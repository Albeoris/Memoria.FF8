using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Retains one immutable decoded image per live registration descriptor, dependent on its sampled VRAM words.</summary>
internal sealed class NativeFieldRegisteredTextureReader
{
    private readonly ConditionalWeakTable<NativeFieldRegisteredTexture, DecodedTexture> decoded = new();

    public PixelImage Read(NativeFieldRegisteredTexture texture, NativeBattleEffectTextureState textures)
    {
        if (texture.Mode > 2 || texture.WidthWords <= 0 || texture.Height <= 0)
        {
            throw new InvalidDataException("Native registered texture has an invalid pixel depth or rectangle.");
        }
        return decoded.GetValue(texture, static _ => new()).Read(texture, textures);
    }

    private sealed class DecodedTexture
    {
        private readonly ulong[] paletteEntries = new ulong[4];
        private NativeBattleVramReadSource source;
        private PixelImage? image;

        public PixelImage Read(NativeFieldRegisteredTexture texture, NativeBattleEffectTextureState textures)
        {
            lock (this)
            {
                NativeBattleVramReadSource current = textures.VramReadSource;
                if (image is not null && Matches(texture, source, current, paletteEntries))
                {
                    source = current;
                    return image;
                }
                image = null;
                Array.Clear(paletteEntries);
                PixelImage next = Decode(texture, textures, paletteEntries);
                source = current;
                image = next;
                return next;
            }
        }
    }

    private static bool Matches(NativeFieldRegisteredTexture texture, NativeBattleVramReadSource previous, NativeBattleVramReadSource current, ulong[] paletteEntries)
    {
        for (int row = 0; row < texture.Height; row++)
        {
            int offset = 2 * ((texture.Y + row) * 1024 + texture.X);
            if (!previous.HasSameSpan(current, offset, texture.WidthWords * 2))
            {
                return false;
            }
        }
        int colors = texture.Mode switch { 0 => 16, 1 => 256, _ => 0 };
        // Unused palette entries need not exist in the native row; only indices present in these texels are read.
        for (int index = 0; index < colors; index++)
        {
            if ((paletteEntries[index >> 6] & (1UL << (index & 63))) != 0 && !previous.HasSameSpan(current, 2 * (texture.PaletteY * 1024 + texture.PaletteX + index), 2))
            {
                return false;
            }
        }
        return true;
    }

    private static PixelImage Decode(NativeFieldRegisteredTexture texture, NativeBattleEffectTextureState textures, ulong[] paletteEntries)
    {
        int shift = 2 - texture.Mode;
        PixelImage image = new(texture.WidthWords << shift, texture.Height);
        for (int y = 0; y < image.Height; y++)
        {
            for (int x = 0; x < image.Width; x++)
            {
                ushort packed = Word(texture.X + (x >> shift), texture.Y + y);
                ushort color = packed;
                if (texture.Mode < 2)
                {
                    int index = texture.Mode == 0 ? (packed >> ((x & 3) * 4)) & 15 : (packed >> ((x & 1) * 8)) & 255;
                    paletteEntries[index >> 6] |= 1UL << (index & 63);
                    color = Word(texture.PaletteX + index, texture.PaletteY);
                }
                image[x, y] = Rgba32.FromPsxBgr555(color);
            }
        }
        return image;

        ushort Word(int x, int y)
        {
            if (x is < 0 or >= 1024 || y is < 0 or >= 512)
            {
                throw new InvalidDataException("Native registered texture sampling leaves shared VRAM.");
            }
            return textures.ReadVramWord(x, y);
        }
    }
}
