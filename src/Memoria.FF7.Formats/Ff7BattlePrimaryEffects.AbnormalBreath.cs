using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleAbnormalBreathSpark(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, int Age, bool Heart);
public sealed record Ff7BattlePrimaryAbnormalBreathController(ushort Targets, Ff7BattleBraverPoint Origin, Ff7BattleBraverPoint Destination) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAbnormalBreathLayer(int Resource, Ff7BattleBraverPoint Position, short Yaw = 0, int Length = 0, Ff7BattleBraverPoint? Step = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleBreathSpiralPoint> Bubbles = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleBraverPoint> Lights = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleAbnormalBreathSpark> Sparks = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryAbnormalBreathDraw(int Resource, Ff7BattleBraverPoint Position, int Age, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleBraverPoint? Step = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleBreathSpiralPoint> Bubbles = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<Ff7BattleAbnormalBreathSpark> Sparks = default) : Ff7BattlePrimaryDraw
{
    public Ff7BattleParticlePoint BubblePosition(Ff7BattleBreathSpiralPoint bubble) => bubble.Position(Position, Step!, Basis!, 256 + Age * 10);
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleAbnormalBreath(Ff7BattlePrimaryState state, ushort targets, Vector3 origin, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryAbnormalBreathController(targets, Ff7BattleBraverPoint.At(origin), Ff7BattleBraverPoint.At(center)) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteAbnormalBreath(Ff7BattlePrimaryCallback callback, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = callback.Age;
        if (callback is Ff7BattlePrimaryAbnormalBreathController controller)
        {
            byte tint = (byte)(4 * Math.Min(16, Math.Min(age, 111 - age)));
            pass.Emit(new Ff7BattlePrimaryGeyserFlashDraw(tint, 0, tint));
            if (age == 0)
            {
                Ff7BattleBraverPoint from = controller.Origin;
                Ff7BattleBraverPoint to = controller.Destination;
                short yaw = Ff7BattleEffectMatrix.ProjectileYaw(from, to);
                short x = (short)(to.X - from.X);
                short z = (short)(to.Z - from.Z);
                int length = (short)((short)(int)Math.Sqrt(x * x + z * z) * 5376 / 2800);
                Ff7BattleBraverPoint step = new((short)((to.X - from.X) / 20), 0, (short)((to.Z - from.Z) / 20));
                pass.Allocate(new Ff7BattlePrimaryAbnormalBreathLayer(2, from, yaw, Step: step, Bubbles: []) { Owner = controller.Owner });
                pass.Allocate(new Ff7BattlePrimaryAbnormalBreathLayer(0, from, (short)(yaw - 1024), length) { Owner = controller.Owner });
            }
            if (age == 48)
            {
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Abnormal Breath requires target joints.");
                ImmutableArray<Ff7BattleBraverPoint>.Builder lights = ImmutableArray.CreateBuilder<Ff7BattleBraverPoint>(BitOperations.PopCount(controller.Targets));
                for (int target = 0; target < 10; target++)
                {
                    if ((controller.Targets & (1 << target)) != 0)
                    {
                        lights.Add(Ff7BattleBraverPoint.At(joint(target, 0)));
                    }
                }
                pass.Allocate(new Ff7BattlePrimaryAbnormalBreathLayer(1, controller.Origin, Lights: lights.MoveToImmutable(), Sparks: []) { Owner = controller.Owner });
                pass.PositionedSounds.Add(new(411, -1, 64));
            }
            if (age == 80)
            {
                pass.ContactMask(controller.Targets);
            }
            return age == 109 ? null : controller with { Age = age + 1 };
        }

        Ff7BattlePrimaryAbnormalBreathLayer layer = (Ff7BattlePrimaryAbnormalBreathLayer)callback;
        switch (layer.Resource)
        {
            case 0:
                int width = 6656 * (256 + age * 10) >> 8;
                Ff7BattleSearchScopeBasis wind = Ff7BattleEffectMatrix.RotateYxz(new((short)(-128 * age), layer.Yaw, 1024));
                pass.Emit(new Ff7BattlePrimaryAbnormalBreathDraw(0, layer.Position, age, Ff7BattleEffectMatrix.Scale(wind, width, layer.Length, width)));
                return age == 44 ? null : layer with { Age = age + 1 };
            case 1:
                return AdvanceAbnormalBreathSparks(layer, pass, context);
            case 2:
                if (!layer.Bubbles.IsEmpty)
                {
                    Ff7BattleSearchScopeBasis yaw = Ff7BattleEffectMatrix.RotateYxz(new(0, layer.Yaw, 0));
                    pass.Emit(new Ff7BattlePrimaryAbnormalBreathDraw(2, layer.Position, age, yaw, layer.Step, layer.Bubbles));
                }
                if (age >= 25 && layer.Bubbles.IsEmpty)
                {
                    return null;
                }
                int spawn = age is >= 1 and < 25 ? 4 : 0;
                return layer with { Age = age + 1, Bubbles = Ff7BattleBreathSpiralPoint.Advance(layer.Bubbles, spawn, 800, context.NextCrt) };
            default:
                throw new InvalidDataException("Unknown FFVII Abnormal Breath layer.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceAbnormalBreathSparks(Ff7BattlePrimaryAbnormalBreathLayer layer, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        int age = layer.Age;
        if (!layer.Sparks.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryAbnormalBreathDraw(3, layer.Position, age, Sparks: layer.Sparks));
        }
        int first = 0;
        while (first < layer.Sparks.Length && layer.Sparks[first].Age == 29)
        {
            first++;
        }
        int spawn = age < 20 ? layer.Lights.Length : 0;
        ImmutableArray<Ff7BattleAbnormalBreathSpark>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleAbnormalBreathSpark>(Math.Min(150, layer.Sparks.Length - first + spawn));
        for (int i = first; i < layer.Sparks.Length; i++)
        {
            Ff7BattleAbnormalBreathSpark spark = layer.Sparks[i];
            Ff7BattleParticlePoint p = spark.Position;
            Ff7BattleParticlePoint v = spark.Velocity;
            Ff7BattleParticlePoint moved = WaterSprayAdvance(p, v);
            next.Add(new(moved, v with { Y = (short)(v.Y + 10) }, spark.Age + 1, spark.Heart));
        }
        if (age < 40)
        {
            int scale = 2048 + 240 * age;
            Ff7BattleSearchScopeBasis basis = Ff7BattleEffectMatrix.Scale(UltimaBeamTilt, scale, scale, scale);
            foreach (Ff7BattleBraverPoint light in layer.Lights)
            {
                pass.Emit(new Ff7BattlePrimaryAbnormalBreathDraw(1, light, age, basis));
                if (age >= 20)
                {
                    continue;
                }
                Ff7BattleParticlePoint point = new(light.X, (short)(-context.NextCrt() % 100), light.Z);
                Ff7BattleParticlePoint speed = WaterSprayVelocity(context.NextCrt);
                bool heart = (context.NextCrt() & 1) != 0;
                if (next.Count == 150)
                {
                    pass.PositionedSounds.Add(new(6, -1, 64));
                    next[0] = next[0] with { Position = point, Velocity = speed, Heart = heart };
                }
                else
                {
                    next.Add(new(point, speed, 0, heart));
                }
            }
        }
        return age == 49 ? null : layer with { Age = age + 1, Sparks = next.MoveToImmutable() };
    }
}
