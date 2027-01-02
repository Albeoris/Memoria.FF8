using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryStardustRayController(Ff7BattleParticlePoint Center, ImmutableArray<byte> Rows, byte Seed = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStardustRayPool(Ff7BattleParticlePoint Center, byte Cursor, ImmutableArray<Ff7BattleParticlePoint> Sky, ImmutableArray<Ff7BattleStardustParticle> Snow, ImmutableArray<Ff7BattleStardustParticle> Stars, ImmutableArray<Ff7BattleStardustParticle> Sparks) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryStardustRayLayer(int Resource, Ff7BattleParticlePoint Position, int Scale, int Step = 0) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleStardustParticle(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, short Acceleration, short Scale, short Angle, short Spin, byte Rays, byte Age = 0);
public sealed record Ff7BattlePrimaryStardustRayDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, int Frame = 0, byte Weight = 255) : Ff7BattlePrimaryDraw
{
    public ImmutableArray<Ff7BattleStardustParticle> Particles { get; init; } = [];
    public ImmutableArray<Ff7BattleParticlePoint> Sky { get; init; } = [];
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleStardustRay(Ff7BattlePrimaryState state, Vector3 center, ImmutableArray<byte> rows)
    {
        if (rows.IsDefaultOrEmpty || rows.Length > 10)
        {
            throw new InvalidDataException("FFVII Stardust Ray requires up to ten ordered hits.");
        }
        return ScheduleWithRelease(state, new Ff7BattlePrimaryStardustRayController(new((short)center.X, -4320, (short)center.Z), rows));
    }

