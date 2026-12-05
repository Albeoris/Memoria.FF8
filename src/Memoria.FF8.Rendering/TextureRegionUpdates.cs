using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Rendering;

public readonly record struct TexturePixelRegion(int X, int Y, int Width, int Height);

/// <summary>Latest pixel changes for a texture whose identity survives successive presents.</summary>
public sealed class TextureRegionUpdates
{
    private static readonly ConditionalWeakTable<PixelImage, TextureRegionUpdates> Registered = new();
    private readonly List<TexturePixelRegion> regions = [];

    public long Revision { get; private set; }
    public ReadOnlySpan<TexturePixelRegion> Regions => CollectionsMarshal.AsSpan(regions);

    public static TextureRegionUpdates? Find(PixelImage image) => Registered.TryGetValue(image, out TextureRegionUpdates? updates) ? updates : null;

    internal static TextureRegionUpdates Create(PixelImage image)
    {
        TextureRegionUpdates updates = new();
        Registered.Add(image, updates);
        return updates;
    }

    internal void PublishFull(PixelImage image)
    {
        Publish(new TexturePixelRegion(0, 0, image.Width, image.Height));
    }

    internal void Publish(TexturePixelRegion region)
    {
        regions.Clear();
        regions.Add(region);
        Revision++;
    }

    internal void Publish(Span<ulong> dirtyRows)
    {
        // FFVII background slots are aligned to 16-pixel cells; coalesce adjoining
        // cells into upload rectangles without including unrelated atlas contents.
        regions.Clear();
        for (int row = 0; row < dirtyRows.Length; row++)
        {
            while (dirtyRows[row] != 0)
            {
                int first = System.Numerics.BitOperations.TrailingZeroCount(dirtyRows[row]);
                int width = System.Numerics.BitOperations.TrailingZeroCount(~(dirtyRows[row] >> first));
                ulong cells = width == 64 ? ulong.MaxValue : ((1UL << width) - 1) << first;
                int end = row;
                while (end < dirtyRows.Length && (dirtyRows[end] & cells) == cells)
                {
                    dirtyRows[end] &= ~cells;
                    end++;
                }
                regions.Add(new(first * 16, row * 16, width * 16, (end - row) * 16));
            }
        }
        Revision++;
    }
}
