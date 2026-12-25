using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryLightShellController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLightShellLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Step = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryLightShellDraw(int Resource, Ff7BattleBraverPoint Position, int Frame, int Scale, byte Weight = 255) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleLightShell(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.LightShell, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeLightShellTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Light Shell requires the source and target joints.");
        Ff7BattleBraverPoint origin = Ff7BattleBraverPoint.At(joint(group.Source, 8));
        Ff7BattleBraverPoint destination = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryLightShellController(target, origin, destination) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteLightShell(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryLightShellController controller)
        {
            if (age == 0)
            {
                Ff7BattleBraverPoint origin = controller.Origin;
                Ff7BattleBraverPoint end = controller.Destination;
                Ff7BattleBraverPoint step = new((short)((end.X - origin.X) / 20), (short)((end.Y - origin.Y) / 20), (short)((end.Z - origin.Z) / 20));
                pass.Allocate(new Ff7BattlePrimaryLightShellLayer(1, origin, step) { Owner = controller.Owner });
            }
            if (age is >= 19 and < 28)
            {
                Ff7BattlePrimaryContext context = pass.Context!;
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Light Shell requires the selected actor joint.");
                if (age == 20)
                {
                    pass.Contact(controller.Target);
                    pass.Allocate(new Ff7BattlePrimaryLightShellLayer(0, Ff7BattleBraverPoint.At(joint(controller.Target, 0))) { Owner = controller.Owner });
                    pass.PositionedSounds.Add(new(393, controller.Target, 64));
                }
                short Scatter(float value) => (short)((short)value + context.NextCrt() % 1600 - 800);
                for (int i = 0; i < 3; i++)
                {
                    Vector3 center = joint(controller.Target, 0);
                    Ff7BattleBraverPoint spark = new(Scatter(center.X), Scatter(center.Y), Scatter(center.Z));
                    pass.Allocate(new Ff7BattlePrimaryLightShellLayer(15 + i, spark) { Owner = controller.Owner });
                }
            }
            return age == 39 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryLightShellLayer layer = (Ff7BattlePrimaryLightShellLayer)callback;
        Ff7BattleBraverPoint position = layer.Position;
        if (layer.Resource == 0)
        {
            pass.Emit(new Ff7BattlePrimaryLightShellDraw(0, position, age, 4096 + age * 800, Ff7BattleStageFade.Alpha((short)(age * 256))));
            return age == 14 ? null : layer with { Age = age + 1 };
        }
        if (layer.Step is null)
        {
            pass.Emit(new Ff7BattlePrimaryLightShellDraw(layer.Resource, position, age, 8192));
            return age == 5 ? null : layer with { Age = age + 1 };
        }

        // Eleven positions span the world origin. The second submits three overlapping quads.
        for (int index = 0; index < 11; index++)
        {
            int numerator = 6 - index;
            Ff7BattleBraverPoint point = new((short)(position.X * numerator / 6), (short)(position.Y * numerator / 6), (short)(position.Z * numerator / 6));
            if (index == 1)
            {
                int scale = 8192 + (Ff7BattleSearchScopeEffect.Sine(age * 1024) >> 1);
                pass.Emit(new Ff7BattlePrimaryLightShellDraw(2, point, 0, scale));
                pass.Emit(new Ff7BattlePrimaryLightShellDraw(3, point, 0, 4096));
            }
            pass.Emit(new Ff7BattlePrimaryLightShellDraw(index == 0 ? 1 : index + 3, point, 0, 4096));
        }
        return age == 19 ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(position, layer.Step) };
    }
}
