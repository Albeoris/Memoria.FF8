using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum BattleRewardPolicy
{
    NativeCombat,
    ResearchAutomaticApOnly,
    DebugNoRewards
}

public enum BattleDefeatCredit
{
    Unattributed,
    Character,
    GuardianForce
}

/// <summary>Observed death and selected reward branches, without action history or random samples.</summary>
public sealed record BattleEnemyDefeat([property: JsonRequired] int Slot, [property: JsonRequired] int Level, [property: JsonRequired] BattleDefeatCredit Credit, [property: JsonRequired] byte? KillerRow, [property: JsonRequired] byte? GuardianForceId, [property: JsonRequired] bool CardSelected, [property: JsonRequired] sbyte DropSelection)
{
    public byte? NativeCommand { get; init; }
    public string? AllocationId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeSharedExperienceBasis? SharedExperience { get; init; }
    public string AllocationKey => AllocationId ?? $"scene-{Slot}";
    public void Validate()
    {
        if (SharedExperience is { ResourceId: < 0 } or { ModelId: < 0 or > 239 } || SharedExperience is not null && NativeCommand is 7 or 29 || Slot is < 0 or >= ExpandedBattleFormation.MaximumRewardSlots || AllocationId is not null && string.IsNullOrWhiteSpace(AllocationId) || Level is < 1 or > GameplayLevelRules.HighestLevel || !Enum.IsDefined(Credit) || KillerRow is >= NativeCharacterVitals.ExtendedRecordCount || GuardianForceId is >= 16 || DropSelection is < -1 or > 3 || Credit == BattleDefeatCredit.Unattributed && (KillerRow is not null || GuardianForceId is not null) || Credit == BattleDefeatCredit.Character && (KillerRow is null || GuardianForceId is not null) || Credit == BattleDefeatCredit.GuardianForce && (KillerRow is null || GuardianForceId is null))
        {
            throw new InvalidDataException("Enemy defeat fact lacks its observed level, credit or selected reward branch.");
        }
    }
}

/// <summary>Current original monster information inputs consumed by494AF0,486650 and486750.</summary>
public sealed record BattleEnemyRewardDefinition(ushort KillExperience, ushort SharedExperience, byte MediumLevel, byte HighLevel, byte CardId, bool GuaranteedCard, byte DropRate, ImmutableArray<BattleStock> Drops)
{
    public void Validate()
    {
        if (CardId >= 110 && CardId != 255 || Drops.IsDefault || Drops.Length != 12 || Drops.Any(stock => stock is null || stock.Id is < 0 or > 255 || stock.Count is < 0 or > 255))
        {
            throw new InvalidDataException("Enemy rewards require the original three four-entry drop tables.");
        }
    }

    public int Tier(int level) => level < MediumLevel ? 0 : level < HighLevel ? 1 : 2;

    public BattleStock Drop(int level, int selection)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfNegative(selection);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(selection, 3);
        return Drops[4 * Tier(level) + selection];
    }

    public bool SelectCard(byte sample) => sample <= (GuaranteedCard ? 255 : 8) && CardId != 255;
    public bool SelectDrop(byte sample) => sample <= DropRate;

    public static sbyte SelectDropSlot(byte sample, bool rareItem, RareItemProbabilities? probabilities = null)
    {
        // Native486650's rare threshold261 is intentionally unreachable for its unsigned byte sample.
        return rareItem ? (probabilities ?? new RareItemProbabilities()).Select(sample) : sample < 178 ? (sbyte)0 : sample < 229 ? (sbyte)1 : sample < 244 ? (sbyte)2 : (sbyte)3;
    }
}

public sealed record BattleExperienceAwards(IReadOnlyDictionary<byte, ushort> Characters, IReadOnlyDictionary<byte, ushort> GuardianForces);

/// <summary>Current enemy operands used to settle shared experience after an escape.</summary>
public sealed record BattleEnemyRemainingExperience(int Slot, int Level, int MaximumHp, int CurrentHp, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? NativeIndex)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ushort? SharedExperience { get; init; }

    public void Validate()
    {
        if (NativeIndex is < 3 or > 6 || Slot < 0 || Slot >= (NativeIndex.HasValue ? NativeBattleSlots.FormationSlotCount : ExpandedBattleFormation.MaximumRewardSlots) || Level is < 1 or > GameplayLevelRules.HighestLevel || MaximumHp < 1 || CurrentHp < 0 || CurrentHp > MaximumHp)
        {
            throw new InvalidDataException("Remaining enemy experience requires its current slot, level and HP operands.");
        }
    }
}
public sealed record BattleRewardOffer(bool IsCard, int Id, int Quantity, bool Accepted);
public sealed record BattleLootOwners(NativeEconomy Economy, NativeCardInventory? Cards, BattleStock[] ItemsGranted, byte[] CardsGranted)
{
    public BattleRewardOffer[] Offers { get; init; } = [];
}

