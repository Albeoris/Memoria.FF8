namespace Memoria.FF7.Formats;

public static partial class Ff7BattlePrimaryEffects
{
    private static Ff7BattlePrimaryAlexander AdvanceAlexanderBeams(Ff7BattlePrimaryAlexander main, PrimaryPass pass, Func<int> random)
    {
        int age = main.Age;
        var space = main.Space;
        if (age == 215)
        {
            main = main with { Beams = AlexanderBeamPaths(random) };
        }
        if (age < 250)
        {
            pass.Emit(new Ff7BattlePrimaryAlexanderBeamDraw(space, age, main.Beams, []));
        }
        if (age is >= 245 and < 250)
        {
            int scale = 1280 + ((age - 245) * 4096 / 5 * 23296 >> 12);
            pass.Emit(new Ff7BattlePrimaryAlexanderDraw(0, space.World(0, 0, 5000), scale));
        }
        if (age is >= 245 and <= 247)
        {
            var rays = new Ff7BattleAlexanderRay[main.Rays.Length + 3];
            main.Rays.CopyTo(rays, 0);
            for (int i = 0; i < 3; i++)
            {
                int angle = i * 3584 / 3 + random() % 1194 - 256;
                var point = AlexanderImpact(angle, 1000);
                BattleRotationWords rotation = new((short)(-512 - (random() & 255)), (short)angle, 0);
                rays[main.Rays.Length + i] = new(point, rotation, 4096 + (random() & 4095), age);
            }
            main = main with { Rays = rays };
        }
        if (age == 250)
        {
            var cracks = new Ff7BattleParticlePoint[300];
            for (int i = 0; i < cracks.Length; i += 3)
            {
                int angle = random() & 4095;
                var center = AlexanderImpact(angle, random() % 4500 + 500);
                for (int j = 0; j < 3; j++)
                {
                    angle += random() % 1280 + 512;
                    int x = center.X + (Ff7BattleSearchScopeEffect.Sine(angle) * 1000 >> 12);
                    int z = center.Z + (Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 1000 >> 12);
                    cracks[i + j] = new((short)x, 0, (short)z);
                }
            }
            main = main with { Beams = [], Cracks = cracks };
        }
        if (age is >= 250 and < 291)
        {
            pass.Emit(new Ff7BattlePrimaryAlexanderBeamDraw(space, age, [], main.Cracks));
        }
        if (age == 291)
        {
            main = main with { Cracks = [] };
        }
        if (age == 257)
        {
            main = main with { Rays = [] };
        }
        foreach (var ray in main.Rays)
        {
            int frame = age - ray.Start;
            if (frame < 10)
            {
                int scale = Math.Min(5, frame) * 4096 / 5 * ray.Scale >> 12;
                int fade = Math.Max(0, frame - 5) * 4096 / 5;
                var basis = space.World(Ff7BattleEffectMatrix.RotateYxz(ray.Rotation));
                pass.Emit(new Ff7BattlePrimaryAlexanderDraw(15, space.World(ray.Position), scale, fade, 4096, basis));
            }
        }
        if (age is >= 250 and < 275)
        {
            int frame = age - 250;
            int progress = frame * 4096 / 25;
            int eased = Ff7BattleWhirlsandSurface.Ease(progress, 4);
            int growth = (eased * 1536 >> 12) + (progress * 2560 >> 12);
            int fade = Math.Max(0, frame - 15) * 4096 / 10;
            pass.Emit(new Ff7BattlePrimaryAlexanderDraw(1, space.World(0, 0, 5000), 9472, fade, growth * 13568 >> 12, Ff7BattleEffectMatrix.RotateYxz(new(0, (short)space.Yaw, 0))));
        }
        if (age is >= 270 and < 282)
        {
            pass.Emit(new Ff7BattlePrimaryAlexanderDraw(3 + age - 270, new(0, -296, 4096), 10240));
        }
        return main;
    }

    private static Ff7BattleParticlePoint[] AlexanderBeamPaths(Func<int> random)
    {
        var points = new Ff7BattleParticlePoint[62];
        int start = random() & 4095;
        for (int side = 0; side < 2; side++)
        {
            int angle = side == 0 ? start : start + 1024 + (random() & 2047);
            int phase = (random() & 2047) - 1024;
            int step = (4096 + (random() & 8191)) / 30 * (side == 0 ? -1 : 1);
            int yaw = (384 + (random() & 255)) * (side == 0 ? 1 : -1);
            int radius = random() % 1000 + 1000;
            var basis = Ff7BattleEffectMatrix.RotateYxz(new(0, (short)yaw, 0));
            for (int i = 0; i <= 30; i++, angle += 119, phase += step)
            {
                int x = Ff7BattleSearchScopeEffect.Sine(angle + 1024) * 3000 >> 12;
                int z = (Ff7BattleSearchScopeEffect.Sine(angle) * 1000 >> 12) + (Ff7BattleSearchScopeEffect.Sine(phase) * radius >> 12);
                var p = Ff7BattleEffectMatrix.Transform(new((short)x, 0, (short)z), basis);
                points[side * 31 + i] = new(p.X, 0, (short)(p.Z + 5000));
            }
        }
        return points;
    }
}
