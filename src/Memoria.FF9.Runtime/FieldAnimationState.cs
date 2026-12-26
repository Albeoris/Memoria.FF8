using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime;

public sealed class FieldAnimationState
{
    public int Clip { get; set; } = -1;
    public int Frame { get; set; }
    public int Fraction { get; set; }
    public int First { get; set; }
    public int Last { get; set; } = 255;
    public int Speed { get; set; } = 16;
    public int DefaultSpeed { get; set; } = 16;
    public int Mode { get; set; }
    public int Repeats { get; set; }
    public bool Automatic { get; set; }
    public bool Executing { get; set; }
    public bool? Reversed { get; set; }
    public int FrameCount { get; set; }

    /// <summary>The event frame indexes the full clip duration, including any script-specific frame count.</summary>
    public float SampleTime(UnityAnimationClip clip, int fallbackFrame)
    {
        int frame = Clip >= 0 ? Frame : fallbackFrame % clip.FrameCount;
        int length = Clip >= 0 && FrameCount > 0 ? FrameCount : clip.FrameCount;
        return frame / (float)length * clip.DurationSeconds;
    }

    internal void SetMode(int flags, int repeats)
    {
        // Replacing the flag byte clears both the current execution and its
        // freeze. The hold bit only freezes the next motion when it finishes.
        Mode = flags & 7;
        Repeats = repeats;
        Executing = false;
        Reversed = null;
        Automatic = Clip >= 0;
    }

    internal void Start(int clip, int frames)
    {
        Automatic = false;
        Clip = clip;
        Speed = DefaultSpeed;
        Frame = First;
        FrameCount = frames;
        Reversed = First > Last;
        Executing = true;
        Fraction = 0;
    }

    internal void Stop()
    {
        Automatic = false;
        Executing = false;
        Reversed = null;
        First = 0;
        Last = 255;
        if ((Mode & 1) == 0)
        {
            Clip = -1;
            Frame = 0;
        }
    }

    internal void Advance()
    {
        if (!Executing)
        {
            return;
        }
        // The script may update the endpoints during playback. Only starting a
        // clip or reflecting at a palindrome boundary changes the direction.
        bool reverse = Reversed ??= First > Last;
        int elapsed = Fraction + Speed;
        Fraction = elapsed & 15;
        int next = Frame + (reverse ? -1 : 1) * (elapsed >> 4);
        int end = !reverse && FrameCount > 0 ? Math.Min(Last, FrameCount - 1) : Last;
        if (reverse ? next >= end : next <= end)
        {
            Frame = next;
            return;
        }
        if ((Mode & 6) == 0 || (Repeats > 0 && --Repeats == 0))
        {
            Stop();
            return;
        }
        if ((Mode & 4) != 0)
        {
            (First, Last) = (end, First);
            Reversed = !reverse;
            Frame = next + (reverse ? 2 : -2);
        }
        else
        {
            Frame = First;
        }
    }
}
