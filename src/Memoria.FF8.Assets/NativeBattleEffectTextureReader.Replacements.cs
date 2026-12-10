using System.Buffers.Binary;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static partial class NativeBattleEffectTextureReader
{
    public static bool HasModelReplacementCandidate(ushort page, ushort clut, int u, int v, int width, int height, IReadOnlyList<NativeBattleTextureReplacement> replacements, string? textureSourceOwner = null)
    {
        return replacements.Any(replacement => IsModelReplacementCandidate(replacement, page, clut, u, v, width, height, textureSourceOwner));
    }

    public static bool HasSameModelReplacementCandidates(ushort page, ushort clut, int u, int v, int width, int height, IReadOnlyList<NativeBattleTextureReplacement>? previous, IReadOnlyList<NativeBattleTextureReplacement>? current, string? textureSourceOwner)
    {
        int previousIndex = 0;
        int currentIndex = 0;
        while (true)
        {
            NativeBattleTextureReplacement? before = NextCandidate(previous, ref previousIndex);
            NativeBattleTextureReplacement? after = NextCandidate(current, ref currentIndex);
            if (before != after)
            {
                return false;
            }
            if (before is null)
            {
                return true;
            }
        }

        NativeBattleTextureReplacement? NextCandidate(IReadOnlyList<NativeBattleTextureReplacement>? items, ref int index)
        {
            while (items is not null && index < items.Count)
            {
                NativeBattleTextureReplacement replacement = items[index++];
                if (IsModelReplacementCandidate(replacement, page, clut, u, v, width, height, textureSourceOwner))
                {
                    return replacement;
                }
            }
            return null;
        }
    }

    private static bool IsModelReplacementCandidate(NativeBattleTextureReplacement replacement, ushort page, ushort clut, int u, int v, int width, int height, string? textureSourceOwner)
    {
        return (page & 0x19F) == (replacement.Page & 0x19F)
            && (replacement.SourceOwner is not null ? string.Equals(textureSourceOwner, replacement.SourceOwner, StringComparison.Ordinal) : (clut & 0x7FFF) == (replacement.Clut & 0x7FFF))
            && Math.Max(u, replacement.U) < Math.Min(u + width, replacement.U + replacement.Width)
            && Math.Max(v, replacement.V) < Math.Min(v + height, replacement.V + replacement.Height);
    }

    public static NativeBattleSamplerTexture? TrySelectModelBinding(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, IReadOnlyList<NativeBattleTextureReplacement> replacements, string? textureSourceOwner = null, NativeBattlePrimitiveTextureWindow? coverage = null)
    {
        return TrySelectModelBinding(state, page, clut, u, v, width, height, retainedPixels, replacements, textureSourceOwner, coverage, null);
    }

    public static NativeBattleSamplerTexture? TrySelectModelBinding(NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, IReadOnlyList<NativeBattleTextureReplacement> replacements, string? textureSourceOwner, NativeBattlePrimitiveTextureWindow? coverage, NativeBattleModelTextureProofs? proofs)
    {
        NativeBattlePrimitiveTextureWindow sampled = coverage ?? new(u, v, width, height);
        NativeBattleTextureReplacement? selected = null;
        foreach (NativeBattleTextureReplacement replacement in replacements)
        {
            if (!IsModelReplacementCandidate(replacement, page, clut, sampled.X, sampled.Y, sampled.Width, sampled.Height, textureSourceOwner))
            {
                continue;
            }

            int left = Math.Max(sampled.X, replacement.U);
            int top = Math.Max(sampled.Y, replacement.V);
            int right = Math.Min(sampled.X + sampled.Width, replacement.U + replacement.Width);
            int bottom = Math.Min(sampled.Y + sampled.Height, replacement.V + replacement.Height);
            if (replacement.SourceOwner is null && !MatchesModelReplacement(state, page, clut, retainedPixels, replacement, left, top, right, bottom, proofs))
            {
                continue;
            }

            bool containsDraw = left == sampled.X && top == sampled.Y && right == sampled.X + sampled.Width && bottom == sampled.Y + sampled.Height;
            if (!containsDraw || selected is not null)
            {
                return null;
            }
            selected = replacement;
        }
        if (selected is not { NativeBattleSampling: { } sampling })
        {
            return null;
        }
        return NativeBattleSamplerTexture.Select(sampling, selected.LogicalImageWidth, selected.LogicalImageHeight, u - selected.U + selected.ImageSourceX, v - selected.V + selected.ImageSourceY, width, height);
    }

    /// <summary>Finds the single overlay whose original texel grid will also be the composed point-sampled grid.</summary>
    public static NativeBattleTextureReplacement? TrySelectPointModelReplacement(NativeBattleEffectTextureState state, ushort page, ushort clut, NativeBattlePrimitiveTextureWindow window, NativeBattlePcTextureWindowPixels? retainedPixels, IReadOnlyList<NativeBattleTextureReplacement> candidates, string? textureSourceOwner)
    {
        NativeBattleTextureReplacement? selected = null;
        foreach (NativeBattleTextureReplacement replacement in candidates)
        {
            if (!IsModelReplacementCandidate(replacement, page, clut, window.X, window.Y, window.Width, window.Height, textureSourceOwner))
            {
                continue;
            }
            int left = Math.Max(window.X, replacement.U);
            int top = Math.Max(window.Y, replacement.V);
            int right = Math.Min(window.X + window.Width, replacement.U + replacement.Width);
            int bottom = Math.Min(window.Y + window.Height, replacement.V + replacement.Height);
            if (replacement.SourceOwner is null && !MatchesModelReplacement(state, page, clut, retainedPixels, replacement, left, top, right, bottom))
            {
                continue;
            }
            if (selected is not null || replacement.LogicalImageWidth <= 0 || replacement.LogicalImageHeight <= 0 || replacement.ImageSourceX < 0 || replacement.ImageSourceY < 0 ||
                replacement.ImageSourceX + replacement.Width > replacement.LogicalImageWidth || replacement.ImageSourceY + replacement.Height > replacement.LogicalImageHeight ||
                replacement.Image.Width < replacement.LogicalImageWidth || replacement.Image.Height < replacement.LogicalImageHeight ||
                replacement.Image.Width % replacement.LogicalImageWidth != 0 || replacement.Image.Height % replacement.LogicalImageHeight != 0)
            {
                return null;
            }
            selected = replacement;
        }
        return selected;
    }

    public static PixelImage ApplyModelReplacements(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, NativeBattlePcTextureWindowPixels? retainedPixels, IReadOnlyList<NativeBattleTextureReplacement> replacements, string? textureSourceOwner = null)
    {
        return ApplyModelReplacements(original, state, page, clut, u, v, retainedPixels, replacements, textureSourceOwner, null);
    }

    public static PixelImage ApplyModelReplacements(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, NativeBattlePcTextureWindowPixels? retainedPixels, IReadOnlyList<NativeBattleTextureReplacement> replacements, string? textureSourceOwner, NativeBattleStageCompositionMemo? stageMemo)
    {
        List<(NativeBattleTextureReplacement Replacement, int Left, int Top, int Right, int Bottom)> selected = [];
        int densityWidth = 1;
        int densityLogicalWidth = 1;
        int densityHeight = 1;
        int densityLogicalHeight = 1;
        foreach (NativeBattleTextureReplacement replacement in replacements)
        {
            bool sourcePage = replacement.SourceOwner is not null;
            if (!IsModelReplacementCandidate(replacement, page, clut, u, v, original.Width, original.Height, textureSourceOwner))
            {
                continue;
            }
            int left = Math.Max(u, replacement.U);
            int top = Math.Max(v, replacement.V);
            int right = Math.Min(u + original.Width, replacement.U + replacement.Width);
            int bottom = Math.Min(v + original.Height, replacement.V + replacement.Height);
            if (left >= right || top >= bottom || !sourcePage && !MatchesModelReplacement(state, page, clut, retainedPixels, replacement, left, top, right, bottom))
            {
                continue;
            }
            if (replacement.LogicalImageWidth <= 0 || replacement.LogicalImageHeight <= 0 || replacement.ImageSourceX < 0 || replacement.ImageSourceY < 0 || replacement.ImageSourceX + replacement.Width > replacement.LogicalImageWidth || replacement.ImageSourceY + replacement.Height > replacement.LogicalImageHeight)
            {
                throw new InvalidDataException("Native replacement image source leaves its original logical material canvas.");
            }
            if ((long)replacement.Image.Width * densityLogicalWidth > (long)densityWidth * replacement.LogicalImageWidth)
            {
                densityWidth = replacement.Image.Width;
                densityLogicalWidth = replacement.LogicalImageWidth;
            }
            if ((long)replacement.Image.Height * densityLogicalHeight > (long)densityHeight * replacement.LogicalImageHeight)
            {
                densityHeight = replacement.Image.Height;
                densityLogicalHeight = replacement.LogicalImageHeight;
            }
            selected.Add((replacement, left, top, right, bottom));
        }
        if (selected.Count == 0)
        {
            return original;
        }
        var first = selected[0];
        NativeBattleTextureReplacement source = first.Replacement;
        if (selected.Count == 1 && source.SourceOwner is not null && source.U == u && source.V == v && source.ImageSourceX == 0 && source.ImageSourceY == 0 &&
            source.Width == original.Width && source.Height == original.Height && source.LogicalImageWidth == original.Width && source.LogicalImageHeight == original.Height &&
            source.Image.Width >= original.Width && source.Image.Height >= original.Height)
        {
            // This complete material samples the immutable source image one for one, including across native palette aliases.
            return source.Image;
        }
        int width = DivideCeiling((long)original.Width * densityWidth, densityLogicalWidth);
        int height = DivideCeiling((long)original.Height * densityHeight, densityLogicalHeight);
        NativeBattlePrimitiveTextureWindow bounds = new(u, v, original.Width, original.Height);
        NativeBattlePrimitiveTextureWindow covered = new(first.Left - u, first.Top - v, first.Right - first.Left, first.Bottom - first.Top);
        bool memoize = stageMemo is not null && selected.Count == 1 && source.SourceOwner is not null && NativeBattleStageCompositionMemo.Accepts(original, width, height);
        if (memoize && stageMemo!.Find(original, source, bounds, covered) is { } composed)
        {
            return composed;
        }
        PixelImage result = new(width, height);
        Span<Rgba32> resultPixels = result.Pixels;
        Span<int> columns = result.Width <= 1024 ? stackalloc int[result.Width] : new int[result.Width];
        if (first.Left != u || first.Top != v || first.Right != u + original.Width || first.Bottom != v + original.Height)
        {
            int replacedLeft = DivideCeiling((long)covered.X * result.Width, original.Width);
            int replacedRight = DivideCeiling((long)(covered.X + covered.Width) * result.Width, original.Width);
            Span<int> nativeColumns = result.Width == original.Width ? [] : columns;
            for (int column = 0; column < nativeColumns.Length; column++)
            {
                nativeColumns[column] = column * original.Width / result.Width;
            }
            ReadOnlySpan<Rgba32> originalPixels = original.Pixels;
            int row = 0;
            for (int sourceY = 0; sourceY < original.Height; sourceY++)
            {
                // Every output row in this group selects the same native row and the same uncovered columns.
                bool partial = sourceY >= covered.Y && sourceY < covered.Y + covered.Height;
                int left = partial ? replacedLeft : result.Width;
                int right = partial ? replacedRight : result.Width;
                ReadOnlySpan<Rgba32> sourceRow = originalPixels.Slice(sourceY * original.Width, original.Width);
                Span<Rgba32> firstRow = resultPixels.Slice(row * result.Width, result.Width);
                FillNativeRange(sourceRow, firstRow, nativeColumns, 0, left);
                FillNativeRange(sourceRow, firstRow, nativeColumns, right, result.Width);
                int rowEnd = DivideCeiling((long)(sourceY + 1) * result.Height, original.Height);
                while (++row < rowEnd)
                {
                    Span<Rgba32> resultRow = resultPixels.Slice(row * result.Width, result.Width);
                    firstRow[..left].CopyTo(resultRow);
                    firstRow[right..].CopyTo(resultRow[right..]);
                }
            }
        }
        foreach (var (replacement, left, top, right, bottom) in selected)
        {
            int firstRow = DivideCeiling((top - v) * result.Height, original.Height);
            int endRow = DivideCeiling((bottom - v) * result.Height, original.Height);
            int firstColumn = DivideCeiling((left - u) * result.Width, original.Width);
            int endColumn = DivideCeiling((right - u) * result.Width, original.Width);
            int columnCount = endColumn - firstColumn;
            if (columnCount == 0)
            {
                continue;
            }
            long sourceXOrigin = (long)(u - replacement.U + replacement.ImageSourceX) * result.Width;
            long sourceXDivisor = (long)result.Width * replacement.LogicalImageWidth;
            int imageWidth = replacement.Image.Width;
            bool contiguousColumns = (long)original.Width * imageWidth == sourceXDivisor;
            Span<int> sourceColumns = columns[..columnCount];
            if (contiguousColumns)
            {
                sourceColumns[0] = checked((int)((sourceXOrigin + (long)firstColumn * original.Width) * imageWidth / sourceXDivisor));
            }
            else
            {
                for (int offset = 0; offset < sourceColumns.Length; offset++)
                {
                    sourceColumns[offset] = checked((int)((sourceXOrigin + (long)(firstColumn + offset) * original.Width) * imageWidth / sourceXDivisor));
                }
            }
            long sourceYOrigin = (long)(v - replacement.V + replacement.ImageSourceY) * result.Height;
            long sourceYDivisor = (long)result.Height * replacement.LogicalImageHeight;
            ReadOnlySpan<Rgba32> replacementPixels = Bc7TextureLevel.Find(replacement.Image) is { } blocks ? blocks.ReadPixels() : replacement.Image.Pixels;
            int previousSourceY = -1;
            for (int row = firstRow; row < endRow; row++)
            {
                int sourceY = checked((int)((sourceYOrigin + (long)row * original.Height) * replacement.Image.Height / sourceYDivisor));
                int destination = row * result.Width + firstColumn;
                Span<Rgba32> resultRow = resultPixels.Slice(destination, columnCount);
                if (!contiguousColumns && sourceY == previousSourceY)
                {
                    resultPixels.Slice(destination - result.Width, columnCount).CopyTo(resultRow);
                    continue;
                }
                previousSourceY = sourceY;
                ReadOnlySpan<Rgba32> sourceRow = replacementPixels.Slice(checked(sourceY * imageWidth), imageWidth);
                if (contiguousColumns)
                {
                    sourceRow.Slice(sourceColumns[0], columnCount).CopyTo(resultRow);
                }
                else
                {
                    for (int column = 0; column < resultRow.Length; column++)
                    {
                        resultRow[column] = sourceRow[sourceColumns[column]];
                    }
                }
            }
        }
        if (memoize)
        {
            stageMemo!.Remember(original, source, bounds, result);
        }
        return result;

        static void FillNativeRange(ReadOnlySpan<Rgba32> sourceRow, Span<Rgba32> resultRow, ReadOnlySpan<int> nativeColumns, int start, int end)
        {
            if (nativeColumns.IsEmpty)
            {
                sourceRow[start..end].CopyTo(resultRow[start..end]);
                return;
            }
            for (int column = start; column < end; column++)
            {
                resultRow[column] = sourceRow[nativeColumns[column]];
            }
        }

    }

    private static bool MatchesModelReplacement(NativeBattleEffectTextureState state, ushort page, ushort clut, NativeBattlePcTextureWindowPixels? retainedPixels, NativeBattleTextureReplacement replacement, int left, int top, int right, int bottom, NativeBattleModelTextureProofs? proofs = null)
    {
        int depth = (page >> 7) & 3;
        if (proofs is not null && retainedPixels is not null)
        {
            switch (proofs.Check(state, page, clut, retainedPixels, replacement))
            {
                case NativeBattleModelTextureProofs.Result.PaletteMismatch:
                case NativeBattleModelTextureProofs.Result.MaterialMismatch:
                    return false;
                case NativeBattleModelTextureProofs.Result.AllWordsMatch:
                    return true;
            }
        }
        else if (!MatchesModelPalette(state, depth, clut, replacement))
        {
            return false;
        }
        int pixelsPerWord = 4 >> depth;
        int pageX = (page & 15) * 64;
        int pageY = (page & 16) * 16;
        if (replacement.RequiresCompleteMaterialWords)
        {
            // A whole alternate material cannot be selected by an unchanged subset of its native texels.
            left = replacement.U;
            top = replacement.V;
            right = left + replacement.Width;
            bottom = top + replacement.Height;
            if (retainedPixels is not null && (pageX + left / pixelsPerWord < retainedPixels.X || pageY + top < retainedPixels.Y || pageX + (right + pixelsPerWord - 1) / pixelsPerWord > retainedPixels.X + retainedPixels.Width || pageY + bottom > retainedPixels.Y + retainedPixels.Height))
            {
                return false;
            }
        }
        for (int row = top; row < bottom; row++)
        {
            for (int column = left / pixelsPerWord * pixelsPerWord; column < right; column += pixelsPerWord)
            {
                int x = pageX + column / pixelsPerWord;
                int y = pageY + row;
                ushort actual = retainedPixels is null ? state.ReadVramWord(x, y) : retainedPixels.ReadWord(x, y);
                int expectedOffset = 2 * ((row - replacement.V) * replacement.WordWidth + (column - replacement.U) / pixelsPerWord);
                if (actual != BinaryPrimitives.ReadUInt16LittleEndian(replacement.PixelWords.AsSpan()[expectedOffset..]))
                {
                    return false;
                }
            }
        }
        return true;
    }

    internal static bool MatchesModelPalette(NativeBattleEffectTextureState state, int depth, ushort clut, NativeBattleTextureReplacement replacement)
    {
        int paletteSize = depth == 0 ? 16 : depth == 1 ? 256 : 0;
        int paletteX = (clut & 63) * 16;
        int paletteY = (clut & 0x7FFF) >> 6;
        int paletteStart = paletteY * 1024 + paletteX;
        Span<byte> palette = stackalloc byte[512];
        if (replacement.PaletteWords.Length != paletteSize * 2 || paletteStart > 1024 * 512 - paletteSize)
        {
            return false;
        }
        state.ReadVramInto(2 * paletteStart, palette[..(paletteSize * 2)]);
        return palette[..(paletteSize * 2)].SequenceEqual(replacement.PaletteWords.AsSpan());
    }

    private static int DivideCeiling(long numerator, int denominator) => checked((int)((numerator + denominator - 1) / denominator));
}
