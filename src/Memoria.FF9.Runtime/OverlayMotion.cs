using System.Numerics;
using System.Text.Json.Serialization;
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
    // The alternate axis supplies a displacement per full revolution, in pixels.
    public bool OffsetAlongX { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OverlayPhase? Phase { get; init; }

    // Once the scene loader has split a mesh, stopping its scroll leaves the individual tiles in place.
    public bool Separated { get; init; }
    private bool UsesSeparateSprites => Separated || (Flags & (4 | 128)) != 0;

    public static OverlayMotion Initial(FieldOverlay overlay) => new(overlay.Flags, overlay.ScrollX, overlay.ScrollY, 0) { OffsetAlongX = overlay.OffsetAlongX };

    public IReadOnlyList<FieldSprite> Sprites(FieldOverlay overlay)
    {
        return UsesSeparateSprites ? overlay.SeparateSprites ?? overlay.Sprites : overlay.Sprites;
    }

    public OverlayMotion WithScroll(bool parallax, bool enabled, int x, int y, int frame)
    {
        int flag = parallax ? 8 : 4;
        int flags = enabled ? Flags | flag : Flags & ~flag;
        return this with { Flags = flags, DeltaX = x, DeltaY = y, StartFrame = frame, Separated = UsesSeparateSprites || enabled && !parallax };
    }

    public OverlayMotion WithOffsetScroll(bool enabled, int speed, int displacement, bool offsetAlongX, int frame)
    {
        int flags = enabled ? Flags | 128 : Flags & ~128;
        return new OverlayMotion(flags, offsetAlongX ? displacement : speed, offsetAlongX ? speed : displacement, frame)
        {
            OffsetAlongX = offsetAlongX,
            Phase = Phase is { } position ? new OverlayPhase(position.X & ~255, position.Y & ~255) : null,
            Separated = UsesSeparateSprites || enabled
        };
    }

    public Vector2 WrapTile(FieldOverlay overlay, Vector2 screenOrigin, Vector2 sprite, Vector2 anchor, OverlayWindow window)
    {
        int extent = OffsetAlongX ? overlay.Height : overlay.Width;
        int crossExtent = OffsetAlongX ? overlay.Width : overlay.Height;
        if (extent <= 0 || crossExtent <= 0)
        {
            return screenOrigin + sprite;
        }

        // At the seam the next strip starts one displacement away. Apply that
        // change to each tile crossing the edge, including reverse motion.
        int displacement = OffsetAlongX ? DeltaX : DeltaY;
        int start = (OffsetAlongX ? window.Height : window.Width) - extent;
        int phase = ((short)(OffsetAlongX ? screenOrigin.Y : screenOrigin.X) - start) % extent + start;
        int position = phase + (int)(OffsetAlongX ? sprite.Y : sprite.X);
        int turns = position + 16 >= extent ? 1 : position <= -16 ? -1 : 0;
        int drift = phase * displacement / extent % crossExtent - turns * displacement;
        int wrapped = position - turns * extent;
        return OffsetAlongX
            ? new Vector2((short)screenOrigin.X + sprite.X + drift, (short)(anchor.Y + window.Y) + wrapped)
            : new Vector2((short)(anchor.X + window.X) + wrapped, (short)screenOrigin.Y + sprite.Y + drift);
    }

    public Vector2 Offset(FieldOverlay overlay, Vector2 cameraDelta, int frame, OverlayWindow? viewport = null, OverlayPosition? position = null, bool subpixelParallax = false)
    {
        if ((Flags & 8) != 0)
        {
            // Fixed-point conversion takes place after adding the overlay origin.
            OverlayPosition origin = position ?? overlay.Origin;
            Vector2 start = new(origin.X, origin.Y);
            Vector2 scaled = start * 256 + cameraDelta * new Vector2(DeltaX, DeltaY);
            Vector2 current = subpixelParallax ? scaled / 256 : new Vector2((short)((int)scaled.X >> 8), (short)((int)scaled.Y >> 8));
            return current - start;
        }
        if ((Flags & 4) == 0)
        {
            if ((Flags & 128) == 0 && Phase == null)
            {
                return default;
            }
            OverlayPosition start = position ?? new OverlayPosition(overlay.X, overlay.Y, overlay.Depth);
            OverlayPhase phase = Phase ?? OverlayPhase.At(start).Advance(this, overlay, viewport ?? OverlayWindow.Default, cameraDelta, frame - StartFrame);
            return new Vector2((phase.X >> 8) - start.X, (phase.Y >> 8) - start.Y);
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
