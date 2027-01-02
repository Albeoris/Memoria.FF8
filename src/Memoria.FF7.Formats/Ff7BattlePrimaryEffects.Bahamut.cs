using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryBahamutController(Ff7BattleSummonSpace Space) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBahamutLight(int Resource, Ff7BattleParticlePoint Position, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBahamutBurst(Ff7BattleParticlePoint Position, BattleRotationWords Rotation, int Size, int Step, int Ring, int RingStep, int Yaw) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryBahamutStreaks(Ff7BattleParticlePoint Center, ImmutableArray<Ff7BattleBahamutRay> Rays) : Ff7BattlePrimaryCallback;
public readonly record struct Ff7BattleBahamutRay(Ff7BattleParticlePoint Direction, short Radius);
public sealed record Ff7BattlePrimaryBahamutModelDraw(int Resource, Ff7BattleParticlePoint Position, BattleRotationWords Rotation, int Scale, int Fade = 0, int? Height = null, int? Depth = null, int Frame = 0, int Yaw = 0) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBahamutSpriteDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, int Light) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryBahamutRaysDraw(Ff7BattleParticlePoint Center, ImmutableArray<Ff7BattleBahamutRay> Rays, int Frame) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleBahamut(Ff7BattlePrimaryState state, int targetZ, int yaw)
    {
        return Schedule(state, new Ff7BattlePrimaryBahamutController(new(targetZ, yaw)));
    }

    private static Ff7BattlePrimaryCallback? ExecuteBahamut(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        int age = callback.Age;
        switch (callback)
        {
            case Ff7BattlePrimaryBahamutController controller:
                return AdvanceBahamut(controller, pass);
            case Ff7BattlePrimaryBahamutLight light:
                if (light.Resource == 0)
                {
                    pass.Emit(new Ff7BattlePrimaryBahamutSpriteDraw(1, light.Position, light.Scale, Math.Min(age, 8 - age) * 32));
                    return age == 7 ? null : light with { Age = age + 1 };
                }
                if (light.Resource == 27)
                {
                    EmitBahamutFlash(pass, light.Position, light.Scale, age);
                    return age == 7 ? null : light with { Age = age + 1 };
                }
                pass.Emit(new Ff7BattlePrimaryBahamutSpriteDraw(10 + age, light.Position, light.Scale, 128));
                return age == 15 ? null : light with { Age = age + 1 };
            case Ff7BattlePrimaryBahamutBurst burst:
                return AdvanceBahamutBurst(burst, pass);
            case Ff7BattlePrimaryBahamutStreaks lines:
                pass.Emit(new Ff7BattlePrimaryBahamutRaysDraw(lines.Center, lines.Rays, age));
                return age == 9 ? null : lines with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown Bahamut callback.");
        }
    }

    private static Ff7BattlePrimaryCallback? AdvanceBahamut(Ff7BattlePrimaryBahamutController controller, PrimaryPass pass)
    {
        int age = controller.Age;
        Ff7BattleSummonSpace space = controller.Space;
        Func<int> random = pass.Context!.NextCrt;
        switch (age)
        {
            case 0:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.FadeTo(4096, 5);
                break;
            case 9:
                pass.HideScene = true;
                break;
            case 155:
                pass.HideScene = false;
                pass.FadeTo(2048, 55);
                break;
            case 360:
                pass.FadeTo(0, 5);
                return null;
        }
        if (age is >= 10 and < 155)
        {
            DrawBahamutSky(pass, space, age - 10);
        }
        if (age is >= 10 and <= 50)
        {
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleParticlePoint star = space.World(random() % 2000 - 1000, -20000, random() % 2000 - 1000);
                pass.Allocate(new Ff7BattlePrimaryBahamutLight(0, star, 4096 + (random() & 4095)));
            }
        }
        if (age is >= 85 and < 140)
        {
            Vector3 model = pass.Context.SummonRoot!();
            int frame = age - 85;
            int rise = frame * 4096 / 55;
            int stretch = Math.Min(32767, ((int)model.Y + 27500) * 4096 / 2000);
            Ff7BattleParticlePoint p = new((short)model.X, (short)(model.Y + 2000), (short)model.Z);
            pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(3, p, new(0, (short)(frame * 128), 0), 7168, rise, stretch));
            // The second wind changes the rotation only. It keeps the first mesh's translation.
            int fade = (frame & 1) == 0 ? rise + ((4096 - rise) >> 4) : rise;
            pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(4, p, new(0, (short)(frame * -160), 0), 7168, fade, Yaw: space.Yaw));
        }
        if (age is >= 250 and < 280)
        {
            ImmutableArray<Ff7BattleBahamutRay>.Builder rays = ImmutableArray.CreateBuilder<Ff7BattleBahamutRay>(4);
            for (int i = 0; i < 4; i++)
            {
                BattleRotationWords rotation = new((short)(random() & 4095), -1024, (short)((random() & 2047) - 1024));
                Matrix4x4 transform = Ff7BattleEffectMatrix.ScaledYxzMatrix(rotation, 4096);
                Ff7BattleParticlePoint axis = new((short)(transform.M11 * 4096 * space.Sign), (short)(transform.M12 * 4096), (short)(transform.M13 * 4096 * space.Sign));
                rays.Add(new(axis, (short)(1000 + random() % 500)));
            }
            pass.Allocate(new Ff7BattlePrimaryBahamutStreaks(space.World(0, -8750, 1700), rays.MoveToImmutable()));
        }
        if (age is >= 255 and < 290)
        {
            int frame = age - 255;
            int size = frame < 25 ? frame * 384 / 25 : 384 + Math.Max(0, frame - 30) * 3712 / 5;
            pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(5, space.World(0, -8750, 1700), default, size, Math.Max(0, frame - 30) * 4096 / 5));
        }
        if (age is >= 285 and < 320)
        {
            DrawBahamutBeam(pass, space, age - 285);
        }
        if (age is >= 315 and < 330)
        {
            if (age < 325 && (age & 1) == 1)
            {
                Ff7BattleParticlePoint p = space.World(random() % 6000 - 3000, random() % 5000 - 5000, random() % 6000 + 7000);
                BattleRotationWords angle = new((short)(random() & 4095), (short)(random() & 4095), (short)(random() & 4095));
                int scale = 256 + (random() & 127);
                int ring = 1024 + (random() & 511);
                pass.Allocate(new Ff7BattlePrimaryBahamutBurst(p, angle, scale, scale, ring, ring, space.Yaw));
            }
            for (int i = 0; i < 2; i++)
            {
                Ff7BattleParticlePoint p = space.World(random() % 8000 - 4000, random() % 4000 - 4000, random() % 10000 + 5000);
                pass.Allocate(new Ff7BattlePrimaryBahamutLight(10, p, 12288 + random() % 14336));
            }
        }
        return controller with { Age = age + 1 };
    }

    private static void DrawBahamutSky(PrimaryPass pass, Ff7BattleSummonSpace space, int frame)
    {
        int fade = frame switch
        {
            < 10 => 4096,
            < 35 => 4096 - (frame - 10) * 4096 / 25,
            < 85 => 0,
            _ => (frame - 85) * 4096 / 60
        };
        int shape = Math.Clamp(frame - 35, 0, 30);
        pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(2, space.World(0, -20100, 0), new(0, (short)(frame * 16), 0), 8192, fade, Frame: shape, Yaw: space.Yaw));
        pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(2, space.World(0, -20000, 0), new(0, (short)(-frame * 16), 0), 8192, fade, Frame: shape, Yaw: space.Yaw));
    }

    private static void DrawBahamutBeam(PrimaryPass pass, Ff7BattleSummonSpace space, int frame)
    {
        const int pitch = 1584;
        int progress = Math.Min(30, frame) * 4096 / 30;
        int fade = Math.Max(0, frame - 30) * 4096 / 5;
        int start = 15000 * fade >> 12;
        int length = frame < 30 ? 15000 * progress >> 12 : 15000 + (-15000 * fade >> 12);
        Ff7BattleParticlePoint Point(int distance) => space.World(0, -8300 + (SilkSine(pitch) * distance >> 12), 2000 - (SilkCosine(pitch) * distance >> 12));
        BattleRotationWords rotation = new(pitch, 0, 0);
        pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(6, Point(length - 1000), rotation, 80, fade, Yaw: space.Yaw));
        pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(7, Point(start), rotation with { Z = (short)(frame * 128) }, 1792, fade, Depth: Math.Min(32767, length * 4096 / 1800), Yaw: space.Yaw));
        for (int time = 0; time <= 25 && time <= frame; time += 5)
        {
            int elapsed = frame - time;
            if (elapsed < 10)
            {
                int size = elapsed * 4096 / 10;
                for (int i = 0; i < 3; i++)
                {
                    size = SilkSine(size / 4);
                }
                pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(8, Point(15000 * (time * 4096 / 30) >> 12), rotation, size * 4608 >> 12, Math.Max(0, elapsed - 5) * 4096 / 5, Yaw: space.Yaw));
            }
        }
        if (frame == 30)
        {
            pass.Allocate(new Ff7BattlePrimaryBahamutLight(27, Point(15000), 8192));
        }
    }

    public static int BahamutRayWeight(int frame) => SilkSine(frame * 4096 / 10 / 4);

    private static void EmitBahamutFlash(PrimaryPass pass, Ff7BattleParticlePoint point, int scale, int age)
    {
        int size = 512 + Math.Min(age, 4) * 5632 / 4;
        pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(27, point, default, scale * size >> 12, Math.Max(0, age - 4) * 1024));
    }

    private static Ff7BattlePrimaryCallback? AdvanceBahamutBurst(Ff7BattlePrimaryBahamutBurst burst, PrimaryPass pass)
    {
        int age = burst.Age;
        int fade = age < 15 ? 4096 - age * 4096 / 15 : (age - 15) * 4096 / 10;
        BattleRotationWords angle = burst.Rotation with { Y = (short)(burst.Rotation.Y + age * 64) };
        pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(9, burst.Position, angle, burst.Size, fade, Frame: age, Yaw: burst.Yaw));
        if (age < 15)
        {
            pass.Emit(new Ff7BattlePrimaryBahamutModelDraw(26, burst.Position, burst.Rotation, burst.Ring, Math.Max(0, age - 10) * 4096 / 5, Yaw: burst.Yaw));
        }
        if (age < 8)
        {
            EmitBahamutFlash(pass, burst.Position, 4096, age);
        }
        return age == 24 ? null : burst with { Age = age + 1, Size = burst.Size + burst.Step, Step = burst.Step * 3840 >> 12, Ring = burst.Ring + burst.RingStep, RingStep = burst.RingStep * 3840 >> 12 };
    }
}
