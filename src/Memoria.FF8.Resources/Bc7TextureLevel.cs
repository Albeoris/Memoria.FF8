using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using CommunityToolkit.HighPerformance;

namespace Memoria.FF8.Resources;

/// <summary>Original byte-domain BC7 blocks for one whole image level, before anyone accesses its writable pixels.</summary>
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
                decoder.DecodeBlock(source.blocks.Span.Slice(block * 16, 16), CompressionFormat.Bc7, new Span2D<ColorRgba32>(colors, first, 4, 4, 0));
                keys[slot] = key;
            }
            ColorRgba32 texel = colors[first + (y & 3) * 4 + (x & 3)];
            return new(texel.r, texel.g, texel.b, texel.a);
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

    /// <summary>Decodes a private pixel copy without opening the writable image.</summary>
    public Rgba32[] DecodePixels()
    {
        return TextureImageDecoder.DecodeBlocks(new BcDecoder(), blocks.Span, width, height, CompressionFormat.Bc7);
    }

    /// <summary>Reads one raster texel from the original blocks without opening the writable image.</summary>
    public Rgba32 ReadTexel(int x, int y)
    {
        return (sampledBlocks ??= new()).Sample(this, x, y);
    }

    /// <summary>Exposes the original block address only for the duration of a synchronous native upload.</summary>
    public T WithPinnedBlocks<T>(Func<nint, T> upload)
    {
        if (!MemoryMarshal.TryGetArray(blocks, out ArraySegment<byte> segment))
        {
            throw new InvalidOperationException("BC7 blocks require an owned file buffer.");
        }
        GCHandle handle = GCHandle.Alloc(segment.Array, GCHandleType.Pinned);
        try
        {
            return upload(handle.AddrOfPinnedObject() + segment.Offset);
        }
        finally
        {
            handle.Free();
        }
    }

    public static Bc7TextureLevel? Find(PixelImage image)
    {
        if (!Levels.TryGetValue(image, out Bc7TextureLevel? level))
        {
            return null;
        }
        if (image.HasExposedPixels)
        {
            Levels.Remove(image);
            return null;
        }
        return level;
    }

    internal void Register(PixelImage image)
    {
        Levels.Add(image, this);
    }

    internal static void Release(PixelImage image)
    {
        Levels.Remove(image);
    }
}