public static class NativeBattleRewardDistribution
{
    public static bool NoExperience(ushort activeFlags, byte formationFlags)
    {
        return (NativeBattleEntryRules.MergeFlags(activeFlags, formationFlags) & 8) != 0;
    }

    public static void ValidateItemBank(IReadOnlyList<BattleStock> items)
    {
        if (items.Count > 24 || items.Any(item => item is null || item.Id is < 0 or > 255 || item.Count is < 0 or > 255))
        {
            throw new InvalidDataException("Native item reward bank requires at most twenty-four ordered BYTE pairs.");
        }
    }

    public static BattleLootOwners Loot(IReadOnlyList<BattleEnemyDefeat> defeats, IReadOnlyDictionary<int, BattleEnemyRewardDefinition> definitions, NativeEconomy economy, NativeCardInventory? cards, IReadOnlyList<BattleStock>? orderedItems = null, NativeItemOrderAliases? itemOrderAliases = null)
    {
        NativeEconomy nextEconomy = economy.DeepCopy();
        NativeCardInventory? nextCards = cards?.DeepCopy();
        List<BattleStock> gathered = [];
        IReadOnlyList<BattleStock> bank = orderedItems ?? defeats.Where(defeat => defeat.DropSelection >= 0).Take(24).Select(defeat => definitions[defeat.Slot].Drop(defeat.Level, defeat.DropSelection)).ToArray();
        ValidateItemBank(bank);
        foreach (BattleStock stock in bank)
        {
            // Original4A6680 stops at the first zero item in the native reward bank.
            if (stock.Id == 0)
            {
                break;
            }
            if (stock.Count == 0)
            {
                continue;
            }
            int index = gathered.FindIndex(item => item.Id == stock.Id);
            if (index < 0)
            {
                gathered.Add(stock);
            }
            else
            {
                gathered[index] = stock with { Count = unchecked((byte)(gathered[index].Count + stock.Count)) };
            }
        }
        List<BattleRewardOffer> offers = [];
        List<BattleStock> granted = [];
        foreach (BattleStock item in gathered)
        {
            int before = nextEconomy.Items.FirstOrDefault(stock => stock.ItemId == item.Id)?.Count ?? 0;
            nextEconomy = nextEconomy.AddItem(item.Id, item.Count, out int nativeResult);
            offers.Add(new BattleRewardOffer(false, item.Id, item.Count, nativeResult == 0));
            nextEconomy = nextEconomy.UpdateItemOrder(item.Id, itemOrderAliases);
            int after = nextEconomy.Items.FirstOrDefault(stock => stock.ItemId == item.Id)?.Count ?? 0;
            if (after > before)
            {
                granted.Add(item with { Count = after - before });
            }
        }
        List<byte> grantedCards = [];
        foreach (BattleEnemyDefeat defeat in defeats.Where(defeat => defeat.CardSelected).Take(8))
        {
            byte id = definitions[defeat.Slot].CardId;
            if (id == 255)
            {
                break;
            }
            NativeCardInventory owner = nextCards ?? throw new InvalidDataException("Selected battle card rewards require their actual native card inventory owner.");
            nextCards = owner.Acquire(id, out int result);
            offers.Add(new BattleRewardOffer(true, id, 1, result == 0));
            if (result == 0)
            {
                grantedCards.Add(id);
            }
        }
        return new BattleLootOwners(nextEconomy, nextCards, granted.ToArray(), grantedCards.ToArray()) { Offers = offers.ToArray() };
    }

    public static BattleExperienceAwards Experience(IReadOnlyList<BattleEnemyDefeat> defeats, NativeCharacterVitals vitals, IReadOnlyDictionary<int, BattleEnemyRewardDefinition> definitions, bool noExperience, IReadOnlyList<BattleEnemyRemainingExperience>? remainingEnemies = null, GameplayTuning? tuning = null, IReadOnlyList<byte>? battleRows = null, NewGamePlusRewardRules? newGamePlusRewards = null, GuardianForceGrowthRule? guardianGrowth = null, bool suppressGuardianSharedExperience = false, bool suppressCharacterExperience = false)
    {
        return ExperienceForParticipatingParty(defeats, vitals, definitions, noExperience, remainingEnemies, tuning, battleRows, null, newGamePlusRewards, guardianGrowth, suppressGuardianSharedExperience, suppressCharacterExperience);
    }

