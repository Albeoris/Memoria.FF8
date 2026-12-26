using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryShiva(int TargetZ, int Yaw, Ff7BattleBraverPoint? Anchor = null, Ff7BattleShivaSparks? Sparks = null) : Ff7BattlePrimaryCallback
{
    internal Ff7BattleSummonSpace Space => new(TargetZ, Yaw);
}

public readonly record struct Ff7BattleShivaFlake(Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, int Remaining, bool Star, bool Expired = false);
public readonly record struct Ff7BattleShivaSpark(Ff7BattleParticlePoint Position, byte Life);
public sealed record Ff7BattlePrimaryShivaSnow(int Parent, ImmutableArray<Ff7BattleShivaFlake> Pool, Ff7BattleHomingVector Center, Ff7BattleHomingVector Spin) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShivaBloom(int Parent, int Resource, BattleRotationWords Rotation = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShivaBurst(int Parent, int Resource) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShivaShot(int Parent, Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, Ff7BattleSearchScopeBasis Basis, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShivaCrystal(int Parent, int Resource, BattleRotationWords Spin, Ff7BattleSearchScopeBasis Basis) : Ff7BattlePrimaryCallback
{
    public static int FaceCount(int resource) => resource switch
    {
        0 => 337,
        1 => 106,
        2 => 72,
        3 => 81,
        _ => throw new InvalidDataException("Unknown Shiva crystal.")
    };
}

public sealed record Ff7BattlePrimaryShivaSmoke(Ff7BattleBraverPoint Position, Ff7BattleBraverPoint Up, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryShivaDraw(int Resource, Ff7BattleBraverPoint Position, int Scale, Ff7BattleSearchScopeBasis? Basis = null, int Fade = 0, int Frame = 0, Ff7BattleBraverPoint? Up = null) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryShivaFlakesDraw(int TargetZ, int Sign, ImmutableArray<Ff7BattleShivaFlake> Flakes) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryShivaSparksDraw(Ff7BattleShivaSpark[] Sparks) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryShivaShatterDraw(int Resource, Ff7BattleBraverPoint Position, Ff7BattleSearchScopeBasis Basis, int Frame) : Ff7BattlePrimaryDraw;

public sealed class Ff7BattleShivaSparks
{
    public int Remainder { get; set; }
    public Ff7BattleShivaSpark[] Slots { get; init; } = [];

    internal void Emit(Ff7BattleParticlePoint point, Func<int> random)
    {
        Remainder += 160;
        if (Remainder < 256)
        {
            return;
        }
        Remainder -= 256;
        for (int i = 0; i < Slots.Length; i++)
        {
            if (Slots[i].Life == 0)
            {
                short Offset(int value) => (short)(value + random() % 200 - 100);
                Slots[i] = new(new(Offset(point.X), Offset(point.Y), Offset(point.Z)), 8);
                return;
            }
        }
        throw new InvalidOperationException("FFVII Shiva exhausted its sparkle pool.");
    }
}

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleShiva(Ff7BattlePrimaryState state, int targetZ, int yaw, int owner = 0)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryShiva(targetZ, yaw) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryShiva ShivaAt(PrimaryPass pass, int slot)
    {
        return pass.Slots[slot] as Ff7BattlePrimaryShiva ?? throw new InvalidDataException("FFVII Shiva effect lost its controller.");
    }

    private static Ff7BattlePrimaryCallback? ExecuteShiva(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        switch (callback)
        {
            case Ff7BattlePrimaryShiva main:
                return AdvanceShiva(main, pass);
            case Ff7BattlePrimaryShivaSnow snow:
                return AdvanceShivaSnow(snow, pass);
            case Ff7BattlePrimaryShivaBloom bloom:
                return AdvanceShivaBloom(bloom, pass);
            case Ff7BattlePrimaryShivaBurst burst:
                return AdvanceShivaBurst(burst, pass);
            case Ff7BattlePrimaryShivaShot shot:
                return AdvanceShivaShot(shot, pass);
            case Ff7BattlePrimaryShivaCrystal crystal:
                return AdvanceShivaCrystal(crystal, pass);
            case Ff7BattlePrimaryShivaSmoke smoke:
                pass.Emit(new Ff7BattlePrimaryShivaDraw(10, smoke.Position, smoke.Scale, Frame: smoke.Age, Up: smoke.Up));
                return smoke.Age == 15 ? null : smoke with { Age = smoke.Age + 1 };
            default:
                throw new InvalidDataException("Unknown FFVII Shiva callback.");
        }
    }

    private static Ff7BattlePrimaryShiva? AdvanceShiva(Ff7BattlePrimaryShiva main, PrimaryPass pass)
    {
        int age = main.Age;
        int slot = pass.Cursor;
        int owner = main.Owner;
        switch (age)
        {
            case 0:
                pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
                pass.FadeTo(2048, 5);
                break;
            case 5:
                pass.Allocate(new Ff7BattlePrimaryShivaSnow(slot, [], new(0, -2000, 0), new(0, -1536, 0)) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryShivaBloom(slot, 6) { Owner = owner });
                break;
            case 120:
                pass.Allocate(new Ff7BattlePrimaryShivaBurst(slot, 7) { Owner = owner });
                break;
            case 170:
                pass.Allocate(new Ff7BattlePrimaryShivaBurst(slot, 4) { Owner = owner });
                break;
            case 200:
                pass.Allocate(new Ff7BattlePrimaryShivaBurst(slot, 0) { Owner = owner });
                pass.Allocate(new Ff7BattlePrimaryShivaBurst(slot, 10) { Owner = owner });
                break;
            case 255:
                pass.FadeTo(0, 4);
                return null;
        }
        Ff7BattleBraverPoint? anchor = age is >= 120 and < 185 ? Ff7BattleBraverPoint.At(ShivaJoint(pass, 47, new(0, 0, -500))) : null;
        Ff7BattleShivaSparks? next = null;
        if (age is >= 170 and <= 220)
        {
            // The pool runs before the shots. Children write into the next page only.
            if (age < 220)
            {
                next = new() { Slots = new Ff7BattleShivaSpark[500], Remainder = main.Sparks?.Remainder ?? 0 };
            }
            if (main.Sparks is { } sparks)
            {
                pass.Emit(new Ff7BattlePrimaryShivaSparksDraw(sparks.Slots));
                for (int i = 0; i < sparks.Slots.Length; i++)
                {
                    var spark = sparks.Slots[i];
                    if (spark.Life > 1)
                    {
                        next!.Slots[i] = spark with { Life = (byte)(spark.Life - 1) };
                    }
                }
            }
        }
        return main with { Age = age + 1, Anchor = anchor, Sparks = next };
    }

    private static Vector3 ShivaJoint(PrimaryPass pass, int bone, Vector3 local)
    {
        var point = pass.Context!.SummonPoint ?? throw new InvalidOperationException("Shiva requires the active summon joints.");
        return point(bone, local);
    }

    private static Ff7BattlePrimaryShivaSnow? AdvanceShivaSnow(Ff7BattlePrimaryShivaSnow snow, PrimaryPass pass)
    {
        Ff7BattlePrimaryShiva main = ShivaAt(pass, snow.Parent);
        int age = snow.Age;
        Func<int> random = pass.Context!.NextCrt;
        Span<Ff7BattleShivaFlake> slots = stackalloc Ff7BattleShivaFlake[200];
        slots.Clear();
        snow.Pool.AsSpan().CopyTo(slots);
        if (age < 165)
        {
            Spawn(slots, new((short)(random() % 6000 - 3000), -5000, (short)(random() % 6000 - 3000)), false);
            if (age >= 105)
            {
                for (int i = 0; i < 5; i++)
                {
                    Spawn(slots, new((short)(random() % 10000 - 5000), (short)(random() % 10000 - 7000), (short)(random() % 10000 - 5000)), true);
                }
            }
        }
        int last = -1;
        for (int i = 0; i < slots.Length; i++)
        {
            ref var flake = ref slots[i];
            if (flake.Remaining <= 1 || flake.Expired)
            {
                flake = default;
                continue;
            }
            int life = flake.Remaining - 1;
            var p = flake.Position;
            var v = flake.Velocity;
            Ff7BattleHomingVector a = age < 105 ? new(0, 30, 0) : age >= 165 ? new(0, 100, 800) : ShivaWind(snow, p);
            Ff7BattleParticlePoint step = new((short)(v.X + a.X), (short)(v.Y + a.Y), (short)(v.Z + a.Z));
            var position = AddCidParticleStep(p, step);
            var velocity = new Ff7BattleParticlePoint(Damp(step.X), Damp(step.Y), Damp(step.Z));
            bool expired = position.X is < -20000 or > 20000 || position.Z is < -20000 or > 20000 || position.Y > 0;
            flake = new(position, velocity, life, flake.Star, expired);
            last = i;
        }
        if (last == -1)
        {
            return null;
        }
        var active = ImmutableArray.Create(slots[..(last + 1)]);
        pass.Emit(new Ff7BattlePrimaryShivaFlakesDraw(main.TargetZ, main.Space.Sign, active));
        if (age is >= 105 and < 165)
        {
            var center = ShivaJoint(pass, 48, Vector3.Zero);
            var force = ShivaJoint(pass, 48, new(0, 0, -1024)) - center;
            snow = snow with { Center = Local(center, main.TargetZ), Spin = Local(force, 0) };
        }
        return snow with { Age = age + 1, Pool = active };

        Ff7BattleHomingVector Local(Vector3 value, int origin) => new((short)(main.Space.Sign * value.X), (short)value.Y, (short)(main.Space.Sign * (value.Z - origin)));

        static short Damp(int value) => (short)(value - (value >> 2));

        static void Spawn(Span<Ff7BattleShivaFlake> slots, Ff7BattleParticlePoint position, bool star)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                if (slots[i].Remaining <= 1 || slots[i].Expired)
                {
                    slots[i] = new(position, default, star ? 21 : 101, star);
                    return;
                }
            }
            throw new InvalidOperationException("FFVII Shiva exhausted its snow pool.");
        }
    }

    private static Ff7BattleHomingVector ShivaWind(Ff7BattlePrimaryShivaSnow snow, Ff7BattleParticlePoint point)
    {
        var n = Ff7BattleHomingVector.Between(new(point.X, point.Y, point.Z), snow.Center, out _);
        var r = snow.Spin;
        return new(Acceleration(n.X, n.Y, n.Z, r.Z, r.Y), Acceleration(n.Y, n.Z, n.X, r.X, r.Z), Acceleration(n.Z, n.X, n.Y, r.Y, r.X));

        static int Acceleration(int direction, int a, int b, int c, int d) => (direction * 100 >> 12) + ((a * c - b * d) / 4096 >> 4);
    }

    private static Ff7BattlePrimaryShivaBloom? AdvanceShivaBloom(Ff7BattlePrimaryShivaBloom bloom, PrimaryPass pass)
    {
        var main = ShivaAt(pass, bloom.Parent);
        int age = bloom.Age;
        switch (bloom.Resource)
        {
            case 6:
                if (age == 100)
                {
                    return null;
                }
                int light = age < 30 ? 4096 - age * 4096 / 30 : Math.Max(0, age - 80) * 4096 / 20;
                pass.Emit(new Ff7BattlePrimaryShivaDraw(6, new(0, 0, (short)main.TargetZ), 12288, Fade: light));
                break;
            case 7:
                if (age == 65)
                {
                    return null;
                }
                int phase = Math.Max(0, age - 50) * 4096 / 15;
                int eased = phase;
                for (int i = 0; i < 3; i++)
                {
                    eased = Ff7BattleSearchScopeEffect.Sine(eased / 4);
                }
                eased = (eased * 193 + phase * 63) >> 8;
                int scale = age < 50 ? 128 + (age * 4096 / 50 * 2944 >> 12) : 3072 + (eased * 13312 >> 12);
                pass.Emit(new Ff7BattlePrimaryShivaDraw(7, main.Anchor!, scale, Fade: phase));
                break;
            case 8:
                if (age == 10)
                {
                    return null;
                }
                var rotation = main.Space.World(Ff7BattleEffectMatrix.RotateYxz(bloom.Rotation));
                int size = 0x3000 + (age * 4096 / 10 * -0x3000 >> 12);
                pass.Emit(new Ff7BattlePrimaryShivaDraw(8, main.Anchor!, size, rotation, Math.Max(0, 4096 - age * 512)));
                break;
        }
        return bloom with { Age = age + 1 };
    }

    private static Ff7BattleBraverPoint ShivaCrystalPosition(int index) => index switch
    {
        0 => new(0, 0, 3000),
        1 => new(2500, 0, 2500),
        2 => new(-3000, 0, 2000),
        3 => new(4800, 0, 1200),
        _ => throw new InvalidDataException("Unknown Shiva crystal.")
    };

    private static Ff7BattlePrimaryShivaBurst? AdvanceShivaBurst(Ff7BattlePrimaryShivaBurst burst, PrimaryPass pass)
    {
        var main = ShivaAt(pass, burst.Parent);
        Func<int> random = pass.Context!.NextCrt;
        int age = burst.Age;
        switch (burst.Resource)
        {
            case 7:
                if (age == 0)
                {
                    pass.Allocate(new Ff7BattlePrimaryShivaBloom(burst.Parent, 7) { Owner = burst.Owner });
                }
                if ((age & 3) == 0)
                {
                    BattleRotationWords rotation = new((short)(random() & 4095), (short)(random() & 4095), (short)(random() & 4095));
                    pass.Allocate(new Ff7BattlePrimaryShivaBloom(burst.Parent, 8, rotation) { Owner = burst.Owner });
                }
                return age == 39 ? null : burst with { Age = age + 1 };
            case 4:
                for (int i = 0; i < 4; i++)
                {
                    var rotation = Ff7BattleEffectMatrix.RotateYxz(new((short)(random() & 4095), 1024, (short)((random() & 1023) - 512)));
                    var v = Ff7BattleEffectMatrix.Transform(new((short)(1500 + random() % 500), 0, 0), rotation);
                    var basis = main.Space.World(Ff7BattleSearchScopeEffect.AimFromDirection(v));
                    int size = 64 + random() % 192;
                    pass.Allocate(new Ff7BattlePrimaryShivaShot(burst.Parent, new(0, -3000, 1000), new(v.X, v.Y, v.Z), basis, size) { Owner = burst.Owner });
                }
                return age == 29 ? null : burst with { Age = age + 1 };
            case 0:
                for (int i = 0; i < 4; i++)
                {
                    BattleRotationWords spin = new((short)(random() % 256 - 128), (short)(random() % 256 - 128), (short)(random() % 256 - 128));
                    var basis = main.Space.World(Ff7BattleSearchScopeEffect.AimFromDirection(ShivaCrystalPosition(i)));
                    pass.Allocate(new Ff7BattlePrimaryShivaCrystal(burst.Parent, i, spin, basis) { Owner = burst.Owner });
                    // The face bank also samples three angular velocities per face. Only the crystal rotation advances.
                    for (int j = 0; j < Ff7BattlePrimaryShivaCrystal.FaceCount(i) * 3; j++)
                    {
                        random();
                    }
                }
                return null;
            case 10:
                for (int i = 0; i < 4; i++)
                {
                    var origin = ShivaCrystalPosition(i);
                    var offset = new Ff7BattleBraverPoint((short)(origin.X + random() % 1600 - 800), 0, (short)(origin.Z + random() % 1600 - 800));
                    var axis = Ff7BattleSearchScopeEffect.AimFromDirection(offset);
                    var up = Ff7BattleEffectMatrix.Transform(new(0, 2896, -2896), main.Space.World(axis));
                    pass.Allocate(new Ff7BattlePrimaryShivaSmoke(main.Space.World(offset), up, 4000 + random() % 8192) { Owner = burst.Owner });
                }
                return age == 14 ? null : burst with { Age = age + 1 };
            default:
                throw new InvalidDataException("Unknown Shiva emitter.");
        }
    }

    private static Ff7BattlePrimaryShivaShot? AdvanceShivaShot(Ff7BattlePrimaryShivaShot shot, PrimaryPass pass)
    {
        var main = ShivaAt(pass, shot.Parent);
        var p = shot.Position;
        pass.Emit(new Ff7BattlePrimaryShivaDraw(4, main.Space.World(new Ff7BattleBraverPoint(p.X, p.Y, p.Z)), shot.Scale, shot.Basis));
        if (shot.Age == 14)
        {
            return null;
        }
        var v = shot.Velocity;
        Ff7BattleParticlePoint next = new((short)(p.X - v.X), (short)(p.Y - v.Y), (short)(p.Z - v.Z));
        main.Sparks!.Emit(new((short)(next.X * main.Space.Sign), next.Y, (short)(next.Z * main.Space.Sign + main.TargetZ)), pass.Context!.NextCrt);
        return shot with { Age = shot.Age + 1, Position = next };
    }

    private static Ff7BattlePrimaryShivaCrystal? AdvanceShivaCrystal(Ff7BattlePrimaryShivaCrystal crystal, PrimaryPass pass)
    {
        int age = crystal.Age;
        if (age == 55)
        {
            return null;
        }
        var main = ShivaAt(pass, crystal.Parent);
        var point = main.Space.World(ShivaCrystalPosition(crystal.Resource));
        if (age < 25)
        {
            int scale = age < 5 ? age * 4096 / 5 * 4608 >> 12 : 4608;
            pass.Emit(new Ff7BattlePrimaryShivaDraw(crystal.Resource, point, scale, crystal.Basis));
        }
        else
        {
            int frame = age - 25;
            BattleRotationWords spin = crystal.Spin;
            var rotation = Ff7BattleEffectMatrix.RotateYxz(new((short)(frame * spin.X), (short)(frame * spin.Y), (short)(frame * spin.Z)));
            var basis = Ff7BattleEffectMatrix.Scale(crystal.Basis, 4608, 4608, 4608);
            pass.Emit(new Ff7BattlePrimaryShivaShatterDraw(crystal.Resource, point, Ff7BattleEffectMatrix.Compose(rotation, basis), frame));
        }
        return crystal with { Age = age + 1 };
    }
}
