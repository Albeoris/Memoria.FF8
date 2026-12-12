using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.GameUi;

internal sealed class PortraitArtworkTreatmentCache(Func<PixelImage, PixelImage, PixelImage>? bindDependencies = null)
{
    private ConditionalWeakTable<PixelImage, PixelImage> images = new();
    private long generation = -1;

    internal int ProcessingCount { get; private set; }

    internal void Invalidate(PixelImage original)
    {
        images.Remove(original);
    }

    internal PixelImage Read(PixelImage original, long publication)
    {
        if (generation != publication)
        {
            images = new();
            generation = publication;
        }
        return images.GetValue(original, image =>
        {
            ProcessingCount++;
            PixelImage treated = PortraitArtworkTreatment.Apply(image);
            return bindDependencies?.Invoke(treated, image) ?? treated;
        });
    }
}

internal static class PortraitArtworkTreatment
{
    internal static PixelImage Apply(PixelImage original)
    {
        int width = original.Width;
        int height = original.Height;
        bool[] outside = new bool[original.Pixels.Length];
        // Existing transparency is authored artwork, so infer paper only for an opaque source.
        if (original.Pixels.All(pixel => pixel.A == byte.MaxValue))
        {
            RemovePaper(original, outside);
        }
        PixelImage result = new(width, height);
        for (int y = 0; y < height; y++)
        {
            float vertical = (y + 0.5f) / height;
            float neck = Math.Clamp((0.98f - vertical) / 0.16f, 0, 1);
            for (int x = 0; x < width; x++)
            {
                int index = y * width + x;
                Rgba32 color = original.Pixels[index];
                float horizontal = (x + 0.5f) / width;
                float sides = Math.Clamp(Math.Min(horizontal, 1 - horizontal) / 0.08f, 0, 1);
                byte alpha = outside[index] ? (byte)0 : (byte)MathF.Round(color.A * sides * neck);
                result.Pixels[index] = new(color.R, color.G, color.B, alpha);
            }
        }
        return result;
    }

    private static void RemovePaper(PixelImage original, bool[] outside)
    {
        int width = original.Width;
        int height = original.Height;
        int[] pending = new int[outside.Length];
        int count = 0;
        int next = 0;
        void VisitPaper(int index)
        {
            if (outside[index])
            {
                return;
            }
            Rgba32 color = original.Pixels[index];
            int minimum = Math.Min(color.R, Math.Min(color.G, color.B));
            int maximum = Math.Max(color.R, Math.Max(color.G, color.B));
            if (minimum >= 248 && maximum - minimum <= 12)
            {
                outside[index] = true;
                pending[count++] = index;
            }
        }
        for (int x = 0; x < width; x++)
        {
            VisitPaper(x);
            VisitPaper((height - 1) * width + x);
        }
        for (int y = 0; y < height; y++)
        {
            VisitPaper(y * width);
            VisitPaper(y * width + width - 1);
        }
        while (next < count)
        {
            int current = pending[next++];
            int x = current % width;
            int y = current / width;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx;
                    int ny = y + dy;
                    if ((uint)nx < width && (uint)ny < height)
                    {
                        VisitPaper(ny * width + nx);
                    }
                }
            }
        }

        bool[] seen = new bool[outside.Length];
        int maximumSpeck = Math.Max(1, (int)MathF.Round(width * height * 0.0002f));
        for (int first = 0; first < outside.Length; first++)
        {
            if (outside[first] || seen[first])
            {
                continue;
            }
            count = 1;
            next = 0;
            pending[0] = first;
            seen[first] = true;
            bool pale = true;
            while (next < count)
            {
                int current = pending[next++];
                Rgba32 color = original.Pixels[current];
                int minimum = Math.Min(color.R, Math.Min(color.G, color.B));
                int maximum = Math.Max(color.R, Math.Max(color.G, color.B));
                pale &= minimum >= 180 && maximum - minimum <= 45;
                int x = current % width;
                int y = current / width;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx;
                        int ny = y + dy;
                        if ((uint)nx >= width || (uint)ny >= height)
                        {
                            continue;
                        }
                        int neighbor = ny * width + nx;
                        if (!outside[neighbor] && !seen[neighbor])
                        {
                            seen[neighbor] = true;
                            pending[count++] = neighbor;
                        }
                    }
                }
            }
            if (pale && count <= maximumSpeck)
            {
                for (int index = 0; index < count; index++)
                {
                    outside[pending[index]] = true;
                }
            }
        }
    }
}
