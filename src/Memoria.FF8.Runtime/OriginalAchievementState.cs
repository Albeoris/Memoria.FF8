using System.Text.Json;

namespace Memoria.FF8.Runtime;

/// <summary>Threshold observations from current saved owners. Null means the required owner or predicate input is unknown.</summary>
public readonly record struct OriginalAchievementProgress
{
    public ushort? GuardianForceMask { get; init; }
    public bool? MaximumSeeDRank { get; init; }
    public bool? MaximumCharacterLevel { get; init; }
    public bool? AllCards { get; init; }
    public bool? MaximumGil { get; init; }
    public bool? WeaponUpgraded { get; init; }
    public bool? AllBlueMagic { get; init; }
    public bool? AllAngeloTricks { get; init; }
    public bool? MagazineCollection { get; init; }
    public long? CardWins { get; init; }
    public bool? Chocobo { get; init; }
    public bool? ObelLake { get; init; }
    public bool? TimberManiacs { get; init; }
    public bool? OmegaProof { get; init; }
}

public static class OriginalAchievementState
{
    public static OriginalAchievementProgress Observe(GameState state, bool? nativeLanguage12 = null)
    {
        return Observe(state, null, nativeLanguage12);
    }

    internal static OriginalAchievementProgress ObserveBattle(GameState state, BattleLiveObservation battle)
    {
        return Observe(state, battle, null);
    }

    private static OriginalAchievementProgress Observe(GameState state, BattleLiveObservation? battle, bool? nativeLanguage12)
    {
        ArgumentNullException.ThrowIfNull(state);
        NativeCharacterVitals? vitals = battle?.Vitals ?? state.CharacterVitals;
        vitals?.Validate();
        ushort? guardianForceMask = vitals is null ? null : GuardianForceMask(vitals, battle);
        NativeCardInventory? cards = battle?.Cards ?? state.CardInventory;
        cards?.Validate();
        NativeEconomy? economy = state.Economy;
        ReadOnlySpan<NativeItemStock> items = battle is { Items.IsDefault: false } ? battle.Items.AsSpan() : economy?.Items;
        economy?.Validate(items);
        state.SeeD?.Validate();
        state.LimitProgress?.Validate();
        state.SavedWorld?.WorldEventFlags116?.Validate();
        bool? omegaProof = OmegaProof(state.EventState);
        return new OriginalAchievementProgress
        {
            GuardianForceMask = guardianForceMask,
            MaximumSeeDRank = state.SeeD is null ? null : state.SeeD.RankPoints >= 3100,
            MaximumCharacterLevel = vitals is null ? null : vitals.Records.Any(character => character.Experience >= 99000),
            AllCards = cards is null ? null : AllCards(cards),
            MaximumGil = economy is null ? null : economy.Gil >= NativeEconomy.GilCeiling,
            WeaponUpgraded = vitals is null ? null : WeaponUpgraded(vitals),
            AllBlueMagic = state.LimitProgress is null ? null : state.LimitProgress.BlueMagicFlags == ushort.MaxValue,
            AllAngeloTricks = state.LimitProgress is null ? null : state.LimitProgress.AngeloFlags == byte.MaxValue,
            MagazineCollection = economy is null ? null : AllMagazines(items),
            CardWins = cards?.TripleTriadStatistics?.Wins,
            Chocobo = WorldFlag(state, 1UL << 3),
            ObelLake = WorldFlag(state, 3UL << 32),
            TimberManiacs = TimberManiacs(state.EventMemory, nativeLanguage12),
            OmegaProof = battle is { OmegaProof: true } ? true : omegaProof
        };
    }

    private static bool? OmegaProof(JsonElement? eventState)
    {
        if (eventState is not { ValueKind: JsonValueKind.Object } vm || !vm.TryGetProperty("Scene", out JsonElement scene) || scene.ValueKind != JsonValueKind.Object || !scene.TryGetProperty("UnlockedTutorials", out JsonElement unlocked))
        {
            return null;
        }
        if (unlocked.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Original achievement tutorial availability requires its current native unlock owner.");
        }
        bool omega = false;
        foreach (JsonElement value in unlocked.EnumerateArray())
        {
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int id) || id is < 0 or >= 128)
            {
                throw new InvalidDataException("Original achievement tutorial availability contains an invalid native identifier.");
            }
            omega |= id == 127;
        }
        return omega;
    }

    private static ushort GuardianForceMask(NativeCharacterVitals vitals, BattleLiveObservation? battle)
    {
        ushort mask = 0;
        for (int id = 0; id < 16; id++)
        {
            if (vitals.GuardianForces[id].Flags != 0)
            {
                mask |= (ushort)(1 << id);
            }
        }
        if (battle is not null)
        {
            foreach (BattleGuardianForceVital guardianForce in battle.GuardianForces)
            {
                if ((uint)guardianForce.Id >= (uint)vitals.GuardianForces.Length)
                {
                    throw new InvalidDataException("Live achievement observation has an invalid native guardian force owner.");
                }
                if (guardianForce.Acquired)
                {
                    mask |= (ushort)(1 << guardianForce.Id);
                }
            }
        }
        return mask;
    }

    private static bool AllMagazines(ReadOnlySpan<NativeItemStock> items)
    {
        const int first = 0xB1;
        const int count = 22;
        const uint complete = (1u << count) - 1;
        uint known = 0;
        foreach (NativeItemStock item in items)
        {
            int index = item.ItemId - first;
            if ((uint)index < count && item.Count != 0)
            {
                known |= 1u << index;
            }
        }
        return known == complete;
    }

    private static bool AllCards(NativeCardInventory cards)
    {
        return cards.Cards.Take(77).All(value => value >= 0x81)
            && cards.Cards.Skip(77).All(value => value == 0xF0)
            && cards.ObtainedRareCards.Take(4).All(value => value == byte.MaxValue)
            && (cards.ObtainedRareCards[4] & 1) != 0;
    }

    private static bool WeaponUpgraded(NativeCharacterVitals vitals)
    {
        ReadOnlySpan<byte> initialWeapons = [0, 7, 11, 15, 19, 24];
        for (int row = 0; row < initialWeapons.Length; row++)
        {
            if (vitals.Records[row].Weapon > initialWeapons[row])
            {
                return true;
            }
        }
        return false;
    }

    private static bool? WorldFlag(GameState state, ulong mask)
    {
        NativeWorldEventFlags? flags = state.SavedWorld?.WorldEventFlags116;
        return flags is null || (flags.KnownMask & mask) != mask ? null : (flags.Value & mask) == mask;
    }

    private static bool? TimberManiacs(NativeEventMemory memory, bool? nativeLanguage12)
    {
        if (!memory.HasRepresentedExactBytes(304, 2))
        {
            return null;
        }
        int flags = memory.Read(304, 2).Values[0];
        if ((flags & 0x3BFE) == 0x3BFE || (flags & 0x3BFD) == 0x3BFD)
        {
            return true;
        }
        bool alternateComplete = (flags & 0x37FE) == 0x37FE || (flags & 0x37FD) == 0x37FD;
        // The additional native masks depend on the selected original resource language.
        return alternateComplete ? nativeLanguage12 : false;
    }
}
