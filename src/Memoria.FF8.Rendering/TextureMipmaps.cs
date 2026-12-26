using System.Numerics;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Rendering;

/// <summary>Authored levels below a static image. Attach once, before publishing the image to a renderer.</summary>
internal static class TextureMipmaps
{
    private static readonly ConditionalWeakTable<PixelImage, Chain> Chains = new();

    public static void Attach(PixelImage image, IReadOnlyList<PixelImage> levels)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentNullException.ThrowIfNull(levels);
        if (levels.Count == 0)
        {
            return;
        }

        int width = image.Width;
        int height = image.Height;
        if (levels.Count != BitOperations.Log2((uint)Math.Max(width, height)))
        {
            throw new ArgumentException("The mip chain must end at 1x1.", nameof(levels));
        }

        PixelImage[] copy = new PixelImage[levels.Count];
        long bytes = 0;
        for (int i = 0; i < copy.Length; i++)
        {
            width = Math.Max(1, width / 2);
            height = Math.Max(1, height / 2);
            PixelImage level = levels[i];
            if (level.Width != width || level.Height != height)
            {
                throw new ArgumentException($"Mip level {i + 1} must be {width}x{height}.", nameof(levels));
            }
            copy[i] = level;
            bytes += (long)width * height * 4;
        }
        Chains.Add(image, new Chain(Array.AsReadOnly(copy), bytes));
    }

    public static IReadOnlyList<PixelImage> Get(PixelImage image) => Chains.TryGetValue(image, out Chain? chain) ? chain.Levels : Array.Empty<PixelImage>();

    public static long RgbaBytes(PixelImage image) => (long)image.Width * image.Height * 4 + (Chains.TryGetValue(image, out Chain? chain) ? chain.Bytes : 0);

    private sealed record Chain(IReadOnlyList<PixelImage> Levels, long Bytes);
}
