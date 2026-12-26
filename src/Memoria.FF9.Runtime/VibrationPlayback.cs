using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public readonly record struct ControllerVibration(byte Left, byte Right);

/// <summary>One cursor over an installed track bank. The clip itself never enters the save.</summary>
public sealed class VibrationPlayback
{
    public int Position { get; set; }
    public int Rate { get; set; } = 256;
    public int Start { get; set; }
    public int End { get; set; }
    public bool Loop { get; set; }
    public bool ReverseAtEnd { get; set; }
    public bool Active { get; set; }
    public byte[] Enabled { get; set; } = [];
    public ControllerVibration Output { get; set; }

    public static VibrationPlayback Create(VibrationClip clip)
    {
        VibrationPlayback player = new() { End = clip.FrameCount - 1, Enabled = new byte[clip.Tracks.Length] };
        player.Enabled[0] = 3;
        return player;
    }

    public void Play(int start)
    {
        Start = start;
        Position = start << 8;
        Active = true;
    }

    public void Activate(bool enabled)
    {
        Active = enabled;
        if (!enabled)
        {
            Output = default;
        }
        else if (Position >> 8 < Start || Position >> 8 > End)
        {
            Position = Start << 8;
        }
    }

    public void Select(int track, int motor, bool enabled, bool exclusive)
    {
        if ((uint)track >= Enabled.Length || (uint)motor >= 2)
        {
            throw new InvalidDataException($"Invalid vibration track {track} channel {motor}.");
        }
        byte mask = (byte)(1 << motor);
        if (exclusive)
        {
            for (int i = 0; i < Enabled.Length; i++)
            {
                Enabled[i] &= (byte)~mask;
            }
            if (enabled)
            {
                Activate(false);
                Position = Start << 8;
            }
        }
        Enabled[track] = enabled ? (byte)(Enabled[track] | mask) : (byte)(Enabled[track] & ~mask);
    }

    internal void Validate(VibrationClip? clip)
    {
        if (clip == null || Enabled == null || Enabled.Length != clip.Tracks.Length || Enabled.Any(flags => flags > 3) ||
            Position is < 0 or > 0xffffff || Rate is < -32768 or > 32768 || Start is < 0 or > 65535 || End is < -1 or > 65535)
        {
            throw new InvalidDataException("Invalid vibration playback state.");
        }
    }

    public ControllerVibration Advance(VibrationClip clip)
    {
        Output = default;
        if (!Active || clip.FrameCount == 0)
        {
            return default;
        }
        if (clip.Tracks.Length != Enabled.Length || Position < 0)
        {
            throw new InvalidDataException("Invalid vibration playback state.");
        }

        int low = 0;
        int high = 0;
        int frame = Position >> 8;
        for (int i = 0; i < Enabled.Length; i++)
        {
            VibrationTrack track = clip.Tracks[i];
            if ((Enabled[i] & 1) != 0 && frame < track.Low.Samples.Length)
            {
                low += track.Low.Samples.Span[frame];
            }
            if ((Enabled[i] & 2) != 0 && frame < track.High.Samples.Length)
            {
                high += track.High.Samples.Span[frame];
            }
        }

        // The PC player sends the high channel to the left motor with a
        // one-unit pulse above 127. The right motor carries the low sum.
        Output = new ControllerVibration((byte)(high > 127 ? 1 : high), (byte)Math.Min(255, low));
        Position = checked(Position + Rate);
        if (Position >> 8 > End || Position >> 8 < Start)
        {
            bool pastEnd = Position >> 8 > End;
            Position = (pastEnd == ReverseAtEnd ? End : Start) << 8;
            if (ReverseAtEnd)
            {
                Rate = -Rate;
            }
            Active = Loop;
        }
        return Output;
    }
}
