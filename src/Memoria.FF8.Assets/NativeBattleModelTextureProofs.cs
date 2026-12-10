using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Exact model texture comparisons shared by draws using the same retained words and live palette publication.</summary>
public sealed class NativeBattleModelTextureProofs
{
    private const int MaximumProofsPerPublication = 64;
    private readonly ConditionalWeakTable<object, Dictionary<Key, Result>> publications = new();

    private readonly record struct Key(int Page, int Clut, NativeBattlePrimitiveTextureWindow RetainedBounds, ImmutableArray<byte> RetainedWords, NativeBattlePrimitiveTextureWindow ModelBounds,
        int WordWidth, ImmutableArray<byte> ModelWords, ImmutableArray<byte> ModelPalette, bool RequiresCompleteMaterialWords);

    internal enum Result
    {
        PaletteMismatch,
        MaterialMismatch,
        CheckRegion,
        AllWordsMatch
    }

    internal Result Check(NativeBattleEffectTextureState state, ushort page, ushort clut, NativeBattlePcTextureWindowPixels pixels, NativeBattleTextureReplacement replacement)
    {
        var key = new Key(page & 0x19F, clut & 0x7FFF, new(pixels.X, pixels.Y, pixels.Width, pixels.Height), pixels.Data,
            new(replacement.U, replacement.V, replacement.Width, replacement.Height), replacement.WordWidth, replacement.PixelWords, replacement.PaletteWords, replacement.RequiresCompleteMaterialWords);
        Dictionary<Key, Result> proofs = publications.GetValue(state.VramPublicationIdentity, static _ => []);
        if (!proofs.TryGetValue(key, out Result result))
        {
            int depth = (page >> 7) & 3;
            result = !NativeBattleEffectTextureReader.MatchesModelPalette(state, depth, clut, replacement) ? Result.PaletteMismatch :
                WholeRegionMatches(page, depth, pixels, replacement) ? Result.AllWordsMatch : replacement.RequiresCompleteMaterialWords ? Result.MaterialMismatch : Result.CheckRegion;
            if (proofs.Count < MaximumProofsPerPublication)
            {
                proofs.Add(key, result);
            }
        }
        return result;
    }

    public void Clear() => publications.Clear();

    private static bool WholeRegionMatches(ushort page, int depth, NativeBattlePcTextureWindowPixels pixels, NativeBattleTextureReplacement replacement)
    {
        int pixelsPerWord = 4 >> depth;
        if (pixelsPerWord == 0 || replacement.U < 0 || replacement.V < 0 || replacement.Width <= 0 || replacement.Width > 256 - replacement.U ||
            replacement.Height <= 0 || replacement.Height > 256 - replacement.V || replacement.U % pixelsPerWord != 0 ||
            replacement.Width != (long)replacement.WordWidth * pixelsPerWord)
        {
            return false;
        }
        int x = (page & 15) * 64 + replacement.U / pixelsPerWord - pixels.X;
        int y = (page & 16) * 16 + replacement.V - pixels.Y;
        int wordWidth = replacement.WordWidth;
        int height = replacement.Height;
        ReadOnlySpan<byte> actual = pixels.Data.AsSpan();
        ReadOnlySpan<byte> expected = replacement.PixelWords.AsSpan();
        if (pixels.Width < wordWidth || pixels.Height < height || x < 0 || x > pixels.Width - wordWidth || y < 0 || y > pixels.Height - height ||
            ((long)y + height - 1) * pixels.Width + x + wordWidth > actual.Length / 2 || expected.Length != 2 * wordWidth * height)
        {
            return false;
        }
        int rowBytes = 2 * wordWidth;
        int nativeOffset = 2 * (y * pixels.Width + x);
        for (int row = 0, expectedOffset = 0; row < height; row++, nativeOffset += 2 * pixels.Width, expectedOffset += rowBytes)
        {
            if (!actual.Slice(nativeOffset, rowBytes).SequenceEqual(expected.Slice(expectedOffset, rowBytes)))
            {
                return false;
            }
        }
        return true;
    }
}
