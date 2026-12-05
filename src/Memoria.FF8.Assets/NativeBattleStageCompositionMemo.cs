using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Reuses completed stage materials while the sampled native pixels and replacement agree.</summary>
public sealed class NativeBattleStageCompositionMemo
{
    private const long MaximumBytes = 96L * 1024 * 1024;
    private const int MaximumCompositions = 12;
    private readonly LinkedList<Composition> recent = new();
    private long retainedBytes;

    private sealed record Composition(PixelImage Original, NativeBattleTextureReplacement Replacement, NativeBattlePrimitiveTextureWindow Bounds, PixelImage Result)
    {
        internal long Bytes => 4L * (Original.Pixels.Length + (long)Result.Pixels.Length);
    }

    internal static bool Accepts(PixelImage original, int width, int height) => (long)width * height <= MaximumBytes / 4 - original.Pixels.Length;

    internal PixelImage? Find(PixelImage original, NativeBattleTextureReplacement replacement, NativeBattlePrimitiveTextureWindow bounds, NativeBattlePrimitiveTextureWindow covered)
    {
        for (LinkedListNode<Composition>? node = recent.Last; node is not null; node = node.Previous)
        {
            Composition entry = node.Value;
            if (entry.Replacement != replacement || entry.Bounds != bounds || !SameUncoveredPixels(entry.Original, original, covered))
            {
                continue;
            }
            recent.Remove(node);
            recent.AddLast(node);
            return entry.Result;
        }
        return null;
    }

    private static bool SameUncoveredPixels(PixelImage before, PixelImage after, NativeBattlePrimitiveTextureWindow covered)
    {
        if (ReferenceEquals(before, after))
        {
            return true;
        }
        // The large output only depends on the native pixels outside the replacement rectangle.
        int right = covered.X + covered.Width;
        int bottom = covered.Y + covered.Height;
        for (int row = 0; row < before.Height; row++)
        {
            int offset = row * before.Width;
            ReadOnlySpan<Rgba32> previous = before.Pixels.AsSpan(offset, before.Width);
            ReadOnlySpan<Rgba32> current = after.Pixels.AsSpan(offset, after.Width);
            bool same = row < covered.Y || row >= bottom ? previous.SequenceEqual(current) :
                previous[..covered.X].SequenceEqual(current[..covered.X]) && previous[right..].SequenceEqual(current[right..]);
            if (!same)
            {
                return false;
            }
        }
        return true;
    }

    internal void Remember(PixelImage original, NativeBattleTextureReplacement replacement, NativeBattlePrimitiveTextureWindow bounds, PixelImage result)
    {
        Composition composition = new(original, replacement, bounds, result);
        while (recent.Count >= MaximumCompositions || retainedBytes > MaximumBytes - composition.Bytes)
        {
            retainedBytes -= recent.First!.Value.Bytes;
            recent.RemoveFirst();
        }
        recent.AddLast(composition);
        retainedBytes += composition.Bytes;
    }

    public void Clear()
    {
        recent.Clear();
        retainedBytes = 0;
    }
}
