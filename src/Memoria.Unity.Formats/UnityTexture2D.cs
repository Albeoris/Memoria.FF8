using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.Unity.Formats;

/// <summary>A Unity 5.2 Texture2D with inline, bottom-up mip data.</summary>
public sealed record UnityTexture2D(string Name, int Width, int Height, int Format, int MipCount, byte[] Data)
{
    private const int Alpha8 = 1;
    private const int Argb4444 = 2;
    private const int Rgb24 = 3;
    private const int Rgba32 = 4;
    private const int Argb32 = 5;
    private const int Rgb565 = 7;
    private const int Dxt1 = 10;
    private const int Dxt5 = 12;

    public static UnityTexture2D FromRgba32(string name, int width, int height, ReadOnlySpan<byte> pixels)
    {
        if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4 || width * height * 4 != pixels.Length)
        {
            throw new InvalidDataException("Invalid RGBA texture extent.");
        }
        byte[] data = GC.AllocateUninitializedArray<byte>(pixels.Length);
        int stride = width * 4;
        for (int row = 0; row < height; row++)
        {
            pixels.Slice(row * stride, stride).CopyTo(data.AsSpan((height - 1 - row) * stride));
        }
        return new UnityTexture2D(name, width, height, Rgba32, 1, data);
    }

    public bool IsEmpty => Width == 0 && Height == 0 && Data.Length == 0;
    public bool IsReadable { get; init; }
    public bool ReadAllowed { get; init; }
    public UnityTextureSettings Settings { get; init; }
    public int ColorSpace { get; init; }
    public int LightmapFormat { get; init; }

    internal static UnityTexture2D Read(UnityReader reader)
    {
        string name = reader.AlignedString();
        int width = reader.Int32();
        int height = reader.Int32();
        int completeSize = reader.Int32();
        int format = reader.Int32();
        int mipCount = reader.Int32();
        bool readable = reader.Byte() != 0;
        bool readAllowed = reader.Byte() != 0;
        reader.Align();
        int imageCount = reader.Int32();
        int dimension = reader.Int32();
        UnityTextureSettings settings = UnityTextureSettings.Read(reader);
        int lightmap = reader.Int32();
        int colorSpace = reader.Int32();
        int dataLength = reader.Int32();
        // Runtime-created textures have serialized descriptors without backing pixels.
        bool empty = width == 0 && height == 0 && imageCount == 0 && mipCount == 1 && dataLength == 0;
        if (dimension != 2 || (!empty && (imageCount != 1 || dataLength == 0)))
        {
            throw new NotSupportedException($"Expected one inline two-dimensional Unity texture for '{name}'.");
        }
        if (completeSize != dataLength)
        {
            throw new InvalidDataException($"Unity texture '{name}' has inconsistent image sizes.");
        }
        if (!empty)
        {
            Validate(width, height, format, mipCount, dataLength);
        }
        byte[] bytes = reader.Bytes(dataLength);
        reader.Align();
        reader.Finish();
        return new UnityTexture2D(name, width, height, format, mipCount, bytes)
        {
            IsReadable = readable,
            ReadAllowed = readAllowed,
            Settings = settings,
            ColorSpace = colorSpace,
            LightmapFormat = lightmap
        };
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
            Argb4444 or Rgb565 => pixels * 2,
            Dxt1 => blocks * 8,
            Dxt5 => blocks * 16,
            _ => throw new NotSupportedException($"Unsupported Unity Texture2D format {format}.")
        };
    }

    internal static void Validate(int width, int height, int format, int mipCount, int dataLength)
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

    public byte[] DecodeRgba32()
    {
        return DecodeRgba32(0);
    }

    /// <summary>Returns one mip as tightly packed RGBA bytes, with the top-left pixel first.</summary>
    public byte[] DecodeRgba32(int mipLevel)
    {
        (int width, int height, int input) = Level(mipLevel);
        byte[] pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
        Decode(pixels, width, height, input);
        return pixels;
    }

    /// <summary>Writes a complete top-down mip directly into the caller's RGBA buffer.</summary>
    public void DecodeRgba32(Span<byte> destination, int mipLevel = 0)
    {
        (int width, int height, int input) = Level(mipLevel);
        if (destination.Length != width * height * 4 || destination.Overlaps(Data))
        {
            throw new ArgumentException("Expected a separate RGBA buffer of exactly one mip level.", nameof(destination));
        }
        Decode(destination, width, height, input);
    }

    private (int Width, int Height, int Offset) Level(int mipLevel)
    {
        if ((uint)mipLevel >= MipCount)
        {
            throw new ArgumentOutOfRangeException(nameof(mipLevel));
        }
        if (IsEmpty)
        {
            return default;
        }
        Validate(Width, Height, Format, MipCount, Data.Length);
        int input = 0;
        for (int level = 0; level < mipLevel; level++)
        {
            input += (int)LevelSize(Math.Max(1, Width >> level), Math.Max(1, Height >> level), Format);
        }
        return (Math.Max(1, Width >> mipLevel), Math.Max(1, Height >> mipLevel), input);
    }

    private void Decode(Span<byte> pixels, int width, int height, int input)
    {
        if (Format is Dxt1 or Dxt5)
        {
            UnityBlockTexture.Decode(Data.AsSpan(input), width, height, Format == Dxt5, pixels);
            return;
        }

        int stride = width * 4;

        for (int y = height - 1; y >= 0; y--)
        {
            for (int x = 0; x < width; x++)
            {
                Span<byte> pixel = pixels.Slice(y * stride + x * 4, 4);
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
                    case Argb4444:
                        int packed = BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(input));
                        pixel[0] = (byte)(((packed >> 8) & 15) * 17);
                        pixel[1] = (byte)(((packed >> 4) & 15) * 17);
                        pixel[2] = (byte)((packed & 15) * 17);
                        pixel[3] = (byte)((packed >> 12) * 17);
                        input += 2;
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
    }
}

public readonly record struct UnityTextureSettings(int FilterMode, int Anisotropy, float MipBias, int WrapMode)
{
    internal static UnityTextureSettings Read(UnityReader reader)
    {
        return new UnityTextureSettings(reader.Int32(), reader.Int32(), reader.Number(), reader.Int32());
    }
}
