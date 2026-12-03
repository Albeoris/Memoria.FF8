using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartResourceProjectile(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        byte? selector = command.CommandId == (byte)Ff7BattleCommand.Throw ? kernel[5].Data.Span[(command.Argument - 128) * 44 + 39] : null;
        Vector3 launch = ImpactAnchor(command.ActorSlot) - new Vector3(0, 100, 0);
        Vector3[] targets = state.Actors.Where(actor => (command.TargetMask & 1 << actor.Actor.Slot) != 0).Select(actor => ImpactAnchor(actor.Actor.Slot)).ToArray();
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleResourceProjectile(EnsurePrimaryEffects(), selector, launch, targets) };
        return action with { ResourceProjectilePending = false, PrimaryCallbacksRunning = true };
    }
}
