using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleCrawlerBreathState(int LastTarget, ImmutableArray<Ff7BattleBreathSpiralPoint> Flakes, short Yaw = 0, int Wind = 0, int Ice = 0);
public sealed record Ff7BattlePrimaryCrawlerBreathController(int Target, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCrawlerBreathLayer(int Resource, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint? Step = null, short Yaw = 0, int Length = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryCrawlerBreathDraw(int Resource, Ff7BattleBraverPoint Position, byte Weight, Ff7BattleSearchScopeBasis? Basis = null, int Scale = 4096, int Frame = 0, Ff7BattleBraverPoint? Step = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleBreathSpiralPoint> Flakes = default) : Ff7BattlePrimaryDraw
{
    public Ff7BattleParticlePoint FlakePosition(Ff7BattleBreathSpiralPoint flake) => flake.Position(Position, Step!, Basis!, 256);
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleCrawlerBreath(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return ScheduleGroup(state with { CrawlerBreath = new(BitOperations.Log2(targets), []) }, new(Ff7BattlePrimaryFamily.CrawlerBreath, targets, 4, Source: source) { Owner = owner });
    }

    private static void InitializeCrawlerBreathTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Crawler Breath requires posed joints.");
        pass.Allocate(new Ff7BattlePrimaryCrawlerBreathController(target, Ff7BattleBraverPoint.At(joint(group.Source, 8)), Ff7BattleBraverPoint.At(joint(target, 0))) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteCrawlerBreath(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryCrawlerBreathLayer { Resource: 2 } blast)
        {
            pass.Emit(new Ff7BattlePrimaryCrawlerBreathDraw(2, blast.Position, 255, Frame: age));
            return age == 15 ? null : blast with { Age = age + 1 };
        }

        Ff7BattleCrawlerBreathState shared = pass.CrawlerBreath ?? throw new InvalidOperationException("FFVII Crawler Breath lost its shared particle field.");
        if (callback is Ff7BattlePrimaryCrawlerBreathController controller)
        {
            Ff7BattleBraverPoint to = controller.Destination;
            if (age == 0)
            {
                Ff7BattleBraverPoint from = controller.Origin;
                short yaw = Ff7BattleEffectMatrix.ProjectileYaw(from, to);
                short x = (short)(to.X - from.X);
                short z = (short)(to.Z - from.Z);
                int length = (short)((short)(int)Math.Sqrt(x * x + z * z) * 5376 / 2800);
                pass.CrawlerBreath = shared with { Yaw = yaw };
                pass.Allocate(new Ff7BattlePrimaryCrawlerBreathLayer(3, from, new((short)((to.X - from.X) / 20), 0, (short)((to.Z - from.Z) / 20)), yaw) { Owner = controller.Owner });
                pass.Allocate(new Ff7BattlePrimaryCrawlerBreathLayer(0, from, Yaw: (short)(yaw - 1024), Length: length) { Owner = controller.Owner });
            }
            if (age == 20)
            {
                int angle = shared.Yaw + 2048;
                short dx = (short)(Ff7BattleSearchScopeEffect.Sine(angle) * 30 >> 12);
                short dz = (short)(Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 30 >> 12);
                Ff7BattleBraverPoint start = new((short)(to.X - dx * 10), (short)(to.Y + 400), (short)(to.Z - dz * 10));
                pass.Allocate(new Ff7BattlePrimaryCrawlerBreathLayer(1, start, new(dx, 40, dz)) { Owner = controller.Owner });
            }
            if (age == 40)
            {
                pass.Contact(controller.Target);
                pass.PositionedSounds.Add(new(149, controller.Target, 64));
            }
            if (age is >= 37 and <= 43)
            {
                short Scatter(float value) => (short)((short)value + context.NextCrt() % 1000 - 500);
                for (int i = 0; i < 2; i++)
                {
                    Vector3 center = context.JointPoint!(controller.Target, 0);
                    pass.Allocate(new Ff7BattlePrimaryCrawlerBreathLayer(2, new(Scatter(center.X), Scatter(center.Y), Scatter(center.Z))) { Owner = controller.Owner });
                }
            }
            if (age == 49)
            {
                if (controller.Target == shared.LastTarget)
                {
                    pass.CrawlerBreath = null;
                }
                return null;
            }
            return controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryCrawlerBreathLayer layer = (Ff7BattlePrimaryCrawlerBreathLayer)callback;
        switch (layer.Resource)
        {
            case 0:
                Ff7BattleSearchScopeBasis wind = Ff7BattleEffectMatrix.RotateYxz(new((short)(-128 * age), layer.Yaw, 1024));
                pass.Emit(new Ff7BattlePrimaryCrawlerBreathDraw(0, layer.Position, ExpandEffectBrightness(shared.Wind << 4), Ff7BattleEffectMatrix.Scale(wind, 6656, layer.Length, 6656)));
                pass.CrawlerBreath = shared with { Wind = shared.Wind + (age < 8 ? 1 : age > 25 ? -1 : 0) };
                return age == 32 ? null : layer with { Age = age + 1 };
            case 1:
                pass.Emit(new Ff7BattlePrimaryCrawlerBreathDraw(1, layer.Position, Ff7BattleStageFade.Alpha((short)(shared.Ice << 9)), Scale: age * 480));
                if (age > 12)
                {
                    pass.CrawlerBreath = shared with { Ice = shared.Ice + 1 };
                }
                return age == 19 ? null : layer with { Age = age + 1, Position = Ff7BattleEffectMatrix.Add(layer.Position, layer.Step!) };
            case 3:
                return AdvanceCrawlerFlakes(pass, context, shared, layer);
            default:
                throw new InvalidDataException("Unknown FFVII Crawler Breath callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceCrawlerFlakes(PrimaryPass pass, Ff7BattlePrimaryContext context, Ff7BattleCrawlerBreathState shared, Ff7BattlePrimaryCrawlerBreathLayer layer)
    {
        ImmutableArray<Ff7BattleBreathSpiralPoint> flakes = shared.Flakes;
        if (!flakes.IsEmpty)
        {
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.RotateYxz(new(0, layer.Yaw, 0));
            pass.Emit(new Ff7BattlePrimaryCrawlerBreathDraw(3, layer.Position, 255, basis, Step: layer.Step, Flakes: flakes));
        }
        int spawn = layer.Age is >= 1 and < 20 ? Math.Min(8, 200 - flakes.Length) : 0;
        if (flakes.IsEmpty && layer.Age >= 20)
        {
            return null;
        }
        if (!flakes.IsEmpty || spawn != 0)
        {
            pass.CrawlerBreath = shared with { Flakes = Ff7BattleBreathSpiralPoint.Advance(flakes, spawn, 512, context.NextCrt) };
        }
        return layer with { Age = layer.Age + 1 };
    }
}
