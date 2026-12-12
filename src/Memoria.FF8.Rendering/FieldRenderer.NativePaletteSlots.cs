using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class FieldRenderer
{
    private readonly Dictionary<BackgroundTile, int> nativePaletteSelections = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<BackgroundTile, (long Generation, TextureValue Source, TextureValue? Replacement)> nativePaletteImages = new(ReferenceEqualityComparer.Instance);

    public NativeFieldPaletteSlots NativePaletteSlots { get; init; } = new();

    public TextureValue? ReadPresentedBackgroundTexture(BackgroundTile tile)
    {
        return nativePaletteImages.TryGetValue(tile, out var selected) ? selected.Replacement ?? selected.Source : tile.Texture?.Value;
    }

    public int? ReadNativePaletteSlot(BackgroundTile tile)
    {
        return nativePaletteSelections.TryGetValue(tile, out int slot) ? slot : null;
    }

    private PixelImage ResolveBackgroundImage(BackgroundTile tile)
    {
        return nativePaletteImages.TryGetValue(tile, out var selected) ? selected.Replacement?.Image ?? selected.Source.Image : tile.ResolvedImage;
    }

    private PixelImage SelectBackgroundImage(BackgroundTile tile, TextureValue source)
    {
        return nativePaletteSelections.TryGetValue(tile, out int slot) ? source.NativePaletteVariants?.Select(slot)?.Image ?? source.Image : source.Image;
    }

    private bool SelectNativePaletteImage(BackgroundTile tile)
    {
        if (tile.NativeTexturePage is not ushort page)
        {
            return false;
        }
        long generation = tile.Texture?.Generation ?? 0;
        if (nativePaletteImages.TryGetValue(tile, out var previous) && previous.Generation == generation)
        {
            return false;
        }
        if (!nativePaletteSelections.TryGetValue(tile, out int slot))
        {
            slot = NativePaletteSlots.Select(page, tile.PackedPalette, (page >> 5 & 3) == 2);
            nativePaletteSelections.Add(tile, slot);
        }
        TextureValue? source = tile.Texture?.Value;
        if (source is null)
        {
            return false;
        }
        PixelImage before = ResolveBackgroundImage(tile);
        TextureValue selected = source.NativePaletteVariants?.Select(slot) ?? source;
        nativePaletteImages[tile] = (generation, source, selected);
        return !ReferenceEquals(before, selected.Image);
    }
}
