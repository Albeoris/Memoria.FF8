using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

internal sealed class Ff7ModelTextureCache
{
    internal const int MaximumAnimatedVariantsPerTexture = 8;
    private const int PaletteSize = 16;
    private readonly ConditionalWeakTable<PcTexture, TextureImages> images = new();

    public PixelImage Get(PcTexture texture, int textureIndex, ImmutableDictionary<int, uint>? actorPalette, bool useColorKey = false)
    {
        Span<uint> colors = stackalloc uint[PaletteSize];
        ushort changed = 0;
        if (actorPalette is not null)
        {
            int start = textureIndex * PaletteSize;
            int end = start + PaletteSize;
            foreach ((int index, uint color) in actorPalette)
            {
                if (index >= start && index < end)
                {
                    int entry = index - start;
                    colors[entry] = color;
                    changed |= (ushort)(1 << entry);
                }
            }
        }

        TextureImages owner = images.GetValue(texture, static _ => new TextureImages());
        if (changed == 0)
        {
            if (useColorKey)
            {
                return owner.Keyed ??= Ff7TextureDecoder.Decode(texture, useColorKey: true);
            }
            return owner.Unkeyed ??= Ff7TextureDecoder.Decode(texture);
        }
        if (texture.BytesPerPixel != 1 || texture.Palettes.Count != 1 || texture.Palettes[0].Count != PaletteSize)
        {
            throw new NotSupportedException("FFVII battle palette animation requires the original indexed texture profile.");
        }
        IReadOnlyList<uint> original = texture.Palettes[0];
        for (int entry = 0; entry < PaletteSize; entry++)
        {
            if ((changed & (1 << entry)) == 0)
            {
                colors[entry] = original[entry];
            }
        }

        // An animated palette always selects the TEX's sole CLUT. The immutable TEX
        // owner includes the selection in its header, and the window comes from the slot.
        List<AnimatedVariant> variants = owner.Variants ??= new(MaximumAnimatedVariantsPerTexture);
        for (int i = 0; i < variants.Count; i++)
        {
            AnimatedVariant variant = variants[i];
            if (variant.TextureIndex == textureIndex && variant.UseColorKey == useColorKey && colors.SequenceEqual(variant.Colors))
            {
                if (i != 0)
                {
                    variants.RemoveAt(i);
                    variants.Insert(0, variant);
                }
                return variant.Image;
            }
        }

        uint[] retainedColors = colors.ToArray();
        PixelImage image = Ff7TextureDecoder.Decode(texture, useColorKey, null, retainedColors);
        if (variants.Count == MaximumAnimatedVariantsPerTexture)
        {
            variants.RemoveAt(variants.Count - 1);
        }
        variants.Insert(0, new AnimatedVariant(textureIndex, useColorKey, retainedColors, image));
        return image;
    }

    private sealed class TextureImages
    {
        public PixelImage? Unkeyed;
        public PixelImage? Keyed;
        public List<AnimatedVariant>? Variants;
    }

    private readonly record struct AnimatedVariant(int TextureIndex, bool UseColorKey, uint[] Colors, PixelImage Image);
}
