using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Buffers.Binary;
using Memoria.Battle;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public enum Ff7BattleOutcome
{
    Fighting,
    Victory,
    Defeat,
    Escaped
}

public sealed record Ff7BattleActorState(int Identity, Ff7BattleAiActor Actor, ushort Gauge, byte[] AiMemory, bool AwaitingTurn = false, bool Defending = false, Ff7BattleStatusTimers Timers = default, byte LimitGauge = 0, Dictionary<byte, int>? AllUses = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CombatGauge? VisitorGauge { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? VisitorOriginSlot { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7VisitorJump? VisitorJump { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleStolenAssets? StolenAssets { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PlayerTheftConsumed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ProvokedByGuest { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RemovedFromParty { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7CaitTransformStats? CaitTransform { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7VincentBattleForm? VincentForm { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Morphed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public sbyte AttackModifier { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public sbyte MagicModifier { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public sbyte EvasionModifier { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public sbyte DefensiveModifier { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public uint LearnedEnemySkills { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<byte, int>? SummonUses { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<byte, int>? QuadraMagicUses { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<int, byte>? FinalAttackUses { get; init; }
    public int? SuccessorSlot { get; init; }
    public uint StatusProtection { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ManipulationController { get; init; }
    public byte? ReflectionCount { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleParameterOperation? ParameterStatus { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ushort? OriginSavedStatuses { get; init; }
    public bool ParameterStatusInitialized { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReceivedGuestInvincibility { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PendingGuestAutoRevive { get; init; }
}
public sealed record Ff7BattleActionState(Ff7BattleQueuedCommand Command, long StartedAt, int Animation, bool Applied = false, BattleActionPoseState? Pose = null, Ff7BattleTargetCallbacks? Reactions = null, Ff7BattleMotion? Motion = null, Ff7BattleFireState? Fire = null, Ff7BattleIceState? Ice = null, Ff7BattleBoltState? Bolt = null, Ff7BattleCureState? Cure = null, Ff7BattleBraverState? Braver = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort MimeTargets { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ElectromagStarted { get; init; }
    public bool GuestPresentationOnly { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuestPlayerTheft { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ResourceProjectilePending { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool InsufficientMpMessagePending { get; init; }

    public ushort GuestAppliedTargets { get; init; }
    public int? FacingYaw { get; init; }
    public Ff7BattleReactionState? TargetReactions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? AttachedTargetBone { get; init; }
    public Ff7BattleHit? PendingDisplayHit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<Ff7BattleHit>? PendingDamagePopups { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<Ff7BattleHit>? RemainingStrikes { get; init; }
    public Ff7BattleGrenadeState? Grenade { get; init; }
    public bool GrenadeStarted { get; init; }
    public Ff7BattleGuestLimitState? GuestLimit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleGuestContinuationState? GuestContinuation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleGuestCompositeState? GuestComposite { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? GuestAttackTargetCue { get; init; }
    public Ff7BattleBeatRushState? BeatRushEffect { get; init; }
    public Ff7BattleBigShotState? BigShot { get; init; }
    public Ff7BattleSmokeShotState? SmokeShot { get; init; }
    public Ff7BattleSmogState? Smog { get; init; }
    public Ff7BattleDestroyedState? Destroyed { get; init; }
    public Ff7BattleSearchScopeState? SearchScope { get; init; }
    public Ff7BattleRocketState? Rockets { get; init; }
    public bool SilkStarted { get; init; }
    public bool WaveStarted { get; init; }
    public bool EnergyBallStarted { get; init; }
    public bool HellBubblesStarted { get; init; }
    public bool TailLaserStarted { get; init; }
    public bool BeamGunStarted { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool PrimaryEffectStarted { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int EffectRowCount { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort EffectHitMask { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort SecondaryTargets { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort LivingTargetsAtStart { get; init; }
    public bool BigBomberStarted { get; init; }
    public bool LaserCannonStarted { get; init; }
    public bool CrossSlashStarted { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MindblowStarted { get; init; }
    public int? DelayedEffectFrames { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSummonPresentation? Summon { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? ResolvedSummonAttack { get; init; }
    public bool PrimaryCallbacksRunning { get; init; }
    public bool EffectRunning => PrimaryCallbacksRunning || Fire is { Completed: false } || Ice is { Completed: false } || Bolt is { Completed: false } || Cure is { Completed: false } || Braver is { Completed: false } || BeatRushEffect is { Completed: false } || BigShot is { Completed: false } || SmokeShot is { Completed: false } || Smog is { Completed: false } || Destroyed is { Completed: false } || SearchScope is { Completed: false } || Rockets is { Completed: false };
}
public sealed record Ff7BattleHit(int Source, int Target, ushort AttackId, Ff7BattleDamageResult Damage, long Tick)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SuppressNumericPopup { get; init; }
    public int? NativeResultMarker { get; init; }
}
public sealed record Ff7BattleReaction(int Slot, long Tick);
public sealed record Ff7BattleLimitSelection(int Slot, ushort Targets, Ff7BeatRushReel Reel);
public sealed record Ff7BattleSnapshot(long RequestId, int FormationId, byte Layout, long Tick, Ff7BattleActorState[] Actors, Ff7BattleRngState Random, Ff7BattleCommandQueueState Queue, Ff7InventorySlot[] Inventory, Ff7BattleActionState? Action = null, Ff7BattleHit? LastHit = null, Ff7BattleOutcome Outcome = Ff7BattleOutcome.Fighting, Ff7BattleReaction? Reaction = null, Ff7BattleLimitSelection? BeatRush = null, short BeatRushPosition = 0, Ff7BattleEscapeState Escape = default, bool EscapeBlocked = false, ushort RequestFlags = 0, byte RequestMode = 0, int? EntryMusicTrack = null, Ff7BattleMessageState? Messages = null, int TerminalFrames = 0, long? EscapePoseStarted = null, [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] Ff7BattleGuestVitalsBinding? GuestVitals = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EscapeSpellPending { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<int, int>? VisitorStockSpent { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int VisitorSuccessfulThefts { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<short> BeatRushPositions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7CaitSlotsState CaitSlots { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte PendingPartyRemoval { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte LuckySevensStrikes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long LuckySevensMessageUntil { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort GuestObservedEnemyDefeats { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? EquipmentOpeningProcessed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleGuestSupportClock? GuestAutomaticSupport { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleMimeAction[]? MimeHistory { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleEconomyState? Economy { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? InitialFormationId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleSizePresentation? ActorSizePresentation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? NativeBattleSpeed { get; init; }
    public Ff7BattleGlobalStatusClock? GlobalStatusClock { get; init; }
    public System.Collections.Immutable.ImmutableArray<Ff7BattleGuestMagicSequence> GuestMagicSequences { get; init; } = [];
    public long NextMagicSequenceId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleQueueEntry? PendingGuestDispatch { get; init; }
    public Ff7ResolvedEnemyExtension[]? EnemyExtensions { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[]? EnemyReferencePartyLevels { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7EnemyLevelRules? EnemyLevelRules { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MaximumCharacterLevel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? SelectedReadyPlayer { get; init; }
    public byte[]? AiGlobalMemory { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattlePartyChange? PartyChange { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FormationSuppressesRewards { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleAiMasks? AiMasks { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ushort? WithdrawnMask { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? PartyAiAliases { get; init; }
    public byte[]? AiSaveBank1 { get; init; }
    public byte[]? AiSaveBankDirty { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ushort[]? AiSaveBankExtendedDirty { get; init; }
    public byte[]? FormationAiMemory { get; init; }
    public byte FormationAiPending { get; init; }
    public ushort? CounterProcessedMask { get; init; }
    public byte? ImprisonedType { get; init; }
    public Ff7BattleCameraPresentation? Camera { get; init; }
    public Ff7BattleIntroState? Intro { get; init; }
    public Ff7BattleActorMotionState? ActorMotion { get; init; }
    public Ff7BattleActorModelState[] ActorModels { get; init; } = [];
    public int ModelPrimaryTarget { get; init; }
    public byte? ActorFadeDuration { get; init; }
    public Ff7BattleHit? DisplayedHit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<Ff7BattleDamagePopup>? ReleasedDamagePopups { get; init; }
    public bool GuestAttackUsed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7GuestMonsterDefeat[]? GuestMonsterDefeats { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7MonsterCardReward[]? PendingMonsterCards { get; init; }
    public bool GuestPresentationAttached { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleGuestProjection? GuestProjection { get; init; }
    public byte? GuestBaseDexterity { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? GuestLimitReadyAt { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort GuestKillsObserved { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort GuestDeathsObserved { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleGuestSlotState[]? GuestSlots { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleGuestOriginStatus[]? GuestOriginStatuses { get; init; }
    public byte OriginStatusClockRemainder { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public uint? GuestProjectedBattleMask { get; init; }

    public IReadOnlyList<Ff7BattleGuestSlotState> GetGuestSlotStates()
    {
        return GuestSlots ?? (GuestVitals is { } binding ? [GetSingleGuestSlotState(binding)] : []);
    }

    internal Ff7BattleGuestSlotState GetSingleGuestSlotState(Ff7BattleGuestVitalsBinding binding)
        => new(binding, GuestProjection, GuestBaseDexterity, GuestLimitReadyAt) { KillsObserved = GuestKillsObserved, DeathsObserved = GuestDeathsObserved };

    public Ff7BattleSoundState? Sounds { get; init; }
    public Ff7BattleSoundReceipt[] SoundRequests { get; init; } = [];
    public short[]? SoundProjectedX { get; init; }
    public int SoundAttacker { get; init; }
    public short BigShotChargeRotation { get; init; }
    public short BigShotCounterRotation { get; init; }
    public Ff7BattleHitmarkState[] Hitmarks { get; init; } = [];
    public Ff7BattleSecondaryState? SecondaryEffects { get; init; }
    public Ff7BattlePrimaryState? PrimaryEffects { get; init; }
    public short SilkDirection { get; init; } = 1;
    public Ff7BattleStageFadeState? StageFade { get; init; }
    public Ff7BattleStageFadeState? RenderStageFade { get; init; }
    public short SearchScopeScaleCounter { get; init; }
    public bool ActionClockPaused { get; init; }
    public bool CursorSuppressedByAction { get; init; }
    public bool CursorSuppressionUsed { get; init; }
}

/// <summary>One FFVII encounter, bound to a single field request and its native physical actor slots.</summary>
public sealed partial class Ff7BattleSession
{
    private readonly IReadOnlyList<KernelSection> kernel;
    private readonly SceneBattleData nativeBattleData;
    private readonly Ff7BattleRng random;
    private readonly Ff7BattleSystemMessages? systemMessages;
    private readonly Ff7BattleCommandResources? commandResources;
    private readonly bool japaneseText;
    private readonly IFf7TextLocalizer? localizer;
    private readonly Ff7Installation? installation;
    private readonly ushort battleEscapes;
    internal uint ElapsedSeconds { get; set; }
    private readonly IReadOnlyList<Ff7CharacterState> storyCharacters;
    private readonly Ff7BattleAnimationResources? animations;
    private readonly IReadOnlyList<Ff7BattleAttack> limits;
    private readonly IReadOnlyList<byte> beatRushSymbols;
    private readonly Ff7BattlePlayerStats?[] party = new Ff7BattlePlayerStats?[3];
    private readonly Ff7CharacterState?[] characters = new Ff7CharacterState?[3];
    private readonly string?[] displayNames = new string?[3];
    private readonly int[] actorSlotIndices = new int[10];
    private readonly int partyActorCount;
    private readonly ConcurrentDictionary<int, string> enemyNames = new(1, 6);
    private readonly ConcurrentDictionary<int, string> attackNames = new(1, 32);
    private readonly int[] limitDivisors = new int[3];
    private int speedDenominator;
    public const int LogicUpdatesPerSecond = 60;
    public const int LogicUpdatesPerPresentation = 4;
    private Ff7BattleSnapshot state;
    internal object ResultVersion => state;

    public Ff7BattleSession(SceneFormation formation, Ff7Progress progress, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> materiaModifiers, long requestId, ushort requestFlags = 0, Ff7BattleSnapshot? snapshot = null, Ff7BattleAnimationResources? animations = null, IReadOnlyList<Ff7BattleAttack>? limits = null, IReadOnlyList<byte>? beatRushSymbols = null, byte requestMode = 0, int? musicTrack = null, short bigShotChargeRotation = 0, short bigShotCounterRotation = 0, short searchScopeScaleCounter = 0, Ff7BattleCameraScriptResources? cameraScripts = null, byte cameraPresentationCounter = 0, short silkDirection = 1, Ff7EnemyExtensionCatalog? enemyExtensions = null, IReadOnlyList<int>? enemyExtensionPartyLevels = null, byte[]? initialSaveBank1 = null, Ff7BattleSnapshot? previousFormation = null, Ff7BattleSystemMessages? systemMessages = null, Ff7BattleCommandResources? commandResources = null, Ff7EnemyLevelRules? enemyLevelRules = null, IReadOnlySet<int>? guestEquipmentSlots = null, IReadOnlyList<Ff7BattleGuestSlotState>? openingGuests = null, bool japaneseText = false, Ff7Installation? installation = null, IReadOnlyList<Ff7BattleVisitor>? battleVisitors = null)
    {
        Formation = formation;
        nativeBattleData = SceneBattleData.Read(formation);
        Ff7EnemyLevelRules? retainedLevelRules = snapshot is not null ? snapshot.EnemyLevelRules : previousFormation?.EnemyLevelRules ?? enemyLevelRules;
        retainedLevelRules?.Validate();
        Ff7EnemyLevelRules activeLevelRules = retainedLevelRules ?? new();
        int? maximumCharacterLevel = (snapshot, previousFormation) switch
        {
            ({ } current, _) => current.MaximumCharacterLevel,
            (_, { } previous) => previous.MaximumCharacterLevel,
            _ when activeLevelRules.CapFixedEnemyLevels || enemyExtensions?.ScalesLevels == true => activeLevelRules.MaximumCharacterLevel,
            _ => null
        };
        Ff7BattleSnapshot? retainedEncounter = snapshot ?? previousFormation;
        IReadOnlyList<Ff7BattleGuestSlotState>? referenceGuests = retainedEncounter?.GetGuestSlotStates() ?? openingGuests;
        BindVisitors(battleVisitors, progress.Party, referenceGuests);
        int[] referenceLevels = retainedEncounter?.EnemyReferencePartyLevels?.ToArray() ?? enemyExtensionPartyLevels?.ToArray() ?? Enumerable.Range(0, progress.Party.Length)
            .Where(slot => progress.Party[slot] != 255)
            .Select(slot => visitors.TryGetValue(slot, out Ff7BattleVisitor? visitor) ? visitor.Stats.Actor.Level : referenceGuests?.Where(guest => guest.Binding.HostSlot == slot).Select(guest => (int?)guest.Binding.Level).SingleOrDefault() ?? progress.Characters.Single(character => character.Id == Ff7NativeCharacterIdentity.RecordId(progress.Party[slot])).Level)
            .ToArray();
        Ff7ResolvedEnemyExtension[] resolvedExtensions = snapshot is null ? ResolveEnemyExtensions(nativeBattleData, enemyExtensions, referenceLevels, activeLevelRules) : snapshot.EnemyExtensions ?? [];
        Data = ApplyEnemyExtensions(nativeBattleData, resolvedExtensions, retainedLevelRules);
        Formation = formation with { EnemyRewards = formation.EnemyRewards.Select(reward => Data.Enemies.FirstOrDefault(e => e.Placement.EnemyId == reward.EnemyId)?.Rewards ?? reward).ToArray() };
        this.kernel = kernel;
        this.systemMessages = systemMessages;
        this.commandResources = commandResources;
        this.japaneseText = japaneseText;
        this.installation = installation;
        battleEscapes = progress.BattleEscapes;
        ElapsedSeconds = progress.Clock?.ElapsedSeconds ?? 0;
        localizer = installation?.Localizer;
        storyCharacters = progress.Characters;
        this.animations = animations;
        this.cameraScripts = cameraScripts;
        this.limits = limits ?? [];
        this.beatRushSymbols = beatRushSymbols ?? [];
        byte nativeBattleSpeed = snapshot?.NativeBattleSpeed ?? progress.NativeBattleSpeed ?? Ff7Progress.DefaultNativeBattleSpeed;
        if (snapshot is null)
        {
            progress = Ff7NativePartyRecovery.Publish(progress, Ff7MateriaResources.ReadRecords(kernel), materiaModifiers).Progress;
        }
        if (guestEquipmentSlots is not null)
        {
            this.guestEquipmentSlots.UnionWith(guestEquipmentSlots);
            this.guestEquipmentSlots.ExceptWith(visitors.Keys);
        }
        if (referenceGuests is not null)
        {
            this.guestEquipmentSlots.UnionWith(referenceGuests.Select(guest => guest.Binding.HostSlot));
        }
        List<Ff7BattleActorState> initialActors = [];
        List<byte> partyDexterity = [];
        for (int slot = 0; slot < characters.Length; slot++)
        {
            int id = progress.Party[slot];
            if (id == 255)
            {
                continue;
            }
            Ff7CharacterState character = progress.Characters.Single(character => character.Id == Ff7NativeCharacterIdentity.RecordId(id));
            visitors.TryGetValue(slot, out Ff7BattleVisitor? visitor);
            bool resident = !this.guestEquipmentSlots.Contains(slot);
            Ff7BattlePlayerStats stats = visitor?.Stats ?? Ff7NativeBattlePlayerStats.Create(character, kernel, materiaModifiers, requireBattleEffects: resident);
            if (maximumCharacterLevel is int cap && stats.Actor.Level > cap)
            {
                stats = stats with { Actor = stats.Actor with { Level = (ushort)cap } };
            }
            characters[slot] = character;
            displayNames[slot] = visitor?.Name ?? Ff7CharacterDisplayName.Resolve(progress.Characters, id, japaneseText, installation);
            party[slot] = stats;
            limitDivisors[slot] = Ff7NativeBattleLimits.ReadGaugeDivisor(character, kernel);
            partyDexterity.Add(visitor?.Stats.Actor.Dexterity ?? referenceGuests?.Where(guest => guest.Binding.HostSlot == slot).Select(guest => guest.BaseDexterity).SingleOrDefault() ?? character.NativeRecord[6]);
            ReadOnlySpan<byte> record = character.NativeRecord;
            uint hp = visitor?.Hp ?? (uint)character.HitPoints;
            uint initialEquipmentStatuses = resident && snapshot is null && previousFormation is null && hp != 0 ? stats.Equipment.InitialStatuses : 0;
            uint statuses = stats.Actor.Statuses | initialEquipmentStatuses | (hp == 0 ? 1u : 0u);
            uint conditions = stats.Actor.BackRow ? 0x48u : 8u;
            initialActors.Add(new(id, new(slot, statuses, conditions, visitor?.Mp ?? (ushort)character.MagicPoints, visitor?.MaximumMp ?? BinaryPrimitives.ReadUInt16LittleEndian(record[58..]), hp, visitor?.MaximumHp ?? BinaryPrimitives.ReadUInt16LittleEndian(record[56..]), stats.Actor.Defense, stats.Actor.MagicDefense, Variant: (byte)(id + 0x10), HurtAction: 5) { ExperienceReward = 0, GilReward = 0 }, 0, [], Timers: Ff7NativeBattleStatusClock.Apply(default, 0, initialEquipmentStatuses), LimitGauge: visitor is null ? record[15] : (byte)0, AllUses: visitor?.GroupUses() ?? (resident ? new(Ff7NativeBattleAll.ReadActions(character, kernel)) : null)) { VisitorOriginSlot = visitor?.OriginSlot, VisitorGauge = visitor?.Gauge?.Initial });
        }
        partyActorCount = initialActors.Count;
        speedDenominator = Ff7NativeAtb.SpeedDenominator(partyDexterity.ToArray());
        foreach (Ff7NativeEnemyState enemy in Ff7NativeEnemyInitialization.Create(Data))
        {
            Ff7BattleAiActor actor = new(enemy.ActorSlot, enemy.Statuses, enemy.Conditions, enemy.MagicPoints, enemy.MaxMagicPoints, enemy.HitPoints, enemy.MaxHitPoints, enemy.Defense, enemy.MagicDefense, IdleAction: enemy.IdleAction, HurtAction: enemy.HurtAction);
            initialActors.Add(new(enemy.EnemyId, actor with { ExperienceReward = Ff7BattleAi.ReadExperienceReward(Data, actor), GilReward = Ff7BattleAi.ReadGilReward(Data, actor) }, 0, []));
        }
        // The encounter never changes its physical roster or the order of its actor/model rows.
        // Restored and projected state may replace the actual arrays, so retain indices only.
        Array.Fill(actorSlotIndices, -1);
        for (int index = 0; index < initialActors.Count; index++)
        {
            actorSlotIndices[initialActors[index].Actor.Slot] = index;
        }
        random = new(kernel[2].Data.Span, snapshot?.Random ?? previousFormation?.Random ?? Ff7BattleRng.BeginBattle(progress.BattleRng?.CrtSeed ?? 1));
        if ((snapshot ?? previousFormation) is { VisitorSuccessfulThefts: < 0 })
        {
            throw new InvalidDataException("A visiting party cannot have a negative theft count.");
        }
        if ((snapshot ?? previousFormation)?.VisitorStockSpent is { } spent)
        {
            sourceInventory.Restore(spent);
        }
        if (snapshot is not null)
        {
            snapshot = RestoreProjectilePresentation(snapshot);
            ValidateSnapshot(snapshot, requestId, initialActors);
            ValidateManipulationSnapshot(snapshot);
            byte[] aliases = snapshot.PartyAiAliases ?? progress.PartyAiAliases ?? Ff7KernelBattleAi.RestoreDeclaredAliases(kernel[2].Data, snapshot.Actors.Where(actor => actor.Actor.Slot < 3).Select(actor => actor.Identity));
            state = CopySnapshot(snapshot with { NativeBattleSpeed = nativeBattleSpeed, PartyAiAliases = aliases, EnemyReferencePartyLevels = referenceLevels });
            state = state with { Actors = state.Actors.Select(actor => RestoreVisitor(actor) with { Actor = actor.Actor with { ExperienceReward = Ff7BattleAi.ReadExperienceReward(Data, actor.Actor), GilReward = Ff7BattleAi.ReadGilReward(Data, actor.Actor) } }).ToArray() };
            RestoreGuestStatusProjection();
            RestoreNativeAiState(initialSaveBank1, progress.Gil);
            RestoreEconomyState();
            RefreshGuestSpeedDenominator();
            InitializeActorModels(snapshot.Tick == 0);
            InitializeCamera(cameraPresentationCounter, snapshot.Tick == 0);
            if (animations is not null)
            {
                EnsurePrimaryEffects();
                RestoreGrenadePresentation();
            }
            return;
        }
        byte layout = Ff7NativeAtb.ResolveLayout(formation.Layout, formation.BattleFlags, (requestFlags & 4) != 0);
        state = new(requestId, formation.FormationId, layout, 0, initialActors.ToArray(), random.Capture(), Ff7BattleCommandQueueState.Create(), (Ff7InventorySlot[])progress.Inventory.Clone(), Escape: Ff7NativeBattleEscape.Start(formation, Ff7NativeAtb.BattleTypeForLayout(layout)), RequestFlags: requestFlags, RequestMode: requestMode, EntryMusicTrack: musicTrack) { BigShotChargeRotation = bigShotChargeRotation, BigShotCounterRotation = bigShotCounterRotation, SearchScopeScaleCounter = searchScopeScaleCounter, SilkDirection = silkDirection, EnemyExtensions = resolvedExtensions, EnemyReferencePartyLevels = referenceLevels, EnemyLevelRules = retainedLevelRules, MaximumCharacterLevel = maximumCharacterLevel, NativeBattleSpeed = nativeBattleSpeed };
        state = state with { PartyAiAliases = progress.PartyAiAliases?.ToArray() ?? Ff7KernelBattleAi.InitialAliases() };
        state = state with { GuestProjectedBattleMask = Ff7GuestBattleStatuses.SupportedOriginBattle };
        if (previousFormation is null && openingGuests is not null)
        {
            foreach (Ff7BattleGuestSlotState guest in openingGuests)
            {
                BindGuestVitals(guest.Binding);
                SetGuestSlotState(guest);
            }
        }
        Ff7BattleAiActor[] setup = Ff7NativeAtb.ApplyFormationConditions(layout, state.Actors.Select(actor => actor.Actor).ToArray(), Data);
        for (int index = 0; index < setup.Length; index++)
        {
            Ff7BattleActorState actor = state.Actors[index];
            state.Actors[index] = actor with { Actor = setup[index] };
        }
        if (previousFormation is not null)
        {
            CarryFormationState(previousFormation);
            state = state with { VisitorStockSpent = previousFormation.VisitorStockSpent, VisitorSuccessfulThefts = previousFormation.VisitorSuccessfulThefts };
        }
        RestoreNativeAiState(initialSaveBank1, progress.Gil, fresh: true);
        RestoreEconomyState();
        foreach (Ff7BattleActorState actor in state.Actors.Where(actor => actor.Actor.Slot < 3 && IsAlive(actor)).ToArray())
        {
            InvokeAi(actor.Actor.Slot, 0);
        }
        InitializeNativeEnemyAi();
        FlushFormationAi();
        InitializeFormationControl(progress);
        RefreshNativeAiMasks();
        Ff7BattleAiMasks masks = Ff7BattleAiCallbacks.ProjectActiveMasks(state.Actors, NativeImprisonedType);
        if (previousFormation is null)
        {
            ushort[] gauges = Ff7NativeAtb.InitializeForLayout(masks.TurnEligible, layout, false, random);
            foreach (Ff7BattleActorState actor in state.Actors)
            {
                Replace(actor with { Gauge = gauges[actor.Actor.Slot] });
            }
        }
        else
        {
            for (int slot = 4; slot < Ff7NativeAtb.SlotCount; slot++)
            {
                ushort gauge = (ushort)((0x80 + (random.NextByte() * 0x40 >> 8)) << 8);
                if (state.Actors.FirstOrDefault(actor => actor.Actor.Slot == slot) is { } actor)
                {
                    Replace(actor with { Gauge = gauge });
                }
            }
        }
        InitializeActorModels(true);
        InitializeCamera(cameraPresentationCounter, true);
        if (animations is not null)
        {
            EnsurePrimaryEffects();
        }
    }

    public SceneFormation Formation { get; }
    public SceneBattleData Data { get; private set; }
    public byte Layout => state.Layout;
    private byte NativeBattleSpeed => state.NativeBattleSpeed.GetValueOrDefault(Ff7Progress.DefaultNativeBattleSpeed);
    public long Tick => state.Tick;
    public short BigShotChargeRotation => state.BigShotChargeRotation;
    public short BigShotCounterRotation => state.BigShotCounterRotation;
    public short SearchScopeScaleCounter => state.SearchScopeScaleCounter;
    public short SilkDirection => state.SilkDirection;
    public long PresentationTick => (Tick + LogicUpdatesPerPresentation - 1) / LogicUpdatesPerPresentation;
    public Ff7BattleOutcome Outcome => state.Outcome;
    public bool RewardsSuppressed => PartyChangeAccepted || state.FormationSuppressesRewards || RequestSuppressesRewards(state.RequestFlags);
    internal static bool RequestSuppressesRewards(ushort flags) => (flags & 0x80) != 0;
    private (Ff7BattleActorState[]? Source, IReadOnlyList<Ff7BattleActorState>? View) actorView;

    public IReadOnlyList<Ff7BattleActorState> Actors
    {
        get
        {
            Ff7BattleActorState[] source = state.Actors;
            if (!ReferenceEquals(actorView.Source, source))
            {
                actorView = (source, Array.AsReadOnly(source));
            }
            return actorView.View!;
        }
    }
    public Ff7BattleActionState? Action => state.Action;
    public Ff7BattleHit? LastHit => state.LastHit;
    public Ff7BattleHit? DisplayedHit => state.DisplayedHit;
    public Ff7BattleReaction? Reaction => state.Reaction;
    public string? Message => Tick < state.LuckySevensMessageUntil ? systemMessages?.ReadPlainMessage(Ff7BattleSystemMessages.LuckySevens) : state.Messages?.Visible;
    public Ff7BattleActionTitle? ActionTitle => state.PrimaryEffects?.ActionTitle;

    public string SceneAttackName(int slot) => attackNames.GetOrAdd(slot, static (key, battle) =>
    {
        SceneBattleAttack attack = battle.Data.Attacks.Single(attack => attack.Slot == key);
        return battle.localizer?.Find(Ff7TextKeys.SceneAttack(battle.Data.FormationId / 4, key)) ?? Ff7BattleText.Decode(attack.Name.Span, battle.japaneseText, fixedWidth: true);
    }, this);
    public bool EscapeBlocked => state.EscapeBlocked;
    public bool EscapeInProgress => state.EscapePoseStarted is not null;
    private bool EscapePartyCanMove => state.Actors.Any(actor => actor.Actor.Slot < 3 && CanAct(actor) && (actor.Actor.Statuses & 0x400) == 0);
    private bool EscapePincerBlocked => Ff7NativeAtb.BattleTypeForLayout(Layout) == 4 && state.Actors.Where(actor => actor.Actor.Slot >= 4 && IsAlive(actor)).Select(actor => FacingGroup(actor.Actor)).Distinct().Count() > 1;
    public bool CanAttemptEscape => Outcome == Ff7BattleOutcome.Fighting && Ff7NativeBattleEscape.IsAllowed(Formation, (state.RequestFlags & 8) != 0) && EscapePartyCanMove && !EscapePincerBlocked;
    public bool ReturnsAfterDefeat => state.RequestMode != 0;
    public int? MusicTrack => Outcome switch
    {
        Ff7BattleOutcome.Victory when CelebrateVictory && (state.RequestFlags & 0x20) == 0 => 46,
        Ff7BattleOutcome.Defeat when !ReturnsAfterDefeat => 58,
        _ => state.EntryMusicTrack
    };
    public bool ResultReady => !FormationTransitionReady && Outcome != Ff7BattleOutcome.Fighting && state.TerminalFrames >= TerminalDuration && EconomyTerminalReady;
    public int? ReadyPlayer => ReadReadyPlayer()?.Actor.Slot;

    private Ff7BattleActorState? ReadReadyPlayer()
    {
        if (IntroActive || PartyChangePending || Outcome != Ff7BattleOutcome.Fighting || BeatRushSelecting || CaitSlotsSelecting || HasReservedGuestDispatch)
        {
            return null;
        }
        if (state.SelectedReadyPlayer is int slot)
        {
            foreach (Ff7BattleActorState actor in state.Actors)
            {
                if (actor.Actor.Slot != slot)
                {
                    continue;
                }
                if (IsReadyPlayer(actor))
                {
                    return actor;
                }
                break;
            }
        }
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (IsReadyPlayer(actor))
            {
                return actor;
            }
        }
        return null;
    }

    private bool IsReadyPlayer(Ff7BattleActorState actor)
    {
        return actor.Actor.Slot < 3 && (actor.Actor.Conditions & 0x10) == 0 && actor.AwaitingTurn && CanAct(actor) &&
            GetGuestAttack(actor.Actor.Slot) is not IFf7BattleGuestProcess { ProcessActive: true } && !HasCompelledPlayerTurn(actor);
    }

    public bool CycleReadyPlayer()
    {
        if (ReadReadyPlayer() is not { } current)
        {
            return false;
        }
        int slot = current.Actor.Slot;
        Ff7BattleActorState? next = state.Actors.FirstOrDefault(actor => actor.Actor.Slot > slot && IsReadyPlayer(actor))
            ?? state.Actors.FirstOrDefault(IsReadyPlayer);
        if (next is null || next.Actor.Slot == slot)
        {
            return false;
        }
        if (GetGuestAttack(next.Actor.Slot) is IFf7BattleGuestLimit { RerollOnReselect: true })
        {
            ObserveGuestLimitReady(next, null, reroll: true);
        }
        state = state with { SelectedReadyPlayer = next.Actor.Slot };
        return true;
    }
    public bool BeatRushSelecting => Outcome == Ff7BattleOutcome.Fighting && state.BeatRush is { Reel.Stopped: false };
    public Ff7BeatRushSlot? BeatRushVisible => state.BeatRush?.Reel.ReadVisibleSymbol(beatRushSymbols);
    public IReadOnlyList<Ff7TifaReelResult> TifaReels => state.BeatRush?.Reel.ReadVisibleSymbols(beatRushSymbols) ?? [];
    public long RequestId => state.RequestId;

    private bool CelebrateVictory => !PartyChangeAccepted && Formation.NextBattleId == -1 && (Formation.BattleFlags & 8) != 0 && (state.RequestFlags & 0x100) == 0;
    private int TerminalDuration => Outcome switch
    {
        Ff7BattleOutcome.Victory when CelebrateVictory => 49,
        Ff7BattleOutcome.Escaped => 8,
        Ff7BattleOutcome.Defeat => 30,
        _ => 1
    };

    public Ff7BattleSnapshot Capture()
    {
        return CopySnapshot(state with { Random = random.Capture() });
    }

    public string Name(int slot)
    {
        if (GetGuestBinding(slot) is { } guest)
        {
            return guest.OriginName;
        }
        if (slot < 3)
        {
            return displayNames[slot]!;
        }
        return enemyNames.GetOrAdd(slot, static (key, battle) =>
        {
            SceneEnemyReward reward = battle.Enemy(key).Rewards;
            return battle.localizer?.Find(Ff7TextKeys.SceneEnemy(battle.Data.FormationId / 4, reward.EnemyId)) ?? Ff7BattleText.Decode(reward.Name.Span, battle.japaneseText, fixedWidth: true);
        }, this);
    }

    public int WeaponModel(int slot) => WeaponModelSelector(slot) & 15;

    private byte WeaponModelSelector(int slot) => WeaponModelSelector(characters[slot]!, kernel);

    internal static byte WeaponModelSelector(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        int weaponId = character.NativeRecord[28];
        return kernel[5].Data.Span[weaponId * 44 + 9];
    }

    internal void ApplyWorldCountdownExpiry()
    {
        if (Outcome == Ff7BattleOutcome.Fighting && (state.RequestFlags & 2) != 0)
        {
            state = state with { Outcome = Ff7BattleOutcome.Defeat, Action = null };
        }
    }

    public void Advance(bool waitForCommand = false, bool confirmLimit = false, bool escapeHeld = false, bool turnBased = false)
    {
        if (PartyChangePending)
        {
            return;
        }
        if (HasReservedGuestDispatch)
        {
            if (Outcome != Ff7BattleOutcome.Fighting)
            {
                ResumeGuestDispatch();
                state = state with { PendingGuestDispatch = null };
                CancelUnavailableMagicSequences();
                return;
            }
            state = state with { Tick = checked(state.Tick + 1) };
            AdvanceGuestAttack();
            if ((Tick - 1) % LogicUpdatesPerPresentation == 0)
            {
                BeginCameraPresentation();
                if (ResumeGuestDispatch())
                {
                    state = state with { PendingGuestDispatch = null };
                    FinishBattleUpdate(waitForCommand, confirmLimit, escapeHeld, turnBased, presentationDue: true);
                }
                else
                {
                    AdvanceReservedGuestPresentation();
                }
            }
            return;
        }
        PresentedGuestContacts = [];
        CancelUnavailableMagicSequences();
        if (Outcome != Ff7BattleOutcome.Fighting)
        {
            if (state.TerminalFrames < TerminalDuration || !EconomyTerminalReady)
            {
                state = state with { Tick = checked(state.Tick + 1) };
                AdvanceEconomyLogic();
                if ((Tick - 1) % LogicUpdatesPerPresentation == 0)
                {
                    AdvanceTerminalEconomyPresentation();
                    if (state.TerminalFrames < TerminalDuration)
                    {
                        state = state with { TerminalFrames = state.TerminalFrames + 1 };
                    }
                    else if (!HasPrimaryPresentationCallbacks)
                    {
                        AdvanceEconomyTerminalPass();
                    }
                    AdvanceGuestVictory();
                    if (Outcome == Ff7BattleOutcome.Escaped)
                    {
                        AppendSounds(Ff7NativeBattleSound.Escape(state.Sounds ?? Ff7BattleSoundState.Empty));
                    }
                    BeginCameraPresentation();
                    AdvanceCameraPresentation();
                    AdvanceBattleSounds();
                    AdvancePrimaryPresentation();
                    PublishSoundScreenPositions();
                    FinishCameraPresentation();
                }
            }
            return;
        }
        if (!(state.EquipmentOpeningProcessed ?? Tick != 0))
        {
            QueueLuckySevens();
            QueueOpeningEquipmentReactions();
        }
        state = state with { Tick = checked(state.Tick + 1) };
        if (IntroActive)
        {
            if ((Tick - 1) % LogicUpdatesPerPresentation == 0)
            {
                AdvanceIntroPresentation();
            }
            return;
        }
        bool presentationDue = (Tick - 1) % LogicUpdatesPerPresentation == 0;
        if (state.PendingPartyRemoval != 0)
        {
            ApplyPendingPartyRemoval();
        }
        AdvanceEconomyLogic();
        if (presentationDue)
        {
            BeginCameraPresentation();
        }
        AdvanceGuestProcesses();
        AdvanceGuestAttack();
        if (presentationDue)
        {
            AdvanceGuestAutomaticSupport(Ff7BattleGuestSupportStage.Entry);
            AdvancePresentation(escapeHeld);
            if (HasReservedGuestDispatch)
            {
                AdvanceReservedGuestPresentation();
                return;
            }
        }
        FinishBattleUpdate(waitForCommand, confirmLimit, escapeHeld, turnBased, presentationDue);
    }

    private void AdvanceReservedGuestPresentation()
    {
        // The queue and numeric clocks remain reserved. Actor poses and camera scripts own their presentation callbacks.
        AdvanceCameraPresentation();
        PublishSoundScreenPositions();
        FinishCameraPresentation();
    }

    private void FinishBattleUpdate(bool waitForCommand, bool confirmLimit, bool escapeHeld, bool turnBased, bool presentationDue)
    {
        if (presentationDue)
        {
            AdvanceCameraPresentation();
            AdvanceBattleSounds();
            AdvancePrimaryPresentation();
            PublishSoundScreenPositions();
            FinishCameraPresentation();
        }
        RefreshNativeAiMasks();
        if (PartyChangePending || Outcome != Ff7BattleOutcome.Fighting)
        {
            return;
        }
        if (BeatRushSelecting)
        {
            AdvanceBeatRush(confirmLimit);
        }
        else if (CaitSlotsSelecting)
        {
            AdvanceCaitSlots(confirmLimit);
        }
        else if (turnBased && !escapeHeld && !state.ActionClockPaused)
        {
            if (ReadyPlayer is null)
            {
                RefillTurnBasedGauges();
            }
        }
        else if (!waitForCommand && !state.ActionClockPaused)
        {
            state = state with { Escape = Ff7NativeBattleEscape.AdvanceClock(state.Escape, escapeHeld, NativeBattleSpeed, Ff7NativeAtb.BattleTypeForLayout(Layout)) };
            AdvanceGauges();
        }
    }

    private void AdvancePresentation(bool escapeHeld)
    {
        if (state.Messages is { } messages)
        {
            state = state with { Messages = Ff7NativeBattleMessage.AdvancePresentation(messages, liveFrame: true, paused: false) };
        }
        if (state.Action is null && state.PendingGuestDispatch is null && !HasPrimaryPresentationCallbacks)
        {
            ResolveGuestAutoRevives();
        }
        bool won = !HasLivingEnemy();
        bool lost = !HasLivingParty();
        if (!lost && state.GuestAutomaticSupport is { WipeConsidered: true } recovered)
        {
            state = state with { GuestAutomaticSupport = recovered with { WipeConsidered = false } };
        }
        bool pincer = EscapePincerBlocked;
        bool partyCanMove = EscapePartyCanMove;
        Ff7BattleEscapeInput escape = Ff7NativeBattleEscape.UpdatePresentation(state.Escape, escapeHeld, Ff7NativeBattleEscape.IsAllowed(Formation, (state.RequestFlags & 8) != 0), partyCanMove, pincer, won || lost, random);
        long? escapePose = escapeHeld && !escape.ShowBlockedMessage && !won && !lost ? state.EscapePoseStarted ?? PresentationTick : null;
        state = state with { Escape = escape.State, EscapeBlocked = escape.ShowBlockedMessage, EscapePoseStarted = escapePose };
        PublishEconomyHeldItems();
        if (escape.Escaped)
        {
            state = state with { Outcome = Ff7BattleOutcome.Escaped, Action = null };
            return;
        }
        if (state.Action is Ff7BattleActionState active)
        {
            if (!active.Command.GuestAttack)
            {
                AdvanceAction(active);
            }
            return;
        }
        if (HasPrimaryPresentationCallbacks || (won || lost) && state.Actors.Any(actor => actor.Actor.Slot >= 4 && HasActorDeathPresentation(actor.Actor.Slot)))
        {
            return;
        }
        if (!won && !lost && OfferPartyChange())
        {
            return;
        }
        PromoteReadyCommands();
        int priorityLimit = won || lost ? state.Queue.Slots.Any(IsQueuedGuestWipeRecovery) ? 2 : 1 : 7;
        Ff7BattleAiMasks? dispatchMasks = null;
        while (true)
        {
            Ff7BattleQueueSelection selection = Ff7BattleCommandQueue.TakeNext(state.Queue, priorityLimit);
            state = state with { Queue = selection.State };
            if (selection.Entry is not { } entry)
            {
                break;
            }
            // Readiness runs the AI and restarts priority selection in the same dispatch.
            // Its script can hide a chosen target before the queued action consumes the published masks.
            bool readiness = entry.Command.CommandId == 0xFF;
            if (readiness)
            {
                dispatchMasks ??= state.AiMasks;
            }
            Dispatch(entry.Command, dispatchMasks);
            if (readiness)
            {
                continue;
            }
            if (HasDeferredGuestProof)
            {
                state = state with { PendingGuestDispatch = entry };
            }
            return;
        }
        if (won || lost)
        {
            if (lost && !won)
            {
                AdvanceGuestAutomaticSupport(Ff7BattleGuestSupportStage.Defeat);
                if (state.Queue.Slots.Any(IsQueuedGuestWipeRecovery))
                {
                    return;
                }
            }
            Ff7BattleOutcome loss = (state.WithdrawnMask.GetValueOrDefault() & 7) == 0 ? Ff7BattleOutcome.Defeat : Ff7BattleOutcome.Escaped;
            state = state with { Outcome = lost ? loss : Ff7BattleOutcome.Victory };
            AdvanceGuestVictory();
        }
    }

    private bool HasLivingEnemy() => HasLivingParticipant(enemy: true);

    private bool HasLivingParty() => HasLivingParticipant(enemy: false);

    private bool HasLivingParticipant(bool enemy)
    {
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            bool onSide = enemy ? actor.Actor.Slot >= 4 && (actor.Actor.Conditions & 0x18) != 0 : actor.Actor.Slot < 3;
            if (onSide && IsAlive(actor) && Ff7NativeBattleStatuses.IsBattleParticipant(actor.Actor.Statuses, NativeImprisonedType))
            {
                return true;
            }
        }
        return false;
    }

    private bool AdvanceGauges(List<Action>? guestReadinessPublications = null, Ff7BattleRng? supportRandom = null)
    {
        ReleaseInvalidManipulations();
        Ff7BattleGlobalStatusClock globalClock = state.GlobalStatusClock ?? default;
        bool globalTick = Ff7NativeBattleStatusClock.AdvanceGlobalClock(ref globalClock, NativeBattleSpeed);
        state = state with { GlobalStatusClock = globalClock };
        bool originStatusTick = AdvanceOriginStatusClock(out bool pendingOriginTimers);
        bool changed = pendingOriginTimers;
        for (int index = 0; index < state.Actors.Length; index++)
        {
            Ff7BattleActorState actor = state.Actors[index];
            int slot = actor.Actor.Slot;
            if (!IsAlive(actor) || slot >= 4 && (actor.Actor.Conditions & 0x10) == 0)
            {
                continue;
            }
            if (originStatusTick)
            {
                changed |= AdvanceOriginStatusTimers(slot);
            }
            Ff7BattleStatusTick status = Ff7NativeBattleStatusClock.Advance(actor.Timers, actor.Actor.Statuses, NativeBattleSpeed, NativeImprisonedType, actor.Actor.MaxHitPoints, globalTick, GetOriginSavedStatuses(slot));
            changed |= status.Timers != actor.Timers || status.Statuses != actor.Actor.Statuses || status.HitPointDelta != 0 || status.Timers.Stop > 0;
            uint hp = (uint)Math.Clamp((long)actor.Actor.HitPoints + status.HitPointDelta, 0, actor.Actor.MaxHitPoints);
            uint statuses = hp == 0 ? status.Statuses | Ff7NativeBattleActionResolver.Death : status.Statuses;
            Ff7BattleActorState beforeStatusTick = actor;
            actor = actor with { Timers = status.Timers, Actor = actor.Actor with { Statuses = statuses, HitPoints = hp }, OriginSavedStatuses = hp == 0 ? (ushort)0 : actor.OriginSavedStatuses };
            actor = ApplyStatusTransitions(beforeStatusTick, actor);
            state.Actors[index] = actor;
            ObserveMixedKnockout(beforeStatusTick, actor);
            if (beforeStatusTick.VincentForm.HasValue && !actor.VincentForm.HasValue)
            {
                RestoreVincentModel(slot);
            }
            if (status.PoisonDue)
            {
                state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, new(3, slot, 0x23, 0, (ushort)(1 << slot))) };
            }
            if (status.DeathSentenceDue)
            {
                state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, new(3, slot, (byte)Ff7BattleCommand.Magic, 0x36, 0) { StatusCountdown = true }) };
            }
            if (GetGuestAttack(slot) is IFf7BattleGuestProcess { ProcessActive: true })
            {
                continue;
            }
            if (actor.ManipulationController is not null)
            {
                continue;
            }
            if (actor.VisitorJump is not null)
            {
                changed |= AdvanceVisitorJump(actor);
                continue;
            }
            if (actor.AwaitingTurn)
            {
                if (TryStageCompelledPlayerTurn(actor))
                {
                    continue;
                }
                ObserveGuestLimitReady(actor, guestReadinessPublications);
                continue;
            }
            Ff7BattleDamageActor stats = Stats(actor);
            ushort gauge = actor.Gauge;
            byte? guestDexterity = GetGuestProjection(slot)?.Dexterity;
            ushort increment = Ff7NativeAtb.Increment(slot, guestDexterity ?? stats.Dexterity, guestDexterity is not null ? (sbyte)0 : stats.DexterityModifier, Ff7NativeBattleStatuses.ProjectClockStatuses(actor.Actor.Statuses, NativeImprisonedType), speedDenominator, NativeBattleSpeed);
            bool ready = Ff7NativeAtb.Advance(ref gauge, increment, false, false);
            changed |= gauge != actor.Gauge;
            actor = actor with { Gauge = gauge, AwaitingTurn = ready };
            state.Actors[index] = actor;
            if (ready && (slot >= 4 || (actor.Actor.Conditions & 0x10) != 0))
            {
                state = state with { Queue = Ff7BattleCommandQueue.StageReady(state.Queue, slot, 0xFF) };
            }
            else if (ready && !TryStageCompelledPlayerTurn(actor))
            {
                ObserveGuestLimitReady(actor, guestReadinessPublications);
            }
        }
        if (originStatusTick && HasLivingParty() && HasLivingEnemy() && state.GuestAutomaticSupport is { EntryInitialized: true })
        {
            AdvanceGuestAutomaticSupport(Ff7BattleGuestSupportStage.Periodic, supportRandom);
        }
        return changed;
    }

    private void Dispatch(Ff7BattleQueuedCommand command, Ff7BattleAiMasks? dispatchMasks)
    {
        if (!command.IsAutomaticAction && command.GuestReaction is null && command.MimeSource is null && DeferMagicSequenceCommand(command))
        {
            return;
        }
        Ff7BattleActorState source = Actor(command.ActorSlot);
        if (IsVincentStrike(command) && (source.VincentForm is not { } form || form.Index != (command.Argument - 0x70) / 2 || command.Callback != 1))
        {
            return;
        }
        if (command.ManipulationController is int controller && ControlledEnemySlot(controller) != command.ActorSlot)
        {
            FinishTurn(controller);
            return;
        }
        if (command.Priority >= 2)
        {
            state = state with { CounterProcessedMask = (ushort)(1 << command.ActorSlot) };
        }
        if (command.CommandId != 0xFF)
        {
            PublishNativeActionContext(command);
        }
        if (command.CommandId == 0xFF)
        {
            if (source.ManipulationController is not null)
            {
                return;
            }
            if (IsAlive(source))
            {
                InvokeAi(command.ActorSlot, 1);
                FlushFormationAi();
            }
            FinishTurn(command.ActorSlot);
            return;
        }
        if (command.Priority != 0)
        {
            foreach (Ff7BattleActorState actor in state.Actors.OrderBy(actor => actor.Actor.Slot).ToArray())
            {
                InvokeAi(actor.Actor.Slot, 7);
            }
        }
        if (command.CommandId == 0x21)
        {
            string message = ReadBattleMessage(command);
            state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, message) };
            if (command.Priority is 1 or 2)
            {
                FinishTurn(command.ActorSlot);
            }
            FlushFormationAi();
            return;
        }
        if (command.CommandId == 0x22)
        {
            if (command.Argument >= 16)
            {
                throw new InvalidDataException("A native callback command requires a valid callback index.");
            }
            foreach (Ff7BattleActorState recipient in state.Actors.Where(actor => (command.TargetMask & 1 << actor.Actor.Slot) != 0).ToArray())
            {
                if (recipient.Actor.Slot != 3)
                {
                    InvokeAi(recipient.Actor.Slot, (byte)command.Argument);
                }
            }
            FlushFormationAi();
            return;
        }
        if (command.CommandId == 0x24)
        {
            state = state with { Action = new(command, Tick, -1) };
            return;
        }
        if (!CanAct(source) && command.Priority != 0 && command.CommandId != 0x23 && !command.StatusCountdown && !IsGuestProcessCleanup(command) && !CanDispatchAngeloWhileKnockedOut(command) && !IsIndependentGuestSupport(command))
        {
            if (source.VisitorJump != null && command.CommandId == (byte)Ff7BattleCommand.Technique)
            {
                Replace(EndVisitorJump(source));
            }
            CancelGuestItem(command);
            if (!command.IsAutomaticAction && command.GuestReaction is null)
            {
                ResetGauge(command.ManipulationController ?? command.ActorSlot);
            }
            return;
        }
        if (TryDispatchGuestAttack(command))
        {
            return;
        }
        if (command.HostAutoPotionInventorySlot.HasValue && !OwnsHostAutoPotion(command))
        {
            return;
        }
        command = ResolveEnemyCommand(command);
        if (!command.IsAutomaticAction && command.MimeSource is null && !AdmitNativeMagicSequence(ref command))
        {
            return;
        }
        ushort mimeTargets = 0;
        if (!command.HostAutoPotionInventorySlot.HasValue && !IsCaitSlots(command))
        {
            command = ResolveDoubleCommandGroup(command);
            if (!UsesResidentCastRows(command))
            {
                command = command with { TargetMask = ResolveQueuedTargets(command, out mimeTargets, dispatchMasks: dispatchMasks) };
            }
        }
        if (command.GroupTarget && Ff7NativeBattleAll.SupportsMegaAllGrouping((Ff7BattleCommand)command.CommandId) && !AdmitsMegaAllGroup(command))
        {
            command = command with { GroupTarget = false };
        }
        if (command.CommandId == (byte)Ff7BattleCommand.Technique && PrepareTechnique(command))
        {
            return;
        }
        int animation = Animation(command);
        Ff7BattleMotion? motion = command.CommandId == (byte)Ff7BattleCommand.Change && animation >= 0 && animations is not null
            ? new(Ff7BattlePosition.FromVector(HomePlacement(command.ActorSlot).Position), default, 0)
            : null;
        state = state with { Action = new(command, Tick, animation, Motion: motion) { MimeTargets = mimeTargets }, SoundAttacker = command.ActorSlot };
    }

    private void InvokeAi(int slot, byte callback)
    {
        Ff7BattleActorState actor = Actor(slot);
        if (actor.RemovedFromParty)
        {
            return;
        }
        Ff7BattleAiActor[] actors = ActiveAiActors();
        Ff7BattleAiMasks masks = state.AiMasks!.Value;
        Ff7BattleAiContext context = new(slot, actors, masks.Targetable, masks.KnockedOut, masks.ExcludedOpponents, callback, GlobalMemory: state.AiGlobalMemory, SaveBank1: state.AiSaveBank1) { TurnEligibleMask = masks.TurnEligible };
        if (slot < 3)
        {
            context = context with { ScriptIdentity = Ff7KernelBattleAi.ResolveIdentity(actor.Identity, state.PartyAiAliases!) };
        }
        Ff7BattleAiResult result = slot < 3
            ? Ff7BattleAi.Run(Ff7KernelBattleAi.ReadScript(kernel[2].Data, context.ScriptIdentity, callback).Span, context, actor.AiMemory, Data, random, kernel[1].Data)
            : Ff7BattleAi.RunActorCallback(context, actor.AiMemory, Data, random, kernel[1].Data);
        Replace(actor with { AiMemory = result.LocalMemory });
        state = state with { AiGlobalMemory = result.GlobalMemory.ToArray() };
        if (result.PartyAliasWrites.Count > 0)
        {
            byte[] aliases = state.PartyAiAliases!.ToArray();
            foreach ((int identity, byte alias) in result.PartyAliasWrites)
            {
                aliases[identity] = alias;
            }
            state = state with { PartyAiAliases = aliases };
        }
        PublishNativeAiResult(actors, result, callback);
    }

    private void PromoteReadyCommands()
    {
        Ff7BattleCommandQueueState queue = state.Queue;
        state = state with { Queue = Ff7BattleCommandQueue.PromoteReady(queue) };
        for (int read = queue.ReadyRead; read != queue.ReadyWrite; read = (read + 1) % queue.Ready.Length)
        {
            ApplyQueueConditions(queue.Ready[read]!);
        }
    }

    private void ApplyQueueConditions(Ff7BattleQueuedCommand command)
    {
        Ff7BattleActorState actor = Actor(command.ActorSlot);
        if (command.GuestAttack && command.GuestReaction is null && GetGuestAttack(command.ActorSlot) is IFf7BattleGuestOrdinaryCommands ordinary && !ordinary.PreservesOriginDefend(command.GuestAbility))
        {
            uint current = GetOriginBattleStatuses(command.ActorSlot);
            if ((current & Ff7GuestBattleStatuses.OriginDefend) != 0)
            {
                StoreOriginBattleStatuses(command.ActorSlot, current & ~Ff7GuestBattleStatuses.OriginDefend, Ff7GuestBattleStatuses.OriginDefend);
            }
        }
        uint conditions = Ff7BattleCommandQueue.ActorConditionsAfterEnqueue(command, actor.Actor.Conditions);
        Replace(actor with { Actor = actor.Actor with { Conditions = conditions }, Defending = (conditions & 0x20) != 0 });
    }

    private Ff7BattleDamageActor Stats(Ff7BattleActorState actor, Ff7BattleParameterOperation? projectedParameter = null)
    {
        Ff7BattleAiActor native = actor.Actor;
        Ff7BattleDamageActor stats = native.Slot < 3 ? party[native.Slot]!.Value.Actor : Ff7NativeBattleDamage.FromEnemy(Enemy(native.Slot));
        if (native.Slot < 3 && !IsGuestVitalsSlot(native.Slot))
        {
            stats = stats with { Kills = BinaryPrimitives.ReadUInt16LittleEndian(characters[native.Slot]!.NativeRecord.AsSpan(0x24)) };
        }
        stats = stats with { Level = native.Level ?? stats.Level, Attack = native.Strength ?? stats.Attack, Magic = native.Magic ?? stats.Magic, Dexterity = native.Speed ?? stats.Dexterity, Evade = native.PhysicalEvasion ?? stats.Evade };
        stats = ProjectGuestDefense(actor, stats with { NativeConditions = native.Conditions, Statuses = native.Statuses, Defense = native.Defense, MagicDefense = native.MagicDefense, BackRow = (native.Conditions & 0x40) != 0, Defending = actor.Defending, CurrentHitPoints = native.HitPoints });
        if (actor.CaitTransform is { } transform)
        {
            stats = transform.Apply(stats);
        }
        stats = stats with { AttackModifier = actor.AttackModifier, MagicModifier = actor.MagicModifier, DefenseModifier = actor.DefensiveModifier, MagicDefenseModifier = actor.VincentForm?.MagicDefenseModifier ?? actor.DefensiveModifier, EvadeModifier = actor.EvasionModifier, DexterityModifier = actor.VincentForm?.DexterityModifier ?? stats.DexterityModifier };
        Ff7BattleParameterOperation? parameter = projectedParameter ?? actor.ParameterStatus;
        stats = stats with { OriginSavedStatuses = GetOriginSavedStatuses(native.Slot), OriginBattleStatuses = GetOriginBattleStatuses(native.Slot) | (projectedParameter?.SourceStatusMask ?? 0) };
        return originStatusStats is null ? parameter?.Project(stats) ?? stats : originStatusStats(stats with { ParameterStatus = parameter });
    }

    private void ResetGauge(int slot)
    {
        Ff7BattleActorState actor = Actor(slot);
        Replace(actor with { Gauge = 0, AwaitingTurn = false });
        if (GetGuestSlotState(slot) is { LimitReadyAt: not null } guest)
        {
            SetGuestSlotState(guest with { LimitReadyAt = null });
        }
    }

    private void FinishTurn(int slot)
    {
        if (GetGuestAttack(slot) is IFf7BattleGuestProcess { ProcessActive: true })
        {
            return;
        }
        CancelGuestMagicSequence(slot);
        if (!state.Queue.Slots.Any(entry => entry?.Command.ActorSlot == slot && entry.Command.Priority >= 2 && entry.Command.CommandId != 0x23))
        {
            ResetGauge(slot);
        }
    }

    private void Replace(Ff7BattleActorState actor, Ff7BattleQueuedCommand? knockoutSource = null, bool preview = false)
    {
        int index = ActorIndex(actor.Actor.Slot);
        Ff7BattleActorState previous = state.Actors[index];
        actor = ApplyStatusTransitions(previous, actor);
        if (actor.VisitorJump != null && !IsAlive(actor))
        {
            actor = EndVisitorJump(actor);
        }
        state.Actors[index] = actor;
        if (!preview)
        {
            if (previous.VincentForm.HasValue && !actor.VincentForm.HasValue)
            {
                RestoreVincentModel(actor.Actor.Slot);
            }
            ObserveMixedKnockout(previous, actor, knockoutSource);
        }
    }

    private int ActorIndex(int slot) => (uint)slot < actorSlotIndices.Length ? actorSlotIndices[slot] : -1;

    private Ff7BattleActorState Actor(int slot)
    {
        int index = ActorIndex(slot);
        return index >= 0 ? state.Actors[index] : throw new InvalidOperationException("The FFVII actor slot is not occupied.");
    }

    private SceneBattleEnemy Enemy(int slot)
    {
        IReadOnlyList<SceneBattleEnemy> enemies = Data.Enemies;
        for (int index = 0; index < enemies.Count; index++)
        {
            SceneBattleEnemy enemy = enemies[index];
            if (enemy.FormationSlot + 4 == slot)
            {
                return enemy;
            }
        }
        throw new InvalidOperationException("The FFVII enemy slot is not occupied.");
    }
    private static ushort Mask(IEnumerable<Ff7BattleActorState> actors) => (ushort)actors.Aggregate(0, (mask, actor) => actor.RemovedFromParty ? mask : mask | 1 << actor.Actor.Slot);
    private static bool IsAlive(Ff7BattleActorState actor) => !actor.RemovedFromParty && actor.Actor.HitPoints != 0 && (actor.Actor.Statuses & 0x4001) == 0;
    private bool CanAct(Ff7BattleActorState actor) => IsAlive(actor) && (Ff7NativeBattleStatuses.ProjectClockStatuses(actor.Actor.Statuses, NativeImprisonedType) & 0x02004404) == 0;
    private string ReadBattleMessage(Ff7BattleQueuedCommand command)
    {
        byte[] source = command.Message ?? throw new InvalidDataException("A FFVII battle message requires its original text.");
        string? text = null;
        if (localizer is not null && command.Callback is byte callback && command.ActorSlot >= 3)
        {
            SceneBattleEnemy? enemy = command.ActorSlot == 3 ? null : Enemy(command.ActorSlot);
            IReadOnlyList<ReadOnlyMemory<byte>>? scripts = enemy is null ? Data.FormationScripts : enemy.Scripts;
            if (scripts is not null && callback < scripts.Count)
            {
                ReadOnlySpan<byte> script = scripts[callback].Span;
                IReadOnlyList<Range> messages = Ff7BattleText.MessageRanges(script, japaneseText);
                for (int index = 0; index < messages.Count; index++)
                {
                    Range range = messages[index];
                    // Snapshots predating message offsets retain the original encoded message.
                    if (command.MessageOffset is int offset && offset != range.Start.Value || !script[range].SequenceEqual(source))
                    {
                        continue;
                    }
                    string key = enemy is null ? Ff7TextKeys.FormationMessage(Data.FormationId, callback, index) : Ff7TextKeys.EnemyMessage(Data.FormationId / 4, enemy.Rewards.EnemyId, callback, index);
                    text = localizer.Find(key);
                    break;
                }
            }
        }
        text = Ff7BattleText.Plain(text ?? Ff7BattleText.Decode(source, japaneseText));
        foreach (Ff7CharacterState character in storyCharacters)
        {
            text = text.Replace(Ff7BattleText.Parameter(0xEA, (ushort)character.Id), Ff7CharacterDisplayName.Localize(installation, character.Id, character.Name), StringComparison.Ordinal);
        }
        return text;
    }

    private void ValidateSnapshot(Ff7BattleSnapshot snapshot, long requestId, List<Ff7BattleActorState> expected)
    {
        snapshot.GlobalStatusClock?.Validate();
        if (snapshot.OriginStatusClockRemainder >= 120)
        {
            throw new InvalidDataException("The saved source status clock phase exceeds its callback period.");
        }
        if (snapshot.Actors?.Any(actor => actor?.OriginSavedStatuses is ushort saved && (saved & ~Ff7OriginSavedStatusRules.Supported) != 0) == true)
        {
            throw new InvalidDataException("FFVII battle snapshot contains an unsupported origin saved-status owner.");
        }
        if (snapshot.Actors?.Any(actor => actor is not null && actor.Timers.Stop > 30) == true)
        {
            throw new InvalidDataException("FFVII battle snapshot has an invalid global status clock or Stop counter.");
        }
        if (snapshot.RequestId != requestId || snapshot.FormationId != Formation.FormationId || snapshot.Layout != Ff7NativeAtb.ResolveLayout(Formation.Layout, Formation.BattleFlags, (snapshot.RequestFlags & 4) != 0) || snapshot.Tick < 0 || snapshot.MaximumCharacterLevel is < 1 or > Ff7EnemyLevelRules.HighestLevel || !Enum.IsDefined(snapshot.Outcome) || snapshot.Actors is null || snapshot.Actors.Any(actor => actor.ReflectionCount > 3) || snapshot.Inventory is null || snapshot.Queue is null || snapshot.EntryMusicTrack is < 1 or > 98 || snapshot.ImprisonedType is > 3)
        {
            throw new InvalidDataException("FFVII battle snapshot conflicts with its native encounter or physical actors.");
        }
        if (snapshot.Actors.Any(actor => actor?.Actor is null || actor.Actor.Level is > Ff7EnemyLevelRules.HighestLevel || actor.AiMemory is not { Length: 0 or Ff7BattleAi.LocalMemorySize }) || !snapshot.Actors.Select(actor => (actor.Actor.Slot, actor.Identity)).SequenceEqual(expected.Select(actor => (actor.Actor.Slot, actor.Identity))))
        {
            throw new InvalidDataException("FFVII battle snapshot has invalid physical actor ownership.");
        }
        ValidatePartyChange(snapshot);
        ValidateGuestLimitSnapshot(snapshot);
        ValidateGuestMonsterDefeats(snapshot);
        ValidateGuestCompositeSnapshot(snapshot);
        foreach (Ff7BattleActorState actor in snapshot.Actors)
        {
            actor.ParameterStatus?.Validate();
            actor.VincentForm?.Validate(actor, snapshot);
            ValidateLearnedEnemySkills(actor, snapshot.RequestFlags);
        }
        ValidateEconomySnapshot(snapshot);
        if (snapshot.TerminalFrames is < 0 or > 49 || snapshot.Messages is { } messages && (messages.Pending is null || messages.Pending.Length > 64 || messages.Pending.Any(entry => entry?.Text is null || entry.Delay > 1 || entry.Remaining > 67)) || snapshot.Action is { } action && (action.Command is null || action.StartedAt < 0 || action.StartedAt > snapshot.Tick || snapshot.Actors.All(actor => actor.Actor.Slot != action.Command.ActorSlot)))
        {
            throw new InvalidDataException("FFVII battle snapshot has an invalid presentation or action cursor.");
        }
        if (snapshot.Action?.Motion is { } motion && !motion.HasValidSteps())
        {
            throw new InvalidDataException("FFVII action motion has invalid remaining steps.");
        }
        if (snapshot.Action is { ResourceProjectilePending: true } projectile && (!projectile.Applied || projectile.Command.CommandId is not ((byte)Ff7BattleCommand.Coin or (byte)Ff7BattleCommand.Throw) || projectile.Command.CommandId == (byte)Ff7BattleCommand.Throw && projectile.Command.Argument is < 128 or >= 256))
        {
            throw new InvalidDataException("A saved FFVII resource projectile launch requires an applied Coin or Throw action.");
        }
        if (snapshot.Action?.DelayedEffectFrames is < 0 or > byte.MaxValue || snapshot.CursorSuppressedByAction && !snapshot.CursorSuppressionUsed)
        {
            throw new InvalidDataException("FFVII battle snapshot has an invalid action effect delay or cursor owner.");
        }
        if (snapshot.Action is { GuestAttackTargetCue: byte cue } guest && (cue != 4 || guest.Applied || guest.GuestLimit is not null || !guest.Command.GuestAttack || guest.Command.CommandId is not ((byte)Ff7BattleCommand.Attack or (byte)Ff7BattleCommand.Magic)))
        {
            throw new InvalidDataException("FFVII battle snapshot has an unowned guest Attack target cue.");
        }
        if (snapshot.Action is { GuestPlayerTheft: true } theft && (theft.Command is not { GuestAttack: true, GuestAbility: 0, CommandId: (byte)Ff7BattleCommand.Attack } || (theft.Command.TargetMask & 0x3F0) != theft.Command.TargetMask || !System.Numerics.BitOperations.IsPow2(theft.Command.TargetMask)))
        {
            throw new InvalidDataException("FFVII battle snapshot has an unowned guest Mug contact.");
        }
        snapshot.Queue.Validate();
        ValidateEquipmentReactions(snapshot);
        ValidateDoubleCommands(snapshot);
        ValidateMimeSnapshot(snapshot);
        ValidatePendingGuestDispatch(snapshot);
        ValidateGuestMagicSequences(snapshot);
        ValidateGuestVitalsSnapshot(snapshot);
        ValidateSoundSnapshot(snapshot);
        ValidateDamagePopupSnapshot(snapshot);
        ValidateTifaSelection(snapshot);
        ValidatePartyMembership(snapshot);
        ValidateLuckySevens(snapshot);
        ValidateCaitSlots(snapshot);
        ValidateSecondaryEffects(snapshot);
        ValidatePrimaryEffects(snapshot);
        ValidateSummonSnapshot(snapshot);
        ValidateCastingSnapshot(snapshot);
        ValidateQuadraMagic(snapshot);
        ValidateCamera(snapshot);
        ValidateActorModels(snapshot);
        if (snapshot.ActorSizePresentation is { } size)
        {
            Ff7NativeBattleActorSize.Validate(size);
        }
        if (snapshot.Hitmarks is null || snapshot.Hitmarks.Any(hitmark => hitmark is null || hitmark.Target is < 0 or > 9 or 3 || hitmark.Definition?.Cues is null || hitmark.Frame < -1 || hitmark.Frame > hitmark.Definition.FrameCount || snapshot.Actors.All(actor => actor.Actor.Slot != hitmark.Target)))
        {
            throw new InvalidDataException("FFVII battle snapshot has an invalid target hitmark.");
        }
    }

    private static Ff7BattleSnapshot CopySnapshot(Ff7BattleSnapshot source)
    {
        Ff7BattleCommandQueueState queue = source.Queue;
        return source with
        {
            Actors = source.Actors.Select(actor => actor with { AiMemory = (byte[])actor.AiMemory.Clone(), AllUses = actor.AllUses is null ? null : new(actor.AllUses), SummonUses = actor.SummonUses is null ? null : new(actor.SummonUses), QuadraMagicUses = actor.QuadraMagicUses is null ? null : new(actor.QuadraMagicUses), FinalAttackUses = actor.FinalAttackUses is null ? null : new(actor.FinalAttackUses) }).ToArray(),
            Inventory = (Ff7InventorySlot[])source.Inventory.Clone(),
            MimeHistory = source.MimeHistory?.ToArray(),
            Economy = source.Economy is null ? null : Ff7BattleEconomy.Copy(source.Economy),
            AiGlobalMemory = source.AiGlobalMemory?.ToArray(),
            PartyAiAliases = source.PartyAiAliases?.ToArray(),
            AiSaveBank1 = source.AiSaveBank1?.ToArray(),
            AiSaveBankDirty = source.AiSaveBankDirty?.ToArray(),
            AiSaveBankExtendedDirty = source.AiSaveBankExtendedDirty?.ToArray(),
            FormationAiMemory = source.FormationAiMemory?.ToArray(),
            EnemyReferencePartyLevels = source.EnemyReferencePartyLevels?.ToArray(),
            EnemyExtensions = source.EnemyExtensions?.Select(extension => extension.Copy()).ToArray(),
            GuestMonsterDefeats = source.GuestMonsterDefeats?.ToArray(),
            PendingMonsterCards = source.PendingMonsterCards?.ToArray(),
            GuestSlots = source.GuestSlots is null ? null : (Ff7BattleGuestSlotState[])source.GuestSlots.Clone(),
            GuestOriginStatuses = source.GuestOriginStatuses is null ? null : source.GuestOriginStatuses.Select(value => value with { Timers = value.Timers is null ? null : (short[])value.Timers.Clone() }).ToArray(),
            Action = CopyActionPrimaryEffects(CopyActionReactions(source.Action is { Motion: { VerticalSteps: not null } motion } action ? action with { Motion = motion.CopyForSnapshot() } : source.Action)),
            Queue = queue with
            {
                Slots = queue.Slots.Select(entry => entry is null ? null : entry with { Command = entry.Command with { Message = entry.Command.Message?.ToArray() } }).ToArray(),
                Ready = queue.Ready.Select(command => command is null ? null : command with { Message = command.Message?.ToArray() }).ToArray(),
                ReadSequences = (byte[])queue.ReadSequences.Clone(),
                WriteSequences = (byte[])queue.WriteSequences.Clone()
            },
            Camera = source.Camera is null ? null : CopyCamera(source.Camera),
            ActorModels = source.ActorModels.Select(model => model with { Joints = model.Joints?.ToArray(), Motion = model.Motion?.CopyForSnapshot() }).ToArray(),
            ActorMotion = source.ActorMotion is null ? null : CopyActorMotion(source.ActorMotion),
            Messages = source.Messages is null ? null : source.Messages with { Pending = (Ff7BattleMessageEntry[])source.Messages.Pending.Clone() },
            Hitmarks = source.Hitmarks.ToArray(),
            SecondaryEffects = source.SecondaryEffects is null ? null : CopySecondaryEffects(source.SecondaryEffects),
            PrimaryEffects = source.PrimaryEffects is null ? null : CopyPrimaryEffects(source.PrimaryEffects),
            Sounds = source.Sounds is null ? null : CopySoundState(source.Sounds),
            SoundRequests = (Ff7BattleSoundReceipt[])source.SoundRequests.Clone(),
            SoundProjectedX = source.SoundProjectedX?.ToArray()
        };
    }
}
