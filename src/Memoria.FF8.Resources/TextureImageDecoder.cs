using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using ImageMagick;

namespace Memoria.FF8.Resources;

public sealed record DecodedTextureImage(PixelImage Image, IReadOnlyList<PixelImage> MipLevels);

/// <summary>Storage-independent PNG, BMP and DDS decoding shared by installed resources and mod packages.</summary>
public static class TextureImageDecoder
{
    /// <summary>Reads the stored dimensions and mip count without decoding pixels.</summary>
    public static long EstimateDecodedBytes(ReadOnlySpan<byte> header, string path)
    {
        if (!Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase))
        {
            (int width, int height) = ReadRasterDimensions(header, path);
            return (long)width * height * 4;
        }

        (int mipWidth, int mipHeight, int mipCount) = ReadDdsDimensions(header);
        long bytes = 0;
        for (int mip = 0; mip < mipCount; mip++)
        {
            bytes += (long)mipWidth * mipHeight * 4;
            mipWidth = Math.Max(1, mipWidth / 2);
            mipHeight = Math.Max(1, mipHeight / 2);
        }
        return bytes;
    }

    public static DecodedTextureImage Decode(byte[] bytes, string path)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return Decode(bytes.AsSpan(), path);
    }

    internal static DecodedTextureImage Decode(ReadOnlySpan<byte> bytes, string path)
    {
        try
        {
            return DecodeCore(bytes, path);
        }
        catch (Exception exception) when (exception is not (InvalidDataException or NotSupportedException or OutOfMemoryException or OperationCanceledException))
        {
            throw new InvalidDataException($"Texture image '{path}' could not be decoded.", exception);
        }
    }

    internal static bool HasBc7LevelHeader(ReadOnlySpan<byte> bytes, string path)
    {
        return Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase) && IsDdsDx10Texture(bytes) && (Read(bytes, 80) & 4) != 0 && Read(bytes, 84) == 0x30315844 && Read(bytes, 128) is 98 or 99;
    }

    // The version-checked file buffer stays immutable for the lifetime of the retained blocks.
    internal static DecodedTextureImage? RetainBc7Levels(ReadOnlyMemory<byte> bytes, string path, object? fileVersion = null)
    {
        if (!HasBc7LevelHeader(bytes.Span, path))
        {
            return null;
        }

        (int width, int height, int mipCount) = ReadDdsDimensions(bytes.Span);
        int offset = 148;
        List<PixelImage> levels = new(mipCount);
        for (int mip = 0; mip < mipCount; mip++)
        {
            int pitch = BlockRowPitch(width, CompressionFormat.Bc7);
            int length = checked(pitch * ((height + 3) / 4));
            Require(bytes.Span, offset, length);
            ReadOnlyMemory<byte> blocks = bytes.Slice(offset, length);
            for (int block = 0; block < length; block += 16)
            {
                if (blocks.Span[block] == 0)
                {
                    // Hardware and the CPU library need not choose the same color for an invalid BC7 mode.
                    return null;
                }
            }
            Bc7TextureLevel level = new(blocks, width, height, pitch, bytes.Length, fileVersion, mip);
            levels.Add(level.CreateDeferredImage());
            offset += length;
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        return new(levels[0], levels.AsReadOnly());
    }

    private static DecodedTextureImage DecodeCore(ReadOnlySpan<byte> bytes, string path)
    {
        if (Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase))
        {
            return DecodeDds(bytes);
        }
        PixelImage image = DecodeRaster(bytes, path, static (width, height) => (new PixelImage(width, height), 0, 0));
        return new(image, Array.AsReadOnly(new[] { image }));
    }

    private static (int Width, int Height) ReadRasterDimensions(ReadOnlySpan<byte> bytes, string path)
    {
        if (!Path.GetExtension(path).Equals(".bmp", StringComparison.OrdinalIgnoreCase))
        {
            return ReadPngDimensions(bytes, path);
        }
        if (bytes.Length < 34 || !bytes.StartsWith("BM"u8) || BinaryPrimitives.ReadUInt32LittleEndian(bytes[14..]) < 40 ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[26..]) != 1 || BinaryPrimitives.ReadUInt16LittleEndian(bytes[28..]) is not (8 or 24 or 32) ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[30..]) != 0)
        {
            throw new InvalidDataException($"Unsupported BMP texture '{path}'. Expected an uncompressed 8, 24 or 32 bit Windows bitmap.");
        }
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes[18..]);
        int height = BinaryPrimitives.ReadInt32LittleEndian(bytes[22..]);
        if (height == int.MinValue)
        {
            throw new InvalidDataException($"Invalid BMP height for '{path}'.");
        }
        height = Math.Abs(height);
        ValidateDimensions(width, height);
        return (width, height);
    }

    internal static (int Width, int Height) ReadPngDimensions(ReadOnlySpan<byte> bytes, string path)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (!Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) || bytes.Length < 24 || !bytes[..8].SequenceEqual(signature))
        {
            throw new InvalidDataException($"Unsupported texture image '{path}'. Expected PNG or a two-dimensional DDS.");
        }
        uint width = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
        uint height = BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]);
        if (width > PixelImage.MaximumDimension || height > PixelImage.MaximumDimension)
        {
            throw new InvalidDataException($"Texture dimensions {width}x{height} are unsupported.");
        }
        ValidateDimensions((int)width, (int)height);
        return ((int)width, (int)height);
    }

    internal static PixelImage DecodePng(ReadOnlySpan<byte> bytes, string path, Func<int, int, (PixelImage Image, int X, int Y)> selectDestination)
    {
        try
        {
            return DecodeRaster(bytes, path, selectDestination);
        }
        catch (Exception exception) when (exception is not (InvalidDataException or NotSupportedException or OutOfMemoryException or OperationCanceledException))
        {
            throw new InvalidDataException($"Texture image '{path}' could not be decoded.", exception);
        }
    }

    private static PixelImage DecodeRaster(ReadOnlySpan<byte> bytes, string path, Func<int, int, (PixelImage Image, int X, int Y)> selectDestination)
    {
        (int width, int height) = ReadRasterDimensions(bytes, path);
        using MagickImage png = new(bytes);
        if (png.Width != width || png.Height != height)
        {
            throw new InvalidDataException("Decoded texture dimensions disagree with the selected canvas.");
        }
        (PixelImage destination, int x, int y) = selectDestination(width, height);
        if (x < 0 || y < 0 || x > destination.Width - width || y > destination.Height - height)
        {
            throw new InvalidDataException("A texture page exceeds the prepared atlas bounds.");
        }
        if (TryCopyRgba(png, destination, x, y, width, height))
        {
            return destination;
        }
        using IPixelCollection<byte> pixels = png.GetPixels();
        byte[] rgba = pixels.ToByteArray(PixelMapping.RGBA) ?? throw new InvalidDataException("Texture decoder returned no pixels.");
        CopyRows(MemoryMarshal.Cast<byte, Rgba32>(rgba), destination, x, y, width, height);
        return destination;
    }

    private static unsafe bool TryCopyRgba(MagickImage png, PixelImage destination, int x, int y, int width, int height)
    {
        if (png.Depth != 8 || png.ColorSpace != ColorSpace.sRGB)
        {
            return false;
        }
        using IUnsafePixelCollection<byte> pixels = png.GetPixelsUnsafe();
        if (pixels.Channels != 4 || pixels.GetChannelIndex(PixelChannel.Red) != 0 || pixels.GetChannelIndex(PixelChannel.Green) != 1 || pixels.GetChannelIndex(PixelChannel.Blue) != 2 || pixels.GetChannelIndex(PixelChannel.Alpha) != 3)
        {
            return false;
        }
        IntPtr area = pixels.GetAreaPointer(0, 0, (uint)width, (uint)height);
        if (area == IntPtr.Zero)
        {
            return false;
        }
        // The native cache area is borrowed only while its pixel collection is open.
        CopyRows(new ReadOnlySpan<Rgba32>(area.ToPointer(), checked(width * height)), destination, x, y, width, height);
        return true;
    }

    private static void CopyRows(ReadOnlySpan<Rgba32> source, PixelImage destination, int x, int y, int width, int height)
    {
        for (int row = 0; row < height; row++)
        {
            source.Slice(row * width, width).CopyTo(destination.Pixels.AsSpan((y + row) * destination.Width + x, width));
        }
    }

    private static (int Width, int Height, int MipCount) ReadDdsDimensions(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 128 || Read(bytes, 0) != 0x20534444 || Read(bytes, 4) != 124 || Read(bytes, 76) != 32)
        {
            throw new InvalidDataException("Invalid DDS header.");
        }
        int width = checked((int)Read(bytes, 16));
        int height = checked((int)Read(bytes, 12));
        ValidateDimensions(width, height);
        if ((Read(bytes, 112) & 0xFE200) != 0 || Read(bytes, 24) > 1)
        {
            throw new NotSupportedException("DDS cube maps and volume textures are unsupported.");
        }
        int mipCount = Math.Max(1, checked((int)Read(bytes, 28)));
        int maximumMips = 1 + (int)Math.Floor(Math.Log2(Math.Max(width, height)));
        if (mipCount > maximumMips)
        {
            throw new InvalidDataException("DDS mip count exceeds its dimensions.");
        }
        return (width, height, mipCount);
    }

    private static DecodedTextureImage DecodeDds(ReadOnlySpan<byte> bytes)
    {
        (int width, int height, int mipCount) = ReadDdsDimensions(bytes);
        uint fourCc = Read(bytes, 84);
        int offset = 128;
        CompressionFormat? compression = null;
        uint red = Read(bytes, 92);
        uint green = Read(bytes, 96);
        uint blue = Read(bytes, 100);
        uint alpha = Read(bytes, 104);
        if ((Read(bytes, 80) & 4) != 0)
        {
            compression = fourCc switch
            {
                0x31545844 => CompressionFormat.Bc1,
                0x33545844 => CompressionFormat.Bc2,
                0x35545844 => CompressionFormat.Bc3,
                0x30315844 => null,
                _ => throw new NotSupportedException($"Unsupported DDS FourCC 0x{fourCc:X8}.")
            };
            if (fourCc == 0x30315844)
            {
                if (!IsDdsDx10Texture(bytes))
                {
                    throw new NotSupportedException("DDS DX10 texture must be one two-dimensional image.");
                }
                offset = 148;
                uint format = Read(bytes, 128);
                compression = format switch
                {
                    71 or 72 => CompressionFormat.Bc1,
                    74 or 75 => CompressionFormat.Bc2,
                    77 or 78 => CompressionFormat.Bc3,
                    98 or 99 => CompressionFormat.Bc7,
                    28 or 29 or 87 or 91 => null,
                    _ => throw new NotSupportedException($"Unsupported DDS DXGI format {format}.")
                };
                red = format is 87 or 91 ? 0xFF0000U : 0xFF;
                green = 0xFF00;
                blue = format is 87 or 91 ? 0xFFU : 0xFF0000;
                alpha = 0xFF000000;
            }
        }
        else if ((Read(bytes, 80) & 0x40) == 0 || Read(bytes, 88) != 32)
        {
            throw new NotSupportedException("Uncompressed DDS requires 32-bit RGBA/BGRA pixels.");
        }
        if (compression is null && !((red == 0xFF && green == 0xFF00 && blue == 0xFF0000) || (red == 0xFF0000 && green == 0xFF00 && blue == 0xFF)) || compression is null && alpha is not (0 or 0xFF000000))
        {
            throw new NotSupportedException("Unsupported DDS channel masks.");
        }
        List<PixelImage> levels = [];
        BcDecoder decoder = new();
        for (int mip = 0; mip < mipCount; mip++)
        {
            Rgba32[] pixels;
            if (compression is CompressionFormat format)
            {
                int length = checked(BlockRowPitch(width, format) * ((height + 3) / 4));
                Require(bytes, offset, length);
                pixels = DecodeBlocks(decoder, bytes.Slice(offset, length), width, height, format);
                offset += length;
            }
            else
            {
                int pitch = mip == 0 && (Read(bytes, 8) & 8) != 0 ? checked((int)Read(bytes, 20)) : checked(width * 4);
                if (pitch < width * 4)
                {
                    throw new InvalidDataException("DDS row pitch is smaller than its pixels.");
                }
                Require(bytes, offset, checked(pitch * height));
                pixels = new Rgba32[checked(width * height)];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        uint value = Read(bytes, offset + y * pitch + x * 4);
                        pixels[y * width + x] = new Rgba32((byte)((value & red) >> (red == 0xFF ? 0 : 16)), (byte)(value >> 8), (byte)((value & blue) >> (blue == 0xFF ? 0 : 16)), alpha == 0 ? byte.MaxValue : (byte)(value >> 24));
                    }
                }
                offset += pitch * height;
            }
            levels.Add(new PixelImage(width, height, pixels));
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
        }
        return new(levels[0], levels.AsReadOnly());
    }

    private static bool IsDdsDx10Texture(ReadOnlySpan<byte> bytes) => bytes.Length >= 148 && Read(bytes, 132) == 3 && Read(bytes, 140) == 1 && (Read(bytes, 136) & 4) == 0;

    private static int BlockRowPitch(int width, CompressionFormat format) => ((width + 3) / 4) * (format == CompressionFormat.Bc1 ? 8 : 16);

    internal static Rgba32[] DecodeBlocks(BcDecoder decoder, ReadOnlySpan<byte> blocks, int width, int height, CompressionFormat format)
    {
        if (format == CompressionFormat.Bc7)
        {
            return DecodeBc7Blocks(decoder, blocks, width, height);
        }
        ColorRgba32[] decoded = decoder.DecodeRaw(blocks.ToArray(), width, height, format);
        Rgba32[] pixels = new Rgba32[decoded.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            pixels[i] = new Rgba32(decoded[i].r, decoded[i].g, decoded[i].b, decoded[i].a);
        }
        return pixels;
    }

    private sealed class Bc7BlockScratch
    {
        internal readonly BcDecoder Decoder = new();
        internal readonly ColorRgba32[] Colors = new ColorRgba32[16];
    }

    private static Rgba32[] DecodeBc7Blocks(BcDecoder decoder, ReadOnlySpan<byte> blocks, int width, int height)
    {
        ValidateDimensions(width, height);
        int columns = (width + 3) / 4;
        int rows = (height + 3) / 4;
        int pitch = checked(columns * 16);
        Require(blocks, 0, checked(rows * pitch));
        Rgba32[] destination = new Rgba32[checked(width * height)];
        if (!decoder.Options.IsParallel || rows == 1)
        {
            ColorRgba32[] colors = new ColorRgba32[16];
            for (int row = 0; row < rows; row++)
            {
                for (int column = 0; column < columns; column++)
                {
                    Bc7TextureLevel.DecodeBlock(decoder, blocks.Slice(row * pitch + column * 16, 16), colors, 0);
                    CopyBc7Block(colors, destination, width, height, column * 4, row * 4);
                }
            }
            return destination;
        }

        // Only a bounded encoded row batch crosses worker boundaries. The final
        // owned pixel plane is published after all disjoint block writes finish.
        int batchRows = Math.Min(rows, Math.Max(1, 256 * 1024 / pitch));
        byte[] encodedRows = ArrayPool<byte>.Shared.Rent(checked(batchRows * pitch));
        ParallelOptions options = new() { MaxDegreeOfParallelism = decoder.Options.TaskCount > 0 ? decoder.Options.TaskCount : -1 };
        try
        {
            for (int firstRow = 0; firstRow < rows; firstRow += batchRows)
            {
                int count = Math.Min(batchRows, rows - firstRow);
                blocks.Slice(firstRow * pitch, count * pitch).CopyTo(encodedRows);
                int firstPixelY = firstRow * 4;
                Parallel.For(0, count, options, static () => new Bc7BlockScratch(), (row, _, scratch) =>
                {
                    for (int column = 0; column < columns; column++)
                    {
                        Bc7TextureLevel.DecodeBlock(scratch.Decoder, encodedRows.AsSpan(row * pitch + column * 16, 16), scratch.Colors, 0);
                        CopyBc7Block(scratch.Colors, destination, width, height, column * 4, firstPixelY + row * 4);
                    }
                    return scratch;
                }, static _ =>
                {
                });
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(encodedRows);
        }
        return destination;
    }

    private static void CopyBc7Block(ColorRgba32[] source, Rgba32[] destination, int width, int height, int x, int y)
    {
        int columns = Math.Min(4, width - x);
        int rows = Math.Min(4, height - y);
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                ColorRgba32 color = source[row * 4 + column];
                destination[(y + row) * width + x + column] = new Rgba32(color.r, color.g, color.b, color.a);
            }
        }
    }

    private static uint Read(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4));

    private static void Require(ReadOnlySpan<byte> bytes, int offset, int length)
    {
        if (offset > bytes.Length || length > bytes.Length - offset)
        {
            throw new InvalidDataException("Truncated DDS pixel data.");
        }
    }

    private static void ValidateDimensions(int width, int height)
    {
        if (width is < 1 or > PixelImage.MaximumDimension || height is < 1 or > PixelImage.MaximumDimension || (long)width * height > PixelImage.MaximumPixelCount)
        {
            throw new InvalidDataException($"Texture dimensions {width}x{height} are unsupported.");
        }
    }
}
