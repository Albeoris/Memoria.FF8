namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryPhoenix AdvancePhoenixParticles(Ff7BattlePrimaryPhoenix main, PrimaryPass pass)
    {
        int age = main.Age;
        var random = pass.Context!.NextCrt;
        bool rays = age >= 150;
        int sectors = main.Sectors;
        Span<Ff7BattlePhoenixParticle> particles = stackalloc Ff7BattlePhoenixParticle[145];
        int count = 0;
        foreach (var particle in main.Particles)
        {
            int life = age < 75 ? 8 : rays || particle.Burst ? 30 : 15;
            if (particle.Age + 1 >= life)
            {
                continue;
            }
            var p = particle.Point;
            var step = particle.Step;
            var next = new Ff7BattleParticlePoint((short)(p.X + step.X), (short)(p.Y + step.Y), (short)(p.Z + step.Z));
            if (!rays)
            {
                int damping = particle.Burst ? 3840 : 3328;
                step = new((short)(step.X * damping >> 12), (short)(step.Y * damping >> 12), (short)(step.Z * damping >> 12));
            }
            particles[count++] = particle with { Point = next, Step = step, Age = particle.Age + 1 };
        }

        Span<Ff7BattlePhoenixRibbon> ribbons = stackalloc Ff7BattlePhoenixRibbon[20];
        int ribbonCount = 0;
        foreach (var ribbon in main.Ribbons)
        {
            if (ribbon.Age + 1 < (rays ? 11 : 45))
            {
                ribbons[ribbonCount++] = ribbon with { Age = ribbon.Age + 1 };
            }
        }
        if (age < 30 && ((age - 10) & 3) != 0)
        {
            int y = -3125 + (age - 10) * 156;
            Ff7BattleParticlePoint point = new((short)(random() % 400 - 200), (short)(y + random() % 400 - 200), (short)(random() % 400 - 200));
            particles[count++] = new(point, default, 4096, 0);
        }
        if (age is >= 75 and < 120)
        {
            for (int i = 0; i < 3; i++)
            {
                int scale = 512 + random() % 1536;
                int radius = 500 + random() % 1000;
                var point = PhoenixCircle(random() & 4095, radius);
                particles[count++] = new(point, new(0, (short)(-500 - random() % 500), 0), scale, 0);
            }
            if (age < 95)
            {
                int sector = random() % 20;
                while ((sectors & (1 << sector)) != 0)
                {
                    sector = (sector + 1) % 20;
                }
                sectors |= 1 << sector;
                int angle = sector * 4096 / 20 + random() % 153;
                int width = 50 + random() % 250;
                ribbons[ribbonCount++] = new(PhoenixCircle(angle, 1500), angle, 16 + (random() & 15), width, 0);
            }
        }
        if (age == 120)
        {
            for (int i = 0; i < 100; i++)
            {
                int scale = 512 + (random() & 1023);
                var basis = Ff7BattleEffectMatrix.RotateYxz(new((short)(random() & 511), 0, (short)(random() & 4095)));
                var step = Ff7BattleEffectMatrix.Transform(new(0, (short)(-300 - random() % 200), 0), basis);
                particles[count++] = new(new(0, -2000, 0), new(step.X, step.Y, step.Z), scale, 0, true);
            }
        }
        if (age is >= 150 and < 204)
        {
            pass.PhoenixRayAngle = (pass.PhoenixRayAngle + (random() & 2047) + 1024) & 4095;
            int width = 100 + random() % 200;
            int speed = 16 + random() % 48;
            ribbons[ribbonCount++] = new(new(0, -3000, -1000), pass.PhoenixRayAngle, (random() & 1) == 0 ? speed : -speed, width, 0);
            if (age < 185)
            {
                for (int i = 0; i < 2; i++)
                {
                    var p = PhoenixCircle(random() & 4095, 1800);
                    var step = (short)(300 + random() % 200);
                    int scale = 4096 + (random() & 8191);
                    particles[count++] = new(new(p.X, p.Z, 0), new(0, 0, step), scale, 0);
                }
            }
        }
        var active = particles[..count].ToArray();
        var strips = ribbons[..ribbonCount].ToArray();
        if (ribbonCount > 0)
        {
            pass.Emit(new Ff7BattlePrimaryPhoenixRibbonDraw(main.Space, rays, strips));
        }
        if (count > 0)
        {
            pass.Emit(new Ff7BattlePrimaryPhoenixDraw(age < 75 ? 7 : rays ? 8 : 6, default, 4096, Particles: active, Space: main.Space));
        }
        return main with { Particles = active, Ribbons = strips, Sectors = sectors };
    }

    private static Ff7BattleParticlePoint PhoenixCircle(int angle, int radius)
    {
        int x = Ff7BattleSearchScopeEffect.Sine(angle) * radius >> 12;
        int z = Ff7BattleSearchScopeEffect.Sine(angle + 1024) * radius >> 12;
        return new((short)x, -500, (short)z);
    }
}
