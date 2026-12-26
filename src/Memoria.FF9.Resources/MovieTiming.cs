using System.Buffers.Binary;

namespace Memoria.FF9.Resources;

/// <summary>Reads the Theora clock and final granule without decoding or buffering the film.</summary>
public readonly record struct MovieTiming(int FrameCount, int RateNumerator, int RateDenominator)
{
    public static MovieTiming Read(Stream stream)
    {
        Span<byte> start = stackalloc byte[70];
        stream.ReadExactly(start);
        if (!start.StartsWith("OggS"u8) || start[4] != 0 || start[26] != 1 || start[27] != 42 || start[28] != 0x80 || !start[29..].StartsWith("theora"u8))
        {
            throw new InvalidDataException("Expected an Ogg Theora identification header.");
        }

        int numerator = BinaryPrimitives.ReadInt32BigEndian(start[50..]);
        int denominator = BinaryPrimitives.ReadInt32BigEndian(start[54..]);
        int shift = BinaryPrimitives.ReadUInt16BigEndian(start[68..]) >> 5 & 31;
        if (numerator <= 0 || denominator <= 0)
        {
            throw new InvalidDataException("Invalid Theora frame rate.");
        }

        // Maximum Ogg page length includes the 27-byte header and 255 lacing values.
        byte[] tail = new byte[Math.Min(stream.Length, 27 + 255 * 256)];
        stream.Seek(-tail.Length, SeekOrigin.End);
        stream.ReadExactly(tail);
        for (int i = tail.Length - 27; i >= 0; i--)
        {
            ReadOnlySpan<byte> page = tail.AsSpan(i);
            if (!page.StartsWith("OggS"u8) || page[4] != 0 || (page[5] & 4) == 0 || !page.Slice(14, 4).SequenceEqual(start.Slice(14, 4)))
            {
                continue;
            }

            int size = 27 + page[26];
            if (size > page.Length)
            {
                continue;
            }
            foreach (byte value in page.Slice(27, page[26]))
            {
                size += value;
            }
            if (size != page.Length)
            {
                continue;
            }
            long granule = BinaryPrimitives.ReadInt64LittleEndian(page[6..]);
            long count = (granule >> shift) + (granule & ((1L << shift) - 1));
            if (count is <= 0 or > int.MaxValue)
            {
                throw new InvalidDataException("Invalid Theora frame count.");
            }
            return new MovieTiming((int)count, numerator, denominator);
        }
        throw new InvalidDataException("Missing Theora end page.");
    }
}
