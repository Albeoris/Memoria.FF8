namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimarySelfDestructController(int Target, Ff7BattleBraverPoint Origin, int Start) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySelfDestructBurst(Ff7BattleBraverPoint Position, int Start) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimarySelfDestructDraw(Ff7BattleBraverPoint Position, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleSelfDestruct(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.SelfDestruct, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeSelfDestructTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        var joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Self-destruct requires the launch joint.");
        pass.Allocate(new Ff7BattlePrimarySelfDestructController(target, Ff7BattleBraverPoint.At(joint(group.Source, 0)), pass.Tick) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteSelfDestruct(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimarySelfDestructBurst burst)
        {
            int frame = pass.Tick - burst.Start;
            pass.Emit(new Ff7BattlePrimarySelfDestructDraw(burst.Position, frame));
            return frame == 15 ? null : burst;
        }
        Ff7BattlePrimarySelfDestructController controller = (Ff7BattlePrimarySelfDestructController)callback;
        int age = pass.Tick - controller.Start;
        if (age < 10)
        {
            Ff7BattleBraverPoint point = ScatterPoint(controller.Origin, 500, pass.Context!.NextCrt);
            pass.Allocate(new Ff7BattlePrimarySelfDestructBurst(point, pass.Tick) { Owner = controller.Owner });
        }
        if (age == 0)
        {
            pass.Contact(controller.Target);
        }
        return age == 19 ? null : controller;
    }

    private static Ff7BattleBraverPoint ScatterPoint(Ff7BattleBraverPoint origin, int radius, Func<int> random)
    {
        int width = 2 * radius;
        return new((short)(origin.X + random() % width - radius), (short)(origin.Y + random() % width - radius), (short)(origin.Z + random() % width - radius));
    }
}
