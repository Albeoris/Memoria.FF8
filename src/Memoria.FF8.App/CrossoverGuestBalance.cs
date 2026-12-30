using System.Collections.Immutable;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Joins the FFVII armor and victory owners to the active FFVIII identities.</summary>
internal sealed class CrossoverGuestBalance(Ff7Session session, Func<Ff7GuestBalance> readRules, Func<Ff7GuestBattleSettlementReceipt[]?> readSettlements)
{
    private Ff7BattleReceipt[]? battles;
    private Ff7GuestBattleSettlementReceipt[]? settlements;
    private long[] guestExperience = new long[9];
    private Ff7CharacterState[]? characters;
    private Ff7GuestBalance? rules;
    private IReadOnlyList<Ff7MixedCombatBinding>? mappings;
    private ImmutableArray<NativeCharacterStatPolicy> policies;

    private static Ff7CharacterState Resident(Ff7Progress progress, int story)
    {
        return progress.Characters.Single(character => character.Id == Ff7NativeCharacterIdentity.RecordId(story));
    }

    internal static void ClampHitPoints(NativeCharacterVitals vitals, IEnumerable<int> rows)
    {
        foreach (int row in rows)
        {
            ushort maximum = vitals.GetMagicMaximumHitPoints(row);
            NativeCharacterVital character = vitals.Records[row];
            if (character.HitPoints.Maximum > maximum)
            {
                vitals.Records[row] = character with { HitPoints = new(Math.Min(character.HitPoints.Minimum, maximum), maximum) };
            }
        }
    }

    internal static ImmutableArray<NativeCharacterStatPolicy> InventoryPolicies(LaunchOptions options, CombinedSessionSave source, IEnumerable<CharacterAppearanceMapping> mappings, int maximumLevel)
    {
        using SeventhHeavenMount mount = new();
        Ff7Installation installation = mount.Open(options);
        Ff7GuestBalance balance = Ff7Scene.ReadGuestInventoryBalance(options, installation.Language);
        if (source.Ff7 is null)
        {
            // Read the starting equipment without opening a world or advancing a field script.
            KernelInitialData initial = Ff7InitialGameData.Load(installation);
            return mappings.Select(mapping =>
            {
                KernelCharacterData resident = initial.Characters[Ff7NativeCharacterIdentity.RecordId(mapping.StoryCharacter)];
                int? bracelet = Ff7Session.EquippedMenuItem(resident.Raw.Span, Ff7EquipmentSlot.Armor);
                return CreatePolicy(balance, mapping.AppearanceCharacter, bracelet, resident.Level);
            }).ToImmutableArray();
        }

        Ff7Progress progress = source.Ff7.Progress;
        long[] earned = EarnedExperience(progress.CompletedBattles, source.GuestBattleSettlements);
        Ff7NativeGrowth? growth = null;
        return mappings.Select(mapping =>
        {
            Ff7CharacterState resident = Resident(progress, mapping.StoryCharacter);
            int level = resident.Level;
            if (earned[resident.Id] > 0)
            {
                growth ??= new(KernelGrowthTables.Read(KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path))[2].Data.Span));
                level = Ff7Session.GuestReferenceLevel(resident, earned[resident.Id], growth, maximumLevel);
            }
            int? bracelet = Ff7Session.EquippedMenuItem(resident.NativeRecord, Ff7EquipmentSlot.Armor);
            return CreatePolicy(balance, mapping.AppearanceCharacter, bracelet, level);
        }).ToImmutableArray();
    }

    public ImmutableArray<NativeCharacterStatPolicy> Resolve(IReadOnlyList<Ff7MixedCombatBinding> bindings, Ff7Progress? preview = null)
    {
        Ff7Progress progress = preview ?? session.Progress;
        Ff7GuestBalance current = readRules();
        Ff7GuestBattleSettlementReceipt[]? receipts = readSettlements();
        if (!ReferenceEquals(settlements, receipts) || !ReferenceEquals(battles, progress.CompletedBattles))
        {
            guestExperience = EarnedExperience(progress.CompletedBattles, receipts);
            settlements = receipts;
            battles = progress.CompletedBattles;
            characters = null;
        }
        if (ReferenceEquals(characters, progress.Characters) && ReferenceEquals(rules, current) && mappings is not null && mappings.SequenceEqual(bindings))
        {
            return policies;
        }
        ImmutableArray<NativeCharacterStatPolicy>.Builder result = ImmutableArray.CreateBuilder<NativeCharacterStatPolicy>(bindings.Count);
        foreach (Ff7MixedCombatBinding binding in bindings)
        {
            Ff7CharacterState resident = Resident(progress, binding.StoryCharacter);
            int level = session.GuestReferenceLevel(resident, guestExperience[resident.Id]);
            int? bracelet = session.EquippedMenuItem(resident, Ff7EquipmentSlot.Armor);
            result.Add(CreatePolicy(current, binding.OriginCharacter, bracelet, level));
        }
        ImmutableArray<NativeCharacterStatPolicy> prepared = result.MoveToImmutable();
        if (preview is null)
        {
            policies = prepared;
            rules = current;
            characters = progress.Characters;
            mappings = bindings;
        }
        return prepared;
    }

    internal static long[] EarnedExperience(Ff7BattleReceipt[] battles, Ff7GuestBattleSettlementReceipt[]? receipts)
    {
        long[] earned = new long[9];
        if (receipts is not { Length: > 0 })
        {
            return earned;
        }
        var rewards = battles.ToDictionary(battle => (battle.FieldGeneration, battle.RequestId, battle.Formation), battle => battle.Reward.Experience);
        foreach (Ff7GuestBattleSettlementReceipt receipt in receipts)
        {
            if (receipt.Outcome == Ff7BattleOutcome.Victory && rewards.TryGetValue((receipt.FieldGeneration, receipt.RequestId, checked((ushort)receipt.FormationId)), out uint experience))
            {
                foreach (Ff7GuestBattleSettlementCharacter guest in receipt.GetGuests())
                {
                    if (guest.SettledHp != 0)
                    {
                        earned[Ff7NativeCharacterIdentity.RecordId(guest.StoryCharacter)] += experience;
                    }
                }
            }
        }
        return earned;
    }

    internal static NativeCharacterStatPolicy CreatePolicy(Ff7GuestBalance balance, int character, int? armorItemId, int level)
    {
        int rank = Ff7Session.BraceletRank(balance, armorItemId);
        Ff7GuestDefenseTier defense = balance.DefenseTiers.Last(tier => tier.Rank <= rank);
        ImmutableArray<NativeJunctionScale>.Builder scales = ImmutableArray.CreateBuilder<NativeJunctionScale>(9);
        decimal fraction = rank / 100m;
        for (int slot = 0; slot < 9; slot++)
        {
            // Keep the fractional contribution until the actual spell stock is applied.
            decimal factor = balance.RankExponents[slot] switch
            {
                1 => fraction,
                2 => fraction * fraction,
                decimal exponent => (decimal)Math.Pow((double)fraction, (double)exponent)
            };
            scales.Add(new(balance.JunctionMaxima[slot] * factor, balance.SourceMaxima[slot]));
        }
        int cap = Math.Min(GameplayLevelRules.HighestLevel, level + balance.LevelAllowance);
        return new(character, cap, scales.MoveToImmutable(), balance.ScaleWeaponUpgrade ? rank : 100, defense.ElementalSlots, defense.StatusSlots, balance.BaseOnlyOffensivePercent)
        {
            JunctionRank = rank,
            OffensiveBonusPercent = balance.OffensiveBonusPercent
        };
    }
}
