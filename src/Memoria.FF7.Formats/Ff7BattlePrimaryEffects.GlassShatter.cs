using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryGlassController : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGlassFlash(Ff7BattleBraverPoint Origin, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGlassBurst(Ff7BattleBraverPoint Origin, ImmutableArray<Ff7BattleGlassShard> Shards) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryGlassFlashDraw(Ff7BattleBraverPoint Origin, int Scale, int Frame) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryGlassFanDraw(Ff7BattleBraverPoint Origin, ImmutableArray<Ff7BattleParticlePoint> Rim) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryGlassBurstDraw(Ff7BattleBraverPoint Origin, ImmutableArray<Ff7BattleGlassShard> Shards, int Frame) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleGlassShard(Ff7BattleParticlePoint Velocity, BattleRotationWords Spin)
{
    public Matrix4x4 Transform(Ff7BattleBraverPoint origin, int age)
    {
        int x = origin.X;
        int y = origin.Y;
        int z = origin.Z;
        int dx = Velocity.X;
        int dz = Velocity.Z;
        for (int i = 0; i < age; i++)
        {
            x += dx;
            y += Velocity.Y + 200 * i;
            z += dz;
            dx = dx * 3 >> 2;
            dz = dz * 3 >> 2;
        }
        Matrix4x4 transform = Ff7BattleEffectMatrix.ScaledYxzMatrix(new((short)(Spin.X * age), (short)(Spin.Y * age), (short)(Spin.Z * age)), 4096);
        transform.Translation = new((short)x, (short)y, (short)z);
        return transform;
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleGlassShatter(Ff7BattlePrimaryState state, int owner = 0)
    {
        return Schedule(state, new Ff7BattlePrimaryGlassController { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteGlass(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryGlassController:
                if (age < 45)
                {
                    TraceGlassShot(pass, age, callback.Owner);
                }
                else if (!pass.Slots.Any(slot => slot is Ff7BattlePrimaryGlassBurst or Ff7BattlePrimaryGlassFlash))
                {
                    return null;
                }
                break;
            case Ff7BattlePrimaryGlassFlash flash:
                pass.Emit(new Ff7BattlePrimaryGlassFlashDraw(flash.Origin, flash.Scale, age + 4));
                if (age == 3)
                {
                    return null;
                }
                break;
            case Ff7BattlePrimaryGlassBurst burst:
                pass.Emit(new Ff7BattlePrimaryGlassBurstDraw(burst.Origin, burst.Shards, age));
                if (age == 14)
                {
                    return null;
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII glass callback.");
        }
        return callback with { Age = age + 1 };
    }

    private static void TraceGlassShot(PrimaryPass pass, int age, int owner)
    {
        Func<int> random = pass.Context!.NextCrt;
        int yaw = age * 1280 / 45 - 768;
        Ff7BattleParticlePoint ray = new((short)Ff7BattleSearchScopeEffect.Sine(yaw), (short)((random() & 511) - 256), (short)WaveCosine(yaw));
        // Intersect the horizontal ray with the cylindrical glass enclosure.
        const int offset = -4500 - 1700;
        const int radius = 3000;
        const int c = (offset * offset - radius * radius) >> 12;
        int b = 2 * ray.Z * offset >> 12;
        int discriminant = b * b - (c << 14);
        if (discriminant >= 0)
        {
            int root = (int)Math.Sqrt(discriminant);
            Ff7BattleBraverPoint near = GlassPoint(ray, (-b - root) / 2);
            Ff7BattleBraverPoint far = GlassPoint(ray, (-b + root) / 2);
            SpawnGlassShards(pass, near, ray, owner, random);
            SpawnGlassShards(pass, far, ray, owner, random);
            if ((age & 1) == 0)
            {
                EmitGlassFan(pass, near, random);
                EmitGlassFan(pass, far, random);
            }
            if (!pass.GlassBroken)
            {
                pass.PositionedSounds.Add(new(551, -1, 64, Channel: 2, Point: near));
                pass.GlassBroken = true;
            }
        }
        else
        {
            Ff7BattleBraverPoint wall = GlassPoint(ray, (-3300 << 12) / ray.X) with { X = -3300 };
            if (wall.Z is > -3500 and < 700)
            {
                pass.Allocate(new Ff7BattlePrimaryGlassFlash(wall, 16384) { Owner = owner });
            }
            if (!pass.GlassBroken)
            {
                pass.PositionedSounds.Add(new(487, -1, 64, Point: wall));
            }
        }
    }

    private static Ff7BattleBraverPoint GlassPoint(Ff7BattleParticlePoint ray, int distance)
    {
        return new((short)(ray.X * distance >> 12), (short)(-1000 + (ray.Y * distance >> 12)), (short)(-4500 + (ray.Z * distance >> 12)));
    }

    private static void SpawnGlassShards(PrimaryPass pass, Ff7BattleBraverPoint origin, Ff7BattleParticlePoint ray, int owner, Func<int> random)
    {
        ImmutableArray<Ff7BattleGlassShard>.Builder shards = ImmutableArray.CreateBuilder<Ff7BattleGlassShard>(20);
        for (int i = 0; i < 20; i++)
        {
            short yaw = (short)(random() % 1792 - 896);
            short pitch = (short)(random() % 1792 - 896);
            Matrix4x4 matrix = Ff7BattleEffectMatrix.ScaledYxzMatrix(new(pitch, yaw, 0), 512);
            Vector3 velocity = Vector3.TransformNormal(new(ray.X, ray.Y, ray.Z), matrix);
            Ff7BattleParticlePoint step = new((short)velocity.X, (short)velocity.Y, (short)velocity.Z);
            BattleRotationWords spin = new((short)((random() & 1023) - 512), (short)((random() & 1023) - 512), (short)((random() & 1023) - 512));
            shards.Add(new(step, spin));
        }
        pass.Allocate(new Ff7BattlePrimaryGlassBurst(origin, shards.MoveToImmutable()) { Owner = owner });
        pass.Allocate(new Ff7BattlePrimaryGlassFlash(origin, 4096) { Owner = owner });
    }

    private static void EmitGlassFan(PrimaryPass pass, Ff7BattleBraverPoint origin, Func<int> random)
    {
        ImmutableArray<Ff7BattleParticlePoint>.Builder rim = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(8);
        for (int i = 0; i < 8; i++)
        {
            int radius = 1000 + random() % 500;
            rim.Add(new((short)(Ff7BattleSearchScopeEffect.Sine(i << 9) * radius >> 12), (short)(WaveCosine(i << 9) * radius >> 11), 0));
        }
        pass.Emit(new Ff7BattlePrimaryGlassFanDraw(origin, rim.MoveToImmutable()));
    }
}
