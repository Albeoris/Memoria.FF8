using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

internal static class Ff9BattleEffectTextures
{
    private static readonly ConditionalWeakTable<Ff9BattleEffectMemory, Dictionary<(int Page, int Palette), PixelImage>> Pages = new();

    public static PixelImage Texture(this Ff9BattleEffectMemory memory, int page, int palette)
    {
        Dictionary<(int Page, int Palette), PixelImage> textures = Pages.GetOrCreateValue(memory);
        page &= 0x19F;
        int depth = page >> 7;
        if (depth == 2)
        {
            palette = 0;
        }
        if (textures.TryGetValue((page, palette), out PixelImage? image))
        {
            return image;
        }

        image = new PixelImage(PsxTexturePage.Size, PsxTexturePage.Size);
        PsxTexturePage.DecodeRgba32(memory, page, palette, MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
        textures.Add((page, palette), image);
        return image;
    }
}
