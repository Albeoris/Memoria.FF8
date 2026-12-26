using System.Numerics;

namespace Memoria.FF7.Formats;

public sealed record Ff7BattlePrimaryPlanetProtectorController(ushort Targets, Ff7BattleParticlePoint[] Anchors, Ff7BattlePlanetProtectorOrbit[] Orbits, Ff7BattlePlanetProtectorStar[] Stars) : Ff7BattlePrimaryCallback;
public sealed record Ff7BattlePrimaryPlanetProtectorDraw(bool Burst, Ff7BattlePlanetProtectorStar[] Stars) : Ff7BattlePrimaryDraw;

public readonly record struct Ff7BattlePlanetProtectorOrbit(Ff7BattleParticlePoint Center, int Start, int Radius, short Angle, short Speed, short Scale, int Direction, short Roll);
public readonly record struct Ff7BattlePlanetProtectorStar(Ff7BattleParticlePoint Point, Ff7BattleParticlePoint Velocity, short Remaining, short Scale, short Roll);

public static partial class Ff7BattlePrimaryEffects
{
    public static Ff7BattlePrimaryState SchedulePlanetProtector(Ff7BattlePrimaryState state, ushort targets, int owner = 0)
    {
        ValidateTargets(targets);
        return Schedule(state, new Ff7BattlePrimaryPlanetProtectorController(targets, [], [], []) { Owner = owner });
    }

    private static Ff7BattlePrimaryCallback? ExecutePlanetProtector(Ff7BattlePrimaryCallback callback, PrimaryPass pass)
    {
        Ff7BattlePrimaryPlanetProtectorController controller = (Ff7BattlePrimaryPlanetProtectorController)callback;
        Ff7BattlePrimaryContext context = pass.Context!;
        int age = controller.Age;
        Ff7BattleParticlePoint[] anchors = controller.Anchors;
        if (age == 0)
        {
            Func<int, int, Vector3> joint = context.JointPoint ?? throw new InvalidOperationException("FFVII Planet Protector requires target joints.");
            anchors = new Ff7BattleParticlePoint[BitOperations.PopCount(controller.Targets)];
            int index = 0;
            for (int target = 0; target < 10; target++)
            {
                if ((controller.Targets & (1 << target)) != 0)
                {
                    Vector3 point = joint(target, 0);
                    anchors[index++] = new((short)point.X, (short)point.Y, (short)point.Z);
                }
            }
            pass.StageRed = 128;
            pass.StageGreen = 96;
            pass.StageBlue = 0;
            pass.FadeTo(2048, 10);
        }
        if (age == 32)
        {
            Vector3 center = context.TargetMaskCenter?.Invoke(controller.Targets) ?? throw new InvalidOperationException("FFVII Planet Protector requires the group center.");
            pass.PositionedSounds.Add(new(125, -1, 64, Point: Ff7BattleBraverPoint.At(center)));
        }

        Ff7BattlePlanetProtectorOrbit[] orbits = controller.Orbits;
        Ff7BattlePlanetProtectorStar[] stars = controller.Stars;
        if (age is >= 25 and < 69)
        {
            if (age > 25)
            {
                pass.Emit(new Ff7BattlePrimaryPlanetProtectorDraw(false, stars));
            }
            stars = AdvancePlanetProtectorStars(stars, anchors.Length);
            if (age <= 64)
            {
                orbits = AdvancePlanetProtectorOrbits(orbits, anchors, stars, age, context);
            }
            else
            {
                orbits = [];
            }
        }
        else if (age >= 70)
        {
            if (age == 70)
            {
                stars = ScatterPlanetProtectorStars(context, anchors);
                pass.ContactMask(controller.Targets);
                pass.FadeTo(0, 10);
            }
            int active = 0;
            int releasing = 0;
            foreach (Ff7BattlePlanetProtectorStar star in stars)
            {
                if (star.Remaining > 0)
                {
                    active++;
                }
                else if (star.Scale != 0)
                {
                    releasing++;
                }
            }
            if (active == 0)
            {
                return releasing > 1 ? controller with { Age = age + 1, Stars = [] } : null;
            }
            pass.Emit(new Ff7BattlePrimaryPlanetProtectorDraw(true, stars));
            stars = AdvancePlanetProtectorBurst(stars);
        }
        return controller with { Age = age + 1, Anchors = anchors, Orbits = orbits, Stars = stars };
    }

    private static Ff7BattlePlanetProtectorStar[] AdvancePlanetProtectorStars(Ff7BattlePlanetProtectorStar[] stars, int targets)
    {
        // Four concurrent spirals per target, two samples per pass and four passes per sample.
        Ff7BattlePlanetProtectorStar[] next = new Ff7BattlePlanetProtectorStar[Math.Min(150, targets * 32)];
        for (int i = 0; i < stars.Length; i++)
        {
            if (stars[i].Remaining > 2)
            {
                next[i] = stars[i] with { Remaining = (short)(stars[i].Remaining - 2) };
            }
        }
        return next;
    }

