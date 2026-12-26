using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public readonly record struct OverlayMotion(int Flags, int DeltaX, int DeltaY, int StartFrame)
{
    public static OverlayMotion Initial(FieldOverlay overlay) => new(overlay.Flags, overlay.ScrollX, overlay.ScrollY, 0);

    public Vector2 Offset(FieldOverlay overlay, Vector2 cameraDelta, int frame)
    {
        if ((Flags & 8) != 0)
        {
            return new Vector2(MathF.Floor(cameraDelta.X * DeltaX / 256), MathF.Floor(cameraDelta.Y * DeltaY / 256));
        }
        if ((Flags & 4) == 0)
        {
            return default;
        }
        int elapsed = frame - StartFrame;
        return new Vector2(Loop(elapsed, DeltaX, overlay.Width), Loop(elapsed, DeltaY, overlay.Height));
    }

    private static int Loop(int elapsed, int speed, int size)
    {
        return size == 0 || speed == short.MaxValue ? 0 : (int)(((long)elapsed * speed >> 8) % size);
    }
}
