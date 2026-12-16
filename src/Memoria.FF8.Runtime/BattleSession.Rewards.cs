using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    private const uint NativeEnemyRewardedFlag = 0x40000;
    private readonly List<BattleEnemyDefeat> enemyDefeats = [];
    private readonly List<BattleStock> nativeRewardItems = [];
    private readonly HashSet<int> nativeVictoryOnlyRewardItemPositions = [];
    public IReadOnlyList<BattleStock> NativeRewardItems => Outcome == BattleOutcome.Escaped && nativeVictoryOnlyRewardItemPositions.Count != 0
        ? nativeRewardItems.Where((_, position) => !nativeVictoryOnlyRewardItemPositions.Contains(position)).ToArray()
        : nativeRewardItems.AsReadOnly();
    public IReadOnlyList<BattleEnemyDefeat> EnemyDefeats => Outcome == BattleOutcome.Escaped && nativeVictoryOnlyRewardItemPositions.Count != 0
        ? enemyDefeats.Select(AdjustEscapedDropPosition).ToArray()
        : enemyDefeats.AsReadOnly();

    private BattleEnemyDefeat AdjustEscapedDropPosition(BattleEnemyDefeat defeat)
    {
        if (defeat.DropBankPosition is not int position)
        {
            return defeat;
        }
        return defeat with { DropBankPosition = position - nativeVictoryOnlyRewardItemPositions.Count(index => index < position) };
    }

    private void ObserveEnemyDefeat(BattleCombatant? actor, BattleCombatant target)
    {
        BattleCombatantDefinition source = target.SourceDefinition;
        if (target.IsPlayer || source.Rewards is not { } rewards)
        {
            return;
        }
        int slot = source.RewardSlot ?? throw new InvalidDataException("Native enemy reward inputs require their actual formation slot.");
        if ((target.NativeCombatantFlags & NativeEnemyRewardedFlag) != 0)
        {
            if (source.NativeAi is not null)
            {
                // Native494410 retains actor flag0x40000 through AI revival; do not award twice.
                return;
            }
            throw new NotSupportedException("Repeated enemy revival rewards require the native per-actor rewarded flag contract.");
        }
        BattleActionPresentation? action = resolvingNativeAction ?? ActiveAction;
        byte? nativeCommand = action?.NativeAction?.Command ?? action?.NativeQueuedCommand ?? (action?.Ability == BattleAbility.Attack ? (byte)1 : null);
        byte? row = actor?.IsPlayer == true ? byte.Parse(actor.Id.AsSpan("party-".Length), System.Globalization.CultureInfo.InvariantCulture) : null;
        BattleDefeatCredit credit = row is null ? BattleDefeatCredit.Unattributed : BattleDefeatCredit.Character;
        byte? guardianForce = null;
        if (row is not null && (nativeCommand == 254 || action is { Ability: BattleAbility.GuardianForce, NativeAction: null }))
        {
            credit = BattleDefeatCredit.GuardianForce;
            guardianForce = checked((byte)(action!.NativeAction is { } native ? native.ActionId - 64 : action.ActionId));
        }
        NativeSharedExperienceBasis? sharedExperience = ObserveSharedExperienceBasis(target, nativeCommand);
        BattleEnemyVariantRewards? variant = ReadEnemyVariantRewards(target);
        if (variant is not null)
        {
            rewards = variant.Apply(rewards);
        }
        // Native494410 grants card486750, then drop486650 before accruing EXP/AP494AF0.
        //Both chance rolls precede their bank-capacity checks. A full item bank suppresses only the rarity roll; stolen800 suppresses both item rolls.
        bool card = rewards.SelectCard(checked((byte)NextRandomByte())) && enemyDefeats.Count(defeat => defeat.CardSelected) < 8;
        sbyte selection = (target.NativeCombatantFlags & 0x800) != 0 ? (sbyte)-1 : rewards.SelectDrop(checked((byte)NextRandomByte())) && nativeRewardItems.Count < 24 ? SelectEnemyItemSlot(variant?.DropWeights) : (sbyte)-1;
        int? dropPosition = selection >= 0 ? nativeRewardItems.Count : null;
        if (selection >= 0)
        {
            nativeRewardItems.Add(rewards.Drop(target.Level, selection));
        }
        BattleEnemyDefeat fact = new(slot, target.Level, credit, row, guardianForce, card, selection) { DropBankPosition = dropPosition, AllocationId = target.Id, NativeCommand = nativeCommand, SharedExperience = sharedExperience };
        if (definition.Tuning.IndividualBattleExperience && nativeCommand is not (7 or 29))
        {
            ushort[] levels = new ushort[NativeCharacterVitals.ExtendedRecordCount];
            foreach (BattleCombatant member in Combatants)
            {
                if (member.Slot is { Side: BattleSide.Allies } occupied)
                {
                    levels[occupied.Position] = checked((ushort)member.Level);
                }
            }
            if (levels.Any(level => level != 0))
            {
                fact = fact with { IndividualExperienceSlotLevels = levels.ToImmutableArray() };
            }
        }
        fact.Validate();
        if (guardianForce is byte id)
        {
            IncrementNativeGuardianForceKill(id);
        }
        enemyDefeats.Add(fact);
        target.NativeCombatantFlags |= NativeEnemyRewardedFlag;
        if (credit == BattleDefeatCredit.Character && actor is not null)
        {
            actor.NativeKillCount = unchecked((ushort)(actor.NativeKillCount + 1));
        }
    }

    private sbyte SelectEnemyItemSlot(BattleEnemyVariantWeights? weights)
    {
        return SelectEnemyItemSlot(weights, checked((byte)NextRandomByte()));
    }

    private sbyte SelectEnemyItemSlot(BattleEnemyVariantWeights? weights, byte sample)
    {
        return weights?.Select(sample) ?? BattleEnemyRewardDefinition.SelectDropSlot(sample, definition.RareItem, definition.Tuning.RareItem);
    }

    private void RestoreEnemyDefeats(BattleEnemyDefeat[] defeats)
    {
        if (defeats is null || defeats.Any(defeat => defeat is null))
        {
            throw new InvalidDataException("Battle snapshot lacks its observed enemy defeat facts.");
        }
        HashSet<string> rewardedAllocations = new(StringComparer.Ordinal);
        foreach (BattleEnemyDefeat defeat in defeats)
        {
            defeat.Validate();
            if (!defeat.IndividualExperienceSlotLevels.IsDefault && !definition.Tuning.IndividualBattleExperience)
            {
                throw new InvalidDataException("Observed individual experience levels require their retained battle rule.");
            }
            if (defeat.SharedExperience is not null && definition.Tuning.SharedExperienceOnDefeat is null)
            {
                throw new InvalidDataException("Adjusted enemy experience requires its retained battle rule.");
            }
            BattleCombatantDefinition source = definition.Combatants.SingleOrDefault(actor => actor.RewardSlot == defeat.Slot && actor.Rewards is not null) ?? throw new InvalidDataException("Observed enemy defeat has no installed reward owner.");
            if (!byId.TryGetValue(defeat.AllocationId ?? source.Id, out BattleCombatant? defeated) || defeated.IsPlayer || defeated.SceneSlot != source.SceneSlot || defeated.SourceDefinition.RewardSlot != source.RewardSlot)
            {
                throw new InvalidDataException("Observed enemy defeat has no matching combatant allocation.");
            }
            if (defeat.SharedExperience is { } experience && experience.ModelId != defeated.ModelId)
            {
                throw new InvalidDataException("Adjusted enemy experience refers to a different resource model.");
            }
            if (!rewardedAllocations.Add(defeated.Id))
            {
                throw new InvalidDataException("Battle snapshot repeats an observed enemy defeat allocation.");
            }
            // A revived expanded enemy can change level while retaining its first defeat's reward operands.
            bool hasHistoricalLevel = source.NativeAi is not null && defeated.ResolvedNativeLevel is not null && (defeated.NativeCombatantFlags & NativeEnemyRewardedFlag) != 0;
            if (defeated.IsAlive && source.NativeAi is null || defeated.Level != defeat.Level && !hasHistoricalLevel)
            {
                throw new InvalidDataException("Observed enemy defeat contradicts its actual combatant state.");
            }
        }
        enemyDefeats.AddRange(defeats);
    }
}