    private static Ff7BattlePrimaryCallback? ExecuteStardustRay(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryStardustRayController controller => AdvanceStardustRay(controller, pass),
            Ff7BattlePrimaryStardustRayPool pool => AdvanceStardustPool(pool, pass),
            Ff7BattlePrimaryStardustRayLayer layer => AdvanceStardustLayer(layer, pass),
            _ => throw new InvalidDataException("FFVII Stardust Ray has an unknown callback.")
        };
    }

    private static Ff7BattlePrimaryCallback? AdvanceStardustRay(Ff7BattlePrimaryStardustRayController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        Ff7BattlePrimaryContext context = pass.Context!;
        Func<int> random = context.NextCrt;
        Ff7BattleParticlePoint center = controller.Center;
        byte seed = controller.Seed;
        if (age == 0)
        {
            seed = (byte)random();
            pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
        }
        if (age is 0 or 31 or 80)
        {
            ushort sound = age == 0 ? (ushort)296 : age == 31 ? (ushort)613 : (ushort)0;
            pass.PositionedSounds.Add(new(sound, -1, 64, Channel: (byte)(age == 31 ? 2 : 1), Point: new(center.X, center.Y, center.Z)));
        }
        pass.HideScene = age is >= 8 and < 72;
        pass.StageTransparency = (short)(Math.Min(8, Math.Min(age, 80 - age)) * 512);
        if (age == 8)
        {
            pass.Allocate(new Ff7BattlePrimaryStardustRayPool(center, seed, [], [], [], []) { Owner = controller.Owner });
        }
        if (age == 54)
        {
            pass.Allocate(new Ff7BattlePrimaryStardustRayLayer(4, new(170, -80, 512), 655, 16) { Owner = controller.Owner });
        }
        if (age is >= 40 and <= 60 && (age & 1) != 0)
        {
            Ff7BattleParticlePoint point = new((short)(center.X + random() % 4608 - 2304), 0, (short)(center.Z + random() % 4608 - 2304));
            int step = (4468 * (2048 + random() % 2560) >> 12) / 6;
            pass.Allocate(new Ff7BattlePrimaryStardustRayLayer(5, point, 0, step) { Owner = controller.Owner });
        }
        if (age >= 40 && age % 4 == 0)
        {
            int row = (age - 40) / 4;
            if (row < controller.Rows.Length)
            {
                int target = controller.Rows[row];
                pass.TargetReactions.Add(new(target, false) { Row = (byte)row });
                Vector3 p = context.JointPoint!(target, 0);
                pass.Allocate(new Ff7BattlePrimaryStardustRayLayer(-1, new((short)p.X, (short)p.Y, (short)p.Z), context.UnscaledRadius(target)) { Owner = controller.Owner });
            }
        }
        return age == 80 ? null : controller with { Age = age + 1, Seed = seed };
    }

    private static Ff7BattlePrimaryCallback? AdvanceStardustLayer(Ff7BattlePrimaryStardustRayLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        Ff7BattleParticlePoint point = layer.Position;
        int scale = layer.Scale;
        int step = layer.Step;
        switch (layer.Resource)
        {
            case -1:
                if (scale <= 0)
                {
                    throw new InvalidDataException("FFVII Stardust Ray requires a positive target radius.");
                }
                Func<int> random = pass.Context!.NextCrt;
                for (int i = 0; i < 4; i++)
                {
                    Ff7BattleParticlePoint hit = new(Jitter(point.X), Jitter(point.Y), Jitter(point.Z));
                    pass.Allocate(new Ff7BattlePrimaryStardustRayLayer(6, hit, 3200 * (2048 + random() % 4096) >> 12) { Owner = layer.Owner });
                }
                return age == 4 ? null : layer with { Age = age + 1 };

                short Jitter(short value) => (short)(value + random() % (2 * scale) - scale);
            case 4:
                pass.Emit(new Ff7BattlePrimaryStardustRayDraw(4, point, scale));
                int x = point.X + (SilkSine(-1234) * step >> 12);
                int y = point.Y + (-SilkCosine(-1234) * step >> 12);
                return age == 20 ? null : layer with { Age = age + 1, Position = new((short)x, (short)y, point.Z), Step = step + (step >> 4) };
            case 5:
                byte opacity = Ff7BattleStageFade.Alpha((short)(Math.Max(0, age - 4) << 9));
                pass.Emit(new Ff7BattlePrimaryStardustRayDraw(5, point, scale, Weight: opacity));
                return age == 12 ? null : layer with { Age = age + 1, Scale = scale + step };
            case 6:
                pass.Emit(new Ff7BattlePrimaryStardustRayDraw(6, point, scale, age));
                return age == 3 ? null : layer with { Age = age + 1 };
            default:
                throw new InvalidDataException("FFVII Stardust Ray has an unknown layer.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceStardustPool(Ff7BattlePrimaryStardustRayPool pool, PrimaryPass pass)
    {
        int age = pool.Age;
        byte cursor = pool.Cursor;
        Func<int> random = pass.Context!.NextCrt;
        ImmutableArray<Ff7BattleParticlePoint> sky = pool.Sky;
        if (age == 0)
        {
            ImmutableArray<Ff7BattleParticlePoint>.Builder stars = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(24);
            for (int i = 0; i < stars.Capacity; i++)
            {
                stars.Add(new((short)(random() % 600), (short)(random() % 300), ++cursor));
            }
            sky = stars.MoveToImmutable();
        }
        else if (age <= 65)
        {
            byte shade = (byte)(Math.Min(8, Math.Min(age, 65 - age)) * 16);
            pass.Emit(new Ff7BattlePrimaryStardustRayDraw(0, default, 4096, Weight: shade) { Sky = sky });
        }
        if (age < 23)
        {
            return pool with { Age = age + 1, Cursor = cursor, Sky = sky };
        }
        int time = age - 23;
        ImmutableArray<Ff7BattleStardustParticle> snow = AdvanceStardustParticles(3, pool.Snow, pool.Center, time, ref cursor, pass);
        ImmutableArray<Ff7BattleStardustParticle> large = AdvanceStardustParticles(1, pool.Stars, pool.Center, time, ref cursor, pass);
        ImmutableArray<Ff7BattleStardustParticle> small = AdvanceStardustParticles(2, pool.Sparks, pool.Center, time, ref cursor, pass);
        return time == 55 ? null : pool with { Age = age + 1, Cursor = cursor, Snow = snow, Stars = large, Sparks = small };
    }

    private static ImmutableArray<Ff7BattleStardustParticle> AdvanceStardustParticles(int resource, ImmutableArray<Ff7BattleStardustParticle> previous, Ff7BattleParticlePoint center, int time, ref byte cursor, PrimaryPass pass)
    {
        if (!previous.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryStardustRayDraw(resource, default, 4096, cursor) { Particles = previous });
        }
        int initial = resource == 3 ? 8 : 6;
        int spawn = time >= 25 ? 0 : Math.Max(initial / 2, initial - time / 2);
        int slots = previous.Length;
        Func<int> random = pass.Context!.NextCrt;
        ImmutableArray<Ff7BattleStardustParticle>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleStardustParticle>(slots + spawn);
        foreach (Ff7BattleStardustParticle particle in previous)
        {
            if (particle.Scale == 0)
            {
                next.Add(default);
                continue;
            }
            if (resource == 3)
            {
                cursor += (byte)(particle.Rays * 3);
            }
            Ff7BattleParticlePoint p = particle.Position;
            Ff7BattleParticlePoint v = particle.Velocity;
            Ff7BattleParticlePoint moved = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
            if (particle.Age == 31 || moved.Y > 0)
            {
                next.Add(default);
                continue;
            }
            int speedY = v.Y + particle.Acceleration;
            next.Add(particle with
            {
                Age = (byte)(particle.Age + 1),
                Position = moved,
                Velocity = v with { Y = (short)Math.Max(0, speedY) },
                Acceleration = (short)(particle.Acceleration - (speedY >= 0 ? 1 : 0)),
                Angle = (short)(particle.Angle + particle.Spin)
            });
        }
        int slot = 0;
        for (int i = 0; i < spawn; i++)
        {
            while (slot < slots && next[slot].Scale != 0)
            {
                slot++;
            }
            int angle = random() % 4096;
            int radius = 80 + random() % 180;
            int cosine = SilkCosine(angle);
            int sine = SilkSine(angle);
            Ff7BattleParticlePoint point = new((short)(center.X + (radius * cosine >> 12)), (short)(center.Y + (resource == 3 ? 0 : radius)), (short)(center.Z + (radius * sine >> 12)));
            short roll = resource == 1 ? ++cursor : (short)0;
            int velocity = 50 + random() % (resource == 1 ? 85 : resource == 2 ? 90 : 80);
            Ff7BattleParticlePoint delta = new((short)(velocity * cosine >> 12), (short)(resource == 3 ? 220 + random() % 110 : 200 + random() % 130), (short)(velocity * sine >> 12));
            short acceleration = (short)(-4 - random() % 4);
            byte rays = resource == 3 ? (byte)(3 + random() % 5) : (byte)0;
            short spin = resource == 1 ? (short)((150 + random() % 220) * ((roll & 1) == 0 ? 1 : -1)) : (short)0;
            int scale = resource switch
            {
                1 => 4320 * (2048 + random() % 5120 - time * 4) >> 12,
                2 => 5120 * (2048 + random() % 4096) >> 12,
                _ => 3891 * (2560 + random() % 4096 - time * 20) >> 12
            };
            Ff7BattleStardustParticle entry = new(point, delta, acceleration, (short)scale, roll, spin, rays);
            if (slot < slots)
            {
                next[slot++] = entry;
            }
            else
            {
                next.Add(entry);
            }
        }
        return next.DrainToImmutable();
    }
}
