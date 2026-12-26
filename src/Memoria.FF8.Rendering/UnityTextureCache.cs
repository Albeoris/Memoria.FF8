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
        PixelImage image = new(texture.Width, texture.Height);
        texture.DecodeRgba32(MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
        return image;
    }
}
