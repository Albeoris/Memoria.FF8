using System.Buffers.Binary;

namespace Memoria.FF9.Resources;

/// <summary>Identifies the video stream even when an Ogg Skeleton or audio header precedes it.</summary>
public readonly record struct MovieHeader(uint Serial, int Width, int Height, int RateNumerator, int RateDenominator, int GranuleShift)
{
    public static MovieHeader Read(Stream stream)
    {
        Span<byte> page = stackalloc byte[27];
        Span<byte> lacing = stackalloc byte[255];
        Span<byte> packet = stackalloc byte[42];
        while (stream.Length - stream.Position >= page.Length)
        {
            stream.ReadExactly(page);
            if (!page.StartsWith("OggS"u8) || page[4] != 0 || (page[5] & 1) != 0)
            {
                break;
            }
            Span<byte> segments = lacing[..page[26]];
            stream.ReadExactly(segments);
            if (segments.Length == 1 && segments[0] == packet.Length)
            {
                stream.ReadExactly(packet);
                if (packet[0] == 0x80 && packet[1..].StartsWith("theora"u8))
                {
                    int width = BinaryPrimitives.ReadInt32BigEndian(packet[14..]) >>> 8;
                    int height = BinaryPrimitives.ReadInt32BigEndian(packet[17..]) >>> 8;
                    int numerator = BinaryPrimitives.ReadInt32BigEndian(packet[22..]);
                    int denominator = BinaryPrimitives.ReadInt32BigEndian(packet[26..]);
                    if (width < 1 || height < 1 || (long)width * height > Array.MaxLength / 4 || numerator <= 0 || denominator <= 0)
                    {
                        throw new InvalidDataException("Invalid Theora picture dimensions or frame rate.");
                    }
                    return new MovieHeader(BinaryPrimitives.ReadUInt32LittleEndian(page[14..]), width, height, numerator, denominator, BinaryPrimitives.ReadUInt16BigEndian(packet[40..]) >> 5 & 31);
                }
            }
            else
            {
                int bytes = 0;
                foreach (byte value in segments)
                {
                    bytes += value;
                }
                if (bytes > stream.Length - stream.Position)
                {
                    break;
                }
                stream.Seek(bytes, SeekOrigin.Current);
            }
            if ((page[5] & 2) == 0)
            {
                break;
            }
        }
        throw new InvalidDataException("Expected an Ogg Theora identification header.");
    }
}

/// <summary>Reads the Theora clock and final granule without decoding or buffering the film.</summary>
public readonly record struct MovieTiming(int FrameCount, int RateNumerator, int RateDenominator)
{
    public static MovieTiming Read(Stream stream)
    {
        MovieHeader header = MovieHeader.Read(stream);
        int shift = header.GranuleShift;

        // Maximum Ogg page length includes the 27-byte header and 255 lacing values.
        byte[] tail = new byte[Math.Min(stream.Length, 27 + 255 * 256)];
        stream.Seek(-tail.Length, SeekOrigin.End);
        stream.ReadExactly(tail);
        for (int i = tail.Length - 27; i >= 0; i--)
        {
            ReadOnlySpan<byte> page = tail.AsSpan(i);
            if (!page.StartsWith("OggS"u8) || page[4] != 0 || (page[5] & 4) == 0 || BinaryPrimitives.ReadUInt32LittleEndian(page[14..]) != header.Serial)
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
            return new MovieTiming((int)count, header.RateNumerator, header.RateDenominator);
        }
        throw new InvalidDataException("Missing Theora end page.");
    }
}
