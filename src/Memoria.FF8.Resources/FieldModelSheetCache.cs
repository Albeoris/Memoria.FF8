using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Resources;

/// <summary>Shares prepared model materials across native texture registrations within one resource source.</summary>
public sealed class FieldModelSheetCache<TKey> where TKey : notnull
{
    private const long Budget = 64L * 1024 * 1024;
    private sealed record Entry(TKey Key, TextureReplacement Replacement, long Bytes);
    private readonly Dictionary<TKey, LinkedListNode<Entry>> entries = [];
    private readonly LinkedList<Entry> recency = [];
    private long retainedBytes;

    public TextureReplacement Read(TKey key, Func<TextureReplacement> prepare)
    {
        lock (entries)
        {
            if (entries.TryGetValue(key, out LinkedListNode<Entry>? cached))
            {
                recency.Remove(cached);
                recency.AddFirst(cached);
                return cached.Value.Replacement;
            }

            TextureReplacement replacement = prepare();
            IEnumerable<PixelImage> images = new[] { replacement.Image }.Concat(replacement.MipLevels ?? []);
            if (replacement.Variants is { } variants)
            {
                images = images.Concat(variants.Values);
            }
            // Charge possible output and borrowed atlases without forcing deferred material crops.
            long bytes = TextureImageMemory.EstimateBytes(images);
            if (bytes > Budget)
            {
                return replacement;
            }
            while (retainedBytes + bytes > Budget && recency.Last is { } oldest)
            {
                recency.RemoveLast();
                entries.Remove(oldest.Value.Key);
                retainedBytes -= oldest.Value.Bytes;
            }
            entries.Add(key, recency.AddFirst(new Entry(key, replacement, bytes)));
            retainedBytes += bytes;
            return replacement;
        }
    }

    public void Clear()
    {
        lock (entries)
        {
            entries.Clear();
            recency.Clear();
            retainedBytes = 0;
        }
    }
}
