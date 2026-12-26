using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public readonly record struct OverlayWindow(int X, int Y, int Width, int Height, int AlphaX, int AlphaY)
{
    public static OverlayWindow Default => new(0, 0, 0, 0, 256, 256);

    public Vector4 Clip(Vector2 anchor, float scale, Vector4 viewport)
    {
        if (Width <= 0 || Height <= 0)
        {
            return viewport;
        }
        Vector2 start = anchor + new Vector2(X, Y) * scale;
        Vector2 end = start + new Vector2(Width, Height) * scale;
        return new Vector4(Math.Max(viewport.X, start.X), Math.Max(viewport.Y, start.Y), Math.Min(viewport.Z, end.X), Math.Min(viewport.W, end.Y));
    }
}

public readonly record struct OverlayMotion(int Flags, int DeltaX, int DeltaY, int StartFrame)
{
    public static OverlayMotion Initial(FieldOverlay overlay) => new(overlay.Flags, overlay.ScrollX, overlay.ScrollY, 0);

    public Vector2 Offset(FieldOverlay overlay, Vector2 cameraDelta, int frame, OverlayWindow? viewport = null)
    {
        if ((Flags & 8) != 0)
        {
            return new Vector2(MathF.Floor(cameraDelta.X * DeltaX / 256), MathF.Floor(cameraDelta.Y * DeltaY / 256));
        }
        if ((Flags & 4) == 0)
        {
            return default;
        }
        // Moving axes follow the camera when anchored to the screen. A window's
        // fixed-point alpha sets how much of the camera displacement to undo.
        OverlayWindow window = viewport ?? OverlayWindow.Default;
        int elapsed = frame - StartFrame;
        int x = Loop(elapsed, DeltaX, overlay.Width);
        int y = Loop(elapsed, DeltaY, overlay.Height);
        return new Vector2(x + OffsetAxis(DeltaX, cameraDelta.X, window.X, window.AlphaX), y + OffsetAxis(DeltaY, cameraDelta.Y, window.Y, window.AlphaY));
    }

    private float OffsetAxis(int velocity, float camera, int origin, int alpha)
    {
        bool anchored = (Flags & 1) != 0;
        float offset = anchored || velocity != 0 ? origin : 0;
        if (anchored && velocity != 0)
        {
            offset += camera;
        }
        if (alpha != 256)
        {
            offset -= camera * Math.Abs(alpha) / 256f;
        }
        return offset;
    }

    private static int Loop(int elapsed, int speed, int size)
    {
        return size == 0 || speed == short.MaxValue ? 0 : (int)(((long)elapsed * speed >> 8) % size);
    }
}
