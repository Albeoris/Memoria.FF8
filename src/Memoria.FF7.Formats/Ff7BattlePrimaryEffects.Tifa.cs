using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryTifaController(int Source, int Target, byte Technique, Ff7BattleBraverPoint? Anchor = null, int ThrowSlot = -1, int Radius = 0, Ff7BattleBraverPoint? Hand = null, Ff7BattleHomingVector ArcOrigin = default, int StepX = 0, int StepZ = 0, Ff7BattleTifaArena? Arena = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaTrail(int Source, byte Technique, ImmutableArray<Ff7BattleHomingVector> Outer, ImmutableArray<Ff7BattleHomingVector> Inner, int Start = 0) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleTifaSpark(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Step, int Red, int Scale, int Age);
public sealed record Ff7BattlePrimaryTifaSparkField(Ff7BattleBraverPoint Anchor, int Speed, int Life, ImmutableArray<Ff7BattleTifaSpark> Particles) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaArc(Ff7BattleHomingVector Origin, Ff7BattleHomingVector Direction, Ff7BattleHomingVector Normal, int Width, int Speed, int ControllerSlot = -1, int Drift = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaWave(Ff7BattleBraverPoint Position, int Scale, int Step, int Lifetime, int Fade) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaSprite(int Resource, Ff7BattleBraverPoint Position, int Scale, int Palette = 1, int Velocity = 0, int Gravity = 0, int Delay = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaModel(int Resource, Ff7BattleBraverPoint Position, int Scale = 4096, int Step = 0, int Lifetime = 10, int Fade = 6, int Decay = 0, int Height = 0, int VerticalStep = 0, int Yaw = 0, int Spin = 0, int Palette = 0, int ThrowSlot = -1) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTifaTrailDraw(ImmutableArray<Ff7BattleHomingVector> Outer, ImmutableArray<Ff7BattleHomingVector> Inner, int Start) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTifaSparkFieldDraw(ImmutableArray<Ff7BattleTifaSpark> Particles) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTifaArcDraw(Ff7BattleHomingVector Origin, Ff7BattleHomingVector A, Ff7BattleHomingVector B) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTifaWaveDraw(Ff7BattleBraverPoint Position, int Scale, int Fade) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTifaSpriteDraw(int Resource, Ff7BattleBraverPoint Position, int Scale, int Frame, int Palette = 1) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTifaModelDraw(int Resource, Ff7BattleBraverPoint Position, int Scale, Ff7BattleSearchScopeBasis? Basis = null, byte Weight = 255, int Palette = 0, Ff7BattleTifaArena? Arena = null, bool Shadow = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleTifa(Ff7BattlePrimaryState state, int source, ushort targets, byte technique, int owner = 0)
    {
        ValidateTargets(targets);
        if (!BitOperations.IsPow2(targets) || technique is < 1 or > 6)
        {
            throw new InvalidDataException("A Tifa strike requires a single target and its action selector.");
        }
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryTifaController(source, BitOperations.TrailingZeroCount(targets), technique) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteTifa(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryTifaController controller:
                return AdvanceTifaController(controller, pass);
            case Ff7BattlePrimaryTifaThrow motion:
                return AdvanceTifaThrow(motion, pass);
            case Ff7BattlePrimaryTifaDolphin dolphin:
                return AdvanceDolphin(dolphin, pass);
            case Ff7BattlePrimaryTifaTrail trail:
                return AdvanceTifaTrail(trail, pass);
            case Ff7BattlePrimaryTifaSparkField field:
                return AdvanceTifaSparkField(field, pass);
            case Ff7BattlePrimaryTifaRock rock:
                return AdvanceTifaRock(rock, pass);
            case Ff7BattlePrimaryTifaCharge charge:
                return AdvanceTifaCharge(charge, pass);
            case Ff7BattlePrimaryTifaStreak streak:
                return AdvanceTifaStreak(streak, pass);
            case Ff7BattlePrimaryTifaArc { ControllerSlot: >= 0 } heavenArc:
                return AdvanceTifaHeavenArc(heavenArc, pass);
            case Ff7BattlePrimaryTifaArc arc:
                var a = arc.Origin.Move(arc.Direction, arc.Speed * (age + 1));
                var b = a.Move(arc.Normal, arc.Width * (age == 0 ? 1 : 3 - age));
                pass.Emit(new Ff7BattlePrimaryTifaArcDraw(arc.Origin, a, b));
                int turn = 30 + pass.Context!.NextCrt() % 60;
                return age == 3 ? null : arc with { Age = age + 1, Normal = arc.Normal.Turn(arc.Direction, turn) };
            case Ff7BattlePrimaryTifaWave wave:
                int fade = Math.Max(0, age - wave.Fade) * (4096 / (wave.Lifetime - wave.Fade));
                pass.Emit(new Ff7BattlePrimaryTifaWaveDraw(wave.Position, wave.Scale, fade));
                return age == wave.Lifetime ? null : wave with { Age = age + 1, Scale = wave.Scale + wave.Step, Step = wave.Step - (wave.Step >> 2) };
            case Ff7BattlePrimaryTifaSprite { Resource: 2 } drop:
                return AdvanceDolphinDrop(drop);
            case Ff7BattlePrimaryTifaSprite sprite:
                pass.Emit(new Ff7BattlePrimaryTifaSpriteDraw(sprite.Resource, sprite.Position, sprite.Scale, age, sprite.Palette));
                return age == 7 ? null : sprite with { Age = age + 1 };
            case Ff7BattlePrimaryTifaModel { Resource: 7 } ring:
                int alpha = Math.Max(0, age - ring.Fade) * (4096 / (ring.Lifetime - ring.Fade));
                pass.Emit(new Ff7BattlePrimaryTifaModelDraw(7, ring.Position, ring.Scale, Weight: Ff7BattleStageFade.Alpha((short)alpha)));
                int step = ring.Decay == 0 ? ring.Step : ring.Step - ring.Step / ring.Decay;
                return age == ring.Lifetime ? null : ring with { Age = age + 1, Scale = (short)(ring.Scale + ring.Step), Step = step };
            case Ff7BattlePrimaryTifaModel { Resource: 6 } dive:
                return AdvanceMeteorDive(dive, pass);
            case Ff7BattlePrimaryTifaModel { Resource: 4 or 8 or 9 or 10 or 11 or 12 } blast:
                return AdvanceTifaBlastModel(blast, pass);
            case Ff7BattlePrimaryTifaModel { Resource: 5, Lifetime: 2 } impact:
                ReadOnlySpan<int> profile = [2560, 4096, 1024];
                pass.Emit(new Ff7BattlePrimaryTifaModelDraw(impact.Resource, impact.Position, impact.Scale * profile[age] >> 12));
                return age == 2 ? null : impact with { Age = age + 1 };
            case Ff7BattlePrimaryTifaModel { Resource: 5 } model:
                ReadOnlySpan<int> sizes = [512, 1280, 4096, 1024, 256];
                pass.Emit(new Ff7BattlePrimaryTifaModelDraw(model.Resource, model.Position, model.Scale * sizes[age] >> 12));
                return age == 4 ? null : model with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Tifa callback.");
        }
    }

    private static Ff7BattlePrimaryTifaController? AdvanceTifaController(Ff7BattlePrimaryTifaController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        int source = controller.Source;
        int owner = controller.Owner;
        int target = controller.Target;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        if (controller.Technique == 3)
        {
            return AdvanceTifaMeteodrive(controller, pass);
        }
        if (controller.Technique == 4)
        {
            return AdvanceDolphinBlow(controller, pass);
        }
        if (controller.Technique == 5)
        {
            return AdvanceMeteorStrike(controller, pass);
        }
        if (controller.Technique == 6)
        {
            return AdvanceFinalHeaven(controller, pass);
        }
        if (controller.Technique == 1)
        {
            switch (age)
            {
                case 11:
                    pass.Allocate(new Ff7BattlePrimaryTifaTrail(source, 1, [], []) { Owner = owner });
                    break;
                case 12:
                    var origin = TifaContactPoint(controller, context, false);
                    controller = controller with { Anchor = origin };
                    LaunchTifaHit(pass, origin, 0, 50, 5120, 4096, 2048);
                    pass.PositionedSounds.Add(new(293, -1, 64, Point: origin));
                    pass.PositionedSounds.Add(new(231, -1, 64, 2, Point: origin));
                    pass.Allocate(new Ff7BattlePrimaryTifaSparkField(origin, 140, 5, []) { Owner = owner });
                    break;
                case 13:
                    pass.Contact(target);
                    break;
                case 14:
                    pass.Allocate(new Ff7BattlePrimaryTifaModel(5, controller.Anchor!) { Owner = owner });
                    LaunchFootDust(pass, source);
                    break;
            }
            if (age is 12 or 13)
            {
                for (int i = 0; i < 8; i++)
                {
                    LaunchTifaArc(pass, controller.Anchor!);
                }
            }
            return age == 28 ? null : controller with { Age = age + 1 };
        }

        switch (age)
        {
            case 0:
                pass.Allocate(new Ff7BattlePrimaryTifaTrail(source, 2, [], []) { Owner = owner });
                var center = context.TargetMaskCenter?.Invoke((ushort)(1 << target)) ?? throw new InvalidOperationException("FFVII Waterkick requires the target mask center.");
                pass.PositionedSounds.Add(new(231, -1, 64, Point: Ff7BattleBraverPoint.At(center)));
                break;
            case 5:
                var origin = TifaContactPoint(controller, context, true);
                controller = controller with { Anchor = origin };
                pass.Allocate(new Ff7BattlePrimaryTifaSparkField(origin, 270, 6, []) { Owner = owner });
                break;
            case 6:
                var point = controller.Anchor!;
                LaunchTifaHit(pass, point, 0, 50, 5120, 4352, 2048);
                int count = 6 + random() % 4;
                for (int i = 0; i < count; i++)
                {
                    LaunchTifaHit(pass, point, 1, 350, 3520, 2560, 1280);
                }
                pass.PositionedSounds.Add(new(293, -1, 64, Point: point));
                pass.Allocate(new Ff7BattlePrimaryTifaWave(point, 2933, 2933, 9, 5) { Owner = owner });
                pass.Contact(target);
                break;
            case 8:
                pass.Allocate(new Ff7BattlePrimaryTifaWave(controller.Anchor!, 2200, 2200, 7, 3) { Owner = owner });
                break;
        }
        return age == 16 ? null : controller with { Age = age + 1 };
    }

    private static Ff7BattleBraverPoint TifaContactPoint(Ff7BattlePrimaryTifaController controller, Ff7BattlePrimaryContext context, bool low)
    {
        var joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Tifa strikes require a target joint.");
        Ff7BattleBraverPoint target = Ff7BattleBraverPoint.At(joint(controller.Target, 0));
        short y = (short)context.ActorPoint(controller.Source, 23, new(0, low ? 200 : 0, 0)).Y;
        return target with { Y = low ? (short)(y - 320) : Math.Max(target.Y, y) };
    }

    private static void LaunchFootDust(PrimaryPass pass, int source)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        var selector = context.JointSelector ?? throw new InvalidOperationException("FFVII dust requires the source joint selectors.");
        int scale = context.ActorScale?.Invoke(source) ?? throw new InvalidOperationException("FFVII dust requires the source scale.");
        pass.SecondaryCallbacks.Add(new Ff7BattleFootDustEmitter(source, selector(source, 11), selector(source, 12), scale));
    }

    private static void LaunchTifaHit(PrimaryPass pass, Ff7BattleBraverPoint anchor, int resource, int spread, int size, int minimum, int variance)
    {
        Func<int> random = pass.Context!.NextCrt;
        short Offset(short value) => (short)(value + random() % (spread * 2) - spread);
        Ff7BattleBraverPoint point = new(Offset(anchor.X), Offset(anchor.Y), Offset(anchor.Z));
        int scale = size * (minimum + random() % variance) >> 12;
        pass.Allocate(new Ff7BattlePrimaryTifaSprite(resource, point, scale) { Owner = pass.CurrentOwner });
    }

    private static Ff7BattleHomingVector TifaDirection(Func<int> random)
    {
        return Ff7BattleHomingVector.Direction(random() % 4096 - 2048, random() % 4096 - 2048, random() % 4096 - 2048, out _);
    }

    private static void LaunchTifaArc(PrimaryPass pass, Ff7BattleBraverPoint origin, int controllerSlot = -1)
    {
        Func<int> random = pass.Context!.NextCrt;
        var axis = TifaDirection(random);
        int drift = 126 + random() % 96;
        int width = controllerSlot >= 0 ? (1000 + random() % 300) / 10 : 400 + random() % 100;
        int speed = controllerSlot >= 0 ? 4500 : 900 + random() % 200;
        var normal = Ff7BattleHomingVector.Direction(-axis.Y - axis.Z, axis.X - axis.Z, axis.X + axis.Y, out _);
        normal = normal.Turn(axis, random() & 4095);
        pass.Allocate(new Ff7BattlePrimaryTifaArc(new(origin.X, origin.Y, origin.Z), axis, normal, width, speed, controllerSlot, drift) { Owner = pass.CurrentOwner });
    }

    private static Ff7BattlePrimaryTifaSparkField? AdvanceTifaSparkField(Ff7BattlePrimaryTifaSparkField field, PrimaryPass pass)
    {
        if (!field.Particles.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryTifaSparkFieldDraw(field.Particles));
        }
        int age = field.Age;
        if (age == field.Life + 3)
        {
            return null;
        }
        int remaining = 0;
        foreach (var spark in field.Particles)
        {
            if (spark.Age < field.Life)
            {
                remaining++;
            }
        }
        var particles = ImmutableArray.CreateBuilder<Ff7BattleTifaSpark>(remaining + (age < 3 ? 20 : 0));
        foreach (var spark in field.Particles)
        {
            if (spark.Age < field.Life)
            {
                particles.Add(spark with { Age = spark.Age + 1, Position = AddCidParticleStep(spark.Position, spark.Step), Scale = spark.Scale - spark.Age * 2 });
            }
        }
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleParticlePoint origin = new(field.Anchor.X, field.Anchor.Y, field.Anchor.Z);
        while (particles.Count < particles.Capacity)
        {
            var axis = TifaDirection(random);
            int speed = field.Speed + random() % (field.Speed >> 1);
            Ff7BattleParticlePoint step = new((short)(axis.X * speed >> 12), (short)(axis.Y * speed >> 12), (short)(axis.Z * speed >> 12));
            particles.Add(new(origin, step, random() % 48, 800 * (2560 + random() % 2048) >> 12, 0));
        }
        return field with { Age = age + 1, Particles = particles.MoveToImmutable() };
    }

    private static Ff7BattlePrimaryTifaTrail? AdvanceTifaTrail(Ff7BattlePrimaryTifaTrail trail, PrimaryPass pass)
    {
        if (trail.Technique == 6)
        {
            return AdvanceTifaHandTrail(trail, pass);
        }
        int age = trail.Age;
        bool low = trail.Technique == 2;
        int window = low ? 7 : 6;
        int start = trail.Start;
        if (low || age < window)
        {
            Ff7BattlePrimaryContext context = pass.Context!;
            var root = VectorAt(low ? 16 : 1);
            var foot = VectorAt(23);
            if (low)
            {
                root = root with { Y = 0 };
            }
            var direction = Ff7BattleHomingVector.Between(root, low ? foot with { Y = 0 } : foot, out _);
            var outer = low ? foot.Move(direction, 300) : root.Move(direction, 600);
            var inner = low ? foot with { Y = -60 } : root.Move(direction, 300);
            int step = low ? 128 : 192;
            trail = trail with { Outer = AppendTifaTrail(trail.Outer, root, outer, step), Inner = AppendTifaTrail(trail.Inner, root, inner, step) };

            Ff7BattleHomingVector VectorAt(int bone)
            {
                Vector3 p = context.ActorPoint(trail.Source, bone, Vector3.Zero);
                return new((short)p.X, (short)p.Y, (short)p.Z);
            }
        }
        if (age > 0 && start < trail.Outer.Length - 1)
        {
            pass.Emit(new Ff7BattlePrimaryTifaTrailDraw(trail.Outer, trail.Inner, start));
        }
        if (age >= window)
        {
            start += 4;
            if (start >= trail.Outer.Length - 1 || low && age == 12)
            {
                return null;
            }
        }
        return trail with { Age = age + 1, Start = start };
    }

    private static ImmutableArray<Ff7BattleHomingVector> AppendTifaTrail(ImmutableArray<Ff7BattleHomingVector> points, Ff7BattleHomingVector root, Ff7BattleHomingVector current, int step)
    {
        if (points.IsEmpty)
        {
            return [current];
        }
        var previous = points[^1];
        var from = Ff7BattleHomingVector.Between(root, previous, out int fromSquared);
        var to = Ff7BattleHomingVector.Between(root, current, out int toSquared);
        int segments = from.AngleTo(to, out var axis) / step;
        if (segments > 3)
        {
            segments--;
        }
        segments = Math.Max(1, segments);
        int retained = points.Length == 1 ? 0 : points.Length;
        var next = ImmutableArray.CreateBuilder<Ff7BattleHomingVector>(retained + segments + 1);
        if (retained > 0)
        {
            next.AddRange(points);
        }
        next.Add(previous);
        int radius = (int)Math.Sqrt(fromSquared);
        int increment = ((int)Math.Sqrt(toSquared) - radius) / segments;
        for (int i = 1; i < segments; i++)
        {
            radius += increment;
            next.Add(root.Move(from.Turn(axis, i * step), radius));
        }
        next.Add(current);
        return next.MoveToImmutable();
    }
}
