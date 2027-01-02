using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryRamuh(Ff7BattleSummonSpace Space, ushort Targets, Ff7BattleParticlePoint Anchor = default) : Ff7BattlePrimaryCallback;
public enum Ff7BattleRamuhPart
{
    Bolt,
    Glow,
    Storm,
    Terrain,
    Discharge,
    Halo,
    Rays,
    Ray,
    Particles,
    Impact
}

public sealed record Ff7BattlePrimaryRamuhLayer(int Parent, Ff7BattleRamuhPart Part, Ff7BattleParticlePoint Position = default, BattleRotationWords Rotation = default, int Duration = 0) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRamuhFragment(Ff7BattleSummonSpace Space, int Resource, Ff7BattleParticlePoint Position, int Scale, Ff7BattleParticlePoint Velocity = default, BattleRotationWords Spin = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryRamuhDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale = 4096, int Weight = 128, Ff7BattleSearchScopeBasis? Basis = null, Ff7BattleBraverPoint? Axis = null) : Ff7BattlePrimaryDraw
{
    public Ff7BattleParticlePoint HaloPoint(int step)
    {
        int angle = step * 256;
        return new((short)(Ff7BattleSearchScopeEffect.Sine(angle) * 1600 >> 12), (short)(Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 1600 >> 12), 0);
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleRamuh(Ff7BattlePrimaryState state, int targetZ, int yaw, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryRamuh(new(targetZ, yaw), targets) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    public static int RamuhCameraShake(int age)
    {
        int amplitude = age switch
        {
            >= 34 and < 44 => 50,
            >= 44 and < 89 => 30,
            >= 89 and < 104 => 10,
            104 => -1,
            _ => 0
        };
        return (age & 1) == 0 ? -amplitude : amplitude;
    }

    public static int RamuhTargetShake(int age) => age switch
    {
        >= 209 and < 239 => (age & 1) == 0 ? 0 : -50,
        >= 239 and <= 259 => 1,
        _ => 0
    };

    private static Ff7BattlePrimaryCallback? ExecuteRamuh(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryRamuh main => AdvanceRamuh(main, pass),
            Ff7BattlePrimaryRamuhLayer layer => AdvanceRamuhLayer(layer, pass),
            Ff7BattlePrimaryRamuhFragment fragment => AdvanceRamuhFragment(fragment, pass),
            _ => throw new InvalidDataException("Unknown FFVII Ramuh callback.")
        };
    }

    private static Ff7BattlePrimaryRamuh? AdvanceRamuh(Ff7BattlePrimaryRamuh main, PrimaryPass pass)
    {
        int age = main.Age;
        int parent = pass.Cursor;
        Ff7BattlePrimaryContext context = pass.Context!;
        void Start(Ff7BattleRamuhPart part, Ff7BattleParticlePoint position = default, int duration = 0)
        {
            pass.Allocate(new Ff7BattlePrimaryRamuhLayer(parent, part, position, Duration: duration) { Owner = main.Owner });
        }
        if (age == 154 || age is >= 184 and < 194)
        {
            Vector3 staff = context.SummonPoint?.Invoke(45, new(0, 0, -500)) ?? throw new InvalidOperationException("FFVII Ramuh requires the active staff joint.");
            main = main with { Anchor = new((short)staff.X, (short)staff.Y, (short)staff.Z) };
        }
        switch (age)
        {
            case 0:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.FadeTo(2048, 4);
                Vector3 center = main.Space.World(RamuhTerrain(context).Position(27, 0));
                main = main with { Anchor = new((short)center.X, (short)center.Y, (short)center.Z) };
                break;
            case >= 4 and < 19:
                if (age == 4)
                {
                    Start(Ff7BattleRamuhPart.Bolt, duration: 15);
                }
                if ((age & 3) == 0)
                {
                    EmitRamuhGlow(main, parent, pass);
                }
                break;
            case 24:
                Start(Ff7BattleRamuhPart.Storm);
                break;
            case 34:
                Start(Ff7BattleRamuhPart.Terrain);
                break;
            case 103:
                pass.Allocate(new Ff7BattlePrimaryGoblinPunchFlash(10) { Owner = main.Owner });
                break;
            case 184:
                Start(Ff7BattleRamuhPart.Discharge, main.Anchor);
                Start(Ff7BattleRamuhPart.Halo, main.Anchor);
                break;
            case 194:
                Start(Ff7BattleRamuhPart.Rays);
                Start(Ff7BattleRamuhPart.Particles);
                break;
            case 239:
                for (int target = 0; target < 10; target++)
                {
                    if ((main.Targets & (1 << target)) == 0)
                    {
                        continue;
                    }
                    Vector3 point = context.JointPoint?.Invoke(target, 0) ?? throw new InvalidOperationException("FFVII Ramuh requires the target joint.");
                    Start(Ff7BattleRamuhPart.Impact, new((short)point.X, (short)point.Y, (short)point.Z));
                }
                break;
            case 259:
                pass.FadeTo(0, 4);
                return null;
        }
        return main with { Age = age + 1 };
    }

    private static Ff7BattleSummonTerrain RamuhTerrain(Ff7BattlePrimaryContext context)
    {
        return context.RamuhRock?.Invoke() ?? throw new InvalidOperationException("FFVII Ramuh requires the rock keyframes.");
    }

    private static void EmitRamuhGlow(Ff7BattlePrimaryRamuh main, int parent, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        var p = main.Anchor;
        short Offset(int value) => (short)(value + main.Space.Sign * (random() % 100 - 50));
        Ff7BattleParticlePoint position = new(Offset(p.X), p.Y, Offset(p.Z));
        pass.Allocate(new Ff7BattlePrimaryRamuhLayer(parent, Ff7BattleRamuhPart.Glow, position) { Owner = main.Owner });
    }

    private static Ff7BattlePrimaryRamuhLayer? AdvanceRamuhLayer(Ff7BattlePrimaryRamuhLayer layer, PrimaryPass pass)
    {
        int age = layer.Age;
        var p = layer.Position;
        if (layer.Part == Ff7BattleRamuhPart.Impact)
        {
            if (age == 20)
            {
                return null;
            }
            pass.Emit(new Ff7BattlePrimaryRamuhDraw(10, p, age % 11, 4000, 128 - age * 128 / 20));
            return layer with { Age = age + 1 };
        }
        var main = pass.Slots[layer.Parent] as Ff7BattlePrimaryRamuh ?? throw new InvalidDataException("FFVII Ramuh lost its controller.");
        var context = pass.Context!;
        Func<int> random = context.NextCrt;
        int duration;
        switch (layer.Part)
        {
            case Ff7BattleRamuhPart.Bolt:
                duration = layer.Duration;
                var bolt = main.Space.World(Ff7BattleEffectMatrix.RotateYxz(layer.Rotation));
                pass.Emit(new Ff7BattlePrimaryRamuhDraw(0, main.Anchor, age & 3, 16384, Axis: bolt.Up));
                break;
            case Ff7BattleRamuhPart.Glow:
                duration = 8;
                p = p with { Y = main.Anchor.Y };
                pass.Emit(new Ff7BattlePrimaryRamuhDraw(1, p, age, 4000));
                break;
            case Ff7BattleRamuhPart.Storm:
                duration = 157;
                short Angle() => (short)((random() & 1023) - 512);
                pass.Allocate(new Ff7BattlePrimaryRamuhLayer(layer.Parent, Ff7BattleRamuhPart.Bolt, Rotation: new(Angle(), 0, Angle()), Duration: 3) { Owner = layer.Owner });
                if ((age & 3) == 0)
                {
                    EmitRamuhGlow(main, layer.Parent, pass);
                }
                break;
            case Ff7BattleRamuhPart.Terrain:
                duration = 175;
                var terrain = RamuhTerrain(context);
                var basis = main.Space.World(Ff7BattleEffectMatrix.RotateYxz(default));
                pass.Emit(new Ff7BattlePrimaryRamuhDraw(14, main.Space.World(0, 0, 0), age, Basis: basis));
                if (age < 55)
                {
                    var anchor = main.Space.World(terrain.Position(27, age + 1));
                    pass.Slots[layer.Parent] = main with { Anchor = new((short)anchor.X, (short)anchor.Y, (short)anchor.Z) };
                    EmitRamuhDebris(terrain, main, age + 1, pass);
                }
                break;
            case Ff7BattleRamuhPart.Discharge:
                if (age == 5)
                {
                    return null;
                }
                duration = 6;
                pass.Emit(new Ff7BattlePrimaryRamuhDraw(11, p, age, 4 * (age * 2048 / 5)));
                break;
            case Ff7BattleRamuhPart.Halo:
                if (age == 15)
                {
                    return null;
                }
                duration = 16;
                pass.Emit(new Ff7BattlePrimaryRamuhDraw(12, p, age, age < 10 ? age * 2048 / 5 : 8192, age < 10 ? 255 : 255 - (age - 10) * 255 / 5));
                break;
            case Ff7BattleRamuhPart.Rays:
                for (int i = 0; i < 8; i++)
                {
                    BattleRotationWords rotation = new((short)(random() % 432 - 1536), (short)(i * 512 + (random() & 255)), 0);
                    pass.Allocate(new Ff7BattlePrimaryRamuhLayer(layer.Parent, Ff7BattleRamuhPart.Ray, Rotation: rotation) { Owner = layer.Owner });
                }
                return null;
            case Ff7BattleRamuhPart.Ray:
                if (age == 45)
                {
                    return null;
                }
                var rotationNow = layer.Rotation;
                var ray = main.Space.World(Ff7BattleEffectMatrix.RotateYxz(rotationNow));
                int scale = Math.Min(2, age) * 14336;
                int brightness = 128 - Math.Max(0, age - 40) * 128 / 5;
                pass.Emit(new Ff7BattlePrimaryRamuhDraw((age & 4) == 0 ? 6 : 8, main.Anchor, age & 3, scale, brightness, Axis: ray.Up));
                pass.Emit(new Ff7BattlePrimaryRamuhDraw(7, main.Anchor, age, scale, Axis: ray.Up));
                return layer with { Age = age + 1, Rotation = rotationNow with { Y = (short)(rotationNow.Y + 80) } };
            case Ff7BattleRamuhPart.Particles:
                duration = 45;
                for (int i = 0; i < 2; i++)
                {
                    Ff7BattleParticlePoint point = new((short)(random() % 2560 - 1280), (short)(random() % 1920 - 960), 4096);
                    pass.Allocate(new Ff7BattlePrimaryRamuhFragment(main.Space, 13, point, 1024 + random() % 3072) { Owner = layer.Owner });
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Ramuh layer.");
        }
        return age + 1 >= duration ? null : layer with { Age = age + 1 };
    }

    private static void EmitRamuhDebris(Ff7BattleSummonTerrain terrain, Ff7BattlePrimaryRamuh main, int frame, PrimaryPass pass)
    {
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < 3; i++)
        {
            var origin = terrain.Position(random() % 136, frame);
            Ff7BattleParticlePoint point = new((short)origin.X, (short)origin.Y, (short)origin.Z);
            int radial = random() & 255;
            Ff7BattleParticlePoint speed = new((short)(point.X * radial >> 12), (short)(-200 - random() % 100), (short)(point.Z * radial >> 12));
            short Spin() => (short)((random() & 15) - 8);
            BattleRotationWords spin = new(Spin(), Spin(), Spin());
            pass.Allocate(new Ff7BattlePrimaryRamuhFragment(main.Space, 2, point, 4096 + (random() & 4095), speed, spin) { Owner = main.Owner });
        }
        for (int i = 0; i < 3; i++)
        {
            int angle = random() & 4095;
            Ff7BattleParticlePoint point = main.Space.World(Ff7BattleSearchScopeEffect.Sine(angle) * 2500 >> 12, 0, WaveCosine(angle) * 2500 >> 12);
            pass.Allocate(new Ff7BattlePrimaryRamuhFragment(main.Space, 5, point, 4096 + random() % 3000) { Owner = main.Owner });
        }
    }

    private static Ff7BattlePrimaryRamuhFragment? AdvanceRamuhFragment(Ff7BattlePrimaryRamuhFragment fragment, PrimaryPass pass)
    {
        int age = fragment.Age;
        switch (fragment.Resource)
        {
            case 2:
                if (age == 12)
                {
                    return null;
                }
                short Angle(short speed) => (short)((byte)(speed * age) << 4);
                var rotation = new BattleRotationWords(Angle(fragment.Spin.X), Angle(fragment.Spin.Y), Angle(fragment.Spin.Z));
                var basis = fragment.Space.World(Ff7BattleEffectMatrix.RotateYxz(rotation));
                var p = fragment.Position;
                var v = fragment.Velocity;
                var center = fragment.Space.World(p.X + v.X * age, p.Y + v.Y * age, p.Z + v.Z * age);
                pass.Emit(new Ff7BattlePrimaryRamuhDraw(age < 8 ? 2 : 3, center, age, fragment.Scale, Basis: basis));
                break;
            case 5:
                pass.Emit(new Ff7BattlePrimaryRamuhDraw(5, fragment.Position, age, fragment.Scale));
                if (age == 7)
                {
                    return null;
                }
                break;
            case 13:
                // The six-frame spark bank has no texture binding. Its slots still advance.
                if (age == 5)
                {
                    return null;
                }
                break;
            default:
                throw new InvalidDataException("Unknown FFVII Ramuh fragment.");
        }
        return fragment with { Age = age + 1 };
    }
}
