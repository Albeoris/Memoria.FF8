using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed class OverlayAnimation
{
    private const int Animate = 2;
    private const int Playing = 4;
    private const int Loop = 16;
    private const int Reverse = 32;

    public int Flags { get; set; }
    public int Cursor { get; set; }
    public int Counter { get; set; }
    public int Rate { get; set; }
    public int[] Wait { get; set; } = [];

    public static OverlayAnimation Create(FieldAnimation source)
    {
        return new OverlayAnimation
        {
            // Field initialization starts on frame zero regardless of the authored preview cursor.
            Rate = 256,
            Flags = 1,
            Wait = source.Frames.Select(frame => frame.Wait).ToArray()
        };
    }

    internal void Restore(FieldAnimation resource)
    {
        if (Wait.Length != resource.Frames.Count)
        {
            throw new InvalidDataException("Animation frame count does not match the field background.");
        }
        // Earlier saves could contain the resource's fixed-point cursor scaled a second time.
        if (resource.StartFrame != 0 && Cursor == resource.StartFrame << 8 && (uint)(Cursor >> 8) >= Wait.Length)
        {
            Cursor = 0;
            Counter = 0;
            if (Flags == resource.Flags && Rate == resource.Rate)
            {
                Rate = 256;
                Flags = 1;
            }
        }
    }

    internal void SetFrame(int first)
    {
        Cursor = first << 8;
        Counter = 0;
        Flags |= Animate;
    }

    internal void Enable(bool active)
    {
        Flags = active ? Flags | Animate | Playing : Flags & ~(Animate | Playing);
    }

    internal void SetRange(int first, int last)
    {
        if ((uint)first >= Wait.Length || (uint)last >= Wait.Length)
        {
            throw new InvalidDataException($"Invalid background animation range {first}..{last}.");
        }
        SetFrame(first);
        Enable(true);
        Wait[last] = -1;
        if (first != last)
        {
            Rate = Math.Abs(Rate) * Math.Sign(last - first);
        }
    }

    internal void Reset(FieldState state, FieldAnimation resource, bool show)
    {
        Cursor = 0;
        Rate = 256;
        Counter = 0;
        Flags = 1;
        Show(state, resource, show ? 0 : -1);
    }

    private static void Show(FieldState state, FieldAnimation resource, int index)
    {
        foreach (FieldAnimationFrame frame in resource.Frames)
        {
            state.OverlayVisibility[frame.OverlayIndex] = false;
        }
        if (index >= 0)
        {
            state.OverlayVisibility[resource.Frames[index].OverlayIndex] = true;
        }
    }

    internal void Advance(FieldState state, FieldAnimation resource)
    {
        if (resource.CameraIndex != state.Camera || (Flags & Animate) == 0 || (Flags & (Playing | Loop)) == 0 || Wait.Length == 0)
        {
            return;
        }

        int index = Cursor >> 8;
        Show(state, resource, index);
        if (Wait[index] < 0)
        {
            Wait[index] = 0;
            Counter = 0;
            Flags &= ~Playing;
            return;
        }
        if (++Counter < Wait[index])
        {
            return;
        }
        Counter = 0;
        Cursor += Rate;
        if ((uint)(Cursor >> 8) >= Wait.Length)
        {
            if ((Flags & Reverse) != 0)
            {
                Rate = -Rate;
            }
            Cursor = Rate < 0 ? (Wait.Length - 1) << 8 : 0;
            Flags &= ~Playing;
        }
    }
}
