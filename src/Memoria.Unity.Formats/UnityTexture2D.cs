using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;

namespace Memoria.Unity.Formats;

/// <summary>A Unity 5.2 Texture2D with inline, bottom-up mip data.</summary>
public sealed record UnityTexture2D(string Name, int Width, int Height, int Format, int MipCount, byte[] Data)
{
    private const int Alpha8 = 1;
    private const int Rgb24 = 3;
    private const int Rgba32 = 4;
    private const int Argb32 = 5;
    private const int Rgb565 = 7;
    private const int Dxt1 = 10;
    private const int Dxt5 = 12;

    internal static UnityTexture2D Read(UnityReader reader)
    {
        string name = reader.AlignedString();
        int width = reader.Int32();
        int height = reader.Int32();
        int completeSize = reader.Int32();
        int format = reader.Int32();
        int mipCount = reader.Int32();
        reader.Skip(4); // Readability flags and alignment
        int imageCount = reader.Int32();
        int dimension = reader.Int32();
        reader.Skip(24); // Texture settings, lightmap format and color space
        int dataLength = reader.Int32();
        if (imageCount != 1 || dimension != 2 || dataLength == 0)
        {
            throw new NotSupportedException($"Expected one inline two-dimensional Unity texture for '{name}'.");
        }
        if (completeSize != dataLength)
        {
            throw new InvalidDataException($"Unity texture '{name}' has inconsistent image sizes.");
        }
        Validate(width, height, format, mipCount, dataLength);
        return new UnityTexture2D(name, width, height, format, mipCount, reader.Bytes(dataLength));
    }

    private static long LevelSize(int width, int height, int format)
    {
        long pixels = (long)width * height;
        long blocks = ((width + 3L) / 4) * ((height + 3L) / 4);
        return format switch
        {
            Alpha8 => pixels,
            Rgb24 => pixels * 3,
            Rgba32 or Argb32 => pixels * 4,
            Rgb565 => pixels * 2,
            Dxt1 => blocks * 8,
            Dxt5 => blocks * 16,
            _ => throw new NotSupportedException($"Unsupported Unity Texture2D format {format}.")
        };
    }

    private static void Validate(int width, int height, int format, int mipCount, int dataLength)
    {
        if (width <= 0 || height <= 0 || (long)width * height > Array.MaxLength / 4 || mipCount < 1 || mipCount > 1 + BitOperations.Log2((uint)Math.Max(width, height)))
        {
            throw new InvalidDataException($"Invalid Unity texture dimensions {width} x {height} or mip count {mipCount}.");
        }
        long size = 0;
        for (int level = 0; level < mipCount; level++)
        {
            size += LevelSize(Math.Max(1, width >> level), Math.Max(1, height >> level), format);
        }
        if (size != dataLength)
        {
            throw new InvalidDataException($"Unity texture requires {size} bytes for {mipCount} mip levels, got {dataLength}.");
        }
    }

    /// <summary>Returns the base mip as tightly packed RGBA bytes, with the top-left pixel first.</summary>
    public byte[] DecodeRgba32()
    {
        Validate(Width, Height, Format, MipCount, Data.Length);
        int stride = Width * 4;
        byte[] pixels = new byte[stride * Height];
        if (Format is Dxt1 or Dxt5)
        {
            int length = (int)LevelSize(Width, Height, Format);
            CompressionFormat compression = Format == Dxt1 ? CompressionFormat.Bc1WithAlpha : CompressionFormat.Bc3;
            byte[] blocks = Data.Length == length ? Data : Data[..length];
            ColorRgba32[] decoded = new BcDecoder().DecodeRaw(blocks, Width, Height, compression);
            ReadOnlySpan<byte> rgba = MemoryMarshal.AsBytes(decoded.AsSpan());
            for (int y = 0; y < Height; y++)
            {
                rgba.Slice(y * stride, stride).CopyTo(pixels.AsSpan((Height - 1 - y) * stride, stride));
            }
            return pixels;
        }

        int input = 0;
        for (int y = Height - 1; y >= 0; y--)
        {
            for (int x = 0; x < Width; x++)
            {
                Span<byte> pixel = pixels.AsSpan(y * stride + x * 4, 4);
                switch (Format)
                {
                    case Alpha8:
                        pixel.Fill(255);
                        pixel[3] = Data[input++];
                        break;
                    case Rgb24:
                        Data.AsSpan(input, 3).CopyTo(pixel);
                        pixel[3] = 255;
                        input += 3;
                        break;
                    case Rgba32:
                        Data.AsSpan(input, 4).CopyTo(pixel);
                        input += 4;
                        break;
                    case Argb32:
                        pixel[3] = Data[input];
                        Data.AsSpan(input + 1, 3).CopyTo(pixel);
                        input += 4;
                        break;
                    case Rgb565:
                        int value = BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(input));
                        pixel[0] = (byte)(((value >> 11) * 255 + 15) / 31);
                        pixel[1] = (byte)((((value >> 5) & 63) * 255 + 31) / 63);
                        pixel[2] = (byte)(((value & 31) * 255 + 15) / 31);
                        pixel[3] = 255;
                        input += 2;
                        break;
                }
            }
        }
        return pixels;
    }
}
