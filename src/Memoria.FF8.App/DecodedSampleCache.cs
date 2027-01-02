using System.Diagnostics.CodeAnalysis;

namespace Memoria.FF8;

/// <summary>Presentation-thread PCM cache. Eviction releases the cache reference, never a playing voice.</summary>
internal sealed class DecodedSampleCache<TKey, TSample>(int byteLimit, Func<TSample, byte[]> pcm, IEqualityComparer<TKey>? comparer = null) where TKey : notnull
{
    private readonly Dictionary<TKey, TSample> samples = new(comparer);
    private readonly Queue<TKey> order = [];
    private int retainedBytes;

    internal bool TryGetValue(TKey key, [MaybeNullWhen(false)] out TSample sample)
    {
        return samples.TryGetValue(key, out sample);
    }

    internal TSample Store(TKey key, TSample sample)
    {
        // Two independent decoder queues can complete the same request before either is pumped.
        if (samples.TryGetValue(key, out TSample? existing))
        {
            return existing;
        }
        int size = pcm(sample).Length;
        if (size == 0 || size > byteLimit)
        {
            return sample;
        }
        while (retainedBytes > byteLimit - size)
        {
            TKey first = order.Dequeue();
            retainedBytes -= pcm(samples[first]).Length;
            samples.Remove(first);
        }
        samples.Add(key, sample);
        order.Enqueue(key);
        retainedBytes += size;
        return sample;
    }

    internal void Clear()
    {
        samples.Clear();
        order.Clear();
        retainedBytes = 0;
    }
}
