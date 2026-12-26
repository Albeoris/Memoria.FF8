using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>Texture and palette uploads stored in a field's TCB file.</summary>
public sealed class FieldTextureBank
{
    private const int Width = 1024;
    private const int Height = 512;
    private readonly ushort[] memory = new ushort[Width * Height];

    public static FieldTextureBank Parse(ReadOnlySpan<byte> data)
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
        for (int i = 0; i < count; i++)
        {
            next = bank.Upload(data, second + 8 + i * 8, next);
        }
        return bank;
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
        if (x + width > Width || y + height > Height || cursor > data.Length - width * height * 2)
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
        int bits = 4 << ((page >> 7) & 3);
        if (bits > 16)
        {
            throw new InvalidDataException("Reserved field texture page format.");
        }

        int baseX = (page & 15) * 64;
        int baseY = (page & 16) * 16;
        int clut = (palette & 0x7fff) * 16;
        byte[] image = new byte[256 * 256 * 4];
        for (int y = 0; y < 256; y++)
        {
            for (int x = 0; x < 256; x++)
            {
                int word = memory[(baseY + y) * Width + ((baseX + x * bits / 16) & (Width - 1))];
                if (bits < 16)
                {
                    int index = (word >> (x * bits % 16)) & ((1 << bits) - 1);
                    word = memory[(clut + index) & (memory.Length - 1)];
                }
                int destination = (y * 256 + x) * 4;
                image[destination] = (byte)((word & 31) << 3);
                image[destination + 1] = (byte)((word >> 5 & 31) << 3);
                image[destination + 2] = (byte)((word >> 10 & 31) << 3);
                image[destination + 3] = word == 0 ? (byte)0 : byte.MaxValue;
            }
        }
        return image;
    }
}
