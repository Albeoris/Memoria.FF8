using System.Numerics;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Rendering;

/// <summary>Conservatively selects MAP origins in file order. Exact culling and palette order belong to the caller.</summary>
internal sealed class FieldBackgroundIndex
{
    private const int TileBucketShift = 4;
    private readonly Layer[] layers;
    private readonly ulong[] selected;
    private readonly ulong[] horizontal;
    private readonly ulong[] vertical;
    private readonly List<int> candidates = [];

    public FieldBackgroundIndex(IReadOnlyList<BackgroundTile> tiles)
    {
        layers = tiles.Select((tile, index) => (tile, index)).GroupBy(item => item.tile.Layer)
            .Select(group => new Layer(group.Key, BuildAxis(group, horizontal: true), BuildAxis(group, horizontal: false))).ToArray();
        selected = new ulong[(tiles.Count + 63) / 64];
        horizontal = new ulong[selected.Length];
        vertical = new ulong[selected.Length];
    }

    public List<int> Find(IReadOnlyDictionary<int, Vector2> offsets, float left, float right, float top, float bottom, Vector2 jitter)
    {
        Array.Clear(selected);
        foreach (Layer layer in layers)
        {
            Vector2 scroll = offsets.GetValueOrDefault(layer.Id);
            Array.Clear(horizontal);
            Array.Clear(vertical);
            AddMatchingBuckets(layer.X, left - scroll.X + jitter.X, right - scroll.X + jitter.X, horizontal);
            AddMatchingBuckets(layer.Y, top - scroll.Y + jitter.Y, bottom - scroll.Y + jitter.Y, vertical);
            for (int word = 0; word < selected.Length; word++)
            {
                selected[word] |= horizontal[word] & vertical[word];
            }
        }
        candidates.Clear();
        for (int word = 0; word < selected.Length; word++)
        {
            ulong bits = selected[word];
            while (bits != 0)
            {
                int index = word * 64 + BitOperations.TrailingZeroCount(bits);
                candidates.Add(index);
                bits &= bits - 1;
            }
        }
        return candidates;
    }

    private static Bucket[] BuildAxis(IEnumerable<(BackgroundTile Tile, int Index)> tiles, bool horizontal)
    {
        return tiles.GroupBy(item => (horizontal ? item.Tile.X : item.Tile.Y) >> TileBucketShift).OrderBy(bucket => bucket.Key)
            .Select(bucket => new Bucket(bucket.Key, bucket.GroupBy(item => item.Index / 64).Select(word =>
            {
                ulong bits = 0;
                foreach (var item in word)
                {
                    bits |= 1UL << (item.Index % 64);
                }
                return new Word(word.Key, bits);
            }).ToArray())).ToArray();
    }

    private static void AddMatchingBuckets(Bucket[] buckets, float low, float high, ulong[] result)
    {
        // Round outward with room for the order of the original float additions.
        // Fall back to the full axis for values outside exact signed subpixel arithmetic.
        bool bounded = float.IsFinite(low) && float.IsFinite(high) && Math.Abs(low) < (1 << 22) && Math.Abs(high) < (1 << 22);
        int first = bounded ? (int)MathF.Floor(low - 1) >> TileBucketShift : int.MinValue;
        int last = bounded ? (int)MathF.Ceiling(high + 1) >> TileBucketShift : int.MaxValue;
        for (int index = LowerBound(buckets, first); index < buckets.Length && buckets[index].Position <= last; index++)
        {
            foreach (Word word in buckets[index].Words)
            {
                result[word.Index] |= word.Bits;
            }
        }
    }

    private static int LowerBound(Bucket[] buckets, int value)
    {
        int low = 0;
        int high = buckets.Length;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (buckets[middle].Position < value)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        return low;
    }

    private sealed record Layer(int Id, Bucket[] X, Bucket[] Y);
    private readonly record struct Bucket(int Position, Word[] Words);
    private readonly record struct Word(int Index, ulong Bits);
}
