using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private readonly record struct VortexProfile(int Height, int Radius, int Drift, int Taper)
    {
        public VortexProfile Approach(VortexProfile end, int elapsed, int duration)
        {
            int amount = elapsed * 4096 / duration;
            int Scale(int diff) => diff * amount >> 12;
            return new(Height + Scale(end.Height - Height), Radius + Scale(end.Radius - Radius), Drift + Scale(end.Drift - Drift), Taper + Scale(end.Taper - Taper));
        }

        public static VortexProfile At(int age)
        {
            VortexProfile start = new(10, 600, 50, 3584);
            VortexProfile moving = new(800, 1100, 250, 3584);
            VortexProfile arrived = new(2600, 2100, 500, 2304);
            VortexProfile peak = new(9000, 4100, 1700, 1312);
            return age switch
            {
                < 17 => start.Approach(moving, age, 17),
                < 27 => moving.Approach(arrived, age - 17, 10),
                < 49 => arrived.Approach(peak, age - 27, 22),
                _ => peak.Approach(new(5000, 1800, 900, 2336), age - 49, 17)
            };
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceFinishingWind(Ff7BattlePrimaryFinishingTouchWind wind, PrimaryPass pass)
    {
        int age = wind.Age;
        short x = wind.StepX;
        short z = wind.StepZ;
        Ff7BattleParticlePoint center = wind.Center;
        if (age is >= 17 and < 27)
        {
            center = center with { X = (short)(center.X + x), Z = (short)(center.Z + z) };
            x -= (short)(x >> 3);
            z -= (short)(z >> 3);
        }
        VortexProfile profile = VortexProfile.At(age);
        Func<int> random = pass.Context!.NextCrt;
        if (age < 66)
        {
            pass.VortexCenter = center;
            pass.VortexRadius = profile.Radius;
            pass.FinishingVortex = RotateFinishingRings(pass.FinishingVortex, profile, random);
            int light = age < 10 ? age * 128 / 10 : age < 54 ? 128 : (66 - age) * 128 / 12;
            pass.Emit(new Ff7BattlePrimaryFinishingTouchWindDraw(center, pass.FinishingVortex.Rings, age, light));
        }
        int groups = age == 23 ? pass.VortexGroups : wind.Groups;
        ImmutableArray<Ff7BattleVortexRock> rocks = AdvanceVortexRocks(wind.Rocks ?? [], center, profile.Radius, groups, age, random);
        if (!rocks.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryFinishingTouchRocksDraw(rocks));
        }
        return age >= 66 && rocks.IsEmpty ? null : wind with { Age = age + 1, Center = center, StepX = x, StepZ = z, Groups = groups, Rocks = rocks };
    }

    private static Ff7BattleVortexField RotateFinishingRings(Ff7BattleVortexField? field, VortexProfile profile, Func<int> random)
    {
        const int count = 16;
        BattleRotationWords phase = field?.Phase ?? default;
        BattleRotationWords rotation = field?.Rotation ?? default;
        ImmutableArray<Ff7BattleVortexRing>.Builder rings = ImmutableArray.CreateBuilder<Ff7BattleVortexRing>(count);
        rings.Count = count;
        for (int i = count - 1; i >= 0; i--)
        {
            BattleRotationWords direction = rotation;
            if (i > 0)
            {
                BattleRotationWords previous = field?.Rings[i - 1].Rotation ?? default;
                direction = new(Jitter(previous.X, 32), Jitter(previous.Y, 32), Jitter(previous.Z, 32));
            }
            int amount = i * 4096 / (count - 1);
            int drift = profile.Drift * (512 + (3584 * amount >> 12)) >> 12;
            Matrix4x4 axis = Ff7BattleEffectMatrix.ScaledYxzMatrix(new(Wave(direction.X), Wave(direction.Y), Wave(direction.Z)), drift);
            int height = -(profile.Height * amount >> 12) + ((int)(axis.M12 * 4096) >> 4);
            Ff7BattleParticlePoint point = new((short)(axis.M11 * 4096), (short)height, (short)(axis.M13 * 4096));
            int taper = SilkSine(SilkSine(amount / 2) / 4);
            int radius = profile.Radius * (4096 - ((4096 - profile.Taper) * taper >> 12)) >> 12;
            rings[i] = new(point, radius, direction);
        }
        phase = new(Jitter(phase.X, 256), Jitter(phase.Y, 256), Jitter(phase.Z, 256));
        rotation = new((short)(rotation.X + Wave(phase.X)), (short)(rotation.Y + Wave(phase.Y)), (short)(rotation.Z + Wave(phase.Z)));
        return new(rings.MoveToImmutable(), phase, rotation);

        short Jitter(short value, int range) => (short)(value + (random() & (range - 1)) - range / 2);
        static short Wave(short angle) => (short)(SilkSine(angle) * 512 >> 12);
    }

    private static ImmutableArray<Ff7BattleVortexRock> AdvanceVortexRocks(ImmutableArray<Ff7BattleVortexRock> rocks, Ff7BattleParticlePoint center, int radius, int groups, int age, Func<int> random)
    {
        // Four fixed callbacks and the airborne groups share the original 51-slot admission limit.
        int retired = 0;
        while (retired < rocks.Length && rocks[retired].Age == 20)
        {
            retired++;
        }
        int active = rocks.Length - retired;
        int spawn = age is >= 32 and <= 54 ? Math.Clamp(51 - 4 - groups - active, 0, 3) : 0;
        int count = active + spawn;
        if (count == 0)
        {
            return [];
        }
        ImmutableArray<Ff7BattleVortexRock>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleVortexRock>(count);
        for (int i = retired; i < rocks.Length; i++)
        {
            Ff7BattleVortexRock rock = rocks[i];
            Ff7BattleParticlePoint point = rock.Position with { Y = (short)(rock.Position.Y + rock.Speed) };
            next.Add(rock with { Age = rock.Age + 1, Position = point, Speed = (short)(rock.Speed + (rock.Speed >> 3)) });
        }
        for (int i = 0; i < spawn; i++)
        {
            int angle = random() & 4095;
            random(); // The sampled offset is discarded by the original position calculation.
            short x = (short)(center.X + (SilkCosine(angle) * radius >> 12));
            short z = (short)(center.Z - (SilkSine(angle) * radius >> 12));
            next.Add(new(new(x, center.Y, z), (short)(-38 - random() % 108), (short)(64 + random() % 230), (short)(48 + random() % 180), (short)(608 + random() % 1408), 0));
        }
        return next.MoveToImmutable();
    }

    private static Ff7BattlePrimaryCallback? AdvanceFinishingDust(Ff7BattlePrimaryFinishingTouchDust dust, PrimaryPass pass)
    {
        bool landing = dust.Landing.HasValue;
        int age = dust.Age;
        int stride = landing ? 1 : 2;
        int emit = landing ? (age < 2 ? 10 : 0) : (age < 65 ? 9 : 0);
        ImmutableArray<Ff7BattleVortexDust> particles = dust.Particles ?? [];
        if (!particles.IsEmpty)
        {
            pass.Emit(new Ff7BattlePrimaryFinishingTouchDustDraw(particles));
        }
        int first = 0;
        while (first < particles.Length && particles[first].Frame + stride >= 16)
        {
            first++;
        }
        int count = particles.Length - first + emit;
        if (count == 0)
        {
            return age == (landing ? 20 : 75) ? null : dust with { Age = age + 1, Particles = [] };
        }
        ImmutableArray<Ff7BattleVortexDust>.Builder next = ImmutableArray.CreateBuilder<Ff7BattleVortexDust>(count);
        for (int i = first; i < particles.Length; i++)
        {
            Ff7BattleVortexDust p = particles[i];
            next.Add(new((short)(p.X + p.StepX), (short)(p.Z + p.StepZ), (short)(p.StepX - (p.StepX >> 3)), (short)(p.StepZ - (p.StepZ >> 3)), p.Scale, (byte)(p.Frame + stride)));
        }
        Func<int> random = pass.Context!.NextCrt;
        Ff7BattleParticlePoint origin = dust.Landing ?? pass.VortexCenter;
        int radius = landing ? dust.Radius : pass.VortexRadius;
        int size = (landing ? Math.Min(1266, 224 + radius) : radius / 3) * 16;
        for (int i = 0; i < emit; i++)
        {
            int angle = random() & 4095;
            int distance = radius + random() % Math.Max(1, radius >> (landing ? 3 : 2));
            int speed = landing ? 90 + random() % 70 + (radius >> 4) : 60 + age * 8 + random() % 50;
            int scale = size * (landing ? 1536 + random() % 2816 : 2048 + age * 8 + random() % 2560) >> 12;
            int cos = SilkCosine(angle);
            int sin = SilkSine(angle);
            short x = (short)(origin.X + (distance * cos >> 12));
            short z = (short)(origin.Z - (distance * sin >> 12));
            next.Add(new(x, z, (short)(speed * cos >> 12), (short)-(speed * sin >> 12), (short)scale, 0));
        }
        return dust with { Age = age + 1, Particles = next.MoveToImmutable() };
    }
}
