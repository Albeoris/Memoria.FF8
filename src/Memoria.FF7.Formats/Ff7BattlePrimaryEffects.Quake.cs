using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryQuakeController(int Target, Ff7BattleBraverPoint Position, int Step) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuakeDraw(Ff7BattleBraverPoint Position, int Scale) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleQuake(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryResourceRelease { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Quake, targets, 1) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeQuakeTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Quake requires the selected actor joints.");
        Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint(target, 0) with { Y = 0 });
        int radius = unchecked((short)(context.UnscaledRadius(target) + 224));
        int step = Math.Min(radius, 1900) / 8;
        pass.Allocate(new Ff7BattlePrimaryQuakeController(target, position, step) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteQuake(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryQuakeController controller = (Ff7BattlePrimaryQuakeController)callback;
        int age = controller.Age;
        int distance = Math.Min(8, Math.Min(age, 22 - age)) * controller.Step;
        int scale = (distance << 12) / 600;
        pass.Emit(new Ff7BattlePrimaryQuakeDraw(controller.Position, scale));
        if (age == 14)
        {
            pass.Contact(controller.Target);
        }
        return age >= 22 ? null : controller with { Age = age + 1 };
    }
}
