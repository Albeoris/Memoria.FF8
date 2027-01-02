using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryShowerController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShowerLayer(int Resource, Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Step = default, int Scale = 4096, short Angle = 0, int Frame = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShowerDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale, byte Weight, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleShower(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.Shower, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeShowerTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Shower requires posed joints.");
        Ff7BattleBraverPoint from = Ff7BattleBraverPoint.At(joint(group.Source, 9));
        Ff7BattleBraverPoint to = Ff7BattleBraverPoint.At(joint(target, 0));
        pass.Allocate(new Ff7BattlePrimaryShowerController(target, from, to) { Owner = group.Owner });
        pass.PositionedSounds.Add(new(287, group.Source, 0));
    }

    private static Ff7BattlePrimaryCallback? ExecuteShower(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryShowerController controller)
        {
            Ff7BattleBraverPoint to = controller.Destination;
            if (age == 0)
            {
                Ff7BattleBraverPoint from = controller.Origin;
                short yaw = Ff7BattleEffectMatrix.ProjectileYaw(from, to);
                pass.Allocate(new Ff7BattlePrimaryShowerLayer(-1, new(from.X, from.Y, from.Z), Scale: WaterSpraySpeed(from, to), Angle: yaw) { Owner = controller.Owner });
            }
            if (age == 32)
            {
                pass.PositionedSounds.Add(new(267, controller.Target, 0));
            }
            if (age is >= 41 and <= 47)
            {
                pass.Allocate(new Ff7BattlePrimaryShowerLayer(5, WaterSprayRing(context, controller.Target, age), Scale: 12288) { Owner = controller.Owner });
                pass.Allocate(new Ff7BattlePrimaryShowerLayer(4, WaterSpraySplash(context, controller.Target), Scale: 8192) { Owner = controller.Owner });
            }
            if (age == 48)
            {
                pass.Allocate(new Ff7BattlePrimaryShowerLayer(0, new(to.X, to.Y, to.Z)) { Owner = controller.Owner });
            }
            if (age == 90)
            {
                pass.Contact(controller.Target);
            }
            return age == 99 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryShowerLayer layer = (Ff7BattlePrimaryShowerLayer)callback;
        Ff7BattleParticlePoint point = layer.Position;
        switch (layer.Resource)
        {
            case -1:
                int radius = 320 + (Ff7BattleSearchScopeEffect.Sine(age * 64) * 320 >> 12);
                short angle = (short)(context.NextCrt() & 4095);
                Ff7BattleParticlePoint step = WaterSprayStep(age, layer.Angle, layer.Scale);
                pass.Allocate(new Ff7BattlePrimaryShowerLayer(1, point, step, radius, angle, age >> 1) { Owner = layer.Owner });
                return age == 31 ? null : layer with { Age = age + 1 };
            case 0:
                int scale = 2048 + 200 * age;
                Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(UltimaBeamTilt, scale, scale, scale);
                pass.Emit(new Ff7BattlePrimaryShowerDraw(0, point, 0, scale, Ff7BattleStageFade.Alpha((short)(age * 64)), basis));
                if (age < 35)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        Ff7BattleParticlePoint velocity = WaterSprayVelocity(context.NextCrt);
                        int size = 1536 + (context.NextCrt() % 3 << 8);
                        pass.Allocate(new Ff7BattlePrimaryShowerLayer(2, point with { Y = 0 }, velocity, size) { Owner = layer.Owner });
                    }
                }
                return age == 59 ? null : layer with { Age = age + 1 };
            case 1:
                pass.Emit(new Ff7BattlePrimaryShowerDraw(1, point, layer.Frame, 8192, 255));
                short x = (short)(point.X + (WaveCosine(layer.Angle) * layer.Scale >> 12));
                short y = (short)(point.Y + (Ff7BattleSearchScopeEffect.Sine(layer.Angle) * layer.Scale >> 12));
                pass.Emit(new Ff7BattlePrimaryShowerDraw(3, new(x, y, point.Z), 0, layer.Scale * 5, 255));
                return age == 31 ? null : layer with { Age = age + 1, Position = WaterSprayAdvance(point, layer.Step), Angle = (short)(layer.Angle + 256) };
            case 2:
                pass.Emit(new Ff7BattlePrimaryShowerDraw(2, point, 0, layer.Scale, ExpandEffectBrightness(Math.Min(8, 30 - age) << 4)));
                return age == 29 ? null : layer with { Age = age + 1, Position = WaterSprayAdvance(point, layer.Step), Step = layer.Step with { Y = (short)(layer.Step.Y + 10) } };
            case 4:
            case 5:
                pass.Emit(new Ff7BattlePrimaryShowerDraw(layer.Resource, point, age, layer.Scale, 255));
                return age == (layer.Resource == 4 ? 7 : 11) ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Shower callback.");
        }
    }
}
