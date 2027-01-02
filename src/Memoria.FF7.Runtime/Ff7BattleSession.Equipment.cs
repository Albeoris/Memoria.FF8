using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private readonly HashSet<int> guestEquipmentSlots = [];

    private Ff7BattlePlayerStats? ResidentPlayerStats(int slot)
    {
        return slot is >= 0 and < 3 && !guestEquipmentSlots.Contains(slot) && !IsGuestVitalsSlot(slot) && GetGuestAttack(slot) is null ? party[slot] : null;
    }

    private Ff7EquipmentEffects ResidentEquipment(int slot) => ResidentPlayerStats(slot)?.Equipment ?? default;

    private Ff7MateriaCommandEffect CommandEquipmentEffects(Ff7BattleQueuedCommand command)
    {
        return command.Priority >= 5 && !command.GuestAttack && ResidentPlayerStats(command.ActorSlot) is { } stats ? Ff7NativeLinkedCommandEffects.ForAction(stats.LinkedCommandEffects, command.CommandId, command.Argument) : Ff7MateriaCommandEffect.None;
    }

    private void QueueAddedCut(Ff7BattleQueuedCommand command, Ff7MateriaCommandEffect effects)
    {
        if ((effects & Ff7MateriaCommandEffect.AddedCut) != 0 && command.TargetMask != 0)
        {
            Ff7BattleQueuedCommand strike = new(3, command.ActorSlot, (byte)Ff7BattleCommand.Attack, 0, command.TargetMask) { AddedCut = true };
            state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, strike) };
        }
    }

    private uint BattleStatusImmunities(Ff7BattleActorState actor)
    {
        int slot = actor.Actor.Slot;
        if (slot >= 4)
        {
            return ~Enemy(slot).NativeStatusMask | actor.StatusProtection;
        }
        Ff7EquipmentEffects equipment = ResidentEquipment(slot);
        return equipment.ImmuneStatuses | equipment.PermanentStatuses | actor.StatusProtection | (actor.VincentForm.HasValue ? Ff7VincentBattleForm.ProtectedStatuses : 0);
    }

    private Ff7BattleDamageAffinity ResolveBattleAffinity(int slot, ushort elements, Ff7BattleDamageAffinity fallback)
    {
        if (slot >= 4)
        {
            return ResolveNativeEnemyAffinity(slot, elements);
        }
        if (elements is 0 or ushort.MaxValue || guestEquipmentSlots.Contains(slot) || IsGuestVitalsSlot(slot) || GetGuestAttack(slot) is not null)
        {
            return fallback;
        }
        return fallback | ReadActorElementAffinity(Actor(slot).Actor, elements);
    }

    private static uint WeaponStatuses(Ff7BattleCommand command, Ff7EquipmentEffects equipment)
    {
        return command == Ff7BattleCommand.Flash ? equipment.AttackStatuses | Ff7NativeBattleActionResolver.Death : equipment.AttackStatuses;
    }

    private Ff7BattleAttack? ReadWeaponStatusAttack(Ff7BattleQueuedCommand command, Ff7BattleDamageAction action, ushort flags, ushort elements)
    {
        if (!UsesWeaponDamage(command.CommandId) || Actor(command.ActorSlot).Actor.HitPoints == Ff7NativeBattleDamage.LuckySevensHitPoints)
        {
            return null;
        }
        uint statuses = WeaponStatuses((Ff7BattleCommand)command.CommandId, ResidentEquipment(command.ActorSlot));
        if (statuses == 0)
        {
            return null;
        }
        byte chance = command.CommandId == (byte)Ff7BattleCommand.Flash ? (byte)63
            : visitors.TryGetValue(command.ActorSlot, out Ff7BattleVisitor? visitor) ? visitor.WeaponStatusThreshold
            : Ff7BattleProfile.AddedEffectChance;
        return new(action.Accuracy, 0, 0, 0, 0, 0, 0, 0, 0, action.Formula, action.Power, 0, chance, byte.MaxValue, 0, statuses, elements, (ushort)(flags | 0x10));
    }
}
