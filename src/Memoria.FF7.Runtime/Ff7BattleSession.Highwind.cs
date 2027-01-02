using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartHighwind(Ff7BattleActionState action)
    {
        ushort targets = action.Command.TargetMask;
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleHighwind(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, TargetMaskCenter(targets), OrderedReactionTargets(action), PrimaryContext());
        SetCameraActiveAction();
        return StartTargetEffect(action, primary);
    }
}
