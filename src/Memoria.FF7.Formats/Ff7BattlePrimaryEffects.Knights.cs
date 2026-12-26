namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryKnightsController : Ff7BattlePrimaryCallback;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleKnights(Ff7BattlePrimaryState state, int owner = 0)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryKnightsController { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteKnights(Ff7BattlePrimaryKnightsController controller, PrimaryPass pass)
    {
        switch (controller.Age)
        {
            case 55:
                pass.StageRed = 0;
                pass.StageGreen = 0;
                pass.StageBlue = 0;
                pass.FadeTo(4096, 30);
                break;
            case 84:
                pass.HideScene = true;
                break;
            case 1040:
                pass.HideScene = false;
                pass.StageTransparency = 0;
                return null;
        }
        return controller with { Age = controller.Age + 1 };
    }
}
