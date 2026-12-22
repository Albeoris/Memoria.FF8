namespace Memoria.FF7.Runtime;

public static partial class Ff7BattleChocoMogCamera
{
    private static Ff7BattleChocoMogCameraTrack BeginOrbit(Ff7BattleChocoMogCameraTrack track, Ff7BattleChocoMogCameraTrack other, int duration, Ff7BattleCameraPoint destination)
    {
        int radius = Distance(track.Point, other.Point);
        Ff7BattleCameraPoint center = other.Motion == Ff7BattleSummonCameraMotion.Linear ? Translate(other.Point, other.Step, other.Remaining) : other.Point;
        return track with
        {
            Motion = Ff7BattleSummonCameraMotion.Orbit,
            Origin = track.Point,
            Step = Delta(track.Point, destination, duration),
            Remaining = duration,
            Progress = radius,
            Increment = (Distance(destination, center) - radius) / duration
        };
    }

    private static Ff7BattleChocoMogCameraTrack Step(Ff7BattleChocoMogCameraTrack track, Ff7BattleCameraPoint center, Ff7BattleSummonCameraContext context)
    {
        track = track with { Remaining = track.Remaining - 1 };
        switch (track.Motion)
        {
            case Ff7BattleSummonCameraMotion.Preserve:
            case Ff7BattleSummonCameraMotion.Hold:
                return track;
            case Ff7BattleSummonCameraMotion.Linear:
                return track with { Point = Add(track.Point, track.Step) };
            case Ff7BattleSummonCameraMotion.Orbit:
                Ff7BattleCameraPoint origin = Add(track.Origin, track.Step);
                int radius = track.Progress + track.Increment;
                Ff7BattleCameraPoint axis = Normal(center.X - origin.X, center.Y - origin.Y, center.Z - origin.Z);
                return track with { Point = Offset(center, axis, radius, -1), Origin = origin, Progress = radius };
            case Ff7BattleSummonCameraMotion.Eased:
            case Ff7BattleSummonCameraMotion.Arc:
                int progress = track.Progress + track.Increment;
                int weight = Ease(progress, track.Easing, context);
                Ff7BattleCameraPoint point = Offset(track.Origin, track.Step, weight, 1);
                if (track.Motion == Ff7BattleSummonCameraMotion.Arc)
                {
                    int bend = context.Angles.Sine(weight / 2) * track.Bend >> 12;
                    point = new(unchecked((short)(point.X - (track.Step.Z * bend >> 12))), point.Y, unchecked((short)(point.Z + (track.Step.X * bend >> 12))));
                }
                return track with { Point = point, Progress = progress };
            default:
                throw new InvalidDataException("Unknown FFVII summon camera motion.");
        }
    }

    internal static int Ease(int progress, int easing, Ff7BattleSummonCameraContext context)
    {
        int value = easing < 0 ? 4096 - progress : progress;
        (int passes, int fraction) = context.Attack switch
        {
            0x45 => (easing, 256),
            0x61 => (Math.Abs(easing >> 8), easing & 255),
            _ => (Math.Abs(easing) >> 8, (Math.Abs(easing) & 255) + 1)
        };
        for (int pass = 0; pass < passes; pass++)
        {
            value = context.Angles.Sine(value / 4);
        }
        if (easing < 0)
        {
            value = 4096 - value;
        }
        return (value * fraction + progress * (256 - fraction)) >> 8;
    }

    private static Ff7BattleCameraPoint Normal(int x, int y, int z)
    {
        float length = MathF.Sqrt((float)((double)x * x + (double)y * y + (double)z * z));
        if (length == 0)
        {
            return default;
        }
        float scale = 4096f / length;
        return new((short)(x * scale), (short)(y * scale), (short)(z * scale));
    }

    private static int Distance(Ff7BattleCameraPoint left, Ff7BattleCameraPoint right)
    {
        Ff7BattleCameraPoint d = Delta(left, right, 1);
        return (int)Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
    }

    private static Ff7BattleCameraPoint Translate(Ff7BattleCameraPoint point, Ff7BattleCameraPoint step, int count) =>
        new(unchecked((short)(point.X + step.X * count)), unchecked((short)(point.Y + step.Y * count)), unchecked((short)(point.Z + step.Z * count)));

    private static Ff7BattleCameraPoint Offset(Ff7BattleCameraPoint point, Ff7BattleCameraPoint axis, int scale, int sign) =>
        new(unchecked((short)(point.X + sign * (axis.X * scale >> 12))), unchecked((short)(point.Y + sign * (axis.Y * scale >> 12))), unchecked((short)(point.Z + sign * (axis.Z * scale >> 12))));
}
