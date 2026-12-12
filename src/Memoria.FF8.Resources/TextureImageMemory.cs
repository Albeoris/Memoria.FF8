using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Resources;

/// <summary>Accounts for deferred image factories without extending their borrowed source lifetime.</summary>
public static class TextureImageMemory
{
    private static readonly ConditionalWeakTable<PixelImage, WeakReference<PixelImage>[]> DeferredSources = new();

    public static PixelImage RegisterDeferredSources(PixelImage image, params PixelImage?[] sources)
    {
        WeakReference<PixelImage>[] dependencies = sources.OfType<PixelImage>().Where(source => !ReferenceEquals(source, image)).Distinct<PixelImage>(ReferenceEqualityComparer.Instance).Select(source => new WeakReference<PixelImage>(source)).ToArray();
        DeferredSources.Add(image, dependencies);
        return image;
    }

    /// <summary>Conservatively charges potential RGBA output plus still-borrowed factory backings once per identity.</summary>
    public static long EstimateBytes(IEnumerable<PixelImage> images)
    {
        HashSet<PixelImage> seen = new(ReferenceEqualityComparer.Instance);
        Stack<PixelImage> pending = new(images);
        long bytes = 0;
        while (pending.TryPop(out PixelImage? image))
        {
            if (!seen.Add(image))
            {
                continue;
            }
            bytes = checked(bytes + (long)image.Width * image.Height * 4);
            if (!image.HasExposedPixels && DeferredSources.TryGetValue(image, out WeakReference<PixelImage>[]? dependencies))
            {
                foreach (WeakReference<PixelImage> dependency in dependencies)
                {
                    if (dependency.TryGetTarget(out PixelImage? source))
                    {
                        pending.Push(source);
                    }
                }
            }
        }
        return bytes;
    }
}
