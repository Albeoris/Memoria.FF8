using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartEarthRave(Ff7BattleActionState action)
    {
        if (action.PendingDamagePopups is not { } contacts)
        {
            throw new InvalidDataException("FFVII Earth Rave requires ordered attack outcomes.");
        }
        ImmutableArray<short>.Builder damage = ImmutableArray.CreateBuilder<short>(contacts.Length);
        foreach (Ff7BattleHit hit in contacts)
        {
            damage.Add(hit.Damage.Missed ? (short)-1 : (short)Math.Abs(hit.Damage.Damage));
        }
        return StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleEarthRave(EnsurePrimaryEffects(), action.Command.ActorSlot, OrderedReactionTargets(action), damage.MoveToImmutable()));
    }
}
