using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryFlameThrowerController(int Target, Ff7BattleBraverPoint Source, Ff7BattleBraverPoint Delta, bool Blue = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTwinFlameController(int Source, ushort Targets, Ff7BattleBraverPoint Delta, bool Burner, bool DoubleBreath) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRollingFireController(int Source, ushort Targets) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryFlameThrowerStream(IReadOnlyList<Ff7BattleFlameThrowerParticle> Particles, bool RollingFire = false) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleFlameThrowerParticle(short X, short Y, short Z, short DeltaX, short DeltaY, short DeltaZ, short Offset, short Velocity, short Acceleration, short Arc, short Lifetime, short Age, bool Blue = false);
public sealed record Ff7BattlePrimaryFlameThrowerDraw(short X, short Y, short Z, int Frame, bool Blue = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    private sealed partial class PrimaryPass
    {
        // All stream callbacks visit the same particle slots, in order, within a pass.
        public List<Ff7BattleFlameThrowerParticle>? FlameParticles;
    }

    public static Ff7BattlePrimaryState ScheduleFlameThrower(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0, bool blue = false, int sourceSelector = 8)
    {
        ValidateTargets(targets);
        if (source is < 0 or > 9 or 3)
        {
            throw new ArgumentOutOfRangeException(nameof(source));
        }
        if (BitOperations.PopCount(targets) > 2)
        {
            throw new NotSupportedException("FFVII Flame Thrower cannot retire more than two simultaneous stream callbacks.");
        }
        byte variant = (blue, sourceSelector) switch
        {
            (false, 8) => 0,
            (true, 8) => 1,
            (true, 9) => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(sourceSelector))
        };
        return ScheduleGroup(state, new(Ff7BattlePrimaryFamily.FlameThrower, targets, 0, Source: source, Variant: variant) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleRollingFire(Ff7BattlePrimaryState state, int source, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryRollingFireController(source, targets) { Owner = owner });
    }

    public static Ff7BattlePrimaryState ScheduleTwinFlame(Ff7BattlePrimaryState state, int source, ushort targets, byte selector, Vector3 origin, Vector3 center, int owner = 0)
    {
        ValidateTargets(targets);
        if (selector is not (0x8B or 0x61 or 0x47))
        {
            throw new ArgumentOutOfRangeException(nameof(selector));
        }
        Ff7BattleBraverPoint delta = Ff7BattleBraverPoint.At((center with { Y = -500 }) - origin);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryTwinFlameController(source, targets, delta, selector == 0x47, selector == 0x61) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static void InitializeFlameThrowerTarget(Ff7BattlePrimaryTargetGroup group, int target, PrimaryPass pass, Ff7BattlePrimaryContext context)
    {
        Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Flame Thrower requires original actor joint selectors.");
        Ff7BattleBraverPoint end = Ff7BattleBraverPoint.At(joint(target, 0));
        Ff7BattleBraverPoint start = Ff7BattleBraverPoint.At(joint(group.Source, group.Variant == 2 ? 9 : 8));
        Ff7BattleBraverPoint delta = new((short)(end.X - start.X), (short)(end.Y - start.Y), (short)(end.Z - start.Z));
        pass.Allocate(new Ff7BattlePrimaryFlameThrowerController(target, start, delta, group.Variant != 0) { Owner = group.Owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteFlameThrower(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is not Ff7BattlePrimaryFlameThrowerStream stream)
        {
            if (callback.Age == 0)
            {
                pass.FlameParticles = [];
                pass.Allocate(new Ff7BattlePrimaryFlameThrowerStream([], callback is Ff7BattlePrimaryRollingFireController) { Owner = callback.Owner });
            }
            if (callback.Age < (callback is Ff7BattlePrimaryRollingFireController ? 58 : 18))
            {
                pass.FlameParticles ??= [.. pass.Slots.OfType<Ff7BattlePrimaryFlameThrowerStream>().First().Particles];
                Ff7BattlePrimaryContext context = pass.Context ?? throw new InvalidOperationException("FFVII Flame Thrower requires the battle random source.");
                if (callback is Ff7BattlePrimaryRollingFireController rolling)
                {
                    EmitRollingFire(rolling, pass.FlameParticles, context);
                }
                else if (callback is Ff7BattlePrimaryTwinFlameController twin)
                {
                    EmitTwinFlames(twin, pass.FlameParticles, context);
                }
                else
                {
                    Ff7BattlePrimaryFlameThrowerController controller = (Ff7BattlePrimaryFlameThrowerController)callback;
                    EmitFlames(controller.Source, controller.Delta, controller.Age, controller.Blue, pass.FlameParticles, context.NextCrt);
                }
            }
            if (callback is Ff7BattlePrimaryRollingFireController fire)
            {
                if (fire.Age == 0)
                {
                    pass.PositionedSounds.Add(new(136, -1, 64));
                }
                if (fire.Age == 50)
                {
                    pass.ContactMask(fire.Targets);
                }
                if (fire.Age == 78)
                {
                    pass.PositionedSounds.Add(new(0, -1, 64));
                    return null;
                }
                return fire with { Age = fire.Age + 1 };
            }
            if (callback.Age == 30)
            {
                if (callback is Ff7BattlePrimaryTwinFlameController twin)
                {
                    pass.ContactMask(twin.Targets);
                }
                else
                {
                    pass.Contact(((Ff7BattlePrimaryFlameThrowerController)callback).Target);
                }
                pass.ReleaseSound(478, 15);
                pass.ReleaseSound(506, 15);
                return null;
            }
            return callback with { Age = callback.Age + 1 };
        }

        List<Ff7BattleFlameThrowerParticle> particles = pass.FlameParticles ??= [.. stream.Particles];
        bool drew = false;
        for (int index = 0; index < particles.Count; index++)
        {
            Ff7BattleFlameThrowerParticle particle = particles[index];
            if (particle.Lifetime == 0)
            {
                continue;
            }
            int travel = Ff7BattleSearchScopeEffect.Sine(particle.Arc * particle.Age / 20);
            short x = (short)(particle.X + ((particle.DeltaX * travel) >> 12));
            short y = (short)(particle.Y + ((particle.DeltaY * travel) >> 12) + particle.Offset);
            if (stream.RollingFire && y > 0)
            {
                y = (short)(-pass.Context!.NextCrt() % 100);
            }
            short z = (short)(particle.Z + ((particle.DeltaZ * travel) >> 12));
            pass.Emit(new Ff7BattlePrimaryFlameThrowerDraw(x, y, z, particle.Age * 10 / particle.Lifetime, particle.Blue));
            drew = true;
            short age = (short)(particle.Age + 1);
            particles[index] = age >= particle.Lifetime ? default : particle with { Age = age, Offset = (short)(particle.Offset + particle.Velocity), Velocity = (short)(particle.Velocity + particle.Acceleration) };
        }
        if (!drew && pass.Slots.Count(slot => slot is not null) <= 2)
        {
            return null;
        }
        return stream with { Age = stream.Age + 1, Particles = particles.AsReadOnly() };
    }

    private static void EmitTwinFlames(Ff7BattlePrimaryTwinFlameController twin, List<Ff7BattleFlameThrowerParticle> particles, Ff7BattlePrimaryContext context)
    {
        int angle = 512 - twin.Age * 56;
        for (int side = 0; side < 2; side++)
        {
            short yaw = (short)(side == 0 ? angle : -angle);
            Ff7BattleSearchScopeBasis rotation = Ff7BattleEffectMatrix.RotateZyx(new(0, yaw, 0));
            Ff7BattleBraverPoint delta = Ff7BattleEffectMatrix.Transform(twin.Delta, rotation);
            Vector3 position;
            if (twin.Burner)
            {
                position = context.ActorPoint(twin.Source, 2, new(side == 0 ? -300 : 300, -400, -1061));
            }
            else
            {
                Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII twin flames require the original source joints.");
                position = joint(twin.Source, 8 + side);
            }
            // The alternate palette flips after each batch, so every pair starts on palette zero.
            EmitFlames(Ff7BattleBraverPoint.At(position), delta, twin.Age, twin.DoubleBreath && side == 1, particles, context.NextCrt);
        }
    }

    private static void EmitRollingFire(Ff7BattlePrimaryRollingFireController controller, List<Ff7BattleFlameThrowerParticle> particles, Ff7BattlePrimaryContext context)
    {
        ReadOnlySpan<short> offsets = [-300, -50, 50, 300];
        Vector3 origin = context.ActorPoint(controller.Source, 2, Vector3.Zero);
        foreach (short x in offsets)
        {
            int y = Math.Abs(x) == 300 ? 150 : 300;
            Vector3 position = context.ActorPoint(controller.Source, 2, new(x, y, 0));
            Vector3 direction = context.ActorPoint(controller.Source, 2, new(x * 8, y * 8, 2400)) - origin;
            EmitFlames(Ff7BattleBraverPoint.At(position), Ff7BattleBraverPoint.At(direction), controller.Age, false, particles, context.NextCrt, rolling: true);
        }
    }

    private static void EmitFlames(Ff7BattleBraverPoint source, Ff7BattleBraverPoint delta, int age, bool blue, List<Ff7BattleFlameThrowerParticle> particles, Func<int> random, bool rolling = false)
    {
        int wave = Ff7BattleSearchScopeEffect.Sine((age << 12) / 6) >> 2;
        int index = 0;
        int spread = rolling ? 100 : 200;
        for (int count = 0; count < (rolling ? 2 : 4); count++)
        {
            while (index < particles.Count && particles[index].Lifetime != 0)
            {
                index++;
            }
            if (index >= 200)
            {
                throw new InvalidOperationException("FFVII Flame Thrower exhausted its native particle pool.");
            }
            if (index == particles.Count)
            {
                particles.Add(default);
            }
            short lifetime = (short)(10 + random() % 15);
            short x = (short)(source.X + random() % spread - spread / 2);
            short y = (short)(source.Y + random() % spread - spread / 2);
            short z = (short)(source.Z + random() % spread - spread / 2);
            int scale = 3584 + wave + random() % 1024;
            short dx = (short)((delta.X * scale) >> 12);
            short dy = (short)((delta.Y * scale) >> 12);
            short dz = (short)((delta.Z * scale) >> 12);
            short acceleration = (short)(-5 - random() % (rolling ? 5 : 15));
            short arc = (short)(rolling ? 1024 + random() % 128 : 1088 + random() % 384);
            particles[index] = new(x, y, z, dx, dy, dz, 0, 75, acceleration, arc, lifetime, 0, blue);
            index++;
        }
    }
}
