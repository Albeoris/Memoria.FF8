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
        PixelImage image = subtractive ? SubtractiveImage(tile) : ResolveBackgroundImage(tile);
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
        private const long MaximumPreparedBytes = 64L * 1024 * 1024;
        private readonly ConditionalWeakTable<IReadOnlyList<BackgroundTile>, Entry> atlases = new();

        internal static PreparedAtlas? Prepare(FieldAssets field)
        {
            if (field.Background.Count == 0)
            {
                return null;
            }
            Dictionary<ushort, ushort> palettes = [];
            foreach (BackgroundTile tile in field.Background)
            {
                if (UsesSubtractivePalette(tile) && tile.IndexedSource is { } source &&
                    !palettes.TryAdd(source.TexturePage, tile.PackedPalette) && palettes[source.TexturePage] != tile.PackedPalette)
                {
                    // This page's first visible primitive pass owns its palette.
                    return null;
                }
            }
            FieldRenderer renderer = new(field, Width, Height, allocateSoftwareFramebuffer: false);
            if (renderer.backgroundSources.Distinct<PixelImage>(ReferenceEqualityComparer.Instance).Sum(ImageBytes) > MaximumPreparedBytes)
            {
                return null;
            }
            var regions = BackgroundTextureAtlas.Build(renderer.BackgroundAtlasImages());
            PixelImage[] images = regions.Values.Select(region => region.Image)
                .Concat(field.Background.Where(tile => tile.PreparedColorLayer).Select(tile => renderer.ResolveBackgroundImage(tile)))
                .Distinct<PixelImage>(ReferenceEqualityComparer.Instance).ToArray();
            if (images.Sum(ImageBytes) > MaximumPreparedBytes)
            {
                return null;
            }
            return new(field.Background, new(renderer.backgroundSources, palettes, renderer.subtractiveImages, regions, StablePalettes: true), images);
        }

        private static long ImageBytes(PixelImage image) => (long)image.Width * image.Height * 4;

        internal bool Publish(PreparedAtlas prepared)
        {
            return atlases.TryAdd(prepared.Tiles, prepared.Atlas) ||
                atlases.TryGetValue(prepared.Tiles, out Entry? entry) && ReferenceEquals(entry, prepared.Atlas);
        }

        internal void Restore(FieldRenderer renderer)
        {
            if (!atlases.TryGetValue(renderer.field.Background, out Entry? entry) || !entry.Sources.AsSpan().SequenceEqual(renderer.backgroundSources) ||
                !entry.StablePalettes && entry.PaletteOwners.Count != renderer.subtractivePaletteOwners.Count ||
                !renderer.subtractivePaletteOwners.All(pair => entry.PaletteOwners.TryGetValue(pair.Key, out ushort clut) && clut == pair.Value))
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
            atlases.AddOrUpdate(renderer.field.Background, new((PixelImage[])renderer.backgroundSources.Clone(), new(renderer.subtractivePaletteOwners), new(renderer.subtractiveImages), renderer.backgroundAtlas, StablePalettes: false));
        }

        internal void Remove(IReadOnlyList<BackgroundTile> tiles)
        {
            atlases.Remove(tiles);
        }

        internal sealed record PreparedAtlas(IReadOnlyList<BackgroundTile> Tiles, Entry Atlas, IReadOnlyList<PixelImage> Images);

        internal sealed record Entry(PixelImage[] Sources, Dictionary<ushort, ushort> PaletteOwners, Dictionary<(PixelImage Image, FieldBackgroundIndexedSource? Source, ushort Clut), PixelImage> SubtractiveImages, Dictionary<PixelImage, BackgroundAtlasRegion> Regions, bool StablePalettes);
    }
}