    private static Ff7BattlePlanetProtectorOrbit[] AdvancePlanetProtectorOrbits(Ff7BattlePlanetProtectorOrbit[] previous, Ff7BattleParticlePoint[] anchors, Ff7BattlePlanetProtectorStar[] stars, int age, Ff7BattlePrimaryContext context)
    {
        Ff7BattlePlanetProtectorOrbit[] orbits = new Ff7BattlePlanetProtectorOrbit[anchors.Length * 4];
        previous.CopyTo(orbits, 0);
        if (age is >= 25 and <= 45 && age % 5 == 0)
        {
            int group = (age - 25) / 5;
            for (int i = 0; i < anchors.Length; i++)
            {
                Ff7BattleParticlePoint center = anchors[i] with { Y = (short)(-4500 - context.NextCrt() % 1000) };
                short scale = (short)(2048 + (context.NextCrt() & 4095));
                int direction = (context.NextCrt() & 1) == 0 ? -1 : 1;
                short roll = (short)(context.NextCrt() & 4095);
                orbits[group % 4 * anchors.Length + i] = new(center, age, 5000, (short)(group * 4096 / 5), 550, scale, direction, roll);
            }
        }

        int index = 0;
        for (int i = 0; i < orbits.Length; i++)
        {
            Ff7BattlePlanetProtectorOrbit orbit = orbits[i];
            if (orbit.Radius == 0 || age - orbit.Start >= 20)
            {
                continue;
            }
            for (int step = 0; step < 2; step++)
            {
                while (index < stars.Length && stars[index].Remaining > 0)
                {
                    index++;
                }
                if (index == stars.Length)
                {
                    throw new InvalidDataException("FFVII Planet Protector exceeded the original star pool.");
                }
                int angle = orbit.Angle * orbit.Direction;
                int x = orbit.Center.X + (orbit.Radius * Ff7BattleSearchScopeEffect.Sine(angle) >> 12);
                int z = orbit.Center.Z + (orbit.Radius * WaveCosine(angle) >> 12);
                stars[index++] = new(new((short)x, orbit.Center.Y, (short)z), default, (short)(7 + step), orbit.Scale, orbit.Roll);
                int radius = orbit.Radius > 500 ? orbit.Radius * 3328 >> 12 : orbit.Radius;
                orbit = orbit with
                {
                    Center = orbit.Center with { Y = (short)(orbit.Center.Y + orbit.Speed) },
                    Radius = radius,
                    Angle = (short)(orbit.Angle + 136533 / radius),
                    Speed = orbit.Speed > 30 ? (short)(orbit.Speed * 7 >> 3) : orbit.Speed,
                    Roll = (short)(orbit.Roll + 256)
                };
            }
            orbits[i] = orbit;
        }
        return orbits;
    }

    private static Ff7BattlePlanetProtectorStar[] ScatterPlanetProtectorStars(Ff7BattlePrimaryContext context, Ff7BattleParticlePoint[] anchors)
    {
        Ff7BattlePlanetProtectorStar[] stars = new Ff7BattlePlanetProtectorStar[anchors.Length * 20];
        for (int i = 0; i < stars.Length; i++)
        {
            short frames = (short)(10 + context.NextCrt() % 5);
            short scale = (short)(2048 + (context.NextCrt() & 4095));
            short pitch = (short)((context.NextCrt() & 2047) - 1024);
            short yaw = (short)(context.NextCrt() & 4095);
            int speed = -(300 + context.NextCrt() % 200);
            Matrix4x4 basis = Ff7BattleEffectMatrix.ScaledYxzMatrix(new(pitch, yaw, 0), speed);
            Ff7BattleParticlePoint velocity = new((short)(basis.M21 * 4096), (short)(basis.M22 * 4096), (short)(basis.M23 * 4096));
            stars[i] = new(anchors[i / 20], velocity, frames, scale, (short)(context.NextCrt() & 4095));
        }
        return stars;
    }

    private static Ff7BattlePlanetProtectorStar[] AdvancePlanetProtectorBurst(Ff7BattlePlanetProtectorStar[] stars)
    {
        Ff7BattlePlanetProtectorStar[] next = new Ff7BattlePlanetProtectorStar[stars.Length];
        for (int i = 0; i < stars.Length; i++)
        {
            Ff7BattlePlanetProtectorStar star = stars[i];
            if (star.Remaining <= 0)
            {
                continue;
            }
            Ff7BattleParticlePoint point = star.Point;
            Ff7BattleParticlePoint step = star.Velocity;
            next[i] = star with
            {
                Point = new((short)(point.X + step.X), (short)(point.Y + step.Y), (short)(point.Z + step.Z)),
                Velocity = new((short)(step.X * 7 >> 3), (short)(step.Y * 7 >> 3), (short)(step.Z * 7 >> 3)),
                Roll = (short)(star.Roll + 256),
                Remaining = (short)(star.Remaining - 1)
            };
        }
        return next;
    }
}
