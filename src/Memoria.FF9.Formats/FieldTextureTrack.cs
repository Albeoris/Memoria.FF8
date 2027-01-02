using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;

namespace Memoria.FF9.Formats;

/// <summary>One model texture animation. Positions address a logical 128 by 128 texture.</summary>
public sealed record FieldTextureTrack(int Destination, int Source, int Rate, int MinDelay, int MaxDelay, Vector2 Target, Vector2 Size, Vector2[] Frames)
{
    public int Duration => (Frames.Length * 4096 + Rate - 1) / Rate;

    public int Sample(int ticks)
    {
        if (Frames.Length == 0 || ticks < 0)
        {
            return -1;
        }
        return (int)Math.Min((long)ticks * Rate / 4096, Frames.Length - 1);
    }

    public static FieldTextureTrack[] Parse(ReadOnlySpan<byte> table, string? bindings)
    {
        return Parse(table, bindings, null);
    }

    public static FieldTextureTrack[] ParseArena(ReadOnlySpan<byte> table)
    {
        FieldTextureTrack[] tracks = Parse(table, null, null);
        for (int i = 0; i < tracks.Length; i++)
        {
            int header = 4 + i * 20;
            bool scroll = tracks[i].Frames.Length == 0;
            if (table[header] != (scroll ? 4 : 0) || table[header + 12] != 1 || tracks[i].MaxDelay != 0)
            {
                throw new InvalidDataException($"Unsupported arena texture animation at index {i}.");
            }
        }
        return tracks;
    }

    internal static FieldTextureTrack[] ParsePages(ReadOnlySpan<byte> table, int pageCount)
    {
        return Parse(table, null, pageCount);
    }

    private static FieldTextureTrack[] Parse(ReadOnlySpan<byte> table, string? bindings, int? pageCount)
    {
        int count = Word(table, 0);
        if (table.Length < 4 + count * 20)
        {
            throw new InvalidDataException("Missing model texture animation descriptors.");
        }

        string[] lines = bindings?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
        FieldTextureTrack[] result = new FieldTextureTrack[count];
        for (int i = 0; i < count; i++)
        {
            int destination = i;
            int source = i;
            if (i + 1 < lines.Length)
            {
                string[] cells = lines[i + 1].Split(',');
                if (cells.Length < 2 || !int.TryParse(cells[0], CultureInfo.InvariantCulture, out destination) || !int.TryParse(cells[1], CultureInfo.InvariantCulture, out source))
                {
                    throw new InvalidDataException("Invalid model texture animation binding.");
                }
            }

            int header = 4 + i * 20;
            if (pageCount.HasValue)
            {
                int copies = table[header + 12];
                int texture = table[header + 13];
                if (copies != 1 || texture >= pageCount.Value)
                {
                    throw new InvalidDataException("Invalid model texture page binding.");
                }
                source = texture;
                destination = texture;
            }
            int rate = (short)Word(table, header + 2);
            int min = Word(table, header + 4);
            int max = Word(table, header + 6);
            if (rate <= 0)
            {
                throw new InvalidDataException("Invalid model texture animation interval.");
            }
            int target = Pointer(table, header + 16, 12);
            Vector2 size = new(Word(table, target + 4) * 2, Word(table, target + 6));
            Vector2[] frames = new Vector2[table[header + 1]];
            int cursor = Pointer(table, target + 8, frames.Length * 4);
            for (int j = 0; j < frames.Length; j++)
            {
                frames[j] = Point(table, cursor + j * 4);
            }

            result[i] = new FieldTextureTrack(destination, source, rate, Math.Min(min, max), Math.Max(min, max), Point(table, target), size, frames);
        }
        return result;
    }

    private static Vector2 Point(ReadOnlySpan<byte> table, int offset)
    {
        // Horizontal coordinates are stored in pairs of texels.
        return new Vector2((short)Word(table, offset) * 2, (short)Word(table, offset + 2));
    }

    private static int Pointer(ReadOnlySpan<byte> table, int offset, int size)
    {
        int value = BinaryPrimitives.ReadInt32LittleEndian(table[offset..]);
        if (value < 0 || value > table.Length - size)
        {
            throw new InvalidDataException("Invalid model texture animation offset.");
        }
        return value;
    }

    private static ushort Word(ReadOnlySpan<byte> table, int offset)
    {
        if (offset > table.Length - 2)
        {
            throw new InvalidDataException("Incomplete model texture animation.");
        }
        return BinaryPrimitives.ReadUInt16LittleEndian(table[offset..]);
    }
}
