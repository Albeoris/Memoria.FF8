using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static partial class NativeBattleEffectTextureReader
{
    /// <summary>Finds one authored image and integer texel mapping for the matching overlays of a full indexed page.</summary>
    public static NativeBattleTextureReplacement? TrySelectLinearModelCrop(NativeBattleEffectTextureState state, ushort page, ushort clut, NativeBattlePcTextureWindowPixels? retainedPixels, IReadOnlyList<NativeBattleTextureReplacement> candidates, NativeBattleModelTextureProofs proofs)
    {
        if (((page >> 7) & 3) >= 2)
        {
            return null;
        }
        NativeBattleTextureReplacement? selected = null;
        foreach (NativeBattleTextureReplacement replacement in candidates)
        {
            if (!IsModelReplacementCandidate(replacement, page, clut, 0, 0, 256, 256, null))
            {
                continue;
            }
            if (replacement.U < 0 || replacement.V < 0 || replacement.Width > 256 - replacement.U || replacement.Height > 256 - replacement.V)
            {
                return null;
            }
            if (!MatchesModelReplacement(state, page, clut, retainedPixels, replacement, replacement.U, replacement.V, replacement.U + replacement.Width, replacement.V + replacement.Height, proofs))
            {
                continue;
            }
            int width = replacement.LogicalImageWidth;
            int height = replacement.LogicalImageHeight;
            if (replacement.ActorId is null || replacement.Animation is not null || width <= 0 || height <= 0 ||
                replacement.ImageSourceX < 0 || replacement.ImageSourceY < 0 || replacement.Width > width - replacement.ImageSourceX || replacement.Height > height - replacement.ImageSourceY ||
                replacement.Image.Width < width || replacement.Image.Height < height || replacement.Image.Width % width != 0 || replacement.Image.Height % height != 0 ||
                Bc7TextureLevel.Find(replacement.Image) is not null)
            {
                return null;
            }
            // Aliased actors can match the same patch. A different overlay may change either its density or its last-writer pixels.
            if (selected is not null && (!ReferenceEquals(selected.Image, replacement.Image) ||
                selected.U != replacement.U || selected.V != replacement.V || selected.Width != replacement.Width || selected.Height != replacement.Height ||
                selected.ImageSourceX != replacement.ImageSourceX || selected.ImageSourceY != replacement.ImageSourceY ||
                selected.LogicalImageWidth != width || selected.LogicalImageHeight != height))
            {
                return null;
            }
            selected = replacement;
        }
        return selected;
    }
}
