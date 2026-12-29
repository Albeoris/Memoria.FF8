using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.Fields;

namespace Memoria.FF7.Runtime;

public sealed class Ff7NativeCamera(PcFieldCamera camera, PcFieldTriggers triggers)
{
    public static Vector2 PresentationOffset(Ff7FieldProcess process, PcFieldCamera? movieCamera = null)
    {
        if (process.Movie is { Playing: true } movie && !process.MovieBackgroundEnabled)
        {
            if (process.MovieCameraDisabled || movie.CameraDisabled)
            {
                return new(process.CameraX, process.CameraY);
            }
            if (movieCamera is null)
            {
                throw new NotSupportedException("Native movie projection requires its current original camera screen offsets.");
            }
            short x = unchecked((short)-unchecked((short)movieCamera.Reserved2));
            short y = unchecked((short)(movieCamera.Reserved2 >> 16));
            return new(x, y);
        }
        return new Vector2(process.CameraX, process.CameraY) + PresentationShakeOffset(process);
    }

    public static Vector2 PresentationShakeOffset(Ff7FieldProcess process)
    {
        ArgumentNullException.ThrowIfNull(process);
        if (process.Movie is { Playing: true } && !process.MovieBackgroundEnabled)
        {
            return Vector2.Zero;
        }
        return new(process.CameraShakeX?.Offset ?? 0, process.CameraShakeY?.Offset ?? 0);
    }

    public (short X, short Y) Follow(Ff7Actor actor, short focus)
    {
        Vector3 target = new(unchecked((short)(actor.X4096 >> 12)), unchecked((short)(actor.Y4096 >> 12)), unchecked((short)((actor.Z4096 >> 12) + focus)));
        Vector3 projected = PcFieldProjection.Project(target, camera, Vector2.Zero);
        if (!float.IsFinite(projected.X) || !float.IsFinite(projected.Y))
        {
            throw new NotSupportedException("FFVII camera target projects onto an undefined native screen coordinate.");
        }
        FieldCameraBounds bounds = FieldCameraBounds.FromImage(triggers.CameraLeft, triggers.CameraRight, triggers.CameraBottom, triggers.CameraTop, 160, 120);
        (short x, short y) = bounds.Follow(unchecked((short)(int)projected.X), unchecked((short)(int)projected.Y));
        if (triggers.CameraScrollConstraint is 1 or 2)
        {
            int startX = bounds.MinX;
            int startY = triggers.CameraScrollConstraint == 1 ? bounds.MinY : bounds.MaxY;
            int dx = bounds.MaxX - startX;
            int dy = (triggers.CameraScrollConstraint == 1 ? bounds.MaxY : bounds.MinY) - startY;
            int numerator = unchecked((x - startX) * dx + (y - startY) * dy);
            int denominator = unchecked(dx * dx + dy * dy) >> 8;
            if (denominator == 0)
            {
                throw new InvalidDataException("FFVII constrained camera line has a zero native interpolation denominator.");
            }
            x = unchecked((short)((unchecked(numerator * dx) / denominator >> 8) + startX));
            y = unchecked((short)((unchecked(numerator * dy) / denominator >> 8) + startY));
        }
        return (unchecked((short)-x), unchecked((short)-y));
    }
}
