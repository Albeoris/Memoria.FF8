using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

public sealed record VibrationChannel(ushort Flags, ReadOnlyMemory<byte> Samples);
public sealed record VibrationTrack(VibrationChannel Low, VibrationChannel High);

/// <summary>Little-endian dual-motor track bank used by field events and battle effects.</summary>
public sealed record VibrationClip(int FrameRate, VibrationTrack[] Tracks, int FrameCount)
{
    public static VibrationClip Read(ReadOnlyMemory<byte> data)
    {
        if (data.Length < 8 || Word(0) != 0xBEAD)
        {
            throw new InvalidDataException("Invalid vibration clip header.");
        }

        int rate = Word(2);
        int count = Word(4);
        int start = Word(6);
        if (rate == 0 || count == 0 || start < 8 || start + count * 12 > data.Length)
        {
            throw new InvalidDataException("Invalid vibration track table.");
        }

        int duration = 0;
        VibrationTrack[] tracks = new VibrationTrack[count];
        for (int i = 0; i < count; i++)
        {
            int offset = start + i * 12;
            tracks[i] = new VibrationTrack(Channel(offset), Channel(offset + 2));
        }
        return new VibrationClip(rate, tracks, duration);

        VibrationChannel Channel(int offset)
        {
            int length = Word(offset + 4);
            int position = Word(offset + 8);
            if (length != 0 && (position < start + count * 12 || position + length > data.Length))
            {
                throw new InvalidDataException("Invalid vibration channel sample range.");
            }
            duration = Math.Max(duration, length);
            return new VibrationChannel(Word(offset), length == 0 ? default : data.Slice(position, length));
        }

        ushort Word(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.Span[offset..]);
    }
}
