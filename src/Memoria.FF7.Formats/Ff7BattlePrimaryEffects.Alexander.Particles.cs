namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryAlexander AdvanceAlexanderSmoke(Ff7BattlePrimaryAlexander main, PrimaryPass pass, Func<int> random)
    {
        int age = main.Age;
        int spiral = age switch
        {
            < 15 => 1,
            < 45 => 2,
            < 75 => 4,
            < 145 => 6,
            _ => 0
        };
        int descent = age is >= 105 and < 150 ? 4 : 0;
        int exhaust = age is >= 190 and < 195 ? 3 : 0;
        int count = spiral + descent + exhaust + (age == 179 ? 40 : 0);
        foreach (var smoke in main.Smoke)
        {
            if (smoke.Age + 1 < SmokeLife(smoke.Type))
            {
                count++;
            }
        }
        if (count == 0)
        {
            return main with { Smoke = [], Jets = [] };
        }
        var particles = new Ff7BattleAlexanderSmoke[count];
        int index = 0;
        foreach (var smoke in main.Smoke)
        {
            if (smoke.Age + 1 < SmokeLife(smoke.Type))
            {
                particles[index++] = MoveAlexanderSmoke(smoke);
            }
        }
        if (age == 179)
        {
            for (int i = 0; i < 20; i++)
            {
                for (int side = 0; side < 2; side++)
                {
                    int angle = i * 4096 / 20 + random() % 204;
                    int speed = 50 + random() % 50;
                    int sine = Ff7BattleSearchScopeEffect.Sine(angle);
                    int cosine = Ff7BattleSearchScopeEffect.Sine(angle + 1024);
                    Ff7BattleParticlePoint point = new((short)((side == 0 ? 4000 : -4000) + (800 * sine >> 12)), 0, (short)(3000 + (800 * cosine >> 12)));
                    Ff7BattleParticlePoint step = new((short)(speed * sine >> 12), (short)(-30 - random() % 20), (short)(speed * cosine >> 12));
                    particles[index++] = new(Ff7BattleAlexanderSmokeType.Burst, point, step, 8192 + (random() & 8191), 0);
                }
            }
        }
        int visible = index;
        for (int i = 0; i < spiral; i++)
        {
            int side = random() % 3;
            int x = side == 2 ? random() % 12000 - 6000 : (random() % 4000 + 2000) * (side == 0 ? 1 : -1);
            int z = side == 2 ? random() % 4000 + 2000 : random() % 12000 - 6000;
            int rise = -20 - random() % 80;
            int turn = -(random() & 63);
            particles[index++] = new(Ff7BattleAlexanderSmokeType.Spiral, new((short)x, 0, (short)z), new(0, (short)rise, 0), random() % 14336 + 6144, -1, turn);
        }
        for (int i = 0; i < descent; i++)
        {
            int angle = random() & 2047;
            int y = random() % 5000 - 6000;
            var point = AlexanderEllipse(angle, y);
            particles[index++] = new(Ff7BattleAlexanderSmokeType.Descent, point, new(0, 130, 0), random() % 12288 + 4096, -1);
        }
        var jets = exhaust == 0 ? [] : new Ff7BattleAlexanderJet[3];
        for (int i = 0; i < exhaust; i++)
        {
            var jet = main.Jets.Length == 0 ? default : main.Jets[i];
            if (jet.Remaining == 0)
            {
                int angle = 256 + random() % 1536;
                int remaining = 2 + random() % 3;
                jet = new((short)angle, (short)(100 + random() % 300), (short)remaining);
            }
            else
            {
                jet = jet with { Remaining = (short)(jet.Remaining - 1) };
            }
            jets[i] = jet;
            var basis = Ff7BattleEffectMatrix.RotateYxz(new(0, jet.Angle, -288));
            var delta = Ff7BattleEffectMatrix.Transform(new(-300, 0, 0), basis);
            var step = Ff7BattleEffectMatrix.Transform(new((short)-jet.Speed, 0, 0), basis);
            particles[index++] = new(Ff7BattleAlexanderSmokeType.Jet, new(delta.X, (short)(delta.Y - 4200), (short)(delta.Z + 2500)), new(step.X, step.Y, step.Z), 4096 + (random() & 2047), -1);
        }
        if (visible > 0)
        {
            pass.Emit(new Ff7BattlePrimaryAlexanderDraw(2, default, 4096, Smoke: particles, Space: main.Space));
        }
        return main with { Smoke = particles, Jets = jets };

        static int SmokeLife(Ff7BattleAlexanderSmokeType type) => type switch
        {
            Ff7BattleAlexanderSmokeType.Spiral => 17,
            Ff7BattleAlexanderSmokeType.Jet => 10,
            _ => 16
        };
    }

    private static Ff7BattleAlexanderSmoke MoveAlexanderSmoke(Ff7BattleAlexanderSmoke smoke)
    {
        int age = smoke.Age + 1;
        if (age == 0)
        {
            return smoke with { Age = age };
        }
        var point = smoke.Point;
        var step = smoke.Step;
        int x = point.X + step.X;
        int y = point.Y + step.Y;
        int z = point.Z + step.Z;
        if (smoke.Type == Ff7BattleAlexanderSmokeType.Spiral)
        {
            int sine = Ff7BattleSearchScopeEffect.Sine(smoke.Angle);
            int cosine = Ff7BattleSearchScopeEffect.Sine(smoke.Angle + 1024);
            x = (point.X * cosine + point.Z * sine) >> 12;
            z = (point.Z * cosine - x * sine) >> 12;
        }
        if (smoke.Type == Ff7BattleAlexanderSmokeType.Jet)
        {
            step = new((short)(step.X * 3584 >> 12), (short)(step.Y * 3584 >> 12), (short)(step.Z * 3584 >> 12));
        }
        if (smoke.Type == Ff7BattleAlexanderSmokeType.Burst)
        {
            step = new((short)(step.X * 3840 >> 12), step.Y, (short)(step.Z * 3840 >> 12));
        }
        return smoke with { Age = age, Point = new((short)x, (short)y, (short)z), Step = step };
    }

    private static Ff7BattleParticlePoint AlexanderEllipse(int angle, int y)
    {
        int x = Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 3000 >> 12;
        int z = (Ff7BattleSearchScopeEffect.Sine(angle) * 1500 >> 12) - 500;
        return new((short)x, (short)y, (short)z);
    }

    private static Ff7BattleAlexanderRock[] AdvanceAlexanderRocks(Ff7BattlePrimaryAlexander main, Ff7BattlePrimaryContext context)
    {
        Span<Ff7BattleAlexanderRock> visible = stackalloc Ff7BattleAlexanderRock[45];
        int count = 0;
        foreach (var rock in main.Rocks)
        {
            if (rock.Age + 1 >= (rock.Burst ? 14 : 15))
            {
                continue;
            }
            var p = rock.Point;
            var v = rock.Step;
            if (rock.Burst)
            {
                p = p with { Y = (short)(p.Y + v.Y - 30) };
                v = v with { Y = (short)(v.Y * 3328 >> 12) };
            }
            else
            {
                p = new((short)(p.X + v.X), (short)(p.Y + v.Y), (short)(p.Z + v.Z));
                if (p.Y > 0)
                {
                    continue;
                }
                v = new((short)(v.X * 3840 >> 12), (short)((v.Y * 3840 >> 12) + 50), (short)(v.Z * 3840 >> 12));
            }
            visible[count++] = rock with { Point = p, Step = v, Age = rock.Age + 1 };
        }
        Func<int> random = context.NextCrt;
        if (main.Age < 125)
        {
            int height = (int)context.SummonRoot!().Y;
            for (int i = 0; i < 3; i++)
            {
                int index = random() % 3;
                int angle = random() % 3584 - 768;
                var point = AlexanderEllipse(angle, height + random() % 4000 - 7000);
                int speed = random() % 70 + 80;
                Ff7BattleParticlePoint step = new((short)(Ff7BattleSearchScopeEffect.Sine(angle + 1024) * speed >> 12), 0, (short)(Ff7BattleSearchScopeEffect.Sine(angle) * speed >> 12));
                visible[count++] = new(index, 0, point, step, 80 + (random() & 255));
            }
        }
        if (main.Age == 250)
        {
            for (int i = 0; i < 40; i++)
            {
                int index = random() % 3;
                var point = AlexanderImpact(random() & 4095, 500 + random() % 4500);
                random();
                short velocity = (short)(-200 - random() % 600);
                visible[count++] = new(index, 0, point, new(0, velocity, 0), 80 + (random() & 511), random() & 0xFFFFFF, true);
            }
        }
        return visible[..count].ToArray();
    }

    private static Ff7BattleParticlePoint AlexanderImpact(int angle, int radius)
    {
        int x = Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12;
        int z = 5000 + (Ff7BattleSearchScopeEffect.Sine(angle + 1024) * radius >> 12);
        return new((short)x, 0, (short)z);
    }
}
