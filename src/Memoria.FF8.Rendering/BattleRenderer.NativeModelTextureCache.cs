using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private const int MaximumModelTextureVariants = 3;
    private const int MaximumModelTextureEntries = 24;
    private const int MaximumModelTextureBytes = 64 * 1024 * 1024;
    private readonly List<NativeModelTextureVariant> nativeModelTextureVariants = [];
    private int nativeModelTextureVariantBytes;

    private sealed record NativeModelTextureVariant(NativeTextureKey Key, NativeBattlePrimitiveTextureWindow Bounds, ImmutableArray<byte> Data, byte[] Palette, PixelImage Native, PixelImage Model, int Bytes);

    private bool TryReuseNativeModelTexture(NativeTextureKey key, NativeBattlePcTextureWindowPixels pixels, ReadOnlySpan<byte> palette, [NotNullWhen(true)] out NativeModelTextureVariant? variant)
    {
        // Native model composition reads indexed words and the live CLUT. Effect and scene-copy resolution still receive the current capture and its provenance.
        NativeBattlePrimitiveTextureWindow bounds = new(pixels.X, pixels.Y, pixels.Width, pixels.Height);
        for (int index = nativeModelTextureVariants.Count - 1; index >= 0; index--)
        {
            NativeModelTextureVariant candidate = nativeModelTextureVariants[index];
            if (candidate.Key != key || candidate.Bounds != bounds || !candidate.Palette.AsSpan().SequenceEqual(palette) || !candidate.Data.AsSpan().SequenceEqual(pixels.Data.AsSpan()))
            {
                continue;
            }
            nativeModelTextureVariants.RemoveAt(index);
            nativeModelTextureVariants.Add(candidate);
            variant = candidate;
            return true;
        }
        variant = null;
        return false;
    }

    private void RetainNativeModelTexture(NativeTextureKey key, NativeBattlePcTextureWindowPixels pixels, ReadOnlySpan<byte> palette, PixelImage native, PixelImage model)
    {
        long bytes = ((long)native.Pixels.Length + (ReferenceEquals(native, model) ? 0 : model.Pixels.Length)) * 4 + pixels.Data.Length + palette.Length;
        if (bytes > MaximumModelTextureBytes)
        {
            return;
        }
        int first = -1;
        int variants = 0;
        for (int index = 0; index < nativeModelTextureVariants.Count; index++)
        {
            if (nativeModelTextureVariants[index].Key == key)
            {
                if (first < 0)
                {
                    first = index;
                }
                variants++;
            }
        }
        if (variants >= MaximumModelTextureVariants)
        {
            RemoveNativeModelTexture(first);
        }
        while (nativeModelTextureVariants.Count >= MaximumModelTextureEntries || nativeModelTextureVariantBytes > MaximumModelTextureBytes - bytes)
        {
            RemoveNativeModelTexture(0);
        }
        nativeModelTextureVariants.Add(new(key, new(pixels.X, pixels.Y, pixels.Width, pixels.Height), pixels.Data, palette.ToArray(), native, model, (int)bytes));
        nativeModelTextureVariantBytes += (int)bytes;
    }

    private void RemoveNativeModelTexture(int index)
    {
        nativeModelTextureVariantBytes -= nativeModelTextureVariants[index].Bytes;
        nativeModelTextureVariants.RemoveAt(index);
    }

    private void RemoveChangedNativeModelTextureVariants(IReadOnlyList<NativeBattleTextureReplacement>? previous, IReadOnlyList<NativeBattleTextureReplacement>? current)
    {
        for (int index = nativeModelTextureVariants.Count - 1; index >= 0; index--)
        {
            NativeTextureKey key = nativeModelTextureVariants[index].Key;
            if (!NativeBattleEffectTextureReader.HasSameModelReplacementCandidates(key.Page, key.Clut, key.X, key.Y, key.Width, key.Height, previous, current, key.TextureSourceOwner))
            {
                RemoveNativeModelTexture(index);
            }
        }
    }

    private void ClearNativeModelTextureVariants()
    {
        nativeModelTextureVariants.Clear();
        nativeModelTextureVariantBytes = 0;
    }
}
