using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Rendering;

public sealed partial class FieldRenderer
{
    private Dictionary<PixelImage, BackgroundAtlasRegion> backgroundAtlas = new(ReferenceEqualityComparer.Instance);
    internal BackgroundAtlasCache? SharedBackgroundAtlas { get; init; }

    private BackgroundAtlasRegion GpuBackgroundRegion(BackgroundTile tile, bool subtractive)
    {
        if (backgroundAtlas.Count == 0)
        {
            SharedBackgroundAtlas?.Restore(this);
        }
        PixelImage image = subtractive ? SubtractiveImage(tile) : tile.ResolvedImage;
        if (backgroundAtlas.TryGetValue(image, out BackgroundAtlasRegion region))
        {
            return region;
        }
        backgroundAtlas = BackgroundTextureAtlas.Build(BackgroundAtlasImages());
        SharedBackgroundAtlas?.Store(this);
        return backgroundAtlas[image];
    }

    internal sealed class BackgroundAtlasCache
    {
        private readonly ConditionalWeakTable<IReadOnlyList<BackgroundTile>, Entry> atlases = new();

        internal void Restore(FieldRenderer renderer)
        {
            if (!atlases.TryGetValue(renderer.field.Background, out Entry? entry) || !entry.Sources.AsSpan().SequenceEqual(renderer.backgroundSources) ||
                entry.PaletteOwners.Count != renderer.subtractivePaletteOwners.Count || !entry.PaletteOwners.All(pair => renderer.subtractivePaletteOwners.TryGetValue(pair.Key, out ushort clut) && clut == pair.Value))
            {
                return;
            }
            renderer.backgroundAtlas = entry.Regions;
            foreach (var pair in entry.SubtractiveImages)
            {
                renderer.subtractiveImages.TryAdd(pair.Key, pair.Value);
            }
        }

        internal void Store(FieldRenderer renderer)
        {
            // The decoded field cache owns the tile-list lifetime. Only the current
            // source images and palette selection need to survive a return crossing.
            atlases.AddOrUpdate(renderer.field.Background, new((PixelImage[])renderer.backgroundSources.Clone(), new(renderer.subtractivePaletteOwners), new(renderer.subtractiveImages), renderer.backgroundAtlas));
        }

        internal void Remove(IReadOnlyList<BackgroundTile> tiles)
        {
            atlases.Remove(tiles);
        }

        private sealed record Entry(PixelImage[] Sources, Dictionary<ushort, ushort> PaletteOwners, Dictionary<(PixelImage Image, FieldBackgroundIndexedSource? Source, ushort Clut), PixelImage> SubtractiveImages, Dictionary<PixelImage, BackgroundAtlasRegion> Regions);
    }
}
