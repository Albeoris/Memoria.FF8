using Memoria.FF8.Rendering;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    public PreparedFieldTextures? PrepareTexturePublication(IReadOnlyDictionary<TextureKey, TextureValue> changed) => renderer?.PrepareTexturePublication(changed);
    public IReadOnlyList<TextureSourceSnapshot> BindPresentedFieldTextureSources(IEnumerable<TextureSourceSnapshot> sources)
    {
        FieldAssets? current = presentationField ?? Field;
        return renderer is null || current is null ? sources.ToArray() : BindPresentedFieldTextureSources(renderer, current, sources);
    }

    internal static IReadOnlyList<TextureSourceSnapshot> BindPresentedFieldTextureSources(FieldRenderer renderer, FieldAssets current, IEnumerable<TextureSourceSnapshot> sources)
    {
        Dictionary<TextureKey, (int Slot, TextureValue Value)> selected = [];
        foreach (BackgroundTile tile in current.Background)
        {
            if (tile.Texture?.TextureKey is { } key && renderer.ReadNativePaletteSlot(tile) is int slot && renderer.ReadPresentedBackgroundTexture(tile) is { } value)
            {
                selected[key] = (slot, value);
            }
        }
        return sources.Select(source => selected.TryGetValue(source.Context.Key, out var selection) ? source with
        {
            Context = source.Context.WithNativePaletteSlot(selection.Slot),
            Resolved = selection.Value,
            InstalledOriginal = source.InstalledOriginal?.SelectNativePalette(selection.Slot)
        } : source).ToArray();
    }
}
