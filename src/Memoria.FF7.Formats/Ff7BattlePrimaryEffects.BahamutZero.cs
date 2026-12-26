using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBahamutZero(Ff7BattleSummonSpace Space, int Charge = 0, short Angle = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryZeroRay(short Angle, int Speed, int Width) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryZeroRing : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryZeroGroup(Ff7BattleSummonSpace Space, int Resource, ImmutableArray<Ff7BattleZeroParticle> Particles) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleZeroParticle(short X, short Y, short Angle, short Size);
public sealed record Ff7BattlePrimaryZeroGroupDraw(Ff7BattleSummonSpace Space, int Resource, int Frame, ImmutableArray<Ff7BattleZeroParticle> Particles) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryZeroSkyDraw(int Frame, Ff7BattleSummonSpace Space) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryZeroModelDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, int Fade = 0, BattleRotationWords Rotation = default, int? Height = null, int? Depth = null, int Yaw = 0, bool Screen = false, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBahamutZero(Ff7BattlePrimaryState state, int targetZ, int yaw)
    {
        return Schedule(state, new Ff7BattlePrimaryBahamutZero(new(targetZ, yaw)));
    }

    private static Ff7BattlePrimaryCallback? ExecuteBahamutZero(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryBahamutZero main:
                return AdvanceZero(main, pass);
            case Ff7BattlePrimaryZeroGroup group:
                // The secondary pool has already run when the line emitter starts.
                if (group.Resource != 21 || age > 0)
                {
                    int frame = group.Resource == 21 ? age - 1 : age;
                    pass.Emit(new Ff7BattlePrimaryZeroGroupDraw(group.Space, group.Resource, frame, group.Particles));
                }
                return age == (group.Resource == 8 ? 9 : group.Resource == 20 ? 14 : 15) ? null : group with { Age = age + 1 };
            case Ff7BattlePrimaryZeroRing ring:
                int scale = 4096 - SummonEase(age * 4096 / 10, -0x2FF);
                int fade = age < 5 ? 4096 - age * 4096 / 5 : 0;
                pass.Emit(new Ff7BattlePrimaryZeroModelDraw(10, ZeroMouth(pass), scale, fade, Basis: ZeroJointBasis(pass)));
                return age == 9 ? null : ring with { Age = age + 1 };
            case Ff7BattlePrimaryZeroRay ray:
                int weight = age < 3 ? age * 4096 / 3 : age < 9 ? 4096 : 4096 - (age - 9) * 4096 / 3;
                short angle = (short)(ray.Angle + ray.Speed);
                pass.Emit(new Ff7BattlePrimaryZeroModelDraw(34, ZeroMouth(pass), weight * ray.Width >> 12, Rotation: new(0, 0, angle)));
                return age == 11 ? null : ray with { Age = age + 1, Angle = angle };
            default:
                throw new InvalidDataException("Unknown Bahamut ZERO callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceZero(Ff7BattlePrimaryBahamutZero main, PrimaryPass pass)
    {
        int age = main.Age;
        switch (age)
        {
            case 34:
            case 664:
                pass.HideScene = true;
                break;
            case 655:
                pass.HideScene = false;
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.FadeTo(4096, 10);
                break;
            case 755:
                pass.HideScene = false;
                pass.StageTransparency = 0;
                break;
            case 770:
                return null;
        }
        if (age is >= 5 and < 55)
        {
            ZeroFlash(pass, age - 5, 25, 35, 15);
        }
        if (age is >= 576 and < 591)
        {
            ZeroFlash(pass, age - 576, 6, 9, 6);
        }
        if (age >= 725)
        {
            ZeroFlash(pass, age - 725, 15, 30, 15);
        }
        if (age is >= 35 and < 655 or >= 666 and < 755)
        {
            pass.Emit(new Ff7BattlePrimaryZeroSkyDraw(age, main.Space));
        }
        if (age is >= 35 and < 585)
        {
            ZeroOrbit(pass, main.Space, age);
        }
        if (age is >= 395 and < 530)
        {
            main = ZeroCharge(pass, main);
        }
        if (age is >= 515 and < 585)
        {
            ZeroBeam(pass, main.Space, age - 515);
        }
        if (age is >= 595 and < 755)
        {
            ZeroImpact(pass, main.Space, age);
        }
        return main with { Age = age + 1 };
    }

    private static void ZeroFlash(PrimaryPass pass, int age, int rise, int startFall, int fall)
    {
        int light = Math.Min(65535, (age + 1) * (65536 / rise)) - Math.Max(0, age - startFall + 1) * (65535 / fall);
        pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(light >> 8)));
    }

    private static void ZeroOrbit(PrimaryPass pass, Ff7BattleSummonSpace space, int age)
    {
        int frame = age - 35;
        int fade = frame switch
        {
            < 110 => 0,
            < 200 => 4096,
            < 255 => 4096 - (frame - 200) * 4096 / 55,
            _ => 0
        };
        Ff7BattleParticlePoint origin = space.World(0, 0, 0);
        pass.Emit(new Ff7BattlePrimaryZeroModelDraw(4, origin, 12288, Yaw: space.Yaw));
        pass.Emit(new Ff7BattlePrimaryZeroModelDraw(5, origin, 12288, fade, new(0, (short)(-4 * frame), 0), Yaw: space.Yaw));
        pass.Emit(new Ff7BattlePrimaryZeroModelDraw(17, new(0, 0, 15000), 2048, Screen: true));
        if (age is >= 235 and < 345)
        {
            int path = SummonEase(Math.Min(30, age - 235) * 4096 / 30, 0x180);
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(6, space.World((-500 * path >> 12) - 400, (-700 * path >> 12) - 500, 0), 10240));
        }
        if (age is >= 241 and < 345)
        {
            int path = SummonEase(Math.Min(60, age - 241) * 4096 / 60, 0x180);
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(7, space.World((-1250 * path >> 12) - 1200, (-1500 * path >> 12) - 3000, 0), 12288));
        }
        if (age is >= 258 and < 283)
        {
            int path = Math.Min(3, age - 258) * 4096 / 3;
            int dim = Math.Max(0, age - 261) * 4096 / 22;
            ReadOnlySpan<byte> resources = [0, 1, 3, 2, 3];
            ReadOnlySpan<short> distances = [2000, 1500, 1000, 500, 200];
            for (int i = 0; i < resources.Length; i++)
            {
                int x = ((SilkSine(640) * distances[i] >> 12) * path >> 12) - 1700;
                int y = ((SilkCosine(640) * distances[i] >> 12) * path >> 12) - 4500;
                pass.Emit(new Ff7BattlePrimaryZeroModelDraw(resources[i], space.World(x, y, 0), 8192, dim));
            }
        }
    }

    private static Ff7BattleSearchScopeBasis ZeroJointBasis(PrimaryPass pass)
    {
        Matrix4x4 matrix = pass.Context!.SummonJoint!(6);
        return new(Axis(Vector3.UnitX), Axis(Vector3.UnitY), Axis(Vector3.UnitZ));

        Ff7BattleBraverPoint Axis(Vector3 direction) => Ff7BattleBraverPoint.At(Vector3.TransformNormal(direction * 4096, matrix));
    }

    private static Ff7BattleParticlePoint ZeroMouth(PrimaryPass pass)
    {
        var p = pass.Context!.SummonPoint!(6, new(0, 150, -750));
        return new((short)p.X, (short)p.Y, (short)p.Z);
    }

    private static Ff7BattlePrimaryBahamutZero ZeroCharge(PrimaryPass pass, Ff7BattlePrimaryBahamutZero main)
    {
        int age = main.Age;
        Func<int> random = pass.Context!.NextCrt;
        if (age < 440)
        {
            if (age < 430)
            {
                var group = ImmutableArray.CreateBuilder<Ff7BattleZeroParticle>(8);
                while (group.Count < group.Capacity)
                {
                    int angle = random() & 4095;
                    int radius = 1400 + random() % 600;
                    group.Add(new((short)(SilkSine(angle) * radius >> 12), (short)(SilkCosine(angle) * -radius >> 12), (short)angle, 0));
                }
                pass.Allocate(new Ff7BattlePrimaryZeroGroup(main.Space, 8, group.MoveToImmutable()));
            }
            int size = 2560 * SummonEase((age - 395) * 4096 / 45, 0) >> 12;
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(9, main.Space.World(0, -10000, -10000), size, Math.Max(0, age - 405) * 4096 / 35));
            return main;
        }
        int frame = age - 440;
        int charge = main.Charge;
        short rotation = main.Angle;
        if (frame < 65)
        {
            charge += 4 + (124 * (frame * 4096 / 65) >> 12);
            if (charge >= 256)
            {
                pass.Allocate(new Ff7BattlePrimaryZeroRing());
                charge -= 256;
            }
        }
        if (frame < 63)
        {
            rotation = (short)(rotation + 1024 + (random() & 2047));
            int speed = 32 + (random() & 31);
            if ((random() & 2048) != 0)
            {
                speed = -speed;
            }
            pass.Allocate(new Ff7BattlePrimaryZeroRay(rotation, speed, 1536 + random() % 2560));
        }
        int scale = frame switch
        {
            < 75 => 1024 * SummonEase(frame * 4096 / 75, 0) >> 12,
            < 83 => 1024 + (7168 * SummonEase((frame - 75) * 4096 / 8, 0x4FF) >> 12),
            < 85 => 8192 + (-6656 * SummonEase((frame - 83) * 4096 / 2, 0x1FF) >> 12),
            _ => 1536
        };
        pass.Emit(new Ff7BattlePrimaryZeroModelDraw(11, ZeroMouth(pass), scale));
        return main with { Charge = charge, Angle = rotation };
    }

    private static void ZeroBeam(PrimaryPass pass, Ff7BattleSummonSpace space, int frame)
    {
        int length = 9141 * (Math.Min(frame, 30) * 4096 / 30) >> 12;
        int depth = length * 4096 / 5103;
        int flicker = (frame & 1) == 0 ? 128 : 0;
        if (frame < 15)
        {
            var anchor = pass.Context!.SummonPoint!(6, new(0, -50, -950));
            // Before the cut the joint carries the summon scale. The beam uses a
            // sixfold local extension and then changes to the distant world matrix.
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(12, new((short)anchor.X, (short)anchor.Y, (short)anchor.Z), 2304, flicker, Depth: depth * 6, Basis: ZeroJointBasis(pass)));
            return;
        }
        BattleRotationWords direction = new(512, 2048, 512);
        pass.Emit(new Ff7BattlePrimaryZeroModelDraw(12, space.World(0, -10000, -10000), 384, flicker, direction, Depth: depth, Yaw: space.Yaw));
        if (frame < 30)
        {
            int offset = (SilkSine(512) * (length - 637)) >> 12;
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(13, space.World(0, -10000 + offset, -10000 + offset), 512, Rotation: direction, Yaw: space.Yaw));
            return;
        }
        int end = frame - 30;
        Ff7BattleParticlePoint origin = space.World(0, -3536, -3536);
        int size = 32 * SummonEase(end * 4096 / 40, 0x2FF) >> 12;
        int explosion = -10000 + (SilkSine(512) * (length - 300) >> 12);
        pass.Emit(new Ff7BattlePrimaryZeroModelDraw(16, space.World(0, explosion, explosion), size, Rotation: new(512, 2048, 0), Yaw: space.Yaw));
        if (end < 30)
        {
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(14, origin, 6144 * (end * 4096 / 30) >> 12, Math.Max(0, end - 5) * 4096 / 25, new(-512, 2048, 0), Yaw: space.Yaw));
        }
        pass.Emit(new Ff7BattlePrimaryZeroModelDraw(15, origin, 2 * (end * 4096 / 40), Rotation: new(-512, 2048, 0), Yaw: space.Yaw));
    }

    private static void ZeroImpact(PrimaryPass pass, Ff7BattleSummonSpace space, int age)
    {
        if (age < 605)
        {
            int frame = age - 595;
            int progress = frame < 5 ? frame * 4096 / 5 : 4096 - (frame - 5) * 4096 / 5;
            short roll = (short)(1536 + (1536 * (frame * 4096 / 10) >> 12));
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(18, new(0, -592, 4096), progress >> 2, Rotation: new(0, 0, roll), Screen: true));
        }
        if (age is >= 610 and < 655)
        {
            int scale = 16 + (992 * SummonEase((age - 610) * 4096 / 45, -0x2F0) >> 12);
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(16, new(0, -592, 4096), scale, Screen: true));
        }
        if (age < 665)
        {
            return;
        }
        var center = space.World(0, 0, 0);
        if (age < 680)
        {
            int width = 28672 - 7 * ((age - 665) * 4096 / 15);
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(16, center, width, Height: 16384, Yaw: space.Yaw));
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(22, center, 512, Yaw: space.Yaw));
        }
        if (age >= 666)
        {
            int frame = age - 666;
            if (frame < 15)
            {
                pass.Emit(new Ff7BattlePrimaryZeroModelDraw(16, center, frame * 4096 / 15, Math.Max(0, frame - 5) * 4096 / 10));
            }
            int radius = 2 * SummonEase(frame * 4096 / 89, -0x280);
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(19, center, radius, Yaw: space.Yaw));
            pass.Emit(new Ff7BattlePrimaryZeroModelDraw(19, center, radius * 3840 >> 12, Yaw: space.Yaw));
        }

        // Emission order is observable in the shared random stream, including
        // the five shock waves between the two particle pools on the second pass.
        if (age < 695)
        {
            ZeroBurst(pass, space, age - 665, 27);
        }
        if (age == 666)
        {
            int radius = 24576;
            var waves = ImmutableArray.CreateBuilder<Ff7BattleZeroParticle>(5);
            for (int i = 0; i < 5; i++)
            {
                short yaw = (short)(pass.Context!.NextCrt() & 4095);
                waves.Add(new(0, (short)(-5000 - 2000 * i), yaw, (short)(4096 + radius)));
                radius >>= 1;
            }
            pass.Allocate(new Ff7BattlePrimaryZeroGroup(space, 20, waves.MoveToImmutable()));
        }
        if (age is >= 666 and < 696)
        {
            ZeroBurst(pass, space, age - 666, 21);
        }
    }

    private static void ZeroBurst(PrimaryPass pass, Ff7BattleSummonSpace space, int frame, int resource)
    {
        int progress = frame * 4096 / 30;
        int rate = 2560 + (-2048 * progress >> 12);
        int count = (rate + (frame * rate & 255)) >> 8;
        var particles = ImmutableArray.CreateBuilder<Ff7BattleZeroParticle>(count);
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < count; i++)
        {
            if (resource == 27)
            {
                int angle = random() & 4095;
                int radius = 10000 * progress >> 12;
                particles.Add(new((short)(SilkSine(angle) * radius >> 12), (short)(SilkCosine(angle) * radius >> 12), 0, (short)(4096 + random() % 1536)));
            }
            else
            {
                particles.Add(new((short)(-random() & 1023), (short)(random() & 4095), 0, (short)(800 + random() % 200)));
            }
        }
        pass.Allocate(new Ff7BattlePrimaryZeroGroup(space, resource, particles.MoveToImmutable()));
    }

    public static int ZeroSkyTilt(int progress) => SummonEase(progress, -0x2F0);

    public static int ZeroSkyExpansion(int progress) => SummonEase(progress, 0x3FF);

    public static int ZeroBlastHeight(int row, int frame)
    {
        int weight = SilkSine(1024 + row * 32);
        int velocity = -(160000 * weight >> 12);
        int acceleration = 1500 + (5000 * SummonEase(weight, -0x3C0) >> 12);
        // The upward impulse is applied once, followed by constant acceleration.
        return Math.Min(0, ((frame + 1) * velocity + frame * (frame + 1) / 2 * acceleration) >> 10);
    }

    public static int ZeroRingRadius(int frame, int size) => SummonEase(frame * 4096 / 15, -0x280) * size >> 12;
}
