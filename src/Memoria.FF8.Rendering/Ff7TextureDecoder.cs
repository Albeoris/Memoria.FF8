using System.Buffers.Binary;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;

namespace Memoria.FF8.Rendering;

public static class Ff7TextureDecoder
{
    public static PixelImage Decode(PcTexture texture, bool useColorKey = false, int? paletteOverride = null)
    {
        return Decode(texture, useColorKey, paletteOverride, default);
    }

    internal static PixelImage Decode(PcTexture texture, bool useColorKey, int? paletteOverride, IReadOnlyList<uint>? replacementPalette)
    {
        PcTextureRenderInfo renderInfo = texture.RenderInfo;
        int palette = paletteOverride ?? checked((int)renderInfo.PaletteIndex);
        if (texture.GetExternalImage(palette) is { } external)
        {
            return DecodeExternal(external);
        }
        if (renderInfo.UsePaletteColorKey != 0)
        {
            throw new NotSupportedException("FF7 TEX per-palette color keys require their original selected-palette contract.");
        }
        if (texture.BytesPerPixel is not (1 or 4) || texture.BytesPerPixel == 1 && texture.Palettes.Count == 0)
        {
            throw new NotSupportedException("FF7 model texture requires the admitted indexed8 or BGRA32 profile.");
        }
        if (texture.BytesPerPixel == 1 && (renderInfo.UsePalette == 0 || renderInfo.BitsPerIndex != 8 || (uint)palette >= texture.Palettes.Count))
        {
            throw new NotSupportedException("FF7 indexed texture has an unsupported selected-palette or index-width contract.");
        }

        PixelImage image = new(texture.Width, texture.Height);
        ReadOnlySpan<byte> bytes = texture.Pixels.Span;
        if (texture.BytesPerPixel == 1)
        {
            IReadOnlyList<uint> source = replacementPalette ?? texture.Palettes[palette];
            bool keyed = useColorKey && renderInfo.ColorKey != 0;
            for (int i = 0; i < image.Pixels.Length; i++)
            {
                byte index = bytes[i];
                uint color = source[index];
                image.Pixels[i] = keyed && index == 0 ? default : ToRgba(color);
            }
        }
        else
        {
            for (int i = 0; i < image.Pixels.Length; i++)
            {
                image.Pixels[i] = ToRgba(BinaryPrimitives.ReadUInt32LittleEndian(bytes[(i * 4)..]));
            }
        }
        return image;
    }

    public static PixelImage DecodeExternal(PcTextureImage external)
    {
        if (external.Width < 1 || external.Height < 1 || (long)external.Width * external.Height != external.Argb.Length)
        {
            throw new InvalidDataException("Invalid FFVII replacement texture dimensions.");
        }
        PixelImage image = new(external.Width, external.Height);
        ReadOnlySpan<uint> pixels = external.Argb.Span;
        for (int i = 0; i < pixels.Length; i++)
        {
            image.Pixels[i] = ToRgba(pixels[i]);
        }
        return image;
    }

    private static Rgba32 ToRgba(uint color)
    {
        return new((byte)(color >> 16), (byte)(color >> 8), (byte)color, (byte)(color >> 24));
    }
}
