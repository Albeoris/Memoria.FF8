using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using CommunityToolkit.HighPerformance;

namespace Memoria.FF8.Resources;

/// <summary>Original byte-domain BC7 blocks for an image level, before anyone accesses its writable pixels.</summary>
public sealed class Bc7TextureLevel
{
    private static readonly ConditionalWeakTable<PixelImage, Bc7TextureLevel> Levels = new();
    private static long nextSampleIdentity;
    [ThreadStatic]
    private static SampleCache? sampledBlocks;
    private readonly ReadOnlyMemory<byte> blocks;
    private readonly int width;
    private readonly int height;
    private readonly long sampleIdentity = Interlocked.Increment(ref nextSampleIdentity);
    private Lazy<Rgba32[]>? readOnlyPixels;

    // The portable raster stripes have independent caches that hold decoded blocks, never image owners.
    private sealed class SampleCache
    {
        private const int Capacity = 256;
        private readonly BcDecoder decoder = new();
        private readonly (long Image, int Block)[] keys = new (long, int)[Capacity];
        private readonly ColorRgba32[] colors = new ColorRgba32[Capacity * 16];

        internal Rgba32 Sample(Bc7TextureLevel source, int x, int y)
        {
            int block = (y >> 2) * (source.RowPitch / 16) + (x >> 2);
            int slot = (block ^ (block >> 8) ^ (int)source.sampleIdentity) & (Capacity - 1);
            int first = slot * 16;
            var key = (source.sampleIdentity, block);
            if (keys[slot] != key)
            {
                ReadOnlySpan<byte> original = source.blocks.Span.Slice(block * 16, 16);
                DecodeBlock(decoder, original, colors, first);
                keys[slot] = key;
            }
            ColorRgba32 texel = colors[first + (y & 3) * 4 + (x & 3)];
            return new(texel.r, texel.g, texel.b, texel.a);
        }
    }

    internal static void DecodeBlock(BcDecoder decoder, ReadOnlySpan<byte> original, ColorRgba32[] destination, int offset)
    {
        if ((original[0] & 0x7F) == 0x40)
        {
            DecodeMode6(original, destination.AsSpan(offset, 16));
        }
        else
        {
            decoder.DecodeBlock(original, CompressionFormat.Bc7, new Span2D<ColorRgba32>(destination, offset, 4, 4, 0));
        }
    }

    private static void DecodeMode6(ReadOnlySpan<byte> original, Span<ColorRgba32> destination)
    {
        // Mode 6 pairs seven-bit RGBA endpoints with one extra bit per endpoint.
        ulong endpoints = BinaryPrimitives.ReadUInt64LittleEndian(original);
        ulong indices = BinaryPrimitives.ReadUInt64LittleEndian(original[8..]);
        int p0 = (int)(endpoints >> 63);
        int p1 = (int)(indices & 1);
        int red0 = Expand(endpoints >> 7, p0);
        int red1 = Expand(endpoints >> 14, p1);
        int green0 = Expand(endpoints >> 21, p0);
        int green1 = Expand(endpoints >> 28, p1);
        int blue0 = Expand(endpoints >> 35, p0);
        int blue1 = Expand(endpoints >> 42, p1);
        int alpha0 = Expand(endpoints >> 49, p0);
        int alpha1 = Expand(endpoints >> 56, p1);
        ReadOnlySpan<byte> weights = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

        // The first texel's fix-up index has only three bits. Each subsequent index has four.
        int weight = weights[(int)(indices >> 1) & 7];
        destination[0] = new(Interpolate(red0, red1, weight), Interpolate(green0, green1, weight), Interpolate(blue0, blue1, weight), Interpolate(alpha0, alpha1, weight));
        indices >>= 4;
        for (int texel = 1; texel < 16; texel++)
        {
            weight = weights[(int)indices & 15];
            destination[texel] = new(Interpolate(red0, red1, weight), Interpolate(green0, green1, weight), Interpolate(blue0, blue1, weight), Interpolate(alpha0, alpha1, weight));
            indices >>= 4;
        }

        static int Expand(ulong value, int pBit)
        {
            return ((int)value & 127) * 2 + pBit;
        }

        static byte Interpolate(int first, int last, int weight)
        {
            return (byte)((first * (64 - weight) + last * weight + 32) >> 6);
        }
    }

