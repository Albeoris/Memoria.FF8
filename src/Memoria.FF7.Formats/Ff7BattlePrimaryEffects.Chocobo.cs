using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryChocobo(Ff7BattleSummonSpace Space, bool Fat, Ff7BattleParticlePoint LeftEye = default, Ff7BattleParticlePoint RightEye = default) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryChocoboSmoke(Ff7BattleSummonSpace Space, bool Fat, Ff7BattleParticlePoint Position, Ff7BattleParticlePoint Velocity, int Scale) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryChocoboDraw(int Resource, Ff7BattleParticlePoint Position, int Frame, int Scale = 4096, int Weight = 0, bool Fat = false) : Ff7BattlePrimaryDraw;

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleChocobo(Ff7BattlePrimaryState state, int targetZ, int yaw, bool fatChocobo, int owner = 0)
    {
        PrimaryPass pass = new(state, null);
        pass.Allocate(new Ff7BattlePrimaryChocobo(new(targetZ, yaw), fatChocobo) { Owner = owner });
        return pass.Finish(state.Tick, preserveReceipts: true);
    }

    private static Ff7BattlePrimaryCallback? ExecuteChocobo(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        return callback switch
        {
            Ff7BattlePrimaryChocobo { Fat: true } main => AdvanceFatChocobo(main, pass),
            Ff7BattlePrimaryChocobo main => AdvanceChocoMog(main, pass),
            Ff7BattlePrimaryChocoboSmoke smoke => AdvanceChocoboSmoke(smoke, pass),
            _ => throw new InvalidDataException("Unknown FFVII Chocobo callback.")
        };
    }

    private static Ff7BattlePrimaryChocobo? AdvanceChocoMog(Ff7BattlePrimaryChocobo main, PrimaryPass pass)
    {
        int tick = main.Age;
        if (tick is >= 65 and < 85)
        {
            int phase = (tick - 65) % 7;
            int scale = phase < 3 ? 4096 + 4096 * phase / 3 : 8192 - 1024 * (phase - 3);
            pass.Emit(new Ff7BattlePrimaryChocoboDraw(18, default, tick - 65, scale));
        }
        if (tick is >= 5 and < 115)
        {
            var random = pass.Context!.NextCrt;
            for (int i = 0; i < 3; i++)
            {
                Ff7BattleParticlePoint origin;
                Ff7BattleParticlePoint velocity;
                int scale;
                if (tick < 65)
                {
                    // The running emitter samples the preceding movement pass.
                    origin = new(0, 0, (short)(250 * Math.Max(0, tick - 6) - 15000));
                    int speed = 100 + random() % 100;
                    int angle = random() & 2047;
                    velocity = new((short)(Ff7BattleSearchScopeEffect.Sine(angle + 1024) * speed >> 12), (short)(-20 - random() % 30), (short)(-Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 12));
                    scale = 4096 + (random() & 2047);
                }
                else
                {
                    origin = new((short)(random() % 4000 - 2000), 0, (short)(random() % 3000 - 3000));
                    velocity = new(0, (short)(-20 - random() % 30), 0);
                    scale = 4096 + (random() & 8191);
                }
                pass.Allocate(new Ff7BattlePrimaryChocoboSmoke(main.Space, false, origin, velocity, scale) { Owner = main.Owner });
            }
        }
        if (tick is >= 85 and < 120)
        {
            for (int i = 0; i < 4; i++)
            {
                int angle = (tick - 85) * 64 + i * 1024;
                int x = 50 + (Ff7BattleSearchScopeEffect.Sine(angle) * 150 >> 12);
                int z = -5000 + (Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 150 >> 12);
                pass.Emit(new Ff7BattlePrimaryChocoboDraw(16, main.Space.World(x, -500, z), 0, 1280));
            }
        }
        if (tick is >= 85 and < 135)
        {
            // The final eye frame outlives the model. The last evaluated joint remains in the actor slot.
            if (tick <= 133)
            {
                main = main with { LeftEye = Eye(-50), RightEye = Eye(50) };
            }
            int frame = (tick - 85) & 7;
            pass.Emit(new Ff7BattlePrimaryChocoboDraw(17, main.LeftEye, frame, 512));
            pass.Emit(new Ff7BattlePrimaryChocoboDraw(17, main.RightEye, frame, 512));
        }
        return tick == 150 ? null : main with { Age = tick + 1 };

        Ff7BattleParticlePoint Eye(int x)
        {
            Vector3 point = pass.Context!.SummonPoint!(13, new(x, 120, -90));
            return new((short)point.X, (short)point.Y, (short)point.Z);
        }
    }

    private static Ff7BattlePrimaryChocobo? AdvanceFatChocobo(Ff7BattlePrimaryChocobo main, PrimaryPass pass)
    {
        int tick = main.Age;
        var center = main.Space.World(0, 0, 0);
        if (tick is >= 1 and < 91)
        {
            int age = tick - 1;
            int progress = age * 4096 / 45;
            int radius = age < 45 ? 4096 + (progress * 6000 >> 12) : 6000;
            int weight = age < 45 ? 4096 - progress : age < 75 ? 0 : (age - 75) * 4096 / 15;
            pass.Emit(new Ff7BattlePrimaryChocoboDraw(17, center, age, radius, weight, Fat: true));
        }
        if (tick is >= 31 and < 43)
        {
            pass.Emit(new Ff7BattlePrimaryChocoboDraw(18, default, tick - 31, Fat: true));
        }
        if (tick is >= 46 and < 61)
        {
            int age = tick - 46;
            int scale = 4096 + ((age * 4096 / 15) * 5000 >> 12);
            int weight = age < 10 ? 0 : (age - 10) * 4096 / 5;
            pass.Emit(new Ff7BattlePrimaryChocoboDraw(0, center, age, scale, weight, Fat: true));
        }
        if (tick is >= 46 and < 52)
        {
            var random = pass.Context!.NextCrt;
            for (int i = 0; i < 15; i++)
            {
                int angle = random() & 4095;
                int speed = 100 + random() % 200;
                int sin = Ff7BattleSearchScopeEffect.Sine(angle);
                int cos = Ff7BattleSearchScopeEffect.Sine(angle + 1024);
                Ff7BattleParticlePoint origin = new((short)(sin * 3500 >> 12), 0, (short)(cos * 3500 >> 12));
                Ff7BattleParticlePoint velocity = new((short)(sin * speed >> 12), (short)(-50 - random() % 100), (short)(cos * speed >> 12));
                int scale = 4000 + (random() & 16383);
                pass.Allocate(new Ff7BattlePrimaryChocoboSmoke(main.Space, true, origin, velocity, scale) { Owner = main.Owner });
            }
        }
        return tick == 91 ? null : main with { Age = tick + 1 };
    }

    private static Ff7BattlePrimaryChocoboSmoke? AdvanceChocoboSmoke(Ff7BattlePrimaryChocoboSmoke smoke, PrimaryPass pass)
    {
        var p = smoke.Position;
        var v = smoke.Velocity;
        pass.Emit(new Ff7BattlePrimaryChocoboDraw(smoke.Age + (smoke.Fat ? 1 : 0), smoke.Space.World(p), 0, smoke.Scale, Fat: smoke.Fat));
        if (smoke.Age == 15)
        {
            return null;
        }
        int damping = smoke.Fat ? 3840 : 3584;
        return smoke with
        {
            Age = smoke.Age + 1,
            Position = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z)),
            Velocity = new((short)(v.X * damping >> 12), smoke.Fat ? (short)(v.Y * 1100 >> 12) : v.Y, (short)(v.Z * damping >> 12))
        };
    }
}
