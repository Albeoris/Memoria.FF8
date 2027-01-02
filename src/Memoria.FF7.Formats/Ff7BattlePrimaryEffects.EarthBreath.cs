using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryEarthBreathController(ushort Targets, Ff7BattleEarthBreathTrail[] Trails, Ff7BattleParticlePoint[][] Bursts) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryEarthBreathDraw(int Resource, Ff7BattleParticlePoint[] Points, int Frame, int Segments = 0, byte Weight = 255) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattleEarthBreathTrail(short X, short Z, int Radius, int Angle, Ff7BattleParticlePoint[] Points);

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState ScheduleEarthBreath(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryEarthBreathController(targets, [], []) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecuteEarthBreath(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryEarthBreathController controller = (Ff7BattlePrimaryEarthBreathController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        Ff7BattleEarthBreathTrail[] trails = controller.Trails;
        Ff7BattleParticlePoint[][] bursts = controller.Bursts;
        if (age == 0)
        {
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Breath of the Earth requires target joints.");
            trails = new Ff7BattleEarthBreathTrail[BitOperations.PopCount(controller.Targets) * 2];
            int index = 0;
            for (int target = 0; target < 10; target++)
            {
                if ((controller.Targets & (1 << target)) == 0)
                {
                    continue;
                }
                Vector3 point = joint(target, 0);
                trails[index++] = new((short)point.X, (short)point.Z, 3000, 0, []);
                trails[index++] = new((short)point.X, (short)point.Z, -3000, 0, []);
            }
        }
        if (age == 15)
        {
            pass.ContactMask(controller.Targets);
        }
        if (age < 45)
        {
            Ff7BattleParticlePoint[] sparks = new Ff7BattleParticlePoint[trails.Length];
            Ff7BattleEarthBreathTrail[] next = new Ff7BattleEarthBreathTrail[trails.Length];
            for (int index = 0; index < trails.Length; index++)
            {
                next[index] = AdvanceEarthBreathTrail(trails[index], age, pass, out sparks[index]);
            }
            trails = next;
            Ff7BattleParticlePoint[][] updated = new Ff7BattleParticlePoint[Math.Min(10, age + 1)][];
            bursts.CopyTo(updated, 0);
            updated[age % 10] = sparks;
            bursts = updated;
        }
        else
        {
            trails = [];
        }

        for (int index = 0; index < bursts.Length; index++)
        {
            int frame = (age + 10 - index) % 10;
            if (age - frame < 45)
            {
                pass.Emit(new Ff7BattlePrimaryEarthBreathDraw(0, bursts[index], frame));
            }
        }
        return age == 53 ? null : controller with { Age = age + 1, Trails = trails, Bursts = bursts };
    }

    private static Ff7BattleEarthBreathTrail AdvanceEarthBreathTrail(Ff7BattleEarthBreathTrail trail, int age, PrimaryPass pass, out Ff7BattleParticlePoint spark)
    {
        int angle = trail.Angle;
        int radius = trail.Radius;
        Ff7BattleParticlePoint[] points = new Ff7BattleParticlePoint[21];
        if (age == 0)
        {
            points[0] = new((short)radius, 0, 0);
        }
        else
        {
            trail.Points.CopyTo(points, 0);
        }
        int segments = 0;
        int intensity = 0;
        Ff7BattleParticlePoint head = default;
        for (int step = 2 * age; step <= 2 * age + 1; step++)
        {
            angle += 128000 / radius;
            int y = 0;
            if (step < 30)
            {
                radius -= Math.Sign(radius) * 83;
                segments = Math.Min(20, step + 1);
                intensity = step * 4096 / 30;
            }
            else
            {
                y = -2000 * ((step - 30) * 4096 / 60) >> 12;
                segments = Math.Min(20, 90 - step);
                intensity = segments * 4096 / 20;
            }
            int x = trail.X + (radius * WaveCosine(angle) >> 12);
            int z = trail.Z - (radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12);
            head = new((short)x, (short)y, (short)z);
            points[(step + 1) % 21] = head;
        }
        int start = (2 * age + 2 - segments) % 21;
        byte weight = (byte)Math.Min(255, 2 * (intensity * 128 >> 12));
        pass.Emit(new Ff7BattlePrimaryEarthBreathDraw(1, points, start, segments, weight));
        Ff7BattlePrimaryContext context = pass.Context!;
        spark = new((short)(head.X + context.NextCrt() % 600 - 300), (short)(head.Y + context.NextCrt() % 600 - 300), (short)(head.Z + context.NextCrt() % 600 - 300));
        return trail with { Radius = radius, Angle = angle, Points = points };
    }
}
