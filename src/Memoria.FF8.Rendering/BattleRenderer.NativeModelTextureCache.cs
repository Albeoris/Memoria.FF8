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
    internal const int MaximumExpandedModelTextureBytes = 256 * 1024 * 1024;
    private readonly List<NativeModelTextureVariant> nativeModelTextureVariants = [];
    private int nativeModelTextureVariantBytes;
    private NativeModelTexturePublication? nativeModelTexturePublication;

    internal sealed class NativeModelTexturePublication
    {
        private readonly object gate = new();
        private Entry[] entries = [];
        private long access;
        private bool retired;

        internal void PublishFrom(BattleRenderer? renderer)
        {
            if (renderer is not null)
            {
                renderer.UseNativeModelTexturePublication(this);
                return;
            }
            lock (gate)
            {
                Volatile.Write(ref entries, []);
            }
        }

        internal void ReadInto(BattleRenderer renderer)
        {
            renderer.UseNativeModelTexturePublication(this);
        }

        internal void Retire(BattleRenderer? renderer)
        {
            lock (gate)
            {
                retired = true;
                Volatile.Write(ref entries, []);
            }
            if (renderer?.nativeModelTexturePublication == this)
            {
                renderer.nativeModelTexturePublication = null;
            }
        }

        internal long RetainedBytes => Volatile.Read(ref entries).Sum(entry => (long)entry.Variant.Bytes);

        private sealed class Entry(NativeModelTextureVariant variant, IReadOnlyList<NativeBattleTextureReplacement>? replacements, long lastAccess)
        {
            internal NativeModelTextureVariant Variant { get; } = variant;
            internal IReadOnlyList<NativeBattleTextureReplacement>? Replacements { get; } = replacements;
            internal long LastAccess = lastAccess;
        }

        private Entry? Find(Entry[] snapshot, NativeTextureKey key, NativeBattlePrimitiveTextureWindow bounds, ImmutableArray<byte> data, ReadOnlySpan<byte> palette, IReadOnlyList<NativeBattleTextureReplacement>? replacements)
        {
            foreach (Entry entry in snapshot)
            {
                if (entry.Variant.Matches(key, bounds, data, palette) &&
                    (ReferenceEquals(entry.Replacements, replacements) || NativeBattleEffectTextureReader.HasSameModelReplacementCandidates(key.Page, key.Clut, key.X, key.Y, key.Width, key.Height, entry.Replacements, replacements, key.TextureSourceOwner)))
                {
                    Interlocked.Exchange(ref entry.LastAccess, Interlocked.Increment(ref access));
                    return entry;
                }
            }
            return null;
        }

        internal NativeModelTextureVariant? Find(NativeTextureKey key, NativeBattlePrimitiveTextureWindow bounds, ImmutableArray<byte> data, ReadOnlySpan<byte> palette, IReadOnlyList<NativeBattleTextureReplacement>? replacements)
        {
            return Find(Volatile.Read(ref entries), key, bounds, data, palette, replacements)?.Variant;
        }

        internal NativeModelTextureVariant Retain(NativeModelTextureVariant variant, IReadOnlyList<NativeBattleTextureReplacement>? replacements, int maximumEntries, int maximumBytes)
        {
            if (variant.Bytes > maximumBytes)
            {
                return variant;
            }
            while (true)
            {
                Entry[] snapshot = Volatile.Read(ref entries);
                // Compare native words and palette outside the gate. If another owner published in the meantime, retry against its entries.
                if (Find(snapshot, variant.Key, variant.Bounds, variant.Data, variant.Palette, replacements) is { } existing)
                {
                    return existing.Variant;
                }
                lock (gate)
                {
                    if (retired)
                    {
                        return variant;
                    }
                    if (!ReferenceEquals(snapshot, entries))
                    {
                        continue;
                    }
                    List<Entry> retained = [.. snapshot];
                    long bytes = retained.Sum(entry => (long)entry.Variant.Bytes);
                    Entry[] actorVariants = retained.Where(entry => entry.Variant.Key == variant.Key && entry.Variant.ActorId == variant.ActorId).ToArray();
                    if (actorVariants.Length >= MaximumModelTextureVariants)
                    {
                        RemoveOldest(actorVariants);
                    }
                    while (retained.Count >= maximumEntries || bytes > maximumBytes - variant.Bytes)
                    {
                        RemoveOldest(retained);
                    }
                    retained.Add(new(variant, replacements, Interlocked.Increment(ref access)));
                    Volatile.Write(ref entries, retained.ToArray());
                    return variant;

                    void RemoveOldest(IEnumerable<Entry> candidates)
                    {
                        Entry oldest = candidates.MinBy(entry => Interlocked.Read(ref entry.LastAccess))!;
                        retained.Remove(oldest);
                        bytes -= oldest.Variant.Bytes;
                    }
                }
            }
        }
    }

    internal sealed record NativeModelTextureVariant(NativeTextureKey Key, string ActorId, NativeBattlePrimitiveTextureWindow Bounds, ImmutableArray<byte> Data, byte[] Palette, PixelImage Native, PixelImage Model, int Bytes)
    {
        internal bool Matches(NativeTextureKey key, NativeBattlePrimitiveTextureWindow bounds, ImmutableArray<byte> data, ReadOnlySpan<byte> palette)
        {
            return Key == key && Bounds == bounds && Palette.AsSpan().SequenceEqual(palette) && Data.AsSpan().SequenceEqual(data.AsSpan());
        }
    }

    private void UseNativeModelTexturePublication(NativeModelTexturePublication publication)
    {
        if (ReferenceEquals(nativeModelTexturePublication, publication))
        {
            return;
        }
        (int maximumEntries, int maximumBytes) = NativeModelTextureLimits();
        foreach (NativeModelTextureVariant variant in nativeModelTextureVariants)
        {
            publication.Retain(variant, nativeModelReplacements, maximumEntries, maximumBytes);
        }
        ClearNativeModelTextureVariants();
        nativeModelTexturePublication = publication;
    }

    private bool TryReuseNativeModelTexture(NativeTextureKey key, NativeBattlePcTextureWindowPixels pixels, ReadOnlySpan<byte> palette, IReadOnlyList<NativeBattleTextureReplacement> replacements, [NotNullWhen(true)] out NativeModelTextureVariant? variant)
    {
        // Native model composition reads indexed words and the live CLUT. Effect and scene-copy resolution still receive the current capture and its provenance.
        NativeBattlePrimitiveTextureWindow bounds = new(pixels.X, pixels.Y, pixels.Width, pixels.Height);
        if (nativeModelTexturePublication is { } publication)
        {
            variant = publication.Find(key, bounds, pixels.Data, palette, replacements);
            return variant is not null;
        }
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

    private PixelImage RetainNativeModelTexture(NativeTextureKey key, string actorId, NativeBattlePcTextureWindowPixels pixels, ReadOnlySpan<byte> palette, PixelImage native, PixelImage model, IReadOnlyList<NativeBattleTextureReplacement> replacements)
    {
        (int maximumEntries, int maximumBytes) = NativeModelTextureLimits();
        long bytes = ((long)native.Width * native.Height + (ReferenceEquals(native, model) ? 0 : (long)model.Width * model.Height)) * 4 + pixels.Data.Length + palette.Length;
        if (bytes > maximumBytes)
        {
            return model;
        }
        var variant = new NativeModelTextureVariant(key, actorId, new(pixels.X, pixels.Y, pixels.Width, pixels.Height), pixels.Data, palette.ToArray(), native, model, (int)bytes);
        if (nativeModelTexturePublication is { } publication)
        {
            return publication.Retain(variant, replacements, maximumEntries, maximumBytes).Model;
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
        nativeModelTextureVariants.Add(variant);
        nativeModelTextureVariantBytes += (int)bytes;
        return model;
    }

    private (int Entries, int Bytes) NativeModelTextureLimits()
    {
        return nativeTextureOwner?.PresentationTextures?.Count > NativeModelBankCount
            ? (MaximumExpandedModelTextureEntries, MaximumExpandedModelTextureBytes)
            : (MaximumModelTextureEntries, MaximumModelTextureBytes);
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
