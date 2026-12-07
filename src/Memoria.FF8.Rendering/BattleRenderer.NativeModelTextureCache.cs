using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private const int MaximumModelTextureVariants = 3;
    private const int NativeModelBankCount = 7;
    private const int MaximumModelTextureEntries = 24;
    private const int MaximumModelTextureBytes = 64 * 1024 * 1024;
    private const int MaximumExpandedModelTextureEntries = 96;
    private const int MaximumExpandedModelTextureBytes = 128 * 1024 * 1024;
    private readonly List<NativeModelTextureVariant> nativeModelTextureVariants = [];
    private int nativeModelTextureVariantBytes;
    private PublishedNativeModelTextures? publishableNativeModelTextures;
    private PublishedNativeModelTextures? borrowedNativeModelTextures;

    private sealed record PublishedNativeModelTextures(ImmutableArray<NativeModelTextureVariant> Variants, IReadOnlyList<NativeBattleTextureReplacement>? Replacements);

    internal sealed class NativeModelTexturePublication
    {
        private PublishedNativeModelTextures? latest;

        // The scene owner publishes completed immutable images and input receipts. Readers never use its renderer or mutable caches.
        internal void PublishFrom(BattleRenderer? renderer)
        {
            Volatile.Write(ref latest, renderer?.CaptureNativeModelTextures());
        }

        internal void ReadInto(BattleRenderer renderer)
        {
            renderer.borrowedNativeModelTextures = Volatile.Read(ref latest);
        }
    }

    private sealed record NativeModelTextureVariant(NativeTextureKey Key, string ActorId, NativeBattlePrimitiveTextureWindow Bounds, ImmutableArray<byte> Data, byte[] Palette, PixelImage Native, PixelImage Model, int Bytes)
    {
        internal bool Matches(NativeTextureKey key, NativeBattlePrimitiveTextureWindow bounds, ImmutableArray<byte> data, ReadOnlySpan<byte> palette)
        {
            return Key == key && Bounds == bounds && Palette.AsSpan().SequenceEqual(palette) && Data.AsSpan().SequenceEqual(data.AsSpan());
        }
    }

    private PublishedNativeModelTextures? CaptureNativeModelTextures()
    {
        if (nativeModelTextureVariants.Count == 0)
        {
            return null;
        }
        return publishableNativeModelTextures ??= new([.. nativeModelTextureVariants.Where(variant => !ReferenceEquals(variant.Native, variant.Model))], nativeModelReplacements);
    }

    private bool TryBorrowNativeModelTexture(NativeTextureKey key, NativeBattlePcTextureWindowPixels pixels, ReadOnlySpan<byte> palette, IReadOnlyList<NativeBattleTextureReplacement> replacements, [NotNullWhen(true)] out NativeModelTextureVariant? variant)
    {
        variant = null;
        if (borrowedNativeModelTextures is not { } publication)
        {
            return false;
        }
        NativeBattlePrimitiveTextureWindow bounds = new(pixels.X, pixels.Y, pixels.Width, pixels.Height);
        foreach (NativeModelTextureVariant candidate in publication.Variants)
        {
            if (candidate.Matches(key, bounds, pixels.Data, palette) &&
                NativeBattleEffectTextureReader.HasSameModelReplacementCandidates(key.Page, key.Clut, key.X, key.Y, key.Width, key.Height, publication.Replacements, replacements, key.TextureSourceOwner))
            {
                variant = candidate;
                return true;
            }
        }
        return false;
    }

    private bool TryReuseNativeModelTexture(NativeTextureKey key, NativeBattlePcTextureWindowPixels pixels, ReadOnlySpan<byte> palette, [NotNullWhen(true)] out NativeModelTextureVariant? variant)
    {
        // Native model composition reads indexed words and the live CLUT. Effect and scene-copy resolution still receive the current capture and its provenance.
        NativeBattlePrimitiveTextureWindow bounds = new(pixels.X, pixels.Y, pixels.Width, pixels.Height);
        for (int index = nativeModelTextureVariants.Count - 1; index >= 0; index--)
        {
            NativeModelTextureVariant candidate = nativeModelTextureVariants[index];
            if (!candidate.Matches(key, bounds, pixels.Data, palette))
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

    private void RetainNativeModelTexture(NativeTextureKey key, string actorId, NativeBattlePcTextureWindowPixels pixels, ReadOnlySpan<byte> palette, PixelImage native, PixelImage model)
    {
        bool expanded = nativeTextureOwner?.PresentationTextures?.Count > NativeModelBankCount;
        int maximumEntries = expanded ? MaximumExpandedModelTextureEntries : MaximumModelTextureEntries;
        int maximumBytes = expanded ? MaximumExpandedModelTextureBytes : MaximumModelTextureBytes;
        long bytes = ((long)native.Pixels.Length + (ReferenceEquals(native, model) ? 0 : model.Pixels.Length)) * 4 + pixels.Data.Length + palette.Length;
        if (bytes > maximumBytes)
        {
            return;
        }
        int first = -1;
        int variants = 0;
        for (int index = 0; index < nativeModelTextureVariants.Count; index++)
        {
            // Separate model banks reuse physical page and CLUT addresses. Their real animation
            // variants compete within an actor, while identical bytes can still share any hit.
            if (nativeModelTextureVariants[index].Key == key && nativeModelTextureVariants[index].ActorId == actorId)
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
        while (nativeModelTextureVariants.Count >= maximumEntries || nativeModelTextureVariantBytes > maximumBytes - bytes)
        {
            RemoveNativeModelTexture(0);
        }
        nativeModelTextureVariants.Add(new(key, actorId, new(pixels.X, pixels.Y, pixels.Width, pixels.Height), pixels.Data, palette.ToArray(), native, model, (int)bytes));
        nativeModelTextureVariantBytes += (int)bytes;
        publishableNativeModelTextures = null;
    }

    private void RemoveNativeModelTexture(int index)
    {
        nativeModelTextureVariantBytes -= nativeModelTextureVariants[index].Bytes;
        nativeModelTextureVariants.RemoveAt(index);
    }

    private void RemoveChangedNativeModelTextureVariants(IReadOnlyList<NativeBattleTextureReplacement>? previous, IReadOnlyList<NativeBattleTextureReplacement>? current)
    {
        publishableNativeModelTextures = null;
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
        publishableNativeModelTextures = null;
    }
}