    internal static BattleExperienceAwards ExperienceForParticipatingParty(IReadOnlyList<BattleEnemyDefeat> defeats, NativeCharacterVitals vitals, IReadOnlyDictionary<int, BattleEnemyRewardDefinition> definitions, bool noExperience, IReadOnlyList<BattleEnemyRemainingExperience>? remainingEnemies, GameplayTuning? tuning, IReadOnlyList<byte>? battleRows, IReadOnlyList<byte>? participatingRows, NewGamePlusRewardRules? newGamePlusRewards, GuardianForceGrowthRule? guardianGrowth, bool suppressGuardianSharedExperience, bool suppressCharacterExperience)
    {
        newGamePlusRewards?.Validate();
        tuning ??= new();
        tuning.Validate();
        if (tuning.SharedExperienceOnDefeat is null && (defeats.Any(defeat => defeat.SharedExperience is not null) || remainingEnemies?.Any(enemy => enemy.SharedExperience.HasValue) == true))
        {
            throw new InvalidDataException("Adjusted enemy experience requires its retained battle rule.");
        }
        guardianGrowth?.Validate();
        vitals.Validate();
        IReadOnlyList<byte> party = battleRows ?? vitals.CombatParty.Where(row => row != 255).ToArray();
        IReadOnlyList<byte> creditOwners = participatingRows ?? party;
        if (party.Count == 0)
        {
            throw new InvalidDataException("Battle experience requires its actual nonempty combat party.");
        }
        int averageLevel = party.Sum(row => vitals.CharacterLevel(vitals.Records[row])) / party.Count;
        Dictionary<byte, int> personal = [];
        Dictionary<byte, int> guardian = [];
        int shared = 0;
        foreach (BattleEnemyDefeat defeat in defeats)
        {
            defeat.Validate();
            BattleEnemyRewardDefinition definition = definitions[defeat.Slot];
            //494AF0's Card29 and Devour7 branches grant AP without accruing either EXP bank.
            if (defeat.NativeCommand is 7 or 29)
            {
                continue;
            }
            ushort sharedBasis = defeat.SharedExperience?.Value ?? definition.SharedExperience;
            shared = Accumulate(shared, ScaledExperience(sharedBasis, defeat.Level, averageLevel, tuning.SharedExperienceScaleLimit), newGamePlusRewards);
            // The final slots receive shared EXP, but earlier owners can still have credited a defeat.
            if (defeat.KillerRow is byte killerRow && !creditOwners.Contains(killerRow))
            {
                throw new InvalidDataException("Enemy defeat credit belongs to a character outside the actual battle party.");
            }
            //494AF0 retains shared EXP but skips personal EXP for internal0, automatic GF245 and scripted death246.
            if (defeat.Credit == BattleDefeatCredit.Character && defeat.NativeCommand is not (0 or 245 or 246))
            {
                byte row = defeat.KillerRow!.Value;
                int level = vitals.CharacterLevel(vitals.Records[row]);
                personal[row] = Accumulate(personal.GetValueOrDefault(row), ScaledExperience(definition.KillExperience, defeat.Level, level), newGamePlusRewards);
            }
            else if (defeat.Credit == BattleDefeatCredit.GuardianForce)
            {
                byte id = defeat.GuardianForceId!.Value;
                if (!vitals.Records[defeat.KillerRow!.Value].Junction.GuardianForceAssignments.Contains(id))
                {
                    throw new InvalidDataException("GF defeat credit requires its actual junctioned summoner.");
                }
                int level = NativeStatDefinitions.Level(vitals.GuardianForces[id].Experience, vitals.Definitions.GuardianForces[id]);
                guardian[id] = Accumulate(guardian.GetValueOrDefault(id), ScaledExperience(definition.KillExperience, defeat.Level, level), newGamePlusRewards);
            }
        }
        foreach (BattleEnemyRemainingExperience enemy in remainingEnemies ?? [])
        {
            enemy.Validate();
            ushort basis = enemy.SharedExperience ?? definitions[enemy.Slot].SharedExperience;
            if (basis == 0 || enemy.CurrentHp == enemy.MaximumHp)
            {
                continue;
            }
            int scaled = 5 * basis * enemy.Level / averageLevel - basis;
            int lostHp = enemy.MaximumHp - enemy.CurrentHp;
            int partial;
            if (tuning.SharedExperienceScaleLimit is int limit)
            {
                scaled = Math.Min(scaled, limit);
                partial = scaled;
                if (enemy.CurrentHp != 0)
                {
                    int product = unchecked(lostHp * scaled);
                    partial = (product < 0 ? int.MaxValue : product) / enemy.MaximumHp;
                }
            }
            else
            {
                partial = enemy.Level > GameplayLevelRules.DefaultMaximumLevel ? (int)((long)lostHp * scaled / enemy.MaximumHp) : unchecked(lostHp * scaled) / enemy.MaximumHp;
            }
            ushort amount = LimitExperience(partial, enemy.Level);
            shared = Accumulate(shared, amount, newGamePlusRewards);
        }
        Dictionary<byte, int> characters = [];
        foreach (byte row in party)
        {
            NativeCharacterVital character = vitals.Records[row];
            if (!suppressCharacterExperience && (character.Status & 5) == 0)
            {
                uint passive = (tuning.ExperienceBoostPassiveMask | tuning.ExperienceBlockPassiveMask) == 0 ? 0 : vitals.Definitions.EquippedStatusPassiveFlags(character.Junction.Abilities);
                if ((passive & tuning.ExperienceBlockPassiveMask) == 0)
                {
                    int characterShare = (passive & tuning.ExperienceBoostPassiveMask) != 0 ? checked(shared * 2) : shared;
                    int subtotal = checked(characterShare + personal.GetValueOrDefault(row));
                    characters[row] = newGamePlusRewards is null ? unchecked((ushort)subtotal) : subtotal;
                }
            }
            if ((character.Status & 1) != 0 && (character.Status & 4) != 0)
            {
                continue;
            }
            int[] assigned = character.Junction.GuardianForceAssignments.ToArray();
            foreach (int id in assigned)
            {
                byte guardianId = checked((byte)id);
                if (vitals.GuardianForces[id].HitPoints == 0)
                {
                    // The result distributor clears a defeated GF's finishing-blow bank as well as withholding its shared EXP.
                    guardian.Remove(guardianId);
                    continue;
                }
                int share = suppressGuardianSharedExperience ? 0 : shared / assigned.Length;
                if (guardianGrowth?.AppliesTo(vitals.GuardianForces[id]) == true)
                {
                    share = guardianGrowth.ScaleSharedExperience(share, nativeWidth: newGamePlusRewards is null);
                }
                int subtotal = checked(guardian.GetValueOrDefault(guardianId) + share);
                guardian[guardianId] = newGamePlusRewards is null ? unchecked((ushort)subtotal) : subtotal;
            }
        }
        return noExperience ? new BattleExperienceAwards(new Dictionary<byte, ushort>(), new Dictionary<byte, ushort>()) : new BattleExperienceAwards(ScaleAwards(characters, tuning.ExperienceMultiplier, newGamePlusRewards), ScaleAwards(guardian, tuning.GuardianExperienceMultiplier, newGamePlusRewards));
    }

