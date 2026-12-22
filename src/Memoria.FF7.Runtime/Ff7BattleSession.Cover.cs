using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private ushort ResolveCoverTarget(Ff7BattleQueuedCommand command, Ff7BattleAttack? record, Ff7BattleDamageAction action, Ff7BattleRng candidateRandom)
    {
        ushort original = command.TargetMask;
        if (original is not (1 or 2 or 4) || (original & (1 << command.ActorSlot)) != 0 || command.StatusCountdown || command.GuestAttack || action.Power == 0)
        {
            return original;
        }
        ushort flags = record?.SpecialFlags ?? party[command.ActorSlot]!.Value.AttackFlags;
        uint statuses = record is null ? ResidentEquipment(command.ActorSlot).AttackStatuses : Ff7NativeBattleStatuses.ReadRecordMask(record);
        if ((flags & 4) != 0 || (statuses & Ff7NativeBattleStatuses.Frog) != 0 || command.CommandId == 0x20 && record?.AttackEffect != byte.MaxValue)
        {
            return original;
        }

        int target = BitOperations.TrailingZeroCount((uint)original);
        int group = FacingGroup(Actor(target).Actor);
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
