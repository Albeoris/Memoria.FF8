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
        Rgba32[] pixels = MemoryMarshal.Cast<byte, Rgba32>(texture.DecodeRgba32().AsSpan()).ToArray();
        return new PixelImage(texture.Width, texture.Height, pixels);
    }
}
