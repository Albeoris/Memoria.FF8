using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Rendering;

/// <summary>One initialized region of a texture whose original physical size controls its sampler.</summary>
internal sealed class BattlePositionedTexture(PixelImage source, int x, int y)
{
    private const int MaximumPlacementsPerImage = 16;
    private static readonly ConditionalWeakTable<PixelImage, Dictionary<Placement, WeakReference<PixelImage>>> placements = new();
    private static readonly ConditionalWeakTable<PixelImage, BattlePositionedTexture> regions = new();
    private readonly record struct Placement(int Width, int Height, int X, int Y);

    internal PixelImage Source { get; } = source;
    internal int X { get; } = x;
    internal int Y { get; } = y;

    internal static BattlePositionedTexture? Find(PixelImage texture)
    {
        return regions.TryGetValue(texture, out BattlePositionedTexture? region) ? region : null;
    }

    internal static PixelImage? TryGetOrCreate(NativeBattleTextureReplacement replacement)
    {
        int width = replacement.LogicalImageWidth;
        int height = replacement.LogicalImageHeight;
        PixelImage source = replacement.Image;
        if (replacement.Animation is not null || TextureRegionUpdates.Find(source) is not null || Bc7TextureLevel.Find(source) is not null ||
            width <= 0 || height <= 0 || source.Width % width != 0 || source.Height % height != 0 ||
            replacement.U < 0 || replacement.V < 0 || width > 256 - replacement.U || height > 256 - replacement.V ||
            replacement.Width != width || replacement.Height != height || replacement.ImageSourceX != 0 || replacement.ImageSourceY != 0)
        {
            return null;
        }
        int scaleX = source.Width / width;
        int scaleY = source.Height / height;
        int physicalWidth = 256 * scaleX;
        int physicalHeight = 256 * scaleY;
        return physicalWidth <= PixelImage.MaximumDimension && physicalHeight <= PixelImage.MaximumDimension && (long)physicalWidth * physicalHeight <= PixelImage.MaximumPixelCount
            ? GetOrCreate(source, physicalWidth, physicalHeight, replacement.U * scaleX, replacement.V * scaleY)
            : null;
    }

    internal static PixelImage GetOrCreate(PixelImage source, int width, int height, int x, int y)
    {
        if (x < 0 || y < 0 || source.Width > width - x || source.Height > height - y)
        {
            throw new ArgumentOutOfRangeException(nameof(x), "The initialized image must lie inside the full texture.");
        }
        var key = new Placement(width, height, x, y);
        var views = placements.GetValue(source, static _ => []);
        lock (views)
        {
            if (views.TryGetValue(key, out WeakReference<PixelImage>? reference) && reference.TryGetTarget(out PixelImage? existing))
            {
                return existing;
            }
            PixelImage texture = PixelImage.FromDeferredPixels(width, height, () =>
            {
                Rgba32[] pixels = new Rgba32[width * height];
                for (int row = 0; row < source.Height; row++)
                {
                    source.Pixels.AsSpan(row * source.Width, source.Width).CopyTo(pixels.AsSpan((y + row) * width + x, source.Width));
                }
                return pixels;
            });
            if (views.Count >= MaximumPlacementsPerImage)
            {
                views.Clear();
            }
            views[key] = new(texture);
            regions.Add(texture, new(source, x, y));
            return texture;
        }
    }
}
