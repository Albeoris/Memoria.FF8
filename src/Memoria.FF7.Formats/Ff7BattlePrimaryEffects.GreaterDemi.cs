using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF7.Formats;

public enum Ff7BattleGravityLayer
{
    Trail,
    Orb,
    Ring,
    Lightning,
    Streak,
    Charge
}

public readonly record struct Ff7BattleGravityStreak(short X, short Y, short EndX, short EndY, short LeftX, short LeftY, short RightX, short RightY, int Birth);

public sealed record Ff7BattlePrimaryGravityController(int Source, int Target, bool Third, Ff7BattleBraverPoint Position) : Ff7BattlePrimaryCallback
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BoltBall { get; init; }
}
public sealed record Ff7BattlePrimaryGravityProjectile(bool Third, Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Step) : Ff7BattlePrimaryCallback
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BoltBall { get; init; }
}
public sealed record Ff7BattlePrimaryGravityParticle(bool Third, Ff7BattleGravityLayer Layer, Ff7BattleBraverPoint Position, int Radius, int Index = 0) : Ff7BattlePrimaryCallback
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BoltBall { get; init; }
}
public sealed record Ff7BattlePrimaryGravityStreaks(Ff7BattleBraverPoint Position, IReadOnlyList<Ff7BattleGravityStreak> Streaks) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGravityDraw(bool Third, Ff7BattleGravityLayer Layer, Ff7BattleBraverPoint Position, int Frame, int Scale, int Radius, byte Brightness, int Index = 0, IReadOnlyList<Ff7BattleGravityStreak>? Streaks = null) : Ff7BattlePrimaryDraw
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool BoltBall { get; init; }

    public Ff7BattleSearchScopeBasis RingBasis()
    {
        return Ff7BattleEffectMatrix.RotateYxz(new((short)(Frame * 80), (short)(Frame * 64 + Index * 1024), (short)(Frame * 80)));
    }

    public Ff7BattleBraverPoint RingPoint(Ff7BattleSearchScopeBasis basis, int i)
    {
        int angle = i * 256 + (Third ? Frame * 64 : 0);
        int sine = Ff7BattleSearchScopeEffect.Sine(angle);
        int cosine = (int)(Math.Cos(angle * 0.087890625f * (Math.PI / 180)) * 4096);
        int radius = 500;
        if (Third)
        {
            int phase = (Frame + Index * 15) * 4096 / 30;
            radius = 1000 * (3072 + (Ff7BattleSearchScopeEffect.Sine(phase) * 1024 >> 12)) >> 12;
            sine = sine * cosine >> 12;
        }
        Ff7BattleBraverPoint local = new((short)(sine * radius >> 12), (short)(cosine * radius >> 12), 0);
        return Ff7BattleEffectMatrix.Add(Position, Ff7BattleEffectMatrix.Transform(local, basis));
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGreaterDemi(Ff7BattlePrimaryState state, int source, ushort targets, bool third, int owner = 0)
    {
        ValidateTargets(targets);
        if (source is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        if (third && BitOperations.PopCount(targets) != 1)
        {
            throw new InvalidDataException("FFVII single Demi3 requires one target.");
        }
        return ScheduleGroup(state, new(third ? Ff7BattlePrimaryFamily.Demi3 : Ff7BattlePrimaryFamily.Demi2, targets, 8, Source: source) { Owner = owner });
    }

    private static void InitializeGreaterDemiTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        bool third = group.Family == Ff7BattlePrimaryFamily.Demi3;
        pass.Allocate(new Ff7BattlePrimaryGravityController(group.Source, target, third, third ? GravityJoint(context, target) : new(0, 0, 0)) { Owner = group.Owner, BoltBall = group.Family == Ff7BattlePrimaryFamily.BoltBall });
    }

    private static Ff7BattleBraverPoint GravityJoint(Ff7BattlePrimaryContext context, int slot, int selector = 0)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII gravity magic requires original effect joints.");
        return Ff7BattleBraverPoint.At(joint(slot, selector));
    }

    private static Ff7BattlePrimaryCallback? ExecuteGreaterDemi(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryGravityController controller:
                return AdvanceGravityController(controller, pass);
            case Ff7BattlePrimaryGravityProjectile projectile:
                Ff7BattleBraverPoint point = Ff7BattleEffectMatrix.Add(projectile.Position, projectile.Step);
                pass.Allocate(new Ff7BattlePrimaryGravityParticle(projectile.Third, Ff7BattleGravityLayer.Trail, point, 0) { Owner = projectile.Owner, BoltBall = projectile.BoltBall });
                return projectile.Age == 7 ? null : projectile with { Age = projectile.Age + 1, Position = point };
            case Ff7BattlePrimaryGravityStreaks emitter:
                return AdvanceGravityStreaks(emitter, pass);
            case Ff7BattlePrimaryGravityParticle particle:
                return AdvanceGravityParticle(particle, pass);
            default:
                throw new InvalidDataException("Unknown FFVII gravity callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceGravityController(Ff7BattlePrimaryGravityController controller, PrimaryPass pass)
    {
        Ff7BattlePrimaryContext context = pass.Context!;
        bool third = controller.Third;
        int age = controller.Age - (third ? 4 : 0);
        int target = controller.Target;
        int owner = controller.Owner;
        if (age == -4)
        {
            pass.FadeTo(1024, 4);
            pass.StageRed = 255;
            pass.StageGreen = 255;
            pass.StageBlue = 255;
        }
        if (age == 0)
        {
            Ff7BattleBraverPoint start = GravityJoint(context, controller.Source, controller.BoltBall ? 8 : 0);
            Ff7BattleBraverPoint end = third ? controller.Position : GravityJoint(context, target);
            Ff7BattleBraverPoint step = new((short)((end.X - start.X) / 8), (short)((end.Y - start.Y) / 8), (short)((end.Z - start.Z) / 8));
            pass.Allocate(new Ff7BattlePrimaryGravityProjectile(third, start, step) { Owner = owner, BoltBall = controller.BoltBall });
            pass.PositionedSounds.Add(new(80, -1, 64, Point: start));
        }
        if (age == 8)
        {
            int radius = context.UnscaledRadius(target);
            Ff7BattleBraverPoint position = third ? controller.Position : GravityJoint(context, target);
            if (third)
            {
                for (int i = 0; i < 3; i++)
                {
                    pass.Allocate(new Ff7BattlePrimaryGravityParticle(true, Ff7BattleGravityLayer.Lightning, position, radius, i) { Owner = owner });
                }
            }
            pass.Allocate(new Ff7BattlePrimaryGravityParticle(third, Ff7BattleGravityLayer.Orb, position, radius) { Owner = owner, BoltBall = controller.BoltBall });
            pass.PositionedSounds.Add(new((ushort)(third ? 74 : 75), -1, 64, Point: position));
            if (third)
            {
                pass.Allocate(new Ff7BattlePrimaryGravityStreaks(position, []) { Owner = owner });
            }
            else
            {
                AddGravityRings(pass, owner, false, GravityJoint(context, target), radius, controller.BoltBall);
                pass.Allocate(new Ff7BattlePrimaryGravityParticle(false, Ff7BattleGravityLayer.Lightning, GravityJoint(context, target), radius) { Owner = owner, BoltBall = controller.BoltBall });
            }
        }
        if (third && age == 12)
        {
            AddGravityRings(pass, owner, true, controller.Position, 0);
        }
        if (age == (third ? 15 : 8))
        {
            pass.Contact(target);
            return null;
        }
        return controller with { Age = controller.Age + 1 };
    }

    private static void AddGravityRings(PrimaryPass pass, int owner, bool third, Ff7BattleBraverPoint position, int radius, bool boltBall = false)
    {
        for (int i = 0; i < 2; i++)
        {
            pass.Allocate(new Ff7BattlePrimaryGravityParticle(third, Ff7BattleGravityLayer.Ring, position, radius, i) { Owner = owner, BoltBall = boltBall });
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceGravityParticle(Ff7BattlePrimaryGravityParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        int frame = age;
        int scale;
        int shade = 128;
        bool third = particle.Third;
        switch (particle.Layer)
        {
            case Ff7BattleGravityLayer.Trail:
                scale = third ? 4608 : 3328;
                break;
            case Ff7BattleGravityLayer.Orb:
                if (age >= (third ? 50 : 40))
                {
                    return null;
                }
                if (third)
                {
                    scale = age < 15 ? 256 + age * 9216 / 15 : 9472 + Math.Max(0, age - 35) * 6912 / 15;
                    shade -= Math.Max(0, age - 35) * 128 / 15;
                }
                else
                {
                    scale = 12288 - 12288 * age / 40;
                    shade = Math.Min(128, age * 128 / 20);
                }
                break;
            case Ff7BattleGravityLayer.Ring:
            case Ff7BattleGravityLayer.Charge:
            case Ff7BattleGravityLayer.Lightning:
                int duration;
                (duration, scale) = particle.Layer switch
                {
                    Ff7BattleGravityLayer.Charge => (20, 4096),
                    Ff7BattleGravityLayer.Ring => third ? (40, 2304) : (25, 1536),
                    _ => (third ? 50 : 45, 8192)
                };
                if (age >= duration)
                {
                    return null;
                }
                shade = age < 5 ? age * 128 / 5 : 128 - Math.Max(0, age - duration + 5) * 128 / 5;
                if (particle.Layer != Ff7BattleGravityLayer.Ring)
                {
                    frame = (age + 2 * particle.Index) % 12;
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII gravity particle.");
        }
        pass.Emit(new Ff7BattlePrimaryGravityDraw(third, particle.Layer, particle.Position, frame, scale, particle.Radius, ExpandEffectBrightness(shade), particle.Index) { BoltBall = particle.BoltBall });
        return particle.Layer == Ff7BattleGravityLayer.Trail && age == 4 ? null : particle with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryCallback? AdvanceGravityStreaks(Ff7BattlePrimaryGravityStreaks emitter, PrimaryPass pass)
    {
        int age = emitter.Age;
        IReadOnlyList<Ff7BattleGravityStreak> streaks = emitter.Streaks;
        // Five births per pass fill the twenty slots. Expiration runs after allocation, leaving every fifth pass without births.
        if (age < 40 && age % 5 < 4)
        {
            int first = age % 5 * 5;
            Ff7BattleGravityStreak[] updated = new Ff7BattleGravityStreak[Math.Min(streaks.Count + 5, 20)];
            for (int i = 0; i < streaks.Count; i++)
            {
                updated[i] = streaks[i];
            }
            for (int i = first; i < first + 5; i++)
            {
                updated[i] = CreateGravityStreak(pass.Context!, age);
            }
            streaks = updated;
        }
        if (age == 43)
        {
            return null;
        }
        pass.Emit(new Ff7BattlePrimaryGravityDraw(true, Ff7BattleGravityLayer.Streak, emitter.Position, age, 4096, 0, 17, Streaks: streaks));
        return emitter with { Age = age + 1, Streaks = streaks };
    }

    private static Ff7BattleGravityStreak CreateGravityStreak(Ff7BattlePrimaryContext context, int age)
    {
        int inner = context.NextCrt() % 1500 + 500;
        int outer = inner + context.NextCrt() % 1000 + 1000;
        int angle = context.NextCrt() & 4095;
        int sine = SilkSine(angle);
        int cosine = SilkCosine(angle);
        short x = (short)(outer * sine >> 12);
        short y = (short)(outer * cosine >> 12);
        short endX = (short)(inner * sine >> 12);
        short endY = (short)(inner * cosine >> 12);
        int dx = endY - y;
        int dy = x - endX;
        float unit = 4096f / MathF.Sqrt(dx * dx + dy * dy);
        int nx = (int)((double)dx * unit);
        int ny = (int)((double)dy * unit);
        return new(x, y, endX, endY, (short)((nx + ny) >> 12), (short)((ny - nx) >> 12), (short)((ny - nx) >> 12), (short)((-nx - ny) >> 12), age);
    }
}
