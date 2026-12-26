using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

internal sealed class UnityTextureCache
{
    private readonly Dictionary<UnityTexture2D, PixelImage> images = new(ReferenceEqualityComparer.Instance);

    public void Clear()
    {
        images.Clear();
    }

    public PixelImage Get(UnityTexture2D texture)
    {
        if (!images.TryGetValue(texture, out PixelImage? image))
        {
            images.Add(texture, image = Decode(texture));
        }
        return image;
    }

    public static PixelImage Decode(UnityTexture2D texture)
    {
        PixelImage image = DecodeLevel(texture, 0);
        if (texture.MipCount > 1)
        {
            PixelImage[] levels = new PixelImage[texture.MipCount - 1];
            for (int level = 1; level < texture.MipCount; level++)
            {
                levels[level - 1] = DecodeLevel(texture, level);
            }
            TextureMipmaps.Attach(image, levels);
        }
        return image;
    }

    private static PixelImage DecodeLevel(UnityTexture2D texture, int level)
    {
        PixelImage image = new(Math.Max(1, texture.Width >> level), Math.Max(1, texture.Height >> level));
        texture.DecodeRgba32(MemoryMarshal.AsBytes(image.Pixels.AsSpan()), level);
        return image;
    }
}