    private static Dictionary<byte, ushort> ScaleAwards(Dictionary<byte, int> awards, int multiplier, NewGamePlusRewardRules? newGamePlusRewards)
    {
        return awards.ToDictionary(pair => pair.Key, pair => newGamePlusRewards?.ScaleExperience(pair.Value) ?? checked((ushort)Math.Min(ushort.MaxValue, (long)pair.Value * multiplier)));
    }

    private static ushort ScaledExperience(ushort basis, int enemyLevel, int recipientLevel, int? limit = null)
    {
        if (basis == 0)
        {
            return 0;
        }
        int value = 5 * basis * enemyLevel / recipientLevel - basis;
        return LimitExperience(limit is int cap ? Math.Min(value, cap) : value, enemyLevel);
    }

    private static ushort LimitExperience(int amount, int enemyLevel)
    {
        if (enemyLevel > GameplayLevelRules.DefaultMaximumLevel)
        {
            return (ushort)Math.Clamp(amount, 1, 60000);
        }
        return amount < 1 ? (ushort)1 : Math.Min(unchecked((ushort)amount), (ushort)60000);
    }

    private static int Accumulate(int accumulated, ushort amount, NewGamePlusRewardRules? newGamePlusRewards)
    {
        // Legacy reward banks retain their original WORD arithmetic. New Game+ resolves the whole recipient subtotal before applying the award cap.
        return newGamePlusRewards is null ? Math.Min(unchecked((ushort)(accumulated + amount)), (ushort)60000) : checked(accumulated + amount);
    }
}
