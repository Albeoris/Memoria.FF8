using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    public void ProvokeEnemy(int guestSlot, int enemySlot)
    {
        if (GetGuestAttack(guestSlot) is null || enemySlot < 4 || !CanAct(Actor(guestSlot)) || !IsAlive(Actor(enemySlot)))
        {
            throw new InvalidOperationException("Provocation requires a guest and a living enemy.");
        }
        Replace(Actor(enemySlot) with { ProvokedByGuest = guestSlot });
    }

    private bool CanInterceptEnemyAttack(Ff7BattleActorState actor)
    {
        int slot = actor.Actor.Slot;
        return slot is >= 0 and < 3 && (state.WithdrawnMask.GetValueOrDefault() & (1 << slot)) == 0 && (actor.Actor.Conditions & 8) != 0 &&
            actor.VincentForm is null && CanAct(actor) && Ff7NativeCover.CanIntercept(actor.Actor.Statuses);
    }

    private ushort ResolveCoverTarget(Ff7BattleQueuedCommand command, Ff7BattleAttack? record, Ff7BattleDamageAction action, Ff7BattleRng candidateRandom, out bool consumeProvocation)
    {
        ushort original = command.TargetMask;
        consumeProvocation = false;
        bool singleEnemyAttack = command.ActorSlot >= 4 && original is 1 or 2 or 4 && !command.StatusCountdown && !command.GroupTarget && !action.Healing;
        if (singleEnemyAttack && Actor(command.ActorSlot).ProvokedByGuest is int guest)
        {
            consumeProvocation = true;
            if (GetGuestAttack(guest) is not null && CanInterceptEnemyAttack(Actor(guest)))
            {
                return (ushort)(1 << guest);
            }
        }
        if (original is not (1 or 2 or 4) || (original & (1 << command.ActorSlot)) != 0 || command.StatusCountdown || command.GuestAttack || action.Power == 0)
        {
            return original;
        }
        ushort flags = record?.SpecialFlags ?? party[command.ActorSlot]!.Value.AttackFlags;
        uint statuses = record is null ? ResidentEquipment(command.ActorSlot).AttackStatuses : Ff7NativeBattleStatuses.ReadRecordMask(record);
        if ((statuses & Ff7NativeBattleStatuses.Frog) != 0 || command.CommandId == 0x20 && record?.AttackEffect != byte.MaxValue)
        {
            return original;
        }

        int target = BitOperations.TrailingZeroCount((uint)original);
        int group = FacingGroup(Actor(target).Actor);
        // Guest interception follows the attack's physical category. The resident Cover flag is independent.
        if (singleEnemyAttack && (action.NativePhysicalCategory ?? action.UsePhysicalStats) && GetGuestAttack(target) is IFf7BattleGuestOrdinaryCommands guestTarget &&
            guestTarget.HidesBehindAlly(checked((int)Actor(target).Actor.HitPoints), checked((int)Actor(target).Actor.MaxHitPoints)))
        {
            Ff7BattleActorState? protector = state.Actors.Where(candidate => candidate.Actor.Slot != target && CanInterceptEnemyAttack(candidate) && FacingGroup(candidate.Actor) == group).MaxBy(candidate => candidate.Actor.HitPoints);
            if (protector is not null)
            {
                return (ushort)(1 << protector.Actor.Slot);
            }
        }
        if ((flags & 4) != 0)
        {
            return original;
        }
        Span<Ff7CoverCandidate> candidates = stackalloc Ff7CoverCandidate[3];
        int count = 0;
        for (int slot = 0; slot < 3; slot++)
        {
            int chance = ResidentEquipment(slot).CoverChancePercent;
            if (chance == 0 || (state.WithdrawnMask.GetValueOrDefault() & (1 << slot)) != 0)
            {
                continue;
            }
            Ff7BattleActorState resident = Actor(slot);
            if (resident.VincentForm is null && IsAlive(resident) && FacingGroup(resident.Actor) == group)
            {
                candidates[count++] = new(slot, chance, resident.Actor.Statuses);
            }
        }
        return (ushort)(1 << Ff7NativeCover.SelectTarget(command.ActorSlot, target, candidates[..count], candidateRandom));
    }
}
