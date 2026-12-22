using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private bool CanUseLimit(Ff7BattleActorState actor, ushort attack)
    {
        int index = attack - 0x80;
        if ((uint)index >= limits.Count || animations is not null && !animations.HasLimitAnimation(attack, actor.Identity))
        {
            return false;
        }
        Ff7BattleAttack record = limits[index];
        return record.AdditionalEffect switch
        {
            0x13 => attack == 0x95 && beatRushSymbols.Count != 0,
            0x14 => true,
            0x18 or 0x1A => Ff7NativeBattleActionResolver.SupportsResidentAttack(ReadKernelAttack(record.AdditionalEffectModifier)),
            _ => Ff7NativeBattleActionResolver.SupportsResidentAttack(record)
        };
    }

    private void ResolveSecondaryAttack(Ff7BattleQueuedCommand command, byte effect, byte secondary)
    {
        Ff7BattleAttack record = ReadKernelAttack(secondary);
        Ff7BattleDamageAction action = Ff7BattleDamageAction.FromAttack(record);
        int side = (command.TargetMask & 15) == 0 ? 0x3F0 : 15;
        int candidates = effect == 0x1A ? side & ~command.TargetMask : command.TargetMask;
        ushort targets = Mask(state.Actors.Where(actor => (candidates & 1 << actor.Actor.Slot) != 0 && (actor.Actor.Conditions & 8) != 0 && IsAlive(actor)));
        Ff7BattleQueuedCommand followup = command with { TargetMask = targets, AttackId = secondary };
        foreach (Ff7BattleActorState actor in state.Actors.Where(actor => (targets & 1 << actor.Actor.Slot) != 0).ToArray())
        {
            ApplyHit(followup, actor.Actor.Slot, action, record, record.Elements);
        }
    }
}
