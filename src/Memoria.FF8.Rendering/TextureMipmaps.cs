using System.Numerics;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Rendering;

/// <summary>Levels below a static image. Attach once, before publishing the image to a renderer.</summary>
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

    internal static PixelImage Downsample(PixelImage source)
    {
        PixelImage result = new(Math.Max(1, source.Width / 2), Math.Max(1, source.Height / 2));
        double width = source.Width / (double)result.Width;
        double height = source.Height / (double)result.Height;
        for (int y = 0; y < result.Height; y++)
        {
            double top = y * height;
            double bottom = Math.Min((y + 1) * height, source.Height);
            for (int x = 0; x < result.Width; x++)
            {
                double left = x * width;
                double right = Math.Min((x + 1) * width, source.Width);
                Vector4 sum = default;
                for (int sy = (int)top; sy < Math.Ceiling(bottom); sy++)
                {
                    double vertical = Math.Min(sy + 1, bottom) - Math.Max(sy, top);
                    for (int sx = (int)left; sx < Math.Ceiling(right); sx++)
                    {
                        double horizontal = Math.Min(sx + 1, right) - Math.Max(sx, left);
                        sum += Premultiplied(source.Pixels[sy * source.Width + sx]) * (float)(horizontal * vertical);
                    }
                }
                if (sum.W > 0)
                {
                    result.Pixels[y * result.Width + x] = new(ToByte(sum.X / sum.W), ToByte(sum.Y / sum.W), ToByte(sum.Z / sum.W), ToByte(sum.W / (float)(width * height)));
                }
            }
        }
        return result;
    }

    internal static Vector4 Premultiplied(Rgba32 color) => new(color.R * color.A, color.G * color.A, color.B * color.A, color.A);

    internal static byte ToByte(float value) => (byte)Math.Clamp(value + 0.5f, 0, 255);

    private sealed record Chain(IReadOnlyList<PixelImage> Levels, long Bytes);
}
