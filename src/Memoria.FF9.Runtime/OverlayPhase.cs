using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>Current overlay origin, including the eight fractional bits that carry into the next field tick.</summary>
public readonly record struct OverlayPhase(int X, int Y)
{
    internal static OverlayPhase At(OverlayPosition position) => new(position.X << 8, position.Y << 8);

    internal OverlayPhase Advance(OverlayMotion motion, FieldOverlay overlay, OverlayWindow window, Vector2 cameraDelta, int ticks)
    {
        int x = Track(X, (short)cameraDelta.X, window.AlphaX, !motion.OffsetAlongX);
        int y = Track(Y, (short)cameraDelta.Y, window.AlphaY, motion.OffsetAlongX);
        if (motion.OffsetAlongX)
        {
            y = Scroll(y, motion.DeltaY, overlay.Height, ticks);
        }
        else
        {
            x = Scroll(x, motion.DeltaX, overlay.Width, ticks);
        }
        return new OverlayPhase(x, y);

        static int Track(int value, int delta, int alpha, bool moving)
        {
            if (moving)
            {
                value += delta << 8;
            }
            return alpha == 256 ? value : (value & ~255) + delta * alpha;
        }

        static int Scroll(int value, int speed, int size, int ticks)
        {
            if (size == 0 || speed == short.MaxValue)
            {
                return value;
            }
            long next = value + (long)speed * ticks;
            return (int)(((next >> 8) % size << 8) | (next & 255));
        }
    }
}

public sealed partial class Ff9Session
{
    private void SetOverlayPosition(int index, OverlayPosition position)
    {
        State.OverlayPositions[index] = position;
        if (State.OverlayMotions.TryGetValue(index, out OverlayMotion motion) && motion.Phase is { } previous)
        {
            OverlayPhase phase = new((position.X << 8) | (previous.X & 255), (position.Y << 8) | (previous.Y & 255));
            State.OverlayMotions[index] = motion with { Phase = phase };
        }
    }

    private void AdvanceOverlayPhases(Vector2? previous)
    {
        Vector2? center = null;
        foreach ((int index, OverlayMotion motion) in State.OverlayMotions)
        {
            if ((motion.Flags & 128) == 0 || previous == null && motion.Phase != null)
            {
                continue;
            }

            // Old snapshots lack the accumulated camera displacement. Use the
            // authored camera center and elapsed speed until the first live tick.
            FieldOverlay layer = GetOverlay(index);
            OverlayPosition initial = State.OverlayPositions.GetValueOrDefault(index, new OverlayPosition(layer.X, layer.Y, layer.Depth));
            OverlayPhase phase = motion.Phase ?? OverlayPhase.At(initial);
            int windowIndex = State.OverlayWindows.GetValueOrDefault(index, layer.Viewport);
            OverlayWindow window = State.ScrollWindows.GetValueOrDefault(windowIndex, OverlayWindow.Default);
            FieldCamera camera = Field.Background!.Cameras[State.Camera];
            center ??= CurrentView().Center;
            Vector2 start = previous ?? new Vector2((camera.MinX + camera.MaxX) / 2, (camera.MinY + camera.MaxY) / 2);
            int ticks = previous.HasValue ? 1 : Math.Max(0, State.Frame - motion.StartFrame);
            State.OverlayMotions[index] = motion with { Phase = phase.Advance(motion, layer, window, center.Value - start, ticks) };
        }
    }
}
