using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>Texture and palette uploads from a TCB table shared by fields, the world and effects.</summary>
public sealed class FieldTextureBank : IPsxTextureSource
{
    private const int Width = PsxTexturePage.Width;
    private const int Height = PsxTexturePage.Height;
    private readonly ushort[] memory = new ushort[Width * Height];

    public static FieldTextureBank Parse(ReadOnlySpan<byte> data)
    {
        return Parse(data, null);
    }

    internal static FieldTextureBank FromEffect(IReadOnlyList<BattleEffectSection> sections)
    {
        return Parse(sections[0].Primary.Span, sections);
    }

    private static FieldTextureBank Parse(ReadOnlySpan<byte> data, IReadOnlyList<BattleEffectSection>? sections)
    {
        FieldTextureBank bank = new();
        int second = Offset(data, 0);
        int next = Offset(data, 4);
        int count = Offset(data, 8);
        for (int i = 0; i < count; i++)
        {
            next = bank.Upload(data, next, next + 8);
        }

        next = Offset(data, second);
        count = Offset(data, second + 4);
        if (sections != null)
        {
            bank.UploadEffectPages(data, sections, second + 8, count, next);
            return bank;
        }
        for (int i = 0; i < count; i++)
        {
            next = bank.Upload(data, second + 8 + i * 8, next);
        }
        return bank;
    }

    private void UploadEffectPages(ReadOnlySpan<byte> table, IReadOnlyList<BattleEffectSection> sections, int header, int count, int cursor)
    {
        // Pages are split into 128-line transfers. A later sector can resume halfway
        // through a rectangle, skipping the unused tail of the preceding sector.
        const int lines = 128;
        const int words = 64;
        int half = 0;
        foreach (BattleEffectSection section in sections)
        {
            if (section.Kind is not (BattleEffectSectionKind.Textures or BattleEffectSectionKind.TextureContinuation))
            {
                continue;
            }
            ReadOnlySpan<byte> source = section.Primary.Span;
            for (int i = 0; i < section.Flags; i++)
            {
                if (count <= 0 || header > table.Length - 8 || table.U16(header + 4) != words || table.U16(header + 6) is not (128 or 256))
                {
                    throw new InvalidDataException("Invalid effect texture transfer.");
                }
                cursor = Upload(source, cursor, table.U16(header), table.U16(header + 2) + half, words, lines);
                half += lines;
                if (half == table.U16(header + 6))
                {
                    half = 0;
                    header += 8;
                    count--;
                }
            }
            cursor = 0;
        }
        if (count != 0)
        {
            throw new InvalidDataException("Incomplete effect texture bank.");
        }
    }

    private static int Offset(ReadOnlySpan<byte> data, int position)
    {
        if (position < 0 || position > data.Length - 4)
        {
            throw new InvalidDataException("Missing field texture table.");
        }
        int value = BinaryPrimitives.ReadInt32LittleEndian(data[position..]);
        if ((uint)value > data.Length)
        {
            throw new InvalidDataException("Invalid field texture offset or count.");
        }
        return value;
    }

    private int Upload(ReadOnlySpan<byte> data, int header, int cursor)
    {
        if (header < 0 || header > data.Length - 8)
        {
            throw new InvalidDataException("Missing texture upload rectangle.");
        }

        int x = BinaryPrimitives.ReadUInt16LittleEndian(data[header..]);
        int y = BinaryPrimitives.ReadUInt16LittleEndian(data[(header + 2)..]);
        int width = BinaryPrimitives.ReadUInt16LittleEndian(data[(header + 4)..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(data[(header + 6)..]);
        return Upload(data, cursor, x, y, width, height);
    }

    internal int Upload(ReadOnlySpan<byte> data, int cursor, int x, int y, int width, int height)
    {
        if ((uint)x > Width || (uint)y > Height || (uint)width > Width - x || (uint)height > Height - y || cursor < 0 || cursor > data.Length - width * height * 2)
        {
            throw new InvalidDataException("Invalid field texture upload.");
        }

        for (int row = 0; row < height; row++)
        {
            int start = (y + row) * Width + x;
            for (int column = 0; column < width; column++)
            {
                memory[start + column] = BinaryPrimitives.ReadUInt16LittleEndian(data[cursor..]);
                cursor += 2;
            }
        }
        return cursor;
    }

    /// <summary>Decode one 256 by 256 PSX page, using top-down texture coordinates.</summary>
    public byte[] DecodeRgba32(int page, int palette)
    {
        byte[] image = new byte[PsxTexturePage.Size * PsxTexturePage.Size * 4];
        PsxTexturePage.DecodeRgba32(this, page, palette, image);
        return image;
    }

    void IPsxTextureSource.CopyRow(int x, int y, Span<ushort> destination)
    {
        memory.AsSpan(y * Width + x, destination.Length).CopyTo(destination);
    }
}
