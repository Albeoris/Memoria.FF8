using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

internal static class Ff9BattleEffectTextures
{
    private const int Width = 1024;
    private const int Height = 512;
    private static readonly ConditionalWeakTable<Ff9BattleEffectMemory, Dictionary<(int Page, int Palette), PixelImage>> Pages = new();

    public static PixelImage Texture(this Ff9BattleEffectMemory memory, int page, int palette)
    {
        Dictionary<(int Page, int Palette), PixelImage> textures = Pages.GetOrCreateValue(memory);
        page &= 0x19F;
        int depth = page >> 7;
        if (depth == 3)
        {
            throw new InvalidDataException("Invalid battle effect texture depth.");
        }
        if (depth == 2)
        {
            palette = 0;
        }
        if (textures.TryGetValue((page, palette), out PixelImage? image))
        {
            return image;
        }

        int startX = (page & 15) * 64;
        int startY = (page & 16) * 16;
        int colors = (palette >> 6 & 511) * Width + (palette & 63) * 16;
        image = new PixelImage(256, 256);
        for (int y = 0; y < 256; y++)
        {
            ReadOnlySpan<short> line = memory.Row(startY + y);
            for (int x = 0; x < 256; x++)
            {
                int word = (ushort)line[(startX + (x >> (2 - depth))) & (Width - 1)];
                if (depth < 2)
                {
                    int entry = depth == 0 ? (word >> (x % 4 * 4)) & 15 : (word >> (x % 2 * 8)) & 255;
                    int index = colors + entry;
                    word = (ushort)memory.Row(index / Width & (Height - 1))[index % Width];
                }

                image.Pixels[y * 256 + x] = word == 0 ? default : new Rgba32(Channel(word), Channel(word >> 5), Channel(word >> 10), 255);
            }
        }

        textures.Add((page, palette), image);
        return image;

        static byte Channel(int value)
        {
            int bits = value & 31;
            return (byte)(bits * 8 + bits / 4);
        }
    }
}
