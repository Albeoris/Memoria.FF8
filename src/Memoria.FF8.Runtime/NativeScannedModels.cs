using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Native COM model Scan flags. Five-word Memoria saves used the same bits for party and enemy model numbers.</summary>
public sealed record NativeScannedModels([property: JsonRequired] string InitOutSha256, [property: JsonRequired] ImmutableArray<uint> Words)
{
    public const int VanillaWordCount = 5;
    public const int NativeWordCount = 8;
    private const int EnemyOffset = 16;

    public static NativeScannedModels FromNativeWords(ImmutableArray<uint> words)
    {
        if (words.IsDefault || words.Length is not (VanillaWordCount or NativeWordCount))
        {
            throw new InvalidDataException("Native Scan history requires five or eight source DWORDs.");
        }
        return new(NativeInputConfiguration.OriginalInitHash, PadNativeWords(words));
    }

    public void Validate()
    {
        if (InitOutSha256 != NativeInputConfiguration.OriginalInitHash || Words.IsDefault || Words.Length is not (VanillaWordCount or NativeWordCount))
        {
            throw new InvalidDataException("Native Scan history has an invalid word count or provenance.");
        }
    }

    public static bool CanTrack(bool player, int model)
    {
        return (uint)model < (player ? EnemyOffset : 256 - EnemyOffset);
    }

    public bool Contains(int model)
    {
        return Contains(false, model);
    }

    public bool Contains(bool player, int model)
    {
        Validate();
        if (!CanTrack(player, model))
        {
            return false;
        }
        if (Words.Length == VanillaWordCount)
        {
            // Old Memoria used overlapping party and enemy IDs below 16.
            return model is >= EnemyOffset and < VanillaWordCount * 32 && HasBit(Words, model);
        }
        int nativeModel = player ? model : model + EnemyOffset;
        return HasBit(Words, nativeModel);
    }

    public NativeScannedModels Add(int model)
    {
        return Add(false, model);
    }

    public NativeScannedModels Add(bool player, int model)
    {
        if (!CanTrack(player, model))
        {
            throw new NotSupportedException("Native Scan target has no representable COM model.");
        }
        NativeScannedModels native = AsNative();
        int nativeModel = player ? model : model + EnemyOffset;
        return native with { Words = native.Words.SetItem(nativeModel / 32, native.Words[nativeModel / 32] | (1u << (nativeModel & 31))) };
    }

    public ImmutableArray<uint> ToVanillaWords()
    {
        NativeScannedModels native = AsNative();
        if (native.Words.Skip(VanillaWordCount).Any(word => word != 0))
        {
            throw new NotSupportedException("Original FF8 export cannot represent this extended Scan history. Use a Memoria save to preserve it.");
        }
        return native.Words[..VanillaWordCount];
    }

    public bool SameValue(NativeScannedModels other)
    {
        NativeScannedModels first = AsNative();
        NativeScannedModels second = other.AsNative();
        return first.Words.SequenceEqual(second.Words);
    }

    public static void ValidateReceipt(NativeScannedModels? before, NativeScannedModels? after)
    {
        if (before is null && after is null)
        {
            return;
        }
        if (before is null || after is null)
        {
            throw new InvalidDataException("Native Scan receipt must preserve its existing Scan history and authenticated owner.");
        }
        NativeScannedModels first = before.AsNative();
        NativeScannedModels second = after.AsNative();
        if (first.Words.Where((word, index) => (word & second.Words[index]) != word).Any())
        {
            throw new InvalidDataException("Native Scan receipt must preserve its existing Scan history and authenticated owner.");
        }
    }

    internal NativeScannedModels AsNative()
    {
        Validate();
        if (Words.Length == NativeWordCount)
        {
            return this;
        }
        uint[] native = new uint[NativeWordCount];
        for (int model = EnemyOffset; model < VanillaWordCount * 32; model++)
        {
            if (HasBit(Words, model))
            {
                int nativeModel = model + EnemyOffset;
                native[nativeModel / 32] |= 1u << (nativeModel & 31);
            }
        }
        return this with { Words = [.. native] };
    }

    private static bool HasBit(ImmutableArray<uint> words, int model)
    {
        return (words[model / 32] & (1u << (model & 31))) != 0;
    }

    private static ImmutableArray<uint> PadNativeWords(ImmutableArray<uint> words)
    {
        return words.Length == NativeWordCount ? words : [.. words, 0, 0, 0];
    }
}
