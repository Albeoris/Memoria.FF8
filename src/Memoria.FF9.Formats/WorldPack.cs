using System.Buffers.Binary;

namespace Memoria.FF9.Formats;

/// <summary>Offset directory shared by NTP files and the texture tails of world model blocks.</summary>
public readonly ref struct WorldPack
{
    private readonly ReadOnlySpan<byte> bytes;

    public int Count { get; }

    public WorldPack(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
        {
            throw new InvalidDataException("Missing world pack header.");
        }
        bytes = data;
        Count = BinaryPrimitives.ReadInt32LittleEndian(data);
        if ((uint)Count > data.Length / 4 - 1)
        {
            throw new InvalidDataException("Invalid world pack entry count.");
        }
        int previous = 4 * (Count + 1);
        for (int i = 0; i < Count; i++)
        {
            int offset = Offset(i);
            if (offset < previous || offset > data.Length || (offset & 3) != 0)
            {
                throw new InvalidDataException($"Invalid world pack offset at index {i}.");
            }
            previous = offset;
        }
    }

    public ReadOnlySpan<byte> this[int index]
    {
        get
        {
            if ((uint)index >= Count)
            {
                throw new InvalidDataException($"Missing world pack entry {index}.");
            }
            // There is no sentinel offset. The final item may include sector padding.
            int end = index + 1 < Count ? Offset(index + 1) : bytes.Length;
            return bytes[Offset(index)..end];
        }
    }

    private int Offset(int index) => BinaryPrimitives.ReadInt32LittleEndian(bytes[((index + 1) * 4)..]);
}

/// <summary>Indexed TIM image in a world texture pack. X coordinates of VRAM transfers are in 16-bit words.</summary>
public readonly ref struct WorldTexture
{
    public int BitsPerPixel { get; }
    public int Width { get; }
    public int Height { get; }
    public int X { get; }
    public int Y { get; }
    public int PaletteX { get; }
    public int PaletteY { get; }
    public int PaletteCount { get; }
    public ReadOnlySpan<byte> Colors { get; }
    public ReadOnlySpan<byte> Pixels { get; }

    public WorldTexture(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || BinaryPrimitives.ReadInt32LittleEndian(data) != 16)
        {
            throw new InvalidDataException("Invalid world TIM header.");
        }
        BitsPerPixel = BinaryPrimitives.ReadInt32LittleEndian(data[4..]) switch
        {
            8 => 4,
            9 => 8,
            int format => throw new NotSupportedException($"Unsupported world TIM format {format}.")
        };

        ReadOnlySpan<byte> palette = data[8..];
        Colors = Transfer(palette, out int x, out int y, out int width, out int height);
        if (width != 1 << BitsPerPixel)
        {
            throw new InvalidDataException("Invalid world TIM palette width.");
        }
        PaletteX = x;
        PaletteY = y;
        PaletteCount = height;

        ReadOnlySpan<byte> image = palette[(12 + Colors.Length)..];
        Pixels = Transfer(image, out x, out y, out width, out height);
        X = x;
        Y = y;
        Width = width * 16 / BitsPerPixel;
        Height = height;
        if (image[(12 + Pixels.Length)..].ContainsAnyExcept((byte)0))
        {
            throw new InvalidDataException("Unexpected trailing world TIM data.");
        }
    }

    private static ReadOnlySpan<byte> Transfer(ReadOnlySpan<byte> data, out int x, out int y, out int width, out int height)
    {
        if (data.Length < 12)
        {
            throw new InvalidDataException("Missing world TIM transfer.");
        }
        int length = BinaryPrimitives.ReadInt32LittleEndian(data);
        x = BinaryPrimitives.ReadUInt16LittleEndian(data[4..]);
        y = BinaryPrimitives.ReadUInt16LittleEndian(data[6..]);
        width = BinaryPrimitives.ReadUInt16LittleEndian(data[8..]);
        height = BinaryPrimitives.ReadUInt16LittleEndian(data[10..]);
        if (width == 0 || height == 0 || x + width > 1024 || y + height > 512 || length != 12 + width * height * 2 || length > data.Length)
        {
            throw new InvalidDataException("Invalid world TIM transfer.");
        }
        return data[12..length];
    }

    /// <summary>Decodes a top-down image with the same color and transparent-zero convention as the field texture bank.</summary>
    public byte[] DecodeRgba32(int palette = 0)
    {
        if ((uint)palette >= PaletteCount)
        {
            throw new ArgumentOutOfRangeException(nameof(palette));
        }
        ReadOnlySpan<byte> colors = Colors[(palette * (2 << BitsPerPixel))..];
        byte[] image = new byte[Width * Height * 4];
        for (int i = 0; i < image.Length / 4; i++)
        {
            int index = BitsPerPixel == 8 ? Pixels[i] : Pixels[i >> 1] >> ((i & 1) * 4) & 15;
            int word = BinaryPrimitives.ReadUInt16LittleEndian(colors[(index * 2)..]);
            image[i * 4] = (byte)((word & 31) << 3);
            image[i * 4 + 1] = (byte)((word >> 5 & 31) << 3);
            image[i * 4 + 2] = (byte)((word >> 10 & 31) << 3);
            image[i * 4 + 3] = word == 0 ? (byte)0 : byte.MaxValue;
        }
        return image;
    }
}
