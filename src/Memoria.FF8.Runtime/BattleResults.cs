using System.Text.Json.Serialization;
using System.Collections.Immutable;
using Memoria.Battle;

namespace Memoria.FF8.Runtime;

public sealed record ScriptedBattleOwner([property: JsonRequired] int FieldId, [property: JsonRequired] int ObjectId, [property: JsonRequired] int ScriptId, [property: JsonRequired] int Operation, [property: JsonRequired] int Flags, [property: JsonRequired] string ProgramHash)
{
    public void Validate()
    {
        if (FieldId < 0 || ObjectId < 0 || ScriptId < 0 || Operation < 0 || Flags is < 0 or > ushort.MaxValue || !BattleEncounterOccurrence.IsHash(ProgramHash))
        {
            throw new InvalidDataException("Scripted encounter fact lacks its original BATTLE owner.");
        }
    }
}

/// <summary>An observed encounter occurrence; it contains no exploration route, RNG or battle input history.</summary>
public sealed record BattleEncounterOccurrence([property: JsonRequired] string OccurrenceId, [property: JsonRequired] int Formation, [property: JsonRequired] string FormationHash, [property: JsonRequired] SceneKind SourceScene, [property: JsonRequired] int SourceFieldId, [property: JsonRequired] long SourceFrame, [property: JsonRequired] string SourceHash, [property: JsonRequired] ScriptedBattleOwner? ScriptedOwner)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(OccurrenceId) || OccurrenceId.Length > 160 || Formation is < 0 or >= 1024 || SourceScene is not (SceneKind.Field or SceneKind.WorldMap) || SourceFieldId < 0 || SourceFrame < 0 || !IsHash(FormationHash) || !IsHash(SourceHash) || ScriptedOwner is not null && (SourceScene != SceneKind.Field || ScriptedOwner.FieldId != SourceFieldId))
        {
            throw new InvalidDataException("Encounter occurrence lacks its identity, source scene or original formation resource.");
        }
        ScriptedOwner?.Validate();
    }

    internal static bool IsHash(string value)
    {
        return value is { Length: 64 } && value.All(Uri.IsHexDigit);
    }
}

public sealed record BattleMagicChange([property: JsonRequired] byte SpellId, [property: JsonRequired] byte CountBefore, [property: JsonRequired] int Change);
public sealed record BattleItemConsumption([property: JsonRequired] byte ItemId, [property: JsonRequired] byte CountBefore, [property: JsonRequired] byte Consumed);
public sealed record NativeBattleGilChange([property: JsonRequired] NativeBattleGil Before, [property: JsonRequired] NativeBattleGil After);
public sealed record BattleEncounterTerminalResult(string Encounter, string GenerationIdentity, string OriginalActorId)
{
    public void Validate(BattleResult result)
    {
        if (string.IsNullOrWhiteSpace(GenerationIdentity) || string.IsNullOrWhiteSpace(OriginalActorId) || result.Encounter.Formation != EncounterBindingResolver.ResolveEncounterId(Encounter) || result.Encounter.SourceScene != SceneKind.Field || result.Encounter.ScriptedOwner is null || result.Outcome != BattleOutcome.Victory || result.NativeResult != 4 || result.DebugVictory || result.RewardPolicy != BattleRewardPolicy.NativeCombat)
        {
            throw new InvalidDataException("Encounter terminal result requires the recognized scripted encounter and its completed native victory.");
        }
    }
}
public sealed record BattlePartyResult([property: JsonRequired] byte Row, [property: JsonRequired] byte CharacterId, [property: JsonRequired] ushort HitPointsBefore, [property: JsonRequired] ushort HitPointsAfter, [property: JsonRequired] ushort StatusBefore, [property: JsonRequired] ushort StatusAfter, [property: JsonRequired] BattleMagicChange[] MagicChanges)
{
    public NativeMagicStock[]? MagicInventoryAfter { get; init; }
    [JsonIgnore]
    public CombatGauge? GaugeAfter { get; init; }
    public int? MagicPointsAfter { get; init; }
}

