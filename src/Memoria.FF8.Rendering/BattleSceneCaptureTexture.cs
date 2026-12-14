using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Rendering;

/// <summary>Four-bit screen samples share their immutable packed pages, even when every triangle selects a different palette.</summary>
internal sealed class BattleSceneCaptureTexture
{
    private static readonly ConditionalWeakTable<PixelImage, BattleSceneCaptureTexture> sources = new();
    private readonly ImmutableArray<byte>[] pages;
    private readonly Rgba32[] palette;
    private readonly int width;
    private readonly int height;

    private BattleSceneCaptureTexture(ImmutableArray<byte>[] pages, Rgba32[] palette, int width, int height)
    {
        this.pages = pages;
        this.palette = palette;
        this.width = width;
        this.height = height;
    }

    internal static PixelImage Create(ImmutableArray<byte>[] pages, Rgba32[] palette, int width, int height)
    {
        BattleSceneCaptureTexture source = new(pages, palette, width, height);
        PixelImage image = PixelImage.FromDeferredPixels(width, height, source.ReadPixels);
        sources.Add(image, source);
        return image;
    }

    internal static bool TryPrepareUpload(PixelImage image, ref Rgba32[] staging, out int count)
    {
        count = 0;
        if (image.HasExposedPixels || !sources.TryGetValue(image, out BattleSceneCaptureTexture? source))
        {
            return false;
        }
        count = image.Width * image.Height;
        if (staging.Length < count)
        {
            staging = new Rgba32[count];
        }
        source.Decode(staging.AsSpan(0, count));
        return true;
    }

    private Rgba32[] ReadPixels()
    {
        Rgba32[] pixels = new Rgba32[width * height];
        Decode(pixels);
        return pixels;
    }

    private void Decode(Span<Rgba32> destination)
    {
        Span<ulong> packedPalette = stackalloc ulong[256];
        Span<Rgba32> pair = stackalloc Rgba32[2];
        for (int index = 0; index < packedPalette.Length; index++)
        {
            pair[0] = palette[index & 15];
            pair[1] = palette[index >> 4];
            packedPalette[index] = MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(pair));
        }
        Span<ulong> pairs = MemoryMarshal.Cast<Rgba32, ulong>(destination);
        int left = 0;
        foreach (ImmutableArray<byte> page in pages)
        {
            int rowBytes = page.Length / height;
            for (int y = 0; y < height; y++)
            {
                ReadOnlySpan<byte> row = page.AsSpan(y * rowBytes, rowBytes);
                Span<ulong> output = pairs.Slice(y * (width / 2) + left, rowBytes);
                for (int index = 0; index < row.Length; index++)
                {
                    output[index] = packedPalette[row[index]];
                }
            }
            left += rowBytes;
        }
    }
}
