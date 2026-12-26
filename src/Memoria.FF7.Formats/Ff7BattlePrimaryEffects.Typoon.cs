using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattleTypoonLayout(ImmutableArray<uint> Stage, Ff7BattleParticlePoint LeftEye, Ff7BattleParticlePoint RightEye, Ff7BattleParticlePoint Mouth, Ff7BattleParticlePoint Sky);
public readonly record struct Ff7BattleTypoonDebris(byte Kind, Ff7BattleParticlePoint Position, short Speed, short Scale, int Spin, byte U, byte V, byte Age = 0)
{
    public Matrix4x4 RockTransform(Ff7BattleSummonSpace space)
    {
        BattleRotationWords rotation = new((short)((Spin & 255) << 4), (short)(((Spin >> 8) & 255) << 4), (short)(((Spin >> 16) & 255) << 4));
        var transform = Ff7BattleEffectMatrix.ScaledYxzMatrix(rotation, Scale);
        transform.Translation = new(Position.X, Position.Y, Position.Z);
        var world = Matrix4x4.CreateScale(space.Sign, 1, space.Sign);
        world.Translation = new(0, 0, space.TargetZ);
        return transform * world;
    }
}
public readonly record struct Ff7BattleTypoonRing(Ff7BattleParticlePoint Center, int Radius);
public sealed record Ff7BattlePrimaryTypoon(Ff7BattleSummonSpace Space, ushort Targets, ushort HitMask, Ff7BattleTypoonDebris[]? Bank = null) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTypoonWind(Ff7BattleSummonSpace Space, int Resource, int Started, Ff7BattleParticlePoint Position, BattleRotationWords Rotation, int Scale, int Speed) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTypoonSmoke(Ff7BattleSummonSpace Space, Ff7BattleParticlePoint Origin, Ff7BattleParticlePoint Travel, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTypoonFunnel(Ff7BattleSummonSpace Space, BattleRotationWords[] Waves, BattleRotationWords Phase = default, BattleRotationWords Speed = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTypoonRocks(Ff7BattleSummonSpace Space, int Parent, bool Falling, Ff7BattleParticlePoint[] Holes, Ff7BattleTypoonDebris[] Rising) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTypoonTarget(int Parent, int Target, Ff7BattleParticlePoint Origin, int Radius, int Height, int Speed = 0, bool Rebounded = false, bool Landed = false) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryTypoonDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale = 4096, int Weight = 0, Ff7BattleSearchScopeBasis? Basis = null) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTypoonFunnelDraw(Ff7BattleSummonSpace Space, Ff7BattleTypoonRing[] Rings, int Frame, int Brightness) : Ff7BattlePrimaryDraw
{
    public Ff7BattleParticlePoint Point(int ring, int sector)
    {
        var row = Rings[ring];
        int angle = Frame * 128 + sector * 256 - ring * 64;
        int x = row.Center.X + (row.Radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12);
        int z = row.Center.Z + (row.Radius * Ff7BattleSearchScopeEffect.Sine(angle + 1024) >> 12);
        return Space.World(x, row.Center.Y, z);
    }
}
public sealed record Ff7BattlePrimaryTypoonDebrisDraw(Ff7BattleSummonSpace Space, Ff7BattleTypoonDebris[] Bank, bool Falling) : Ff7BattlePrimaryDraw;
public sealed record Ff7BattlePrimaryTypoonHolesDraw(Ff7BattleSummonSpace Space, Ff7BattleParticlePoint[] Vertices) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleTypoon(Ff7BattlePrimaryState state, int targetZ, int yaw, ushort targets, ushort hitMask, int owner = 0)
    {
        ValidateTargets(targets);
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryTypoon(new(targetZ, yaw), targets, (ushort)(targets & hitMask)) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteTypoon(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryTypoon main => AdvanceTypoon(main, pass),
            Ff7BattlePrimaryTypoonWind wind => AdvanceTypoonWind(wind, pass),
            Ff7BattlePrimaryTypoonSmoke smoke => AdvanceTypoonSmoke(smoke, pass),
            Ff7BattlePrimaryTypoonFunnel funnel => AdvanceTypoonFunnel(funnel, pass),
            Ff7BattlePrimaryTypoonRocks rocks => AdvanceTypoonRocks(rocks, pass),
            Ff7BattlePrimaryTypoonTarget target => AdvanceTypoonTarget(target, pass),
            _ => throw new InvalidDataException("Unknown FFVII Typoon callback.")
        };
    }

    public static int TypoonPitch(int tick)
    {
        int age = tick - 284;
        if (age is < 0 or >= 120)
        {
            return 0;
        }
        if (age < 10)
        {
            int progress = (age + 1) * 4096 / 10;
            int inverse = 4096 - progress;
            for (int i = 0; i < 2; i++)
            {
                inverse = Ff7BattleSearchScopeEffect.Sine(inverse / 4);
            }
            int value = ((4096 - inverse) * 2560 + progress * 1536) >> 12;
            return value >> 1;
        }
        if (age < 20)
        {
            int offset = (4091 - (age - 10) * 4096 / 15) * 32 >> 12;
            return (age & 1) == 0 ? 2048 - offset : 2048 + offset;
        }
        return 2048;
    }

    public static Ff7BattleParticlePoint RotateTypoonPoint(Ff7BattleParticlePoint point, int pitch)
    {
        var basis = Ff7BattleEffectMatrix.RotateYxz(new((short)pitch, 0, 0));
        var result = Ff7BattleEffectMatrix.Transform(new(point.X, point.Y, point.Z), basis);
        return new(result.X, result.Y, result.Z);
    }

    private static Ff7BattlePrimaryTypoon? AdvanceTypoon(Ff7BattlePrimaryTypoon main, PrimaryPass pass)
    {
        int tick = main.Age;
        var space = main.Space;
        var context = pass.Context!;
        var layout = context.TypoonLayout?.Invoke() ?? throw new InvalidOperationException("FFVII Typoon requires the summon layout.");
        Func<int> random = context.NextCrt;
        if (tick >= 310)
        {
            var next = main.Bank is null ? new Ff7BattleTypoonDebris[300] : (Ff7BattleTypoonDebris[])main.Bank.Clone();
            if (main.Bank is not null)
            {
                AdvanceTypoonBank(space, next, pass);
            }
            main = main with { Bank = next };
        }
        if (tick == 0)
        {
            pass.FadeTo(4096, 5);
        }
        if (tick < 404)
        {
            int index = tick / 16 % 6;
            uint a = layout.Stage[index];
            uint b = layout.Stage[(index + 1) % 6];
            byte Color(int shift)
            {
                int start = (byte)(a >> shift);
                return (byte)(start + (((byte)(b >> shift) - start) * (tick & 15) >> 4));
            }
            pass.StageRed = Color(0);
            pass.StageGreen = Color(8);
            pass.StageBlue = Color(16);
        }
        else if (tick == 404)
        {
            pass.StageRed = pass.StageGreen = pass.StageBlue = 0;
            pass.StageTransparency = 0;
        }
        if (tick is >= 5 and < 90)
        {
            SpawnTypoonWind(main, pass, 2);
            SpawnTypoonWind(main, pass, 3);
        }
        if (tick is >= 75 and < 90)
        {
            int age = tick - 75;
            int fade = age < 3 ? 0 : (age - 3) * 4096 / 12;
            int scale = age < 3 ? age * 2048 / 3 : (4096 - fade) >> 1;
            pass.Emit(new Ff7BattlePrimaryTypoonDraw(0, space.World(layout.LeftEye), age, scale, fade));
            pass.Emit(new Ff7BattlePrimaryTypoonDraw(0, space.World(layout.RightEye), age, scale, fade));
        }
        if (tick is >= 155 and < 195)
        {
            for (int i = 0; i < 2; i++)
            {
                int angle = random() & 4095;
                int distance = random() % 2000;
                var origin = layout.Mouth;
                Ff7BattleParticlePoint travel = new((short)((distance * Ff7BattleSearchScopeEffect.Sine(angle) >> 12) - origin.X), (short)-origin.Y, (short)((distance * WaveCosine(angle) >> 12) + 7000 - origin.Z));
                pass.Allocate(new Ff7BattlePrimaryTypoonSmoke(space, origin, travel, 2000 + (random() & 4095)) { Owner = main.Owner });
            }
        }
        if (tick == 170)
        {
            // The producer initializes three scratch words before the funnel updates its independent ring bank.
            random();
            random();
            random();
            pass.Allocate(new Ff7BattlePrimaryTypoonFunnel(space, new BattleRotationWords[16]) { Owner = main.Owner });
            pass.Allocate(new Ff7BattlePrimaryTypoonRocks(space, pass.Cursor, false, [], []) { Owner = main.Owner });
        }
        if (tick is >= 285 and < 405)
        {
            pass.Emit(new Ff7BattlePrimaryTypoonDraw(1, space.World(layout.Sky), tick - 285, 16384));
        }
        if (tick == 310)
        {
            pass.Allocate(new Ff7BattlePrimaryTypoonRocks(space, pass.Cursor, true, [], []) { Owner = main.Owner });
        }
        if (tick is >= 310 and < 330)
        {
            pass.Emit(new Ff7BattlePrimaryTypoonDraw(25, default, tick - 310, Weight: (tick - 310) * 4096 / 20));
        }
        if (tick is >= 320 and < 340 && (tick & 1) == 0)
        {
            int mask = main.HitMask;
            for (int i = 320; i < tick; i += 2)
            {
                mask &= mask - 1;
            }
            if (mask != 0)
            {
                int slot = BitOperations.TrailingZeroCount((uint)mask);
                Vector3 root = context.ActorRoot!(slot);
                pass.Allocate(new Ff7BattlePrimaryTypoonTarget(pass.Cursor, slot, new((short)root.X, (short)root.Y, (short)root.Z), context.UnscaledRadius(slot), (int)root.Y) { Owner = main.Owner });
            }
        }
        if (tick is >= 280 and <= 287 or >= 380 and <= 408)
        {
            int shade = tick switch
            {
                < 284 => Math.Min(65535, (tick - 279) * 16384),
                < 288 => 65535 - (tick - 283) * 16383,
                < 405 => Math.Min(65535, (tick - 379) * 4369),
                _ => 65535 - (tick - 404) * 13107
            };
            pass.Emit(new Ff7BattlePrimaryTypoonDraw(26, default, tick, Weight: shade >> 8));
        }
        if (tick > 408 && main.Bank is not null && Array.TrueForAll(main.Bank, p => p.Kind == 0))
        {
            return null;
        }
        return main with { Age = tick + 1 };
    }

    private static void SpawnTypoonWind(Ff7BattlePrimaryTypoon main, PrimaryPass pass, int resource)
    {
        bool streak = resource == 2;
        int age = main.Age - 5;
        int progress = Math.Min(4096, age * 4096 / 60);
        int rate = streak ? 128 + (progress * 128 >> 12) : 16 + (progress * 48 >> 12);
        if (((age * rate) & 255) + rate < 256)
        {
            return;
        }
        Func<int> random = pass.Context!.NextCrt;
        int angle = random() & 4095;
        int radius = random() % (streak ? 300 : 200);
        int y = (random() % 4000 - 8000) * progress >> 12;
        var position = new Ff7BattleParticlePoint((short)(radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12), (short)y, (short)(radius * WaveCosine(angle) >> 12));
        int speed = streak ? (30 + random() % 20) * progress >> 12 : 0;
        short Tilt() => (short)((((random() & 63) - 32) >> 4) * 16);
        BattleRotationWords rotation = streak ? new(Tilt(), (short)((random() & 255) << 4), Tilt()) : new(0, (short)(random() & 4095), 0);
        int factor = streak ? 1792 + (random() & 511) : 1536 + random() % 592;
        int scale = factor * (1024 + (progress * 3072 >> 12)) >> 12;
        pass.Allocate(new Ff7BattlePrimaryTypoonWind(main.Space, resource, age, position, rotation, scale, speed) { Owner = main.Owner });
    }

    private static Ff7BattlePrimaryTypoonWind? AdvanceTypoonWind(Ff7BattlePrimaryTypoonWind wind, PrimaryPass pass)
    {
        int age = wind.Age;
        int final = wind.Started + age - 90;
        bool streak = wind.Resource == 2;
        int duration = streak ? 5 : 10;
        int scale = wind.Scale;
        int height = streak ? scale : 1024;
        int weight;
        if (final >= 0)
        {
            if (final >= 10)
            {
                return null;
            }
            weight = final * 4096 / 10;
            int wave = weight;
            for (int i = 0; i < 3; i++)
            {
                wave = Ff7BattleSearchScopeEffect.Sine(wave / 4);
            }
            scale = scale * (4096 + wave) >> 12;
        }
        else
        {
            if (age >= duration * 3)
            {
                return null;
            }
            weight = age < duration ? 4096 - age * 4096 / duration : Math.Max(0, age - 2 * duration) * 4096 / duration;
            if (streak)
            {
                height = scale = scale * (4096 + (age * 4096 / 15 * -2048 >> 12)) >> 12;
            }
        }
        var basis = Ff7BattleEffectMatrix.Scale(Ff7BattleEffectMatrix.RotateYxz(wind.Rotation), scale, height, scale);
        pass.Emit(new Ff7BattlePrimaryTypoonDraw(wind.Resource, wind.Space.World(wind.Position), age, Weight: weight, Basis: wind.Space.World(basis)));
        return wind with
        {
            Age = age + 1,
            Position = wind.Position with { Y = (short)(wind.Position.Y + wind.Speed) },
            Rotation = wind.Rotation with { Y = (short)(wind.Rotation.Y + (streak ? 256 : 64)) }
        };
    }

    private static Ff7BattlePrimaryTypoonSmoke? AdvanceTypoonSmoke(Ff7BattlePrimaryTypoonSmoke smoke, PrimaryPass pass)
    {
        int age = smoke.Age;
        int progress = age * 256;
        int sin = Ff7BattleSearchScopeEffect.Sine(progress / 2);
        int Arc(int delta) => ((delta * sin >> 12) * 640) >> 12;
        var d = smoke.Travel;
        var p = smoke.Origin;
        var point = smoke.Space.World(p.X + (d.X * progress >> 12), p.Y + (d.Y * progress >> 12) + Arc(d.Z), p.Z + (d.Z * progress >> 12) - Arc(d.Y));
        pass.Emit(new Ff7BattlePrimaryTypoonDraw(4 + age, point, 0, smoke.Scale));
        return age == 15 ? null : smoke with { Age = age + 1 };
    }

    private static Ff7BattlePrimaryTypoonFunnel? AdvanceTypoonFunnel(Ff7BattlePrimaryTypoonFunnel funnel, PrimaryPass pass)
    {
        int age = funnel.Age;
        int progress = Math.Min(4096, age * 4096 / 50);
        int height = 1000 + (19000 * progress >> 12);
        int radius = 1000 + (3000 * progress >> 12);
        int wobble = 100 + (900 * progress >> 12);
        int offset = Ff7BattleSearchScopeEffect.Sine((4096 - progress) / 4) >> 1;
        int weight = age < 170 ? Math.Min(128, age * 128 / 10) : 128 + (((age - 170) * 4096 / 15 * -128) >> 12);
        Func<int> random = pass.Context!.NextCrt;
        var waves = new BattleRotationWords[16];
        var rings = new Ff7BattleTypoonRing[16];
        for (int i = 15; i >= 0; i--)
        {
            BattleRotationWords wave = funnel.Phase;
            if (i > 0)
            {
                var old = funnel.Waves[i - 1];
                wave = new(Jitter(old.X), Jitter(old.Y), Jitter(old.Z));
            }
            waves[i] = wave;
            int fraction = i * 4096 / 15;
            var basis = Ff7BattleEffectMatrix.RotateYxz(new(Deflection(wave.X), Deflection(wave.Y), Deflection(wave.Z)));
            short amplitude = (short)(wobble * (512 + (3584 * fraction >> 12)) >> 12);
            var p = Ff7BattleEffectMatrix.Transform(new(amplitude, 0, 0), basis);
            var center = new Ff7BattleParticlePoint(p.X, (short)(-(height * fraction >> 12) + (p.Y >> 4)), (short)(7000 + p.Z));
            int phase = Ff7BattleSearchScopeEffect.Sine((fraction >> 1) + offset);
            int shape = Ff7BattleSearchScopeEffect.Sine(phase / 4);
            rings[i] = new(center, radius * (4096 - (shape >> 1)) >> 12);
        }
        var speed = new BattleRotationWords(Jitter(funnel.Speed.X, 128), Jitter(funnel.Speed.Y, 128), Jitter(funnel.Speed.Z, 128));
        var angles = new BattleRotationWords((short)(funnel.Phase.X + Deflection(speed.X)), (short)(funnel.Phase.Y + Deflection(speed.Y)), (short)(funnel.Phase.Z + Deflection(speed.Z)));
        pass.Emit(new Ff7BattlePrimaryTypoonFunnelDraw(funnel.Space, rings, age, weight));
        return age == 184 ? null : funnel with { Waves = waves, Phase = angles, Speed = speed, Age = age + 1 };

        short Jitter(short value, int range = 16) => (short)(value + (random() & (range * 2 - 1)) - range);
        static short Deflection(short phase) => (short)(Ff7BattleSearchScopeEffect.Sine(phase) >> 3);
    }

    private static Ff7BattlePrimaryTypoonRocks? AdvanceTypoonRocks(Ff7BattlePrimaryTypoonRocks rocks, PrimaryPass pass)
    {
        int age = rocks.Age;
        var main = (Ff7BattlePrimaryTypoon)pass.Slots[rocks.Parent]!;
        bool falling = rocks.Falling;
        Func<int> random = pass.Context!.NextCrt;
        var holes = rocks.Holes;
        var bank = falling ? main.Bank! : new Ff7BattleTypoonDebris[Math.Min(age + 1, 15) * 2];
        if (!falling)
        {
            for (int i = 0; i < rocks.Rising.Length; i++)
            {
                var rock = rocks.Rising[i];
                if (rock.Kind != 0 && rock.Age < 14)
                {
                    bank[i] = rock with
                    {
                        Age = (byte)(rock.Age + 1),
                        Position = rock.Position with { Y = (short)(rock.Position.Y + rock.Speed) },
                        Spin = AdvanceTypoonSpin(rock.Spin, 16, 32)
                    };
                }
            }
        }
        else if (age < 45)
        {
            Array.Resize(ref holes, holes.Length + 30);
        }
        if (age < 50)
        {
            int cursor = 0;
            for (int i = 0; i < (falling ? 5 : 2); i++)
            {
                cursor = TypoonFreeSlot(bank, cursor);
                if (cursor < 0)
                {
                    throw new InvalidOperationException("FFVII Typoon exhausted its debris bank.");
                }
                byte kind = (byte)(1 + random() % 3);
                int angle = random() & 4095;
                int distance = falling ? 3000 + random() % 7000 : 1000 + random() % 4000;
                int x = distance * Ff7BattleSearchScopeEffect.Sine(angle) >> 12;
                int z = distance * WaveCosine(angle) >> 12;
                short speed = (short)(falling ? 0 : -400 - random() % 200);
                int spin = random();
                short scale = (short)(falling ? 256 + random() % 1536 : 128 + random() % 384);
                byte Uv(int coordinate) => (byte)(falling ? (coordinate + 10000) * 80 / 20000 : 20 + (coordinate + 5000) * 40 / 10000);
                bank[cursor] = new(kind, new((short)x, 0, (short)(z + 7000)), speed, scale, spin, Uv(x), Uv(z));
                if (falling)
                {
                    int width = scale * 5000 >> 12;
                    for (int corner = 0; corner < 6; corner++)
                    {
                        int direction = 682 * corner + (random() & 511);
                        if (age < 45)
                        {
                            holes[age * 30 + i * 6 + corner] = new((short)(x + (width * Ff7BattleSearchScopeEffect.Sine(direction) >> 12)), 0, (short)(z + 7000 + (width * WaveCosine(direction) >> 12)));
                        }
                    }
                }
            }
        }
        if (!falling)
        {
            pass.Emit(new Ff7BattlePrimaryTypoonDebrisDraw(rocks.Space, bank, false));
            return age == 63 ? null : rocks with { Age = age + 1, Rising = bank };
        }
        if (age < 45)
        {
            pass.Emit(new Ff7BattlePrimaryTypoonHolesDraw(rocks.Space, holes));
        }
        return age == 49 ? null : rocks with { Age = age + 1, Holes = holes };
    }

    private static int AdvanceTypoonSpin(int spin, int y, int z)
    {
        return ((spin + 1) & 255) | ((spin + (y << 8)) & 0xFF00) | ((spin + (z << 16)) & 0xFF0000);
    }

    private static int TypoonFreeSlot(Ff7BattleTypoonDebris[] bank, int cursor = 0)
    {
        for (int i = cursor; i < bank.Length; i++)
        {
            if (bank[i].Kind == 0)
            {
                return i;
            }
        }
        return -1;
    }

    private static void AdvanceTypoonBank(Ff7BattleSummonSpace space, Ff7BattleTypoonDebris[] bank, PrimaryPass pass)
    {
        var visible = new Ff7BattleTypoonDebris[bank.Length];
        Func<int> random = pass.Context!.NextCrt;
        for (int i = 0; i < bank.Length; i++)
        {
            var particle = bank[i];
            if (particle.Kind == 0)
            {
                continue;
            }
            visible[i] = particle;
            if (particle.Kind >= 4)
            {
                bank[i] = particle.Age == 7 ? default : particle with { Age = (byte)(particle.Age + 1) };
                continue;
            }
            short height = (short)(particle.Position.Y + particle.Speed);
            if (height <= -20000)
            {
                int slot = TypoonFreeSlot(bank);
                if (slot >= 0)
                {
                    bank[slot] = new(4, particle.Position with { Y = -20000 }, 0, (short)(3000 + random() % 5000), 0, 0, 0);
                }
                bank[i] = particle.Age != 0 ? default : particle with { Age = 1, Position = particle.Position with { Y = -20000 }, Speed = (short)(100 + random() % 200) };
            }
            else
            {
                bank[i] = particle with
                {
                    Position = particle.Position with { Y = height },
                    Speed = (short)((particle.Speed * 3968 >> 12) - 50),
                    Spin = AdvanceTypoonSpin(particle.Spin, 8, 16)
                };
            }
        }
        pass.Emit(new Ff7BattlePrimaryTypoonDebrisDraw(space, visible, true));
    }

    private static Ff7BattlePrimaryTypoonTarget? AdvanceTypoonTarget(Ff7BattlePrimaryTypoonTarget target, PrimaryPass pass)
    {
        var main = (Ff7BattlePrimaryTypoon)pass.Slots[target.Parent]!;
        if (main.Age - 1 >= 404)
        {
            return null;
        }
        if (target.Landed)
        {
            return target;
        }
        int speed = target.Speed - 50;
        int height = target.Height + speed;
        if (height - target.Radius > -20000)
        {
            return target with { Speed = speed, Height = height, Age = target.Age + 1 };
        }
        height = target.Radius - 20000;
        Func<int> random = pass.Context!.NextCrt;
        var bank = main.Bank!;
        for (int i = 0; i < 5; i++)
        {
            int slot = TypoonFreeSlot(bank);
            if (slot < 0)
            {
                break;
            }
            int angle = i * 819 + random() % 819;
            int x = target.Origin.X + (target.Radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12);
            int z = target.Origin.Z + (target.Radius * WaveCosine(angle) >> 12);
            bank[slot] = new(5, new((short)x, -20000, (short)z), 0, (short)(3000 + random() % 5000), 0, 0, 0);
        }
        if (target.Rebounded)
        {
            pass.TargetReactions.Add(new(target.Target, false));
            return target with { Landed = true, Height = height };
        }
        return target with { Speed = 200 + random() % 200, Height = height, Rebounded = true, Age = target.Age + 1 };
    }
}