/// <summary>Observed persistent effects of a completed live encounter. Reward amounts are recomputed from current installed rules.</summary>
public sealed partial record BattleResult([property: JsonRequired] BattleEncounterOccurrence Encounter, [property: JsonRequired] BattleOutcome Outcome, [property: JsonRequired] BattlePartyResult[] Party, [property: JsonRequired] BattleItemConsumption[] ItemConsumptions, [property: JsonRequired] int[] DefeatedEnemySlots, [property: JsonRequired] int[] RewardEligibleGuardianForceIds, [property: JsonRequired] bool DebugVictory, [property: JsonRequired] BattleRewardPolicy RewardPolicy, [property: JsonRequired] BattleEnemyDefeat[] EnemyDefeats)
{
    public GameplayTuning Tuning { get; init; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<int, int> TechniqueDebits { get; init; } = ImmutableDictionary<int, int>.Empty;
    public GuardianForceGrowthRule? GuardianForceGrowth { get; init; }
    public bool SuppressCharacterExperience { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SuppressGuardianSharedExperience { get; init; }
    public byte? NativeResult { get; init; }
    public BattleEncounterTerminalResult? EncounterTerminal { get; init; }
    public BattleNativeGrowthChange[] NativeGrowthChanges { get; init; } = [];
    public BattleNativeCardChange? NativeCardChange { get; init; }
    public ChocoboRewardLedger? ChocoboRewardsBefore { get; init; }
    public ChocoboRewardLedger? ChocoboRewardsAfter { get; init; }
    public NativeCrtRandomState? NativeCrtRandomBefore { get; init; }
    public NativeCrtRandomState? NativeCrtRandomAfter { get; init; }
    public NativeItemStock[]? NativeItemInventoryAfter { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleGilChange? NativeGilChange { get; init; }
    public NativeKnownMagic? NativeKnownMagicBefore { get; init; }
    public NativeKnownMagic? NativeKnownMagicAfter { get; init; }
    public NativeScannedModels? NativeScannedModelsBefore { get; init; }
    public NativeScannedModels? NativeScannedModelsAfter { get; init; }
    public BattleStock[] ScriptedItems { get; init; } = [];
    public BattleStock[]? NativeRewardItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleEnemyVariantState? EnemyVariants { get; init; }
    public BattleEnemyRemainingExperience[] RemainingEnemyExperience { get; init; } = [];
    public uint[]? PersistentAiVariablesBefore { get; init; }
    public uint[]? PersistentAiVariablesAfter { get; init; }
    public NativeBattleScriptState NativeScriptEffects { get; init; } = new();
    public BattleGuardianForceChange[] GuardianForceChanges { get; init; } = [];
    public BattleGuardianForceCompatibilityChange[] GuardianForceCompatibilityChanges { get; init; } = [];

    [JsonRequired]
    public int EnemySlotCount { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsesOriginalEnemySlots { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public System.Collections.Immutable.ImmutableSortedDictionary<int, BattleEnemyRosterSource>? AddedEnemySources { get; init; }
    public System.Collections.Immutable.ImmutableArray<BattlePartyOccupancyChange> PartyOccupancyChanges { get; init; } = [];

    [JsonIgnore]
    public IReadOnlySet<byte> DepartedPartyRows
    {
        get
        {
            HashSet<byte> departed = [];
            foreach (BattlePartyOccupancyChange change in PartyOccupancyChanges)
            {
                departed.Add(change.OutgoingRow);
                if (change.IncomingRow is byte incoming)
                {
                    departed.Remove(incoming);
                }
            }
            return departed;
        }
    }

    public void Validate()
    {
        if (Encounter is null)
        {
            throw new InvalidDataException("Battle outcome requires its observed encounter occurrence.");
        }
        Encounter.Validate();
        if (TechniqueDebits is null || TechniqueDebits.Any(pair => pair.Key < 0 || pair.Value <= 0))
        {
            throw new InvalidDataException("A technique debit requires a valid inventory entry and a positive quantity.");
        }
        if (EnemyVariants is { } variants)
        {
            if (variants.Selections is null || variants.Selections.Keys.Any(model => model is < 0 or > 239) || variants.Random is null)
            {
                throw new InvalidDataException("Battle results require their retained enemy variant selections and random owner.");
            }
            variants.Random.Validate();
        }
        GuardianForceGrowth?.Validate();
        if (SuppressCharacterExperience && Tuning?.UseSavedExperienceSetting != true)
        {
            throw new InvalidDataException("Character experience suppression requires its admitted native settings rule.");
        }
        if (SuppressGuardianSharedExperience && GuardianForceGrowth?.RespectSavedExperienceSetting != true)
        {
            throw new InvalidDataException("GF experience suppression requires its captured growth rule.");
        }
        if (PartyOccupancyChanges.IsDefault || PartyOccupancyChanges.Any(change => change is null || change.Slot.Side != BattleSide.Allies ||
            change.Slot.Position >= ExpandedBattleFormation.MaximumAllies || change.OutgoingRow >= NativeCharacterVitals.ExtendedRecordCount || (change.OutgoingStatus & 0x20) != 0 ||
            change.IncomingRow is byte incoming && (Encounter.Formation != 511 || incoming >= NativeCharacterVitals.NativeRecordCount || incoming == change.OutgoingRow)) ||
            !PartyOccupancyChanges.IsEmpty && RewardPolicy == BattleRewardPolicy.ResearchAutomaticApOnly)
        {
            throw new InvalidDataException("Battle outcome requires ordered native party occupancy facts.");
        }
        int addedCount = AddedEnemySources?.Count ?? 0;
        if (Party is null || Party.Length is < 1 or > ExpandedBattleFormation.MaximumAllies ||
            EnemySlotCount < 1 || EnemySlotCount > ExpandedBattleFormation.MaximumRewardSlots ||
            UsesOriginalEnemySlots && EnemySlotCount != NativeBattleSlots.FormationSlotCount + addedCount ||
            !UsesOriginalEnemySlots && EnemySlotCount > ExpandedBattleFormation.MaximumEnemies)
        {
            throw new InvalidDataException("Battle outcome has an invalid actor or reward slot domain.");
        }
        if (AddedEnemySources is not null)
        {
            if (addedCount > ExpandedBattleFormation.MaximumAddedEnemies ||
                UsesOriginalEnemySlots && !AddedEnemySources.Keys.SequenceEqual(Enumerable.Range(NativeBattleSlots.FormationSlotCount, addedCount)) ||
                AddedEnemySources.Any(entry => entry.Key < 1 || entry.Key >= EnemySlotCount || entry.Value is null))
            {
                throw new InvalidDataException("Battle outcome has invalid added enemy placements.");
            }
            foreach (BattleEnemyRosterSource source in AddedEnemySources.Values)
            {
                source.Validate();
            }
        }
        (Tuning ?? throw new InvalidDataException("Battle reward tuning is missing.")).Validate();
        MagicSystemReceipt?.Validate();
        NativeKnownMagic.ValidateReceipt(NativeKnownMagicBefore, NativeKnownMagicAfter);
        NativeScannedModels.ValidateReceipt(NativeScannedModelsBefore, NativeScannedModelsAfter);
        ValidateNativeSpecialEffects();
        NativeGlobalRandomChange?.Validate();
        ValidateNativeDeathCounts();
        ValidateRemainingEnemyExperience();
        if (NativeItemInventoryAfter is { } finalItems)
        {
            BattleSession.ValidateNativeItemInventory(finalItems);
        }
        if (NativeGilChange is { } gil && (gil.Before is null || gil.After is null || gil.Before == gil.After || !gil.After.IsAtMost(gil.Before) || RewardPolicy == BattleRewardPolicy.ResearchAutomaticApOnly))
        {
            throw new InvalidDataException("Battle Gil change requires observed consumption from the live wallets.");
        }
        if (NativeRewardItems is { } rewardItems)
        {
            NativeBattleRewardDistribution.ValidateItemBank(rewardItems);
            if (rewardItems.Length > 0 && RewardPolicy != BattleRewardPolicy.NativeCombat)
            {
                throw new InvalidDataException("Native item reward pairs require their actual combat reward policy.");
            }
        }
        else if (ScriptedItems is { Length: > 0 })
        {
            throw new InvalidDataException("Battle result requires its explicitly migrated ordered native reward bank when scripted item rewards occurred.");
        }
        if (GuardianForceCompatibilityChanges is null || GuardianForceCompatibilityChanges.Any(change => change is null || Party is null || !Party.Any(member => member.Row == change.Row) || change.Before is not { Length: >= 16 and <= NativeCharacterVitals.MaximumGuardianForceCount } || change.After is null || change.After.Length != change.Before.Length || change.Before.SequenceEqual(change.After)) || GuardianForceCompatibilityChanges.Select(change => change.Row).Distinct().Count() != GuardianForceCompatibilityChanges.Length)
        {
            throw new InvalidDataException("Battle GF compatibility changes require unique party rows and sixteen before/after WORDs.");
        }
        if (GuardianForceChanges is null || GuardianForceChanges.Any(change => change is null || change.Id is < 0 or >= NativeCharacterVitals.MaximumGuardianForceCount || change.HitPointsBefore == change.HitPointsAfter) || GuardianForceChanges.Select(change => change.Id).Distinct().Count() != GuardianForceChanges.Length)
        {
            throw new InvalidDataException("Battle GF HP changes require unique before/after owners.");
        }
        if (NativeResult is byte nativeResult && (nativeResult is < 1 or > 5 || RewardPolicy != BattleRewardPolicy.NativeCombat || Outcome == BattleOutcome.Victory && nativeResult != 4 || Outcome == BattleOutcome.Escaped && nativeResult != 2 || Outcome is BattleOutcome.Defeat or BattleOutcome.ScriptedExit && nativeResult is not (1 or 3 or 5)))
        {
            throw new InvalidDataException("Battle result counter receipt contradicts its native completion.");
        }
        (NativeScriptEffects ?? throw new InvalidDataException("Battle script effects are missing.")).Validate();
        if (RewardPolicy == BattleRewardPolicy.NativeCombat && (Outcome == BattleOutcome.ScriptedExit) != NativeScriptEffects.ScriptedExitRequested)
        {
            throw new InvalidDataException("Native scripted battle exit requires its actual opcode57 request.");
        }
        if ((PersistentAiVariablesBefore is null) != (PersistentAiVariablesAfter is null) || PersistentAiVariablesBefore is { Length: not 8 } || PersistentAiVariablesAfter is { Length: not 8 } || PersistentAiVariablesBefore is not null && RewardPolicy != BattleRewardPolicy.NativeCombat)
        {
            throw new InvalidDataException("Native persistent battle variable effects require their complete before/after owners.");
        }
        if (ScriptedItems is null || ScriptedItems.Any(item => item is null || item.Id is < 1 or > 255 || item.Count is < 1 or > 65535) || ScriptedItems.Select(item => item.Id).Distinct().Count() != ScriptedItems.Length || RewardPolicy != BattleRewardPolicy.NativeCombat && ScriptedItems.Length != 0)
        {
            throw new InvalidDataException("Battle script item rewards require their observed native combat owner.");
        }
        if (Outcome is not (BattleOutcome.Victory or BattleOutcome.Defeat or BattleOutcome.ScriptedExit or BattleOutcome.Escaped) || Party is null || Party.Length < 1 || Party.Length > NativeCharacterVitals.ExtendedRecordCount || Party.Any(member => member is null || member.Row >= NativeCharacterVitals.ExtendedRecordCount || member.CharacterId > 10 || member.MagicChanges is null || member.MagicChanges.Length > 64 || member.MagicChanges.Any(change => change is null || change.SpellId is 0 or >= 64 || change.CountBefore > 100 || change.Change == 0 || change.CountBefore + change.Change is < 0 or > 100) || member.MagicChanges.Select(change => change.SpellId).Distinct().Count() != member.MagicChanges.Length) || Party.Select(member => member.Row).Distinct().Count() != Party.Length || ItemConsumptions is null || ItemConsumptions.Any(item => item is null || item.ItemId == 0 || item.CountBefore is 0 or > 100 || item.Consumed == 0 || item.Consumed > item.CountBefore) || ItemConsumptions.Select(item => item.ItemId).Distinct().Count() != ItemConsumptions.Length || DefeatedEnemySlots is null || DefeatedEnemySlots.Any(slot => (uint)slot >= EnemySlotCount) || DefeatedEnemySlots.Distinct().Count() != DefeatedEnemySlots.Length || RewardEligibleGuardianForceIds is null || RewardEligibleGuardianForceIds.Any(id => id is < 0 or >= NativeCharacterVitals.MaximumGuardianForceCount) || RewardEligibleGuardianForceIds.Distinct().Count() != RewardEligibleGuardianForceIds.Length || Outcome is not (BattleOutcome.Victory or BattleOutcome.Escaped) && RewardEligibleGuardianForceIds.Length != 0 || DebugVictory && (Outcome != BattleOutcome.Victory || RewardEligibleGuardianForceIds.Length != 0))
        {
            throw new InvalidDataException("Invalid factual battle outcome or persistent effect operands.");
        }
        EncounterTerminal?.Validate(this);
        IReadOnlySet<byte> departed = DepartedPartyRows;
        bool partyCanAct = Party.Any(member => !departed.Contains(member.Row) && (member.StatusAfter & 5) == 0);
        if (Outcome == BattleOutcome.Victory && EncounterTerminal is null && !partyCanAct || Outcome == BattleOutcome.Defeat && partyCanAct)
        {
            throw new InvalidDataException("Battle outcome contradicts its observed party HP or KO effects.");
        }
        if (!Enum.IsDefined(RewardPolicy) || EnemyDefeats is null || EnemyDefeats.Any(defeat => defeat is null) || EnemyDefeats.Select(defeat => defeat.AllocationKey).Distinct(StringComparer.Ordinal).Count() != EnemyDefeats.Length || DebugVictory != (RewardPolicy == BattleRewardPolicy.DebugNoRewards) || RewardPolicy != BattleRewardPolicy.NativeCombat && EnemyDefeats.Length != 0 || RewardPolicy == BattleRewardPolicy.ResearchAutomaticApOnly && (Outcome != BattleOutcome.Victory || Encounter.ScriptedOwner is null) || RewardPolicy == BattleRewardPolicy.NativeCombat && !EnemyDefeats.Select(defeat => defeat.Slot).Distinct().Order().SequenceEqual(DefeatedEnemySlots.Order()))
        {
            throw new InvalidDataException("Battle reward policy contradicts its observed native defeats or declared research/debug backend.");
        }
        foreach (BattleEnemyDefeat defeat in EnemyDefeats)
        {
            defeat.Validate();
        }
        ValidateNativeGuardianForceCounters();
    }

    private void ValidateRemainingEnemyExperience()
    {
        const string invalidAllocations = "Remaining enemy experience facts require unique current native escape allocations.";
        if (RemainingEnemyExperience is null || RemainingEnemyExperience.Length > 0 && (RewardPolicy != BattleRewardPolicy.NativeCombat || Outcome != BattleOutcome.Escaped))
        {
            throw new InvalidDataException(invalidAllocations);
        }

        HashSet<int> physicalIndices = [];
        HashSet<int> physicalSourceSlots = [];
        HashSet<int> logicalSourceSlots = [];
        foreach (BattleEnemyRemainingExperience enemy in RemainingEnemyExperience)
        {
            if (enemy is null || enemy.Slot >= EnemySlotCount)
            {
                throw new InvalidDataException(invalidAllocations);
            }
            enemy.Validate();
            if (enemy.NativeIndex is int index)
            {
                if (!physicalIndices.Add(index))
                {
                    throw new InvalidDataException(invalidAllocations);
                }
                physicalSourceSlots.Add(enemy.Slot);
            }
            else if (!logicalSourceSlots.Add(enemy.Slot))
            {
                throw new InvalidDataException(invalidAllocations);
            }
        }
        if (logicalSourceSlots.Overlaps(physicalSourceSlots))
        {
            throw new InvalidDataException(invalidAllocations);
        }
    }

    public BattleResult DeepCopy()
    {
        return this with { MagicSystemReceipt = MagicSystemReceipt?.DeepCopy(), RemainingEnemyExperience = RemainingEnemyExperience.ToArray(), NativeRewardItems = NativeRewardItems?.ToArray(), NativeItemInventoryAfter = NativeItemInventoryAfter?.ToArray(), GuardianForceCompatibilityChanges = GuardianForceCompatibilityChanges.Select(change => change with { Before = change.Before.ToArray(), After = change.After.ToArray() }).ToArray(), GuardianForceChanges = GuardianForceChanges.ToArray(), GuardianForceCounterChanges = GuardianForceCounterChanges.ToArray(), Party = Party.Select(member => member with { MagicChanges = member.MagicChanges.ToArray(), MagicInventoryAfter = member.MagicInventoryAfter?.ToArray() }).ToArray(), ItemConsumptions = ItemConsumptions.ToArray(), DefeatedEnemySlots = DefeatedEnemySlots.ToArray(), RewardEligibleGuardianForceIds = RewardEligibleGuardianForceIds.ToArray(), EnemyDefeats = EnemyDefeats.ToArray(), ScriptedItems = ScriptedItems.ToArray(), PersistentAiVariablesBefore = PersistentAiVariablesBefore?.ToArray(), PersistentAiVariablesAfter = PersistentAiVariablesAfter?.ToArray(), NativeGrowthChanges = NativeGrowthChanges.ToArray(), NativeDeathCountChanges = NativeDeathCountChanges.ToArray(), NativeCardChange = NativeCardChange is { } cardChange ? new(cardChange.Before.DeepCopy(), cardChange.After.DeepCopy()) : null, NativeScriptEffects = NativeScriptEffects.DeepCopy() };
    }
}
