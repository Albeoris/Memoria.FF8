using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartAireTamStorm(Ff7BattleActionState action)
    {
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleAireTamStorm(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask);
        SetCameraActiveAction();
        return StartTargetEffect(action, primary);
    }
}