    internal Bc7TextureLevel(ReadOnlyMemory<byte> blocks, int width, int height, int rowPitch, int encodedFileBytes, object? fileVersion, int mipIndex)
    {
        this.blocks = blocks;
        this.width = width;
        this.height = height;
        RowPitch = rowPitch;
        EncodedFileBytes = encodedFileBytes;
        FileVersion = fileVersion;
        MipIndex = mipIndex;
    }

    public int RowPitch { get; }
    public int EncodedFileBytes { get; }
    /// <summary>An opaque identity for a selected immutable catalog file version, when available.</summary>
    public object? FileVersion { get; }
    public int MipIndex { get; }
    public ReadOnlySpan<byte> Blocks => blocks.Span;
    internal ReadOnlyMemory<byte> EncodedLevel => blocks;

    internal PixelImage CreateDeferredImage()
    {
        PixelImage? image = null;
        image = PixelImage.FromDeferredPixels(width, height, () =>
        {
            Release(image!);
            return DecodePixels();
        });
        Register(image);
        return image;
    }

    internal PixelImage? TryCropAligned(int x, int y, int cropWidth, int cropHeight)
    {
        if (((x | y | cropWidth | cropHeight) & 3) != 0 || x < 0 || y < 0 || cropWidth <= 0 || cropHeight <= 0 || (long)x + cropWidth > width || (long)y + cropHeight > height)
        {
            return null;
        }
        int pitch = cropWidth / 4 * 16;
        int rows = cropHeight / 4;
        byte[] croppedBlocks = new byte[checked(pitch * rows)];
        for (int row = 0; row < rows; row++)
        {
            blocks.Span.Slice((y / 4 + row) * RowPitch + x / 4 * 16, pitch).CopyTo(croppedBlocks.AsSpan(row * pitch, pitch));
        }
        // The crop has its own image identity, distinct from every level of the mounted file.
        Bc7TextureLevel cropped = new(croppedBlocks, cropWidth, cropHeight, pitch, 0, null, MipIndex);
        return cropped.CreateDeferredImage();
    }

    /// <summary>Decodes a private pixel copy without opening the writable image.</summary>
    public Rgba32[] DecodePixels()
    {
        return TextureImageDecoder.DecodeBlocks(new BcDecoder(), blocks.Span, width, height, CompressionFormat.Bc7);
    }

    internal bool HasReadPixels => Volatile.Read(ref readOnlyPixels)?.IsValueCreated == true;

    internal ReadOnlySpan<Rgba32> ReadPixels()
    {
        Lazy<Rgba32[]>? pixels = Volatile.Read(ref readOnlyPixels);
        if (pixels is null)
        {
            Lazy<Rgba32[]> candidate = new(DecodePixels);
            pixels = Interlocked.CompareExchange(ref readOnlyPixels, candidate, null) ?? candidate;
        }
        return pixels.Value;
    }

    /// <summary>Copies the shared decoded colors into an editable image without opening the original image's writable pixels.</summary>
    public Rgba32[] CopyPixelsForEditing()
    {
        return ReadPixels().ToArray();
    }

    /// <summary>Reads one raster texel from the original blocks without opening the writable image.</summary>
    public Rgba32 ReadTexel(int x, int y)
    {
        return (sampledBlocks ??= new()).Sample(this, x, y);
    }

    public static Bc7TextureLevel? Find(PixelImage image)
    {
        if (!Levels.TryGetValue(image, out Bc7TextureLevel? level))
        {
            return null;
        }
        if (image.HasExposedPixels)
        {
            Release(image);
            return null;
        }
        return level;
    }

    private void Register(PixelImage image)
    {
        Levels.Add(image, this);
    }

    private static void Release(PixelImage image)
    {
        if (Levels.TryGetValue(image, out Bc7TextureLevel? level))
        {
            Volatile.Write(ref level.readOnlyPixels, null);
        }
        Levels.Remove(image);
    }
}
