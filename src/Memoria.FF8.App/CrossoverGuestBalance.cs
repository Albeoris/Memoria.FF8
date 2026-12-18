using System.Collections.Immutable;
using Memoria.FF7.Runtime;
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
        for (int slot = 0; slot < 9; slot++)
        {
            bool quadratic = balance.RankExponents[slot] == 2;
            int numerator = checked(balance.JunctionMaxima[slot] * (quadratic ? rank * rank : rank));
            int denominator = checked(balance.SourceMaxima[slot] * (quadratic ? 10000 : 100));
            scales.Add(new(numerator, denominator));
        }
        int cap = Math.Min(GameplayLevelRules.HighestLevel, level + balance.LevelAllowance);
        return new(character, cap, scales.MoveToImmutable(), balance.ScaleWeaponUpgrade ? rank : 100, defense.ElementalSlots, defense.StatusSlots, balance.BaseOnlyOffensivePercent) { JunctionRank = rank };
    }
}
