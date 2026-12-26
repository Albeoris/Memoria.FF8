using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryQuakeController(int Target, Ff7BattleBraverPoint Position, int Step, bool Club = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryQuakeDraw(Ff7BattleBraverPoint Position, int Scale, bool Club = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleQuake(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleWithRelease(state, new Ff7BattlePrimaryTargetGroup(Ff7BattlePrimaryFamily.Quake, targets, 1) { Owner = owner });
    }

    private static void InitializeQuakeTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        AllocateQuakeTarget(target, group.Owner, pass, context, club: false);
    }

    private static void AllocateQuakeTarget(int target, int owner, PrimaryPass pass, Ff7BattlePrimaryContext context, bool club)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Quake requires the selected actor joints.");
        Ff7BattleBraverPoint position = Ff7BattleBraverPoint.At(joint(target, 0) with { Y = 0 });
        int radius = unchecked((short)(context.UnscaledRadius(target) + 224));
        int step = Math.Min(radius, 1900) / 8;
        pass.Allocate(new Ff7BattlePrimaryQuakeController(target, position, step, club) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteQuake(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryQuakeController controller = (Ff7BattlePrimaryQuakeController)callback;
        int age = controller.Age;
        int distance = Math.Min(8, Math.Min(age, 22 - age)) * controller.Step;
        int scale = (distance << 12) / 600;
        pass.Emit(new Ff7BattlePrimaryQuakeDraw(controller.Position, scale, controller.Club));
        if (age == 14)
        {
            pass.Contact(controller.Target);
        }
        return age >= 22 ? null : controller with { Age = age + 1 };
    }
}
