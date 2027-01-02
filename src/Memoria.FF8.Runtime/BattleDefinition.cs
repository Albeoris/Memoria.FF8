using System.Collections.Immutable;
using Memoria.Battle;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum BattleAtbMode
{
    Normal,
    TurnBased
}

[JsonConverter(typeof(JsonStringEnumConverter<BattleAssistMode>))]
public enum BattleAssistMode
{
    Off,
    ImmortalPhoenix,
    Remastered
}

public enum BattleGunbladeMode
{
    Manual,
    Automatic
}

public enum BattleOutcome
{
    Active,
    Victory,
    Defeat,
    ScriptedExit,
    Escaped
}

public enum BattleAbility
{
    Attack,
    Magic,
    Draw,
    GuardianForce,
    Item,
    EnemyAbility,
    NativeCommand,
    LimitBreak,
    Technique
}

public enum BattleActionEffect
{
    Damage,
    Heal,
    Revive,
    FullHeal,
    Scan,
    Status,
    RemoveStatus,
    Native
}

public sealed record BattleActionDefinition(BattleAbility Ability, int Id, string Name, BattleActionEffect Effect, int Power, bool Allies, bool AllTargets = false, BattleStatusKind[]? Statuses = null, int DrawResist = 0, int Element = 0, int LevelPowerCoefficient = 0, int ConstantPower = 0, int Level = 1, int DamagePercent = 0, bool Available = true, string? DisplayName = null)
{
    internal int RecipientCount { get; init; } = 1;
    public byte? NativeAttackFlags { get; init; }
    public BattleNativeAction? NativeAction { get; init; }
    public bool? NativeGuardianBoostAvailable { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleGuardianSummon? GuardianSummon { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? GuardianForceSummonDamageLimit { get; init; }
}
public sealed record BattleStock(int Id, int Count);
public sealed record BattleDrawSpell(int Id, int Resistance);

public enum BattleStatusKind
{
    Poison,
    Regen,
    Haste,
    Slow,
    Protect,
    Shell,
    Blind,
    Silence,
    Sleep
}

public sealed record BattleCombatantDefinition
{
    [JsonIgnore]
    public ImmutableArray<BattleTechnique> Techniques { get; init; } = [];
    public CombatModifiers Modifiers { get; init; }
    public CombatGaugeRules? GaugeRules { get; init; }
    public BattleMagicPoints? MagicPoints { get; init; }
    [JsonIgnore]
    public uint? StatusPassiveFlags => MagicPoints is null ? NativePlayerStatRules?.NativeStatusPassiveFlags : 0u;
    public int? MagicRecordId { get; init; }
    public byte? Information246 { get; init; }
    public byte? Information247 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? Information254 { get; init; }
    public BattleNativeEnemySpecial? NativeSpecial { get; init; }
    public BattleNativeCharacterGrowth? NativeGrowth { get; init; }
    public ushort[]? GuardianForceCompatibility { get; init; }
    public int? SceneSlot { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? InitialOriginalEnemyOrdinal { get; init; }
    public bool InitialActive { get; init; } = true;
    public bool InitialHidden { get; init; }
    public bool InitialUntargetable { get; init; }
    public bool InitialSuspended { get; init; }
    public uint NativeCombatantFlags { get; init; }
    public NativeBattleAiDefinition? NativeAi { get; init; }
    public NativeBattleEnemyTemplate? NativeTemplate { get; init; }
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsPlayer { get; init; }
    public int ModelId { get; init; }
    public int Costume { get; init; }
    public int MaximumHp { get; init; } = 100;
    public double MaximumHpMultiplier { get; init; } = 1;
    public int CurrentHp { get; init; } = 100;
    public int Speed { get; init; } = 100;
    public int Attack { get; init; } = 20;
    public int Defense { get; init; } = 5;
    public int AbilityPoints { get; init; }
    public int? RewardSlot { get; init; }
    public BattleEnemyRewardDefinition? Rewards { get; init; }
    public int Level { get; init; } = 1;
    public int Magic { get; init; } = 20;
    public int Spirit { get; init; } = 5;
    public int Evasion { get; init; }
    public int Luck { get; init; }
    public ushort NativeKillCount { get; init; }
    public int Hit { get; init; } = 255;
    public bool? NativeCharacterFlag100 { get; init; }
    public int PhysicalPower { get; init; } = 20;
    public int DrainPercent { get; init; }
    public int ElementAttack { get; init; }
    public int ElementAttackPercent { get; init; }
    public int[] ElementDefenses { get; init; } = [800, 800, 800, 800, 800, 800, 800, 800];
    public BattleStock[] MagicStocks { get; init; } = [];
    public NativeMagicStock[]? NativeMagicInventory { get; init; }
    public NativeBattleDrawSlot[]? NativeDrawSlots { get; init; }
    public BattleDrawSpell[] DrawSpells { get; init; } = [];
    public NativeBattleMugDefinition? NativeMug { get; init; }
    public int[] DrawGuardianForces { get; init; } = [];
    public int InitialAtb { get; init; }
    public int? WeaponId { get; init; }
    public string? WeaponName { get; init; }
    public bool AutoRegen { get; init; }
    public bool AutoRevive { get; init; }
    public bool Hide { get; init; }
    public int[] EquipmentIds { get; init; } = [];
    public BattleAbility[] Abilities { get; init; } = [BattleAbility.Attack];
    public ImmutableArray<BattleNativeCommandBinding> NativeCommands { get; init; } = [];
    public ImmutableArray<byte> NativeCommandSlots { get; init; } = [];
    public BattleNativeLimitDefinition? NativeLimit { get; init; }
    public BattleNativeLimitFamilyDefinition[]? NativeLimitFamilies { get; init; }
    public BattleWeaponProfile? WeaponProfile { get; init; }
    public ImmutableArray<ushort> NativeRenzokukenMagicIds { get; init; } = [];
    public BattleNativeAction? NativeAttack { get; init; }
    public BattleNativePlayerStatRules? NativePlayerStatRules { get; init; }
    public bool NativeStartsWithFullGauge { get; init; }
    public ushort NativeRetainedStatusBits { get; init; }
    public ushort NativeStatus0 { get; init; }
    public ushort? NativeDeathCount { get; init; }
    public uint NativeStatus1 { get; init; }
    public byte[] NativeStatusResistances { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public System.Collections.Immutable.ImmutableArray<int>? ExpandedEnemyBaseStatistics { get; init; }
}

public sealed record BattleDefinition
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsesOriginalEnemySlots { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableSortedDictionary<int, BattleEnemyRosterSource>? AddedEnemySources { get; init; }
    public EncounterCompiledDefinition? EncounterMod { get; init; }
    public bool GuardianFormsEnabled { get; init; }
    public bool LimitOncePerTurn { get; init; }
    [JsonIgnore]
    public bool EffectiveLimitOncePerTurn => LimitOncePerTurn || Tuning.ForceLimitOncePerTurn;
    public bool InvincibilityOncePerBattle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuardianForceOncePerBattle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianForceGrowthRule? GuardianForceGrowth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeRefinementUnlockRule? RefinementUnlockNotification { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeDevourRules? DevourRules { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeGuardianBoostProfile? GuardianBoostProfile { get; init; }
    public BattleEnemyVariantAdmission? EnemyVariantAdmission { get; init; }
    public bool SelphieCardSlots { get; init; }
    public bool DrawOncePerSpell { get; init; }
    public ImmutableArray<BattleGuardianFormResources> GuardianFormResources { get; init; } = [];
    public NativeCharacterVitals? MagicVitals { get; init; }
    public NativeBattleClockRules? NativeClockRules { get; init; }
    public NativeBattleSupportRules? NativeSupportRules { get; init; }
    public NativeBattleRetainedMemory? NativeRetainedMemory { get; init; }
    public NativeVibrationProcessState? NativeVibrationProcess { get; init; }
    public NativeGlobalSoundProcess? NativeGlobalSoundProcess { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleMusicProcessState? NativeMusicProcess { get; init; }
    public ImmutableArray<NativeBattleModuleResource> NativeModuleResources { get; init; } = [];
    public ImmutableArray<NativeBattleDefensiveResource> NativeDefensiveResources { get; init; } = [];
    public ImmutableArray<NativeBattleStaticMeshResource> NativeEffectMeshes { get; init; } = [];
    public ImmutableArray<NativeBattleEffectBinding> NativeEffectCatalog { get; init; } = [];
    public NativeBattleEffectInitializerAsset? NativeCommonEffectTexture { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleArchiveFile? NativeEntryWaveFile { get; init; }
    public NativeBattleArchiveFile? NativeVictoryFile { get; init; }
    public NativeBattleActionCameraRules? NativeActionCameraRules { get; init; }
    public NativeBattleCameraBank? NativeStageCameraBank { get; init; }
    public NativeBattleStageSource? NativeStageSource { get; init; }
    public ImmutableArray<byte> NativeStageCameraSelectors { get; init; } = [];
    public ImmutableArray<byte> NativeStageCameraControl { get; init; } = [];
    public NativeBattleEntryInput? NativeEntry { get; init; }
    public NativeGlobalRandomState? NativeGlobalRandom { get; init; }
    public NativeKnownMagic? NativeKnownMagic { get; init; }
    public NativeScannedModels? NativeScannedModels { get; init; }
    public BattleDropHistory KnownDrops { get; init; } = new();
    public bool? NativeScanAlwaysShow { get; init; }
    public ChocoboWorldMode? ChocoboWorldMode { get; init; }
    public ChocoboRewardLedger ChocoboRewards { get; init; } = new();
    public NativeCardInventory? NativeCards { get; init; }
    public NativeCrtRandomState? NativeCrtRandom { get; init; }
    // Field settlement compares the source seed; live battle resumes after its allocation draws.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public NativeCrtRandomState? NativeCrtRandomAfterInitialization { get; init; }
    public NativeBattleUiRandomState? NativeBattleUiRandom { get; init; }
    public uint? NativeElapsedCounter { get; init; }
    public BattleNativeDevourEffect[] NativeDevourEffects { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public uint? NativeWeaponRecipeBits { get; init; }
    public string?[] NativeCardNames { get; init; } = [];
    public string?[] NativeItemNames { get; init; } = [];
    public byte? NativeSavedBattleFlags { get; init; }
    public byte NativeSavedBattleFlagsKnownMask { get; init; }
    public bool? NativeExamTimerZero { get; init; }
    public NativeExamTimerState? NativeExamTimerAtEntry { get; init; }
    public NativeBattleStatusRules? NativeStatusRules { get; init; }
    public byte? NativeMessageSpeed { get; init; }
    public string?[] NativeGlobalMessages { get; init; } = [];
    public string[] NativeCommandNames { get; init; } = [];
    public uint[]? PersistentAiVariables { get; init; }
    public string Name { get; init; } = "Debug battle";
    public int? StageId { get; init; }
    public int? EncounterId { get; init; }
    public BattleCombatantDefinition[] Combatants { get; init; } = [];

    [JsonIgnore]
    public ImmutableDictionary<byte, BattleCombatantDefinition> PartyReplacementCandidates { get; init; } = ImmutableDictionary<byte, BattleCombatantDefinition>.Empty;

    [JsonIgnore]
    public int EnemySlotCount => UsesOriginalEnemySlots
        ? NativeBattleSlots.FormationSlotCount + (AddedEnemySources?.Count ?? 0)
        : Combatants.Count(actor => !actor.IsPlayer);
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplayLevelRules LevelRules { get; init; } = GameplayLevelRules.Default;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableSortedDictionary<int, int>? FixedEnemyLevels { get; init; }
    public ImmutableSortedDictionary<int, ExpandedEnemyLevelProfile>? ExpandedEnemyLevels { get; init; }
    public BattleActionDefinition[] ActionDefinitions { get; init; } = [];
    public BattleNativeAction[] NativeActions { get; init; } = [];
    public BattleGuardianForceVital[] GuardianForces { get; init; } = [];
    public byte? NativeBattleSpeed { get; init; }
    public uint? NativeSavedOptions { get; init; }
    public Dictionary<byte, byte[]> NativeScanNames { get; init; } = [];
    public Dictionary<string, byte[]> NativeScanActorNames { get; init; } = [];
    public ImmutableArray<byte> NativeInputButtonMap { get; init; } = [];
    public NativePocketStationState? NativePocketStation { get; init; }
    public string? NativeChocoboName { get; init; }
    public NativeLimitProgress? LimitProgress { get; init; }
    public ImmutableArray<BattleNativeRenzokukenResource> NativeRenzokukenResources { get; init; } = [];
    public ImmutableArray<byte> NativeCommandSequences { get; init; } = [];
    public NativeShotAvailabilityState? NativeShotAvailability { get; init; }
    public bool? NativeLimitsDisabled { get; init; }
    public byte? NativeFieldBattleRules { get; init; }
    public BattleStock[] Items { get; init; } = [];
    public NativeItemStock[]? NativeItemInventory { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> NativeBattleItemOrder { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> ArrangedBattleItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleGil? NativeGil { get; init; }
    public byte NativeSeed { get; init; }
    public ushort NativeFlags { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? ExpandedFormationFlags { get; init; }
    public ushort? NativeFieldBattleMode { get; init; }
    public NativeBattleRandomState? InitialRandom { get; init; }
    public GameplayTuning Tuning { get; init; } = new();
    public ImmutableArray<StatusStatModifier> StatusStatModifiers { get; init; } = [];
    public AngelWingPolicy? AngelWingPolicy { get; init; }
    public AngelWingWeaponPolicy? AngelWingWeaponPolicy { get; init; }
    public ImmutableArray<CompelledCommandExclusion> CompelledCommandExclusions { get; init; } = [];
    public ImmutableArray<PostActionHpCost> PostActionHpCosts { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleDrawPolicy? DrawPolicy { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleStatusTimingPolicy? StatusTimingPolicy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? EnemyHpLinearCoefficient { get; init; }
    public int? NativePrimaryDamageLimit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleFormulaRules? FormulaRules { get; init; }
    public NativeBattleDamageStages? NativeDamageStages { get; init; }
    public NativeBattleDamagePreparation? NativeDamagePreparation { get; init; }
    public NativeBattleWeaponDamageRules? NativeWeaponDamage { get; init; }
    public NativeBattleCommandVariant[]? NativeCommandVariants { get; init; }
    public ImmutableDictionary<byte, byte> WeaponSetupAttackTypes { get; init; } = ImmutableDictionary<byte, byte>.Empty;
    public bool ChronoGuard { get; init; }
    public bool DeathGuard { get; init; }
    public bool RareItem { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StrategicPhoenixRecovery { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public BattleAssistMode BattleAssist { get; init; }
    internal bool GuaranteesPhoenixRecovery => StrategicPhoenixRecovery || BattleAssist == BattleAssistMode.ImmortalPhoenix;
}

public enum BattleActionPhase
{
    Windup,
    Recovery
}

public sealed record ExpandedEnemyLevel(int MaximumHp, ImmutableArray<int> BaseStatistics, int AiLevelBand);

public sealed record ExpandedEnemyLevelProfile(ImmutableArray<ExpandedEnemyLevel> Levels, ImmutableArray<ImmutableArray<NativeBattleDrawSlot>> DrawBands);

internal sealed record BattleExpandedAiCallbackRequest(BattleActorReference Actor, byte Stage);

public sealed record BattleAttackCommand(string ActorId, string TargetId, [property: JsonIgnore] BattleTargetRequest TargetRequest, BattleAbility Ability = BattleAbility.Attack, int ActionId = 0, bool DrawCast = false)
{
    internal ImmutableArray<AngelWingTacticCast> AngelWingCasts { get; init; } = [];
    [JsonIgnore]
    internal bool StrategicPhoenix { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StrategicEmergencyCure { get; init; }
    [JsonIgnore]
    internal BattleExpandedAiCallbackRequest? ExpandedAiCallback { get; init; }
    [JsonIgnore]
    internal ImmutableArray<NativeMagicReflectionCast> SecondaryReflectionCasts { get; init; } = [];
    [JsonIgnore]
    internal BattleRosterMutation.Operation? RosterOperation { get; init; }
    public BattleGuardianFormAction? GuardianFormAction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? GuardianFormLearnedAbility { get; init; }
    [JsonIgnore]
    internal bool HasGuardianFormAction => GuardianFormAction is not null || GuardianFormLearnedAbility is not null && NativeQueuedCommand != 38;
    public BattleGuardianFormInvocation? GuardianFormInvocation { get; init; }
    public string? MagicReservationId { get; init; }
    public BattleSmartAttackPreview? SmartAttack { get; init; }
    [System.Text.Json.Serialization.JsonRequired]
    public byte? NativeAiCallbackStage { get; init; }
    public BattleNativeRenzokukenInvocation? NativeRenzokuken { get; init; }
    public BattleNativeDuelInvocation? NativeDuel { get; init; }
    public BattleNativeSlotsRoll? NativeSlots { get; init; }
    [JsonIgnore]
    public ImmutableArray<BattleMagicCastInvocation> MagicCasts { get; init; } = [];
    public int NativeMagicCastMode { get; init; }
    public BattleNativeDrawContext? NativeDraw { get; init; }
    public string? DrawCastTargetId { get; init; }
    public BattleNativePlayerReaction? NativePlayerReaction { get; init; }
    public NativeLimitCallback? NativeLimitCallback { get; init; }
    public BattleNativeGraphicCommand? NativeGraphic { get; init; }
    public BattleIndependentGuardianInvocation? IndependentGuardian { get; init; }
    public byte? NativeQueuedCommand { get; init; }
    public bool FreeNativeMagic { get; init; }
    public int? ReservedNativeItemSlot { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleReservedItemFollowup? NativeItemFollowup { get; init; }
    public BattleNativeSpecialContext? NativeSpecial { get; init; }
    public BattleNativeAction? NativeAction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? DevourCrisisLevel { get; init; }
    public byte? NativeSequence { get; init; }
}
public sealed record BattleActionPresentation(string ActorId, string TargetId, BattleActionPhase Phase, [property: JsonIgnore] BattleTargetRequest TargetRequest, BattleAbility Ability = BattleAbility.Attack, int ActionId = 0, bool DrawCast = false)
{
    internal BattleAttackCommand? FollowUp { get; init; }
    internal ImmutableArray<AngelWingTacticCast> AngelWingCasts { get; init; } = [];
    [JsonIgnore]
    internal bool StrategicPhoenix { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StrategicEmergencyCure { get; init; }
    internal BattleDiagnosticPeriodicStatus? DiagnosticDoomExpiration { get; init; }
    [JsonIgnore]
    internal BattleExpandedAiCallbackRequest? ExpandedAiCallback { get; init; }
    public BattleGuardianFormAction? GuardianFormAction { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? GuardianFormLearnedAbility { get; init; }
    [JsonIgnore]
    internal bool HasGuardianFormAction => GuardianFormAction is not null || GuardianFormLearnedAbility is not null && NativeQueuedCommand != 38;
    public BattleGuardianFormInvocation? GuardianFormInvocation { get; init; }
    public string? MagicReservationId { get; init; }
    public BattleSmartAttackPreview? SmartAttack { get; init; }
    [System.Text.Json.Serialization.JsonRequired]
    public byte? NativeAiCallbackStage { get; init; }
    public BattleNativeRenzokukenInvocation? NativeRenzokuken { get; init; }
    public BattleNativeDuelInvocation? NativeDuel { get; init; }
    public BattleNativeSlotsRoll? NativeSlots { get; init; }
    [JsonIgnore]
    public ImmutableArray<BattleMagicCastInvocation> MagicCasts { get; init; } = [];
    public int NativeMagicCastMode { get; init; }
    public BattleNativeDrawContext? NativeDraw { get; init; }
    public string? DrawCastTargetId { get; init; }
    public BattleNativePlayerReaction? NativePlayerReaction { get; init; }
    public NativeLimitCallback? NativeLimitCallback { get; init; }
    public BattleNativeGraphicCommand? NativeGraphic { get; init; }
    public BattleIndependentGuardianInvocation? IndependentGuardian { get; init; }
    public byte? NativeQueuedCommand { get; init; }
    public bool FreeNativeMagic { get; init; }
    public int? ReservedNativeItemSlot { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleReservedItemFollowup? NativeItemFollowup { get; init; }
    public BattleNativeSpecialContext? NativeSpecial { get; init; }
    public short? GunbladeTriggerTiming { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte? DevourCrisisLevel { get; init; }
    public BattleNativeAction? NativeAction { get; init; }
    public byte? NativeSequence { get; init; }
}
public sealed record BattleEvent(long Frame, string Kind, string? ActorId, string? TargetId, int Amount, string Message, BattleAbility Ability = BattleAbility.Attack)
{
    /// <summary>The magic a successful party Draw stocked or cast, for the Bestiary.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? DrawnMagicId { get; init; }
    /// <summary>The item a successful Mug stole, for the Bestiary.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? StolenItemId { get; init; }
    /// <summary>The kernel Devour effect a successful Devour applied, for the Bestiary.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? DevourEffectId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool DeferredImpact { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ProtectMitigatesDamage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShellMitigatesDamage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleTextIdentity? NativeTextIdentity { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleAiHeapMessage? NativeAiHeapMessage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleLevelChange? LevelChange { get; init; }
    public NativeBattleSequenceSound? NativeSound { get; init; }
    public NativeBattleModuleSound? NativeModuleSound { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NativeUiSound { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleMusicCommandReceipt? NativeMusicCommand { get; init; }
    public bool NativeStopAllSounds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? NativeStopSoundVoice { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleSoundGainRequest? NativeSoundGain { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleFileAudioRequest? NativeFileAudio { get; init; }
    public byte? NativeGraphicMagicId { get; init; }
    public byte? NativeSequence { get; init; }
    public int? NativeMessageMode { get; init; }
    public int NativeMessageDelayFrames { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsEnemyActionTitle { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAutomaticActionTitle { get; init; }
}
public enum BattleAutoReviveState
{
    Ready,
    Pending,
    Spent
}

public sealed record BattleCombatantSnapshot(string Id, int CurrentHp, int Atb)
{
    [JsonIgnore]
    public CombatGauge? Gauge { get; init; }
    public int? AirborneTicks { get; init; }
    public int? MagicPoints { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<int, int>? GroupMagicUses { get; init; }
    public ImmutableDictionary<int, int>? MagicUses { get; init; }
    public ImmutableDictionary<int, int>? MagicRepeatUses { get; init; }
    public byte[] DrawnMagicIds { get; init; } = [];
    public byte? LimitTurnCrisis { get; init; }
    public bool ReceivedInvincibility { get; init; }
    public BattleAutoReviveState AutoReviveState { get; init; }
    public NativeBattleAtbState? NativeAtb { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeRearFacingFreeze? NativeRearFacingFreeze { get; init; }
    public ushort[]? GuardianForceCompatibility { get; init; }
    public NativeBattleStatusSnapshot? NativeStatus { get; init; }
    public BattleStock[] MagicStocks { get; init; } = [];
    public NativeMagicStock[]? NativeMagicInventory { get; init; }
    public NativeBattleDrawSlot[]? NativeDrawSlots { get; init; }
    public NativeBattleParticipantSnapshot? NativeParticipant { get; init; }
}

public sealed record BattleSnapshot
{
    public ImmutableDictionary<int, int> TechniqueDebits { get; init; } = ImmutableDictionary<int, int>.Empty;
    public ImmutableDictionary<string, NativeBattleVector> ReadPresentationInitialPositions()
    {
        return PresentationContinuation?.Resources.NativeGraphics?.Bindings.Where(binding => binding.InitialPosition.HasValue)
            .ToImmutableDictionary(binding => binding.ActorId, binding => binding.InitialPosition!.Value, StringComparer.Ordinal)
            ?? ImmutableDictionary<string, NativeBattleVector>.Empty;
    }

    [JsonIgnore]
    internal BattlePresentationSnapshot? PresentationContinuation { get; init; }
    [JsonIgnore]
    internal BattleSession.BattleLogicalContinuation? LogicalContinuation { get; init; }
    [JsonIgnore]
    internal ImmutableHashSet<BattleStrategicActionUse>? StrategicActionUses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableHashSet<string>? StrategicSelfBerserk { get; init; }
    [JsonIgnore]
    internal ImmutableArray<BattlePartyOccupancyChange> PartyOccupancyChanges { get; init; } = [];
    [JsonIgnore]
    internal ImmutableArray<PartyReplacementDescriptor> PendingPartyReplacements { get; init; } = [];

    public BattleScanKnowledge ScanKnowledge { get; init; } = new();
    public BattleEncounterAllocationState? EncounterAllocation { get; init; }
    public BattleEncounterPolicyState? EncounterPolicies { get; init; }
    public ImmutableDictionary<string, EncounterNativeEventState> EncounterNativeEvents { get; init; } = ImmutableDictionary<string, EncounterNativeEventState>.Empty;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleStorageGraph? StorageGraph { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleDiagnosticTerminalHoldState? DiagnosticTerminalHold { get; init; }
    public BattleOriginalStockDrawOperation[]? OriginalStockDrawOperations { get; init; }
    public NativeBattleEscapeState Escape { get; init; } = new();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleTurnAdvanceRequest? TurnAdvance { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string[]? PendingNativeStatusRefreshes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleGuardianFormsSnapshot? GuardianForms { get; init; }
    public NativeCharacterVitals? MagicVitals { get; init; }
    public NativeExamTimerState? NativeExamTimer { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? NativeHostCallbacks { get; init; }
    public NativeGlobalSoundProcess? NativeGlobalSoundProcess { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleMusicProcessState? NativeMusicProcess { get; init; }
    public NativeVibrationProcessState? NativeVibrationProcess { get; init; }
    [System.Text.Json.Serialization.JsonRequired]
    public NativeBattleActionMemory? NativeActionMemory { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattlePresentationStatusMemory? NativePresentationStatusMemory { get; init; }
    [System.Text.Json.Serialization.JsonRequired]
    public NativeBattlePartyStatusMirrors? NativePartyStatusMirrors { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleAiLocalMemory? NativeAiLocals { get; init; }
    [System.Text.Json.Serialization.JsonRequired]
    public NativeBattleActionScratch? NativeActionScratch { get; init; }
    [System.Text.Json.Serialization.JsonRequired]
    public System.Collections.Immutable.ImmutableArray<byte?> NativeElementAttack { get; init; } = [null, null, null, null, null, null, null];
    [System.Text.Json.Serialization.JsonRequired]
    public byte? NativeReactionOrder { get; init; }
    public NativeBattleClockState? NativeClock { get; init; }
    public NativeBattleSupportState? NativeSupport { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattlePendingEnemyDraw? PendingEnemyDraw { get; init; }
    public NativeBattleTimedAction? NativeTimedAction { get; init; }
    public byte? NativeEntryAdvantage { get; init; }
    public NativeGlobalRandomState? NativeGlobalRandom { get; init; }
    public ulong NativeGlobalRandomCalls { get; init; }
    public NativeKnownMagic? NativeKnownMagic { get; init; }
    public NativeScannedModels? NativeScannedModels { get; init; }
    public ChocoboRewardLedger ChocoboRewards { get; init; } = new();
    public NativeCardInventory? NativeCards { get; init; }
    public NativeCrtRandomState? NativeCrtRandom { get; init; }
    public NativeBattleUiRandomState? NativeBattleUiRandom { get; init; }
    public int Version { get; init; } = 1;
    public BattleDefinition Definition { get; init; } = new();
    public BattleDifficulty Difficulty { get; init; } = BattleDifficulty.Normal;
    public BattleAtbMode Mode { get; init; }
    public BattleGunbladeMode GunbladeMode { get; init; }
    public long Frame { get; init; }
    public BattleOutcome Outcome { get; init; }
    public BattleOutcome? DebugOutcome { get; init; }
    public BattleCombatantSnapshot[] Combatants { get; init; } = [];
    public NativeBattleEnemyAllocation[] NativeAllocations { get; init; } = [];
    public BattleAttackCommand[] QueuedActions { get; init; } = [];
    public BattleActionPresentation? ActiveAction { get; init; }
    public BattleEvent[] Events { get; init; } = [];
    public BattleStock[] Items { get; init; } = [];
    public NativeItemStock[]? NativeItemInventory { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleGil? NativeGil { get; init; }
    [System.Text.Json.Serialization.JsonRequired]
    public BattleEnemyDefeat[] EnemyDefeats { get; init; } = [];

    public NativeBattleRandomState? Random { get; init; }
    public uint[]? NativeAiVariables { get; init; }
    public uint[]? PersistentAiVariables { get; init; }
    public BattleStock[] ScriptedRewards { get; init; } = [];
    public BattleStock[]? NativeRewardItems { get; init; }
    public int[]? NativeVictoryOnlyRewardItemPositions { get; init; }
    public BattleEnemyVariantState? EnemyVariants { get; init; }
    [JsonIgnore]
    internal BattlePreviousTarget? NativeLastAllocatedTarget { get; init; }
    public NativeBattleScriptState NativeScriptState { get; init; } = new();
    public Dictionary<string, string> Taunts { get; init; } = [];
    public BattleNativeLimitState[] NativeLimits { get; init; } = [];
    public BattleNativeSlotsDeal? PendingSlotsDeal { get; init; }
    public BattleGuardianForceVital[] GuardianForces { get; init; } = [];
    public BattleGuardianForceCast[] GuardianForceCasts { get; init; } = [];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public uint SummonedGuardianForceMask { get; init; }
}

public sealed partial class BattleCombatant
{
    internal ushort[]? MutableGuardianForceCompatibility { get; set; }
    internal IReadOnlyList<ushort>? GuardianForceCompatibility => MutableGuardianForceCompatibility;
    private uint nativeCombatantFlags;
    private int currentHp;
    private BattleCombatantDefinition definition;
    private readonly bool useExpandedEnemyTypes;
    private readonly IReadOnlyList<BattleNativeLimitFamilyDefinition>? nativeLimitFamilies;
    internal BattleCombatantDefinition SourceDefinition => definition;
    internal ushort NativeStatus0 { get; set; }
    private uint nativeStatus1;
    internal uint NativeStatus1
    {
        get => nativeStatus1;
        set
        {
            if ((nativeStatus1 & ~value & 0xE0) != 0)
            {
                NativeBarrierHits = NativeBarrierHits.RetainActive(value);
            }
            nativeStatus1 = value;
        }
    }

    internal NativeBattleBarrierHits NativeBarrierHits { get; set; }
    internal bool ReceivedInvincibility { get; set; }
    internal BattleAutoReviveState AutoReviveState { get; set; }
    internal short[] NativeStatusTimers { get; }
    internal byte[] MutableNativeStatusResistances { get; private set; }

    internal BattleCombatant(BattleCombatantDefinition definition, ExpandedEnemyLevelProfile? enemyLevels, bool useExpandedEnemyTypes = false, int savedStatusTimers = 0)
    {
        NativeStatusTimers = Enumerable.Repeat((short)-1111, 14 + savedStatusTimers).ToArray();
        MutableGuardianForceCompatibility = definition.GuardianForceCompatibility?.ToArray();
        this.definition = definition;
        RestoreGauge(null);
        RestoreMagicPoints(null);
        this.useExpandedEnemyTypes = useExpandedEnemyTypes && !definition.IsPlayer;
        nativeLimitFamilies = definition.NativeLimitFamilies is { } families ? Array.AsReadOnly(families) : null;
        ExpandedEnemyLevels = enemyLevels;
        NativePendingReaction = definition.InitialActive ? new(0, 0) : new(null, null);
        MutableNativeStatusResistances = InitialNativeStatusResistances();
        NativeGrowth = definition.NativeGrowth;
        nativeCombatantFlags = definition.NativeCombatantFlags | (definition.NativeTemplate?.NativeCombatantFlags ?? 0);
        if (definition.IsPlayer)
        {
            //48B5F0 initializes players to8801; lifecycle assignment below owns the active bit.
            nativeCombatantFlags |= 0x8800;
        }
        CurrentHp = definition.CurrentHp;
        NativeKillCount = definition.NativeKillCount;
        NativeDeathCount = definition.NativeDeathCount;
        Atb = CurrentHp == 0 ? 0 : definition.InitialAtb;
        NativeStatus0 = (ushort)((definition.NativeTemplate?.NativeStatusAllocation?.Saved ?? definition.NativeStatus0) | definition.NativeRetainedStatusBits);
        RefreshNativeHpStatusFlags();
        NativeStatus1 = ReadInitialBattleStatuses(definition.NativeTemplate?.NativeStatusAllocation);
        if (definition.NativeCharacterFlag100 == true)
        {
            nativeCombatantFlags |= 0x100;
        }
        RestoreMagicInventory(definition.NativeMagicInventory ?? ExpandMagicStocks(definition.MagicStocks));
        RestoreDrawSlots(definition.NativeDrawSlots ?? ExpandDrawSlots(definition.DrawSpells, definition.DrawGuardianForces));
        IsActive = definition.InitialActive;
        Hidden = definition.InitialHidden;
        Untargetable = definition.InitialUntargetable;
        Suspended = definition.InitialSuspended;
        ResolvedNativeLevel = definition.NativeTemplate is not null && definition.InitialActive ? definition.Level : null;
    }

    public string Id => definition.Id;
    public string Name => NativeDisplayNameIndex is int index ? definition.NativeAi!.DisplayNames[index] : definition.Name;
    public bool IsPlayer => definition.IsPlayer;
    public int ModelId => definition.ModelId;
    public int Costume => definition.Costume;
    public ImmutableArray<BattleNativeCommandBinding> NativeCommands => definition.NativeCommands;
    public ImmutableArray<byte> NativeCommandSlots => definition.NativeCommandSlots;
    public BattleNativeLimitDefinition? NativeLimitReadiness => definition.NativeLimit;
    public IReadOnlyList<BattleNativeLimitFamilyDefinition>? NativeLimitFamilies => nativeLimitFamilies;
    public BattleWeaponProfile? WeaponProfile => definition.WeaponProfile;
    public BattleLimitFamily? SelectedNativeLimitFamily { get; internal set; }
    public BattleLimitFamily? ActiveNativeLimitFamily => SelectedNativeLimitFamily ?? definition.NativeLimitFamilies?.FirstOrDefault()?.Family;
    public BattleNativeLimitDefinition? NativeLimit => definition.NativeLimitFamilies is { } families ? families.FirstOrDefault(family => family.Family == SelectedNativeLimitFamily)?.Definition ?? families.FirstOrDefault()?.Definition : definition.NativeLimit;
    public ImmutableArray<ushort> NativeRenzokukenMagicIds => definition.NativeRenzokukenMagicIds;
    public BattleNativeAction? NativeAttack => definition.NativeAttack;
    public int? SceneSlot => definition.SceneSlot;
    public uint NativeCombatantFlags
    {
        get => nativeCombatantFlags;
        internal set => nativeCombatantFlags = value;
    }
    public bool IsActive
    {
        get => (nativeCombatantFlags & 1) != 0;
        internal set => SetNativeCombatantFlag(1, value);
    }
    internal bool NativeHidden => (nativeCombatantFlags & 2) != 0;
    internal bool NativeUntargetable => (nativeCombatantFlags & 0x40) != 0;
    public bool Hidden
    {
        get => AirborneTicks.HasValue || NativeHidden;
        internal set => SetNativeCombatantFlag(2, value);
    }
    public bool Untargetable
    {
        get => AirborneTicks.HasValue || NativeUntargetable;
        internal set => SetNativeCombatantFlag(0x40, value);
    }
    public bool Suspended
    {
        get => (nativeCombatantFlags & 0x80) != 0;
        internal set => SetNativeCombatantFlag(0x80, value);
    }

    private void SetNativeCombatantFlag(uint mask, bool enabled)
    {
        nativeCombatantFlags = enabled ? nativeCombatantFlags | mask : nativeCombatantFlags & ~mask;
    }
    internal NativeBattleAiDefinition? NativeAi => definition.NativeAi;
    internal uint[] AiVariables { get; } = new uint[8];
    internal Dictionary<int, NativeBattleAiActorValue> AiActorReferences { get; } = [];
    internal byte AiTurnCount { get; set; }
    internal string? LastAttackerId { get; set; }
    internal byte? LastNativeHealing { get; set; }
    internal bool NativeAllocationPendingStatistics { get; set; }
    internal NativeBattleLastAction? LastNativeAction { get; set; }
    internal BattlePreviousTarget? PreviousAiTarget { get; set; }
    internal byte? NativeDrawnSpell { get; set; }
    internal BattleAbility? LastAttackerAbility { get; set; }
    internal bool AiDeathHandled { get; set; }
    internal BattleSide Side => IsPlayer ? BattleSide.Allies : BattleSide.Enemies;
    public BattleRosterSlot? Slot { get; private set; }
    public int? NativeActorIndex { get; private set; }

    internal void BindRosterSlot(BattleRosterSlot? slot, bool bindNative = true)
    {
        if (slot is { } assigned && assigned.Side != Side)
        {
            throw new InvalidDataException("The battle slot belongs to a different side.");
        }
        Slot = slot;
        NativeActorIndex = bindNative && slot is { } candidate ? NativeBattleSlots.TryEncode(candidate) : null;
    }

    internal int RequireNativeActorIndex()
    {
        return NativeActorIndex ?? throw new NotSupportedException($"Battle actor {Id} has no original participant binding.");
    }

    internal int? ResolvedNativeLevel { get; set; }
    internal bool NativeLevelReprojected { get; private set; }
    internal ExpandedEnemyLevelProfile? ExpandedEnemyLevels { get; }
    internal byte[] NativeStatMultipliers { get; } = [10, 10, 10, 10, 10, 10];

    internal void RestoreResolvedEncounterCopy(BattleCombatantDefinition resolved)
    {
        definition = resolved;
        ResolvedNativeLevel = resolved.Level;
        NativeLevelReprojected = false;
    }

    internal void BindNativeLevel(int level)
    {
        if (definition.NativeTemplate is null && ExpandedEnemyLevels is { } expanded)
        {
            if (level < 1 || level > expanded.Levels.Length)
            {
                throw new InvalidDataException("Expanded enemy level exceeds its installed level projections.");
            }
            ExpandedEnemyLevel row = expanded.Levels[level - 1];
            ImmutableArray<int> stats = row.BaseStatistics;
            int maximum = definition.MaximumHpMultiplier == 1 ? row.MaximumHp : EncounterActorProperties.ScaleMaximumHp(row.MaximumHp, definition.MaximumHpMultiplier);
            definition = definition with
            {
                Level = level, MaximumHp = maximum, Attack = unchecked((byte)stats[0]), Defense = unchecked((byte)stats[1]),
                Magic = unchecked((byte)stats[2]), Spirit = unchecked((byte)stats[3]), Speed = Math.Max(1, (int)unchecked((byte)stats[4])),
                Evasion = unchecked((byte)stats[5]), ExpandedEnemyBaseStatistics = stats,
                NativeAi = definition.NativeAi is null ? null : definition.NativeAi with { LevelBand = row.AiLevelBand }
            };
            ResolvedNativeLevel = level;
            NativeLevelReprojected = true;
            return;
        }
        NativeBattleEnemyTemplate template = definition.NativeTemplate ?? throw new InvalidDataException("Native reserve allocation lacks its installed level template.");
        if ((uint)level >= template.Levels.Length)
        {
            throw new InvalidDataException("Native reserve level exceeds its installed projection catalog.");
        }
        NativeBattleEnemyLevel projection = template.Levels[level];
        int maximumHp = definition.MaximumHpMultiplier == 1 ? projection.MaximumHp : EncounterActorProperties.ScaleMaximumHp(projection.MaximumHp, definition.MaximumHpMultiplier);
        definition = definition with { Level = level, MaximumHp = maximumHp, Attack = projection.Strength, Defense = projection.Vitality, Magic = projection.Magic, Spirit = projection.Spirit, Speed = Math.Max(1, projection.Speed), Evasion = projection.Evasion, ElementDefenses = projection.ElementDefenses, DrawSpells = projection.DrawSpells, DrawGuardianForces = projection.DrawGuardianForces, NativeAi = definition.NativeAi is null ? null : definition.NativeAi with { LevelBand = projection.AiLevelBand } };
        ResolvedNativeLevel = level;
        NativeLevelReprojected = true;
    }
    internal NativeBattleEnemyTemplate? NativeTemplate => definition.NativeTemplate;
    private byte? EnemyInformationFlags => definition.NativeTemplate?.NativeStatusAllocation?.Information247 ?? definition.Information247;
    public NativeEnemyType EnemyTypes => !IsPlayer && EnemyInformationFlags is byte flags ? NativeEnemyTypeProjection.Read(flags) : NativeEnemyType.None;

    private uint ReadInitialBattleStatuses(NativeBattleStatusAllocation? allocation)
    {
        uint statuses = allocation?.Battle ?? definition.NativeStatus1;
        return useExpandedEnemyTypes && EnemyInformationFlags is byte flags ? NativeEnemyTypeProjection.RemoveReassignedStartupStatuses(statuses, flags) : statuses;
    }

    internal void ResetNativeStatusAllocation()
    {
        NativeBattleStatusAllocation? allocation = definition.NativeTemplate?.NativeStatusAllocation;
        MutableNativeStatusResistances = InitialNativeStatusResistances();
        NativeStatus0 = allocation?.Saved ?? (ushort)(definition.NativeStatus0 | definition.NativeRetainedStatusBits);
        NativeStatus1 = ReadInitialBattleStatuses(allocation);
        NativeBarrierHits = default;
        Array.Fill(NativeStatusTimers, (short)-1111);
    }
    public int MaximumHp => GuardianFormVitals?.MaximumHitPoints ?? definition.MaximumHp;
    internal BattleGuardianFormVitalOwner? GuardianFormVitals { get; set; }
    internal int HumanHitPoints
    {
        get => currentHp;
        set => currentHp = value;
    }
    public int CurrentHp
    {
        get => GuardianFormVitals?.HitPoints ?? currentHp;
        internal set => SetHitPoints(value, recovery: false);
    }

    internal void AddNativeHitPointWord(short amount)
    {
        //487DF0 opcode60 directly adds a sign-extended WORD to the DWORD; no clamp, status refresh or hit callback.
        if (GuardianFormVitals is { } form)
        {
            form.HitPoints = unchecked(form.HitPoints + amount);
        }
        else
        {
            currentHp = unchecked(currentHp + amount);
        }
    }

    internal bool InclusiveLowHitPointThreshold { get; set; }

    internal void SetRecoveredHitPoints(int value)
    {
        SetHitPoints(value, recovery: true);
    }

    private void SetHitPoints(int value, bool recovery)
    {
        if (GuardianFormVitals is { } form)
        {
            form.HitPoints = value;
        }
        else
        {
            currentHp = value;
        }
        RefreshNativeHpStatusFlags(recovery);
    }

    internal void RefreshNativeHpStatusFlags(bool recovery = false)
    {
        //494360 updates the HP flags at the HP commit boundary, not when AI queries the saved WORD.
        NativeStatus0 &= 0xFCFF;
        if (CurrentHp != 0 && IsBelowHitPointThreshold(CurrentHp, MaximumHp >> 1, InclusiveLowHitPointThreshold && !recovery))
        {
            NativeStatus0 |= 0x200;
            if (IsBelowQuarterHitPointThreshold(CurrentHp, MaximumHp, InclusiveLowHitPointThreshold))
            {
                NativeStatus0 |= 0x100;
            }
        }
    }

    public static bool IsBelowQuarterHitPointThreshold(int hitPoints, int maximumHp, bool inclusive)
    {
        return IsBelowHitPointThreshold(hitPoints, maximumHp >> 2, inclusive);
    }

    internal static bool IsBelowHitPointThreshold(int hitPoints, int threshold, bool inclusive)
    {
        return inclusive ? hitPoints <= threshold : hitPoints < threshold;
    }

    public int Speed => ScaleNativeStat(4, definition.Speed);
    public int Attack => checked(ScaleNativeStat(0, definition.Attack) * (GuardianFormVitals?.Adjustments.StrengthPercent ?? 100) / 100);
    public int Defense => ScaleNativeStat(1, definition.Defense);
    public int Level => definition.Level;
    public int Magic => checked(ScaleNativeStat(2, definition.Magic) * (GuardianFormVitals?.Adjustments.MagicPercent ?? 100) / 100);
    public int Spirit => ScaleNativeStat(3, definition.Spirit);
    public int Evasion => ScaleNativeStat(5, definition.Evasion);
    public int Luck => definition.Luck;
    public ushort NativeKillCount { get; internal set; }
    public ushort? NativeDeathCount { get; internal set; }
    public int Hit => definition.Hit;
    public bool? NativeCharacterFlag100 => definition.NativeCharacterFlag100;
    public ushort NativeRetainedStatusBits => definition.NativeRetainedStatusBits;
    //4868C0/486C70 clear Berserk, then copy the complete native WORD to the saved character record.
    public ushort PersistentStatus => (ushort)(NativeStatus0 & ~(ClearBattleExitSavedStatuses | 0x20 | (RecognizesAutoBerserk ? AutoBerserkMarker : 0)));
    internal ushort ClearBattleExitSavedStatuses { get; set; }

    internal const ushort AutoBerserkMarker = 0x80;
    internal bool RecognizesAutoBerserk { get; set; }
    internal bool HasAutoBerserk => RecognizesAutoBerserk && (NativeStatus0 & AutoBerserkMarker) != 0;
    public bool IsBerserk => (NativeStatus0 & 0x20) != 0 || HasAutoBerserk;

    internal ushort ProjectBerserkForControl(ushort saved)
    {
        return RecognizesAutoBerserk && (saved & AutoBerserkMarker) != 0 ? (ushort)(saved | 0x20) : saved;
    }
    internal IReadOnlyList<byte> NativeStatusResistances => GuardianFormVitals is { } form ? form.StatusResistances : MutableNativeStatusResistances;

    private byte[] InitialNativeStatusResistances()
    {
        return definition.NativeStatusResistances.Length == 40 ? definition.NativeStatusResistances.ToArray() : definition.NativeTemplate?.NativeStatusAllocation is { } allocation ? allocation.Resistances.ToArray() : definition.NativeStatusResistances.ToArray();
    }

    internal void SetNativeStatMultiplier(int index, byte multiplier)
    {
        if ((uint)index >= NativeStatMultipliers.Length || IsPlayer)
        {
            throw new NotSupportedException("Native battle AI statistic multiplier requires one of the six enemy statistic rows.");
        }
        if (definition.ExpandedEnemyBaseStatistics is not { Length: 6 } && definition.NativeTemplate?.Levels[Level].BaseStatistics.Length != 6)
        {
            throw new NotSupportedException("Native battle AI statistic multiplier requires the original six pre-byte statistic values.");
        }
        NativeStatMultipliers[index] = multiplier;
    }

    private int ScaleNativeStat(int index, int projected)
    {
        int[]? originalStats = definition.NativeTemplate?.Levels[Level].BaseStatistics;
        System.Collections.Immutable.ImmutableArray<int>? expandedStats = definition.ExpandedEnemyBaseStatistics;
        if (NativeStatMultipliers[index] == 10 && originalStats is not { Length: 6 } && expandedStats is null)
        {
            return projected;
        }
        // The installed template follows Level. The fallback may retain the entry-level projection.
        int original = originalStats is { Length: 6 } ? originalStats[index] : expandedStats is { Length: 6 } expanded ? expanded[index] : projected;
        //48C1C0 multiplies the signed495930 result, divides by10, then caps and writes its lowBYTE.
        return unchecked((byte)Math.Min(255, original * NativeStatMultipliers[index] / 10));
    }
    public int PhysicalPower => definition.PhysicalPower;
    public int DrainPercent => definition.DrainPercent;
    public int ElementAttack => definition.ElementAttack;
    public int ElementAttackPercent => definition.ElementAttackPercent;
    internal IReadOnlyList<int> HumanElementDefenses => Array.AsReadOnly(definition.ElementDefenses);
    public IReadOnlyList<int> ElementDefenses => GuardianFormVitals is { } form ? form.ElementDefenses : HumanElementDefenses;
    internal ReadOnlySpan<int> ElementDefenseSpan => GuardianFormVitals is { } form ? form.ElementDefenses.AsSpan() : definition.ElementDefenses;
    internal int ElementDefenseAt(int index) => ElementDefenseSpan[index];
    private readonly NativeMagicStock[] nativeMagicInventory = Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray();
    internal Func<NativeCharacterVitals>? MagicOwner { get; set; }
    internal Action<NativeCharacterVitals>? SetMagicOwner { get; set; }
    public int? MagicRecordId => definition.MagicRecordId;
    // The story row still identifies an occupant for scripts and results. Its junctions belong to the resident.
    internal int? LoadoutRow => MagicPoints is null ? MagicRecordId : null;
    internal NativeMagicStock[] NativeMagicInventory => MagicOwner is not null && LoadoutRow is int row ? MagicOwner().Records[MagicOwner().MagicSystem.SharedMagicStock ? 0 : row].MagicInventory : nativeMagicInventory;
    public IReadOnlyList<BattleStock> MagicStocks => (MagicOwner is not null && LoadoutRow is int row ? MagicOwner().GetMagicInventory(row) : NativeMagicInventory.AsEnumerable()).Where(stock => stock.SpellId != 0 && stock.Count > 0).Select(stock => new BattleStock(stock.SpellId, stock.Count)).ToArray();
    public IReadOnlyList<NativeMagicStock> NativeMagicSlots => Array.AsReadOnly(NativeMagicInventory);
    public IReadOnlyList<BattleDrawSpell> DrawSpells => nativeDrawSlots.Where(slot => slot.Id is > 0 and < 64).Select(slot => new BattleDrawSpell(slot.Id, slot.Resistance)).ToArray();
    public NativeBattleMugDefinition? NativeMug => definition.NativeTemplate?.NativeMug ?? definition.NativeMug;
    public IReadOnlyList<int> DrawGuardianForces => nativeDrawSlots.Where(slot => slot.Id >= 64).Select(slot => slot.Id - 64).ToArray();
    public int? WeaponId => definition.WeaponId;
    public string? WeaponName => definition.WeaponName;
    public bool AutoRegen => definition.AutoRegen;
    public bool AutoRevive => definition.AutoRevive;
    public bool Hide => definition.Hide;
    public IReadOnlyList<int> EquipmentIds => Array.AsReadOnly(definition.EquipmentIds);
    public IReadOnlyList<BattleAbility> Abilities => Array.AsReadOnly(definition.Abilities);
    public int Atb
    {
        get => AtbGauge?.Display ?? displayAtb;
        internal set
        {
            if (value < Atb)
            {
                LimitTurnCrisis = null;
            }
            if (AtbGauge is { } native)
            {
                AtbGauge = native with { Current = checked((int)((long)native.Maximum * value / BattleSession.AtbMaximum)) };
            }
            else
            {
                displayAtb = value;
            }
        }
    }
    public bool IsBusy { get; internal set; }
    public bool IsAlive => IsActive && (BattleSession.NativeSavedStatusBits(this) & 1) == 0;
    public bool IsEjected => (NativeStatus1 & 0x10000) != 0;
    public bool CanAct => BattleSession.CanNativeBattleActorAct(this);
    public bool IsReady => CanAct && !IsBusy && Atb == BattleSession.AtbMaximum;
}
