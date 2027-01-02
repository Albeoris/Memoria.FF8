using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public readonly record struct Ff7BattleNeoFragment(ushort Speed, byte Fall);
public readonly record struct Ff7BattleNeoActor(int Target, Ff7BattleBraverPoint Origin, bool ShadowSuppressed);
public sealed record Ff7BattlePrimaryNeoBahamut(Ff7BattleSummonSpace Space, ushort Targets, ImmutableArray<Ff7BattleNeoActor> Actors, ImmutableArray<Ff7BattleNeoFragment> Fragments) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNeoBahamutParticle(int Resource, Ff7BattleParticlePoint Position, int Scale, BattleRotationWords Rotation = default, Ff7BattleParticlePoint Velocity = default, int Variant = 0, int Duration = 0, Ff7BattleParticlePoint Acceleration = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryNeoBahamutDraw(int Resource, Ff7BattleParticlePoint Position, int Scale, BattleRotationWords Rotation = default, int Fade = 0, int Frame = 0, int? Depth = null, int? Height = null, int Yaw = 0) : Ff7BattlePrimaryDraw;
public readonly record struct Ff7BattleNeoSky(byte Green, byte Blue, byte? Glow);
public sealed record Ff7BattlePrimaryNeoBahamutTerrainDraw(Ff7BattleSummonSpace Space, int Frame, ImmutableArray<Ff7BattleNeoFragment> Fragments) : Ff7BattlePrimaryDraw
{
    [System.Text.Json.Serialization.JsonIgnore]
    public Ff7BattleNeoSky? Sky
    {
        get
        {
            int age = Frame - 145;
            if (age is < 0 or >= 370)
            {
                return null;
            }
            int darken = age switch
            {
                >= 218 and < 260 => (age - 218) * 4096 / 42,
                >= 260 and < 275 => 4096 - (age - 260) * 4096 / 15,
                _ => 0
            };
            int light = 4096 - (darken * 3072 >> 12);
            return new(Shade(32), Shade(128), age < 350 ? Shade(255) : null);

            byte Shade(int channel) => (byte)MathF.Round(channel * light / 4096f);
        }
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleNeoBahamut(Ff7BattlePrimaryState state, int targetZ, int yaw, ushort targets)
    {
        return Schedule(state, new Ff7BattlePrimaryNeoBahamut(new(targetZ, yaw), targets, [], []));
    }

    private static Ff7BattlePrimaryCallback? ExecuteNeoBahamut(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        if (callback is Ff7BattlePrimaryNeoBahamutParticle particle)
        {
            return MoveNeoParticle(particle, pass);
        }
        var main = (Ff7BattlePrimaryNeoBahamut)callback;
        int age = main.Age;
        Func<int> random = pass.Context!.NextCrt;
        switch (age)
        {
            case 10:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.FadeTo(2048, 25);
                break;
            case 24:
                main = main with { Actors = NeoActors(pass, main.Targets) };
                break;
            case 160:
                pass.StageTransparency = 0;
                break;
            case 490:
                // Sample once in face order, including quads after all triangles.
                var pieces = ImmutableArray.CreateBuilder<Ff7BattleNeoFragment>(434);
                while (pieces.Count < pieces.Capacity)
                {
                    pieces.Add(new((ushort)(512 + (random() & 255)), (byte)(random() % 100)));
                }
                main = main with { Fragments = pieces.MoveToImmutable() };
                break;
            case 565:
                return null;
        }
        if (age is >= 150 and < 185 or >= 540 and < 565)
        {
            int elapsed = age < 540 ? age - 150 : age - 540;
            int release = age < 540 ? 15 : 10;
            int light = Math.Min(65535, (elapsed + 1) * (65536 / 10)) - Math.Max(0, elapsed - 19) * (65535 / release);
            pass.Emit(new Ff7BattlePrimaryMindblowPulseDraw((byte)(light >> 8)));
        }
        if (age is >= 25 and < 565)
        {
            pass.Emit(new Ff7BattlePrimaryNeoBahamutTerrainDraw(main.Space, age - 25, main.Fragments));
        }
        if (age is >= 24 and <= 559)
        {
            MoveNeoActors(main, pass);
        }
        if (age is >= 5 and < 170)
        {
            LiftNeoIsland(main, pass, random);
        }
        DrawNeoSky(main, pass);
        if (age is >= 388 and < 560)
        {
            FireNeoBeam(main, pass, random);
        }
        return main with { Age = age + 1 };
    }

    private static ImmutableArray<Ff7BattleNeoActor> NeoActors(PrimaryPass pass, ushort targets)
    {
        uint mask = (uint)((pass.Context!.ModelMask ?? targets) & 0x3F0);
        var actors = ImmutableArray.CreateBuilder<Ff7BattleNeoActor>(BitOperations.PopCount(mask));
        while (mask != 0)
        {
            int target = BitOperations.TrailingZeroCount(mask);
            mask &= mask - 1;
            var model = pass.ReadActorModel(target);
            actors.Add(new(target, Ff7BattleBraverPoint.At(pass.Context.ActorRoot!(target)), model.ShadowSuppressed));
            pass.WriteActorModel(new(target, model with { ShadowSuppressed = true }));
        }
        return actors.MoveToImmutable();
    }

    private static void MoveNeoActors(Ff7BattlePrimaryNeoBahamut main, PrimaryPass pass)
    {
        int age = main.Age - 24;
        if (main.Actors.IsEmpty || age is > 145 and < 495)
        {
            return;
        }
        int y = age switch
        {
            < 45 => -5000 * (age * 4096 / 45) >> 12,
            < 145 => -20000 * ((age - 45) * 4096 / 100) >> 12,
            145 => 0,
            _ => -20000
        };
        int velocity = 0;
        for (int i = 495; i < age && y < 0; i++)
        {
            velocity = (velocity * 4032 >> 12) + 60;
            y = Math.Min(0, y + velocity);
        }
        foreach (var actor in main.Actors)
        {
            int target = actor.Target;
            var position = actor.Origin;
            if (age == 535)
            {
                var restored = pass.ReadActorModel(target) with { ShadowSuppressed = actor.ShadowSuppressed };
                pass.WriteActorModel(new(target, restored, WorldX: position.X, WorldY: position.Y, WorldZ: position.Z));
            }
            else if (age < 495)
            {
                pass.WriteActorModel(new(target, WorldY: (short)y));
            }
            else
            {
                pass.WriteActorModel(new(target, WorldX: (short)(position.X + main.Space.Sign * (y / 4)), WorldY: (short)y));
            }
        }
    }

    private static Ff7BattleParticlePoint NeoRimPoint(PrimaryPass pass, Func<int> random)
    {
        var rim = pass.Context!.NeoBahamutRim!.Invoke();
        int index = random() % rim.Count;
        var a = rim[index];
        var b = rim[(index + 1) % rim.Count];
        int t = random() & 4095;
        short Coordinate(int start, int end) => (short)((start * t + end * (4096 - t)) >> 12);
        return new(Coordinate(a.X, b.X), Coordinate(a.Y, b.Y), Coordinate(a.Z, b.Z));
    }

    private static int NeoEmissionCount(int age, int rate) => (rate + (age * rate & 255)) >> 8;

    private static void LiftNeoIsland(Ff7BattlePrimaryNeoBahamut main, PrimaryPass pass, Func<int> random)
    {
        int frame = main.Age - 5;
        var space = main.Space;
        if (frame < 45)
        {
            int rate = frame < 20 ? 128 + (frame * 4096 / 20 >> 5) : 256;
            for (int i = 0; i < NeoEmissionCount(frame, rate); i++)
            {
                var position = space.World(NeoRimPoint(pass, random));
                pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(16, position, 12288 + (random() & 4095), Duration: Math.Min(8, 45 - frame)));
            }
        }
        frame = main.Age - 25;
        if (frame is >= 0 and < 4)
        {
            for (int i = 0; i < 4; i++)
            {
                var position = space.World(NeoRimPoint(pass, random));
                pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(18, position, 20480 + random() % 12288, Duration: 8));
            }
        }
        // The retiring rim emitter frees an earlier slot than the debris emitter.
        int lineFrame = main.Age - 100;
        if (lineFrame is >= 0 and < 30 && NeoEmissionCount(lineFrame, 96) != 0)
        {
            int x = random() % 1000 + 5000;
            int z = random() % 20000 - 10000;
            int angle = 64 + (random() & 63);
            int sign = (random() & 4096) == 0 ? 1 : -1;
            pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(3, space.World(x * sign, -20000, z), 20480 + random() % 12288, new((short)(angle * sign), 1024, 0), Variant: space.Yaw, Duration: 25));
        }
        if (frame is >= 0 and < 25 or >= 45 and < 120)
        {
            int height = frame < 25 ? -111 * frame : -200 * (frame - 45);
            int count = frame < 25 ? 5 : 1;
            for (int i = 0; i < count; i++)
            {
                int resource = 5 + random() % 3 * 2;
                int angle = random() & 4095;
                int radius = random() & 4095;
                int x = (SilkSine(angle) * 4000 >> 12) * radius >> 12;
                int y = height + ((4096 - radius) * 4000 >> 12);
                int z = (SilkCosine(angle) * 4000 >> 12) * radius >> 12;
                int speed = random() % 100 * space.Sign;
                Ff7BattleParticlePoint velocity = new((short)(SilkSine(radius) * speed >> 12), 0, (short)(SilkCosine(radius) * speed >> 12));
                int scale = 256 + (random() & 255);
                int rotation = random();
                pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(resource, space.World(x, y, z), scale, NeoSpin(rotation), velocity, frame < 25 ? 0 : 512, 25));
            }
        }
    }

    private static BattleRotationWords NeoSpin(int seed) => new((byte)seed, (byte)(seed >> 8), (byte)(seed >> 16));

    private static void DrawNeoSky(Ff7BattlePrimaryNeoBahamut main, PrimaryPass pass)
    {
        int age = main.Age;
        var space = main.Space;
        if (age is >= 70 and < 115)
        {
            pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(14, space.World(0, -20000, 0), 26624, Fade: Math.Max(0, age - 85) * 4096 / 30, Yaw: space.Yaw));
        }
        if (age is >= 70 and < 170)
        {
            int progress = Math.Max(0, age - 80) * 4096 / 90;
            int width = 3840 + (1920 * progress >> 12);
            pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(4, space.World(0, 0, 0), width, new(1024, 0, 0), Depth: 2000 + (1000 * progress >> 12), Yaw: space.Yaw));
        }
        if (age is >= 85 and < 170)
        {
            int frame = age - 85;
            int size = 9600 + (SummonEase(frame * 4096 / 85, 0x1C0) * 20400 >> 12);
            int fade = Math.Max(0, 4096 - frame * 4096 / 30);
            var position = space.World(0, -20000, 0);
            for (int sign = -1; sign <= 1; sign += 2)
            {
                pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(11, position, sign * size, new(0, (short)(sign * frame * 24), 0), fade, Height: size, Depth: size, Yaw: space.Yaw));
                pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(12, position, sign * 8192, new(0, (short)(sign * frame * 64), 0), fade, Height: 8192, Depth: 8192, Yaw: space.Yaw));
            }
        }
        if (age is >= 170 and < 430)
        {
            int progress = Math.Max(0, age - 171) * 4096 / 260;
            int x = 1000 + (-2000 * progress >> 12);
            int fade = Math.Max(0, age - 388) * 4096 / 42 * 3072 >> 12;
            pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(13, space.World(x, 5000, 0), 14336, new(0, 1024, 0), fade, Yaw: space.Yaw));
        }
    }

    private static void FireNeoBeam(Ff7BattlePrimaryNeoBahamut main, PrimaryPass pass, Func<int> random)
    {
        var space = main.Space;
        int age = main.Age;
        int charge = age - 388;
        var focus = space.World(0, -1500, -7500);
        if (charge < 22)
        {
            for (int i = 0; i < 3; i++)
            {
                var angle = new BattleRotationWords((short)(random() & 4095), -1024, (short)(random() % 768));
                var offset = Ff7BattleEffectMatrix.Transform(new((short)(3000 + random() % 2000), 0, 0), Ff7BattleEffectMatrix.RotateYxz(angle));
                var position = space.World(offset.X, offset.Y - 1500, offset.Z - 7500);
                Ff7BattleParticlePoint velocity = new((short)((focus.X - position.X) / 20), (short)((focus.Y - position.Y) / 20), (short)((focus.Z - position.Z) / 20));
                pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(17, position, 768 + random() % 768, Velocity: velocity, Duration: 20));
            }
        }
        if (charge < 62)
        {
            int size = charge switch
            {
                < 37 => (charge * 4096 / 37) >> 1,
                < 47 => 2048 + ((charge - 37) * 4096 / 10 * 6144 >> 12),
                _ => 8192 + ((charge - 47) * 4096 / 15 * -6144 >> 12)
            };
            pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(1, focus, size));
        }
        if (charge < 27 && (charge & 1) != 0)
        {
            int angle = random() & 2047;
            int spin = (random() & 31) + 32;
            spin = (random() & 2048) == 0 ? spin : -spin;
            pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(20, focus, 2048 + (random() & 4095), new(0, 0, (short)angle), Variant: spin, Duration: 15));
        }
        int frame = age - 430;
        if (frame is >= 0 and < 109)
        {
            const short pitch = -21;
            int width = 1280 + (SummonEase(Math.Clamp(frame - 39, 0, 39) * 4096 / 40, 0x180) * 11008 >> 12);
            int depth = -((Math.Min(3, frame) * 31500 / 4) * 4096 / 9000);
            pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(0, focus, -width, new(pitch, 0, 0), Depth: depth, Height: width, Yaw: space.Yaw));
            if (frame < 4)
            {
                for (int i = 0; i < 2; i++)
                {
                    int z = frame * 31500 / 4 - 500 - i * 3937;
                    var position = space.World(0, -1500 - (SilkSine(pitch) * z >> 12), -7500 + (SilkCosine(pitch) * z >> 12));
                    pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(15, position, 1024, new(pitch, 0, (short)(random() & 4095)), Variant: space.Yaw, Duration: 10));
                }
            }
        }
        if (age is >= 445 and < 485)
        {
            int resource = 5 + random() % 3 * 2;
            int x = random() % 6000 - 3000;
            int z = random() % 6000 - 3000;
            Vector3 direction = Vector3.Normalize(new(-x, -1500, -7500 - z));
            int speed = 300 + random() % 200;
            int friction = 70 + random() % 30;
            short Axis(float direction, int scale) => (short)((int)(direction * 4096) * scale >> 12);
            Ff7BattleParticlePoint velocity = new(Axis(direction.X, speed * space.Sign), Axis(direction.Y, speed), Axis(direction.Z, speed * space.Sign));
            Ff7BattleParticlePoint acceleration = new(Axis(direction.X, -friction * space.Sign), 0, Axis(direction.Z, -friction * space.Sign));
            pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(resource, space.World(x, 0, z), 32 + (random() & 255), Velocity: velocity, Variant: space.Yaw, Duration: 30, Acceleration: acceleration));
        }
        frame = age - 520;
        if (frame < 0)
        {
            return;
        }
        var burst = space.World(-5000, -20000, 0);
        if (frame < 30)
        {
            int size = 1280 + (SummonEase(frame * 4096 / 30, -0x210) * 19200 >> 12);
            pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(2, burst, size, Fade: Math.Max(0, frame - 15) * 4096 / 15));
        }
        if (frame < 10)
        {
            for (int i = 0; i < 6; i++)
            {
                int resource = 5 + random() % 3 * 2;
                var point = space.World(random() % 4000 - 2000, -20000, random() % 4000 - 2000);
                Ff7BattleParticlePoint velocity = new(0, (short)(random() % 100), 0);
                int size = 80 + random() % 496;
                pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(resource, point, size, NeoSpin(random()), velocity, space.Yaw));
            }
        }
        int spinAngle = (random() & 2047) - 512;
        pass.Allocate(new Ff7BattlePrimaryNeoBahamutParticle(20, burst, 2048 + (random() & 4095), new(0, 0, (short)spinAngle), Duration: Math.Min(10, 40 - frame)));
    }

    private static Ff7BattlePrimaryCallback? MoveNeoParticle(Ff7BattlePrimaryNeoBahamutParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        int duration = particle.Duration;
        int resource = particle.Resource;
        var p = particle.Position;
        var v = particle.Velocity;
        var rotation = particle.Rotation;
        int scale = particle.Scale;
        int variant = particle.Variant;
        if (duration != 0 && age == duration)
        {
            return null;
        }
        switch (resource)
        {
            case 16:
            case 18:
                pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(resource, p, scale, Frame: age));
                if (resource == 16)
                {
                    pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(19, p, scale, Frame: age));
                }
                break;
            case 17:
                pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(17, p, scale, Fade: Math.Max(0, 10 - age) * 4096 / 10));
                break;
            case 3:
                int fade = Math.Max(0, Math.Max(10 - age, age - 15)) * 4096 / 10;
                pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(3, p, 8192, rotation, fade, Depth: scale, Yaw: variant));
                break;
            case 15:
                int expansion = SummonEase(age * 4096 / 10, 0x1FF);
                pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(15, p, scale + (expansion >> 2), rotation, expansion, Yaw: variant));
                rotation = rotation with { Z = (short)(rotation.Z + 128) };
                break;
            case 20:
                int weight = Math.Min(5, Math.Min(age, duration - age)) * 4096 / 5;
                pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(20, p, scale, rotation, 4096 - weight, Depth: duration));
                rotation = rotation with { Z = (short)(rotation.Z + variant) };
                break;
            default:
                return MoveNeoStone(particle, pass);
        }
        if (age + 1 == duration)
        {
            return null;
        }
        return particle with { Age = age + 1, Position = StepNeoParticle(p, v), Rotation = rotation };
    }

    private static Ff7BattleParticlePoint StepNeoParticle(Ff7BattleParticlePoint p, Ff7BattleParticlePoint v) => new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));

    private static Ff7BattlePrimaryCallback? MoveNeoStone(Ff7BattlePrimaryNeoBahamutParticle particle, PrimaryPass pass)
    {
        int age = particle.Age;
        int resource = particle.Resource;
        var p = particle.Position;
        var v = particle.Velocity;
        var rotation = particle.Rotation;
        int variant = particle.Variant;
        int fade = 0;
        var display = p;
        switch (particle.Duration)
        {
            case 25:
                if (age >= 20)
                {
                    resource++;
                    fade = (age - 20) * 4096 / 5;
                }
                fade = 4096 - ((4096 - fade) * (4096 - variant) >> 12);
                break;
            case 30:
                fade = Math.Max(0, age - 20) * 4096 / 10;
                break;
            default:
                display = p with { X = (short)(p.X + (variant == 0 ? 1 : -1) * (p.Y / 4)) };
                break;
        }
        pass.Emit(new Ff7BattlePrimaryNeoBahamutDraw(resource, display, particle.Scale, rotation, fade, Yaw: particle.Duration == 25 ? 0 : variant));
        p = StepNeoParticle(p, v);
        switch (particle.Duration)
        {
            case 25:
                if (p.Y > 0 || age == 24)
                {
                    return null;
                }
                v = v with { Y = (short)(v.Y + 50) };
                rotation = new((byte)(rotation.X + 8), (byte)(rotation.Y + 32), (byte)(rotation.Z + 48));
                break;
            case 30:
                if (age == 29)
                {
                    return null;
                }
                var force = particle.Acceleration;
                v = new((short)((v.X * 3968 >> 12) + force.X), (short)(v.Y * 3968 >> 12), (short)((v.Z * 3968 >> 12) + force.Z));
                int ease = SummonEase((age + 1) * 4096 / 30, -0x2E0);
                rotation = new((short)(rotation.X + (786 * ease >> 12)), 0, (short)(rotation.Z + (37 * ease >> 12)));
                break;
            default:
                if (p.Y >= 0)
                {
                    return null;
                }
                v = v with { Y = (short)((v.Y * 4032 >> 12) + 60) };
                rotation = new((byte)(rotation.X + 1), (byte)(rotation.Y + 8), (byte)(rotation.Z + 16));
                break;
        }
        return particle with { Age = age + 1, Position = p, Velocity = v, Rotation = rotation };
    }
}
