using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Resources;

/// <summary>Original byte-domain BC7 blocks for one whole image level, before anyone accesses its writable pixels.</summary>
public sealed class Bc7TextureLevel
{
    private static readonly ConditionalWeakTable<PixelImage, Bc7TextureLevel> Levels = new();
    private readonly ReadOnlyMemory<byte> blocks;

    internal Bc7TextureLevel(ReadOnlyMemory<byte> blocks, int rowPitch, int encodedFileBytes)
    {
        this.blocks = blocks;
        RowPitch = rowPitch;
        EncodedFileBytes = encodedFileBytes;
    }

    public int RowPitch { get; }
    public int EncodedFileBytes { get; }
    public ReadOnlySpan<byte> Blocks => blocks.Span;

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
