using static Memoria.FF8.Runtime.BattlePresentationProcess;
using System.Collections.Immutable;
using Memoria.Battle;

namespace Memoria.FF8.Runtime;

/// <summary>
/// Owns the current battle roster, native action preparation, and combat outcomes.
/// </summary>
public sealed partial class BattleSession
{
    public const int AtbMaximum = 10_000;
    public const int MaximumAdvanceFrames = 18_000;
    private BattleDefinition definition;
    private readonly InstalledActionCatalog installedActions;
    // Callback and snapshot order follows the original definition and allocation history.
    private readonly List<BattleCombatant> combatants;
    private readonly List<BattleCombatant> allies = [];
    private readonly List<BattleCombatant> enemies = [];
    private readonly Dictionary<string, BattleCombatant> byId;
    private readonly Queue<BattleAttackCommand> actions = new();
    private readonly DiagnosticBattleEventLog events = [];
    private NativeBattleRandomState random;

    public BattleSession(BattleDefinition definition, BattleAtbMode mode) : this(definition, mode, true)
    {
    }

    private sealed record OwnedBattleDefinition(BattleDefinition Definition, InstalledActionCatalog Actions)
    {
        internal void RequireIdentity(BattleDefinition definition)
        {
            if (!ReferenceEquals(Definition, definition))
            {
                throw new InvalidOperationException("A private battle candidate requires its exact captured definition owner.");
            }
        }
    }

    private BattleSession(BattleDefinition definition, BattleAtbMode mode, bool initializeNativeAi, OwnedBattleDefinition? ownedDefinition = null)
    {
        ValidateMode(mode);
        if (ownedDefinition is null)
        {
            BattleDefinition clonedDefinition = CloneDefinition(BattleGuardianFormProfiles.RestoreLegacyResources(definition));
            GameplayTuning tuning = (clonedDefinition.Tuning ?? throw new InvalidDataException("Battle tuning is missing.")).DiscardLegacyStatusStatTuning();
            this.definition = NativeBattleStorageSnapshots.Capture(clonedDefinition with { StatusStatModifiers = StatusStatRules.Resolve(clonedDefinition.StatusStatModifiers), Tuning = tuning });
        }
        else
        {
            ownedDefinition.RequireIdentity(definition);
            this.definition = definition;
        }
        if (ownedDefinition is null)
        {
            this.definition.AngelWingPolicy?.Validate();
            this.definition.AngelWingWeaponPolicy?.Validate();
            this.definition.DrawPolicy?.Validate();
            this.definition.StatusTimingPolicy?.Validate();
            if (this.definition.AngelWingPolicy is not null && this.definition.AngelWingWeaponPolicy is not null ||
                this.definition.CompelledCommandExclusions.IsDefault ||
                this.definition.CompelledCommandExclusions.Any(rule => rule is null || !Enum.IsDefined(rule.Status) || !Enum.IsDefined(rule.Command)))
            {
                throw new InvalidDataException("The battle has an invalid or conflicting automatic command policy.");
            }
            if (this.definition.PostActionHpCosts.IsDefault || this.definition.PostActionHpCosts.Any(rule => rule is null) ||
                this.definition.PostActionHpCosts.Select(rule => (rule.Command, rule.ActionId)).Distinct().Count() != this.definition.PostActionHpCosts.Length)
            {
                throw new InvalidDataException("The battle has invalid or conflicting post-action HP costs.");
            }
            foreach (PostActionHpCost hpCost in this.definition.PostActionHpCosts)
            {
                hpCost.Validate();
            }
        }
        nativeGil = this.definition.NativeGil;
        chocoboRewards = this.definition.ChocoboRewards.ObserveInventory(this.definition.NativeItemInventory ?? []);
        nativeCards = this.definition.NativeCards?.DeepCopy();
        nativeCrtRandom = this.definition.NativeCrtRandomAfterInitialization ?? this.definition.NativeCrtRandom;
        nativeBattleUiRandom = this.definition.NativeBattleUiRandom;
        nativeGlobalRandom = this.definition.NativeGlobalRandom;
        // The private candidate shares the definition already admitted by this encounter.
        if (ownedDefinition is null)
        {
            ValidateDefinition(this.definition);
        }
        installedActions = ownedDefinition?.Actions ?? new(this.definition);
        NativeGlobalSoundProcess = this.definition.NativeGlobalSoundProcess;
        NativeMusicProcess = this.definition.NativeMusicProcess;
        NativeVibrationProcess = this.definition.NativeVibrationProcess ?? this.definition.NativeRetainedMemory?.VibrationProcess;
        InitializeNativeRetainedMemory(definitionAlreadyAdmitted: ownedDefinition is not null);
        nativeScannedModels = this.definition.NativeScannedModels;
        nativeKnownMagic = this.definition.NativeKnownMagic;
        combatants = this.definition.Combatants.Select(CreateCombatant).ToList();
        foreach (BattleCombatant actor in combatants)
        {
            (actor.IsPlayer ? allies : enemies).Add(actor);
        }
        Combatants = combatants.AsReadOnly();
        byId = combatants.ToDictionary(actor => actor.Id, StringComparer.Ordinal);
        if (initializeNativeAi || ownedDefinition is null)
        {
            InitializeBattleMagic(this.definition.MagicVitals, initializeNativeAi);
        }
        NativeItemStock[] initialItems = this.definition.NativeItemInventory ?? ExpandItemStocks(this.definition.Items);
        ValidateNativeItemInventory(initialItems);
        nativeItems = initialItems.ToArray();
        techniqueInventory = new TechniqueInventory(this.definition.Combatants.Concat(this.definition.PartyReplacementCandidates.Values).SelectMany(actor => actor.Techniques));
        foreach (BattleGuardianForceVital gf in this.definition.GuardianForces)
        {
            if (gf.Id is < 0 or >= NativeCharacterVitals.MaximumGuardianForceCount || gf.Acquired && gf.HitPoints > gf.MaximumHitPoints || !guardianForces.TryAdd(gf.Id, gf))
            {
                throw new InvalidDataException("Invalid battle GF HP owner.");
            }
        }
        if (initializeNativeAi)
        {
            foreach (BattleCombatant ally in allies)
            {
                // 48B310 records whether the entry inventory contains any magic.
                if (NativeAiDrawInventory(ally).Any(stock => stock.SpellId != 0))
                {
                    ally.NativeStatus1 |= 1u << 30;
                }
                else
                {
                    ally.NativeStatus1 &= ~(1u << 30);
                }
            }
            RefreshNativeEnemyDrawSlots();
        }
        random = this.definition.InitialRandom ?? NativeBattleRandomState.Initialize(this.definition.NativeSeed);
        random.Validate();
        persistentAiVariables = this.definition.PersistentAiVariables?.ToArray();
        Mode = mode;
        InitializeNativeSupportState();
        InitializeNativeBattleClock();
        int allySlot = 0;
        int enemySlot = 0;
        int nativeAllies = Math.Min(allies.Count, this.definition.MagicVitals is { } vitals
            ? vitals.GetBattlePartyRows(NativeBattleSlots.AllyCount).Length
            : NativeBattleSlots.AllyCount);
        foreach (BattleCombatant actor in combatants.ToArray())
        {
            if (actor.IsPlayer)
            {
                actor.BindRosterSlot(BattleRosterSlot.Ally(allySlot), bindNative: allySlot < nativeAllies);
                allySlot++;
            }
            else
            {
                bool addedEnemy = IsAddedEnemy(actor);
                if (actor.IsActive && addedEnemy)
                {
                    int position = NativeBattleSlots.EnemyCount + actor.SourceDefinition.SceneSlot!.Value - definition.AddedEnemySources!.Keys.First();
                    actor.BindRosterSlot(BattleRosterSlot.Enemy(position), bindNative: false);
                }
                else
                {
                    if (actor.IsActive)
                    {
                        int compactOrdinal = enemySlot++;
                        actor.BindRosterSlot(BattleRosterSlot.Enemy(actor.SourceDefinition.InitialOriginalEnemyOrdinal ?? compactOrdinal), bindNative: !addedEnemy);
                    }
                    else
                    {
                        actor.BindRosterSlot(null);
                    }
                }
            }
            if (initializeNativeAi)
            {
                actor.LastNativeAction = new(0, null, null, null, null, 0);
                InitializeTimedStatusRules(actor);
            }
        }
        if (initializeNativeAi)
        {
            InitializeEnemyVariants();
            RefreshNativeKnownMagicStocks();
            InitializeNativeEntry();
            InitializeNativeParticipants();
            if (nativeBattleClock is null)
            {
                InitializeNativeSupportCallbacks();
            }
        }
        if (nativeScriptState.ScriptedExitRequested)
        {
            CompleteBattleIfNeeded();
        }
        else
        {
            Outcome = DetermineOutcome();
        }
        RefreshPreparedPresentation();
    }

    private BattleCombatant CreateCombatant(BattleCombatantDefinition source)
    {
        ExpandedEnemyLevelProfile? enemyLevels = source.IsPlayer ? null : definition.ExpandedEnemyLevels?.GetValueOrDefault(source.ModelId);
        BattleCombatant actor = new(source, enemyLevels, definition.Tuning.UseExpandedEnemyTypes, definition.StatusTimingPolicy?.StatusDuration?.SavedTimerCount ?? 0);
        actor.RecognizesAutoBerserk = definition.StatusTimingPolicy?.AutoBerserk is not null;
        actor.ClearBattleExitSavedStatuses = definition.StatusTimingPolicy?.ClearBattleExitSavedStatuses ?? 0;
        if (definition.StatusTimingPolicy?.InclusiveLowHitPointThreshold == true)
        {
            actor.InclusiveLowHitPointThreshold = true;
            actor.RefreshNativeHpStatusFlags();
        }
        actor.ReceivedInvincibility = actor.IsPlayer && (NativeBattleStatusBits(actor) & ActiveInvincibilityMask) != 0;
        InitializeNativeAtb(actor);
        return actor;
    }

    private bool UsesOriginalEnemySlots => definition.UsesOriginalEnemySlots;

    public BattleDifficulty Difficulty { get; private set; } = BattleDifficulty.Normal;
    public BattleAtbMode Mode { get; private set; }
    public long Frame { get; private set; }
    public BattleOutcome Outcome { get; private set; }
    public byte? NativeResult => ReadNativeResult(Outcome);
    internal static byte? ReadNativeResult(BattleOutcome outcome)
    {
        return outcome switch { BattleOutcome.Active => null, BattleOutcome.Victory => 4, BattleOutcome.Escaped => 2, BattleOutcome.Defeat or BattleOutcome.ScriptedExit => 1, _ => throw new InvalidOperationException("Unknown native battle outcome.") };
    }
    public bool CanReturnToField => Outcome is BattleOutcome.Victory or BattleOutcome.Escaped || Outcome == BattleOutcome.ScriptedExit && ((definition.NativeFieldBattleMode ?? throw new NotSupportedException("Native scripted exit requires the actual field battle-mode WORD182.")) & 0x200) != 0;
    public IReadOnlyList<BattleCombatant> Combatants { get; }
    public IReadOnlyList<BattleEvent> Events => events.View;
    public int RestoredPresentationEventCount { get; private set; }
    public BattleEvent? LatestScanOrTriggerNotification => events.LatestScanOrTriggerNotification;
    public IReadOnlyList<BattleAttackCommand> QueuedActions => actions.ToArray();
    public BattleActionPresentation? ActiveAction { get; private set; }
    public string Name => definition.Name;
    public int? EncounterId => definition.EncounterId;
    public IReadOnlyList<BattleStock> Items => nativeItems.Where(stock => stock.ItemId != 0 && stock.Count > 0).Select(stock => new BattleStock(stock.ItemId, stock.Count)).ToArray();
    public IReadOnlyList<BattleActionDefinition> ActionDefinitions => definition.ActionDefinitions.Select(action => action with { Statuses = action.Statuses?.ToArray() }).ToArray();

    public void SetDifficulty(BattleDifficulty difficulty)
    {
        if (!Enum.IsDefined(difficulty))
        {
            throw new ArgumentOutOfRangeException(nameof(difficulty));
        }
        if (Difficulty == BattleDifficulty.Hardcore && difficulty != BattleDifficulty.Hardcore)
        {
            throw new InvalidOperationException("Hardcore difficulty cannot be disabled.");
        }
        Difficulty = difficulty;
    }

    public void SetMode(BattleAtbMode mode)
    {
        ValidateMode(mode);
        if (mode != Mode)
        {
            StopTurnAdvance();
        }
        Mode = mode;
    }

    /// <summary>Steps one original battle callback for a deterministic driver.</summary>
    public void Tick()
    {
        RequireExpandedPresentationDispatchIdle();
        try
        {
            DispatchTurnBasedFrame();
            Presentation!.RetainGuardianAnimationFinale();
        }
        finally
        {
            RefreshNativeSlotsDeal();
        }
    }

    private bool HasPendingTurn => nativeScriptState.HasWaitCounter() || HasUnblockedCommand() || ActiveAction is not null || nativeTimedAction is not null || NativeScriptAllocationPending || HasPendingExpandedDoom || HasPendingPartyReplacement;

    private bool HasUnblockedCommand()
    {
        foreach (BattleAttackCommand command in actions)
        {
            if (!IsHeldCommand(command))
            {
                return true;
            }
        }
        return false;
    }

    private bool HasExpiredGuardianForm => guardianForms?.Values.Any(form => form is { Phase: BattleGuardianFormPhase.Active, RemainingTicks: 0 }) == true;

    private bool HasGuardianForceTimeBoundary => HasExpiredGuardianForm || guardianForceCasts.Count != 0 && guardianForceCasts.Values.Any(IsGuardianForceChargeDispatchable);

    private bool ExpandedTimedLimitOwnsInput => nativeShotProcesses.Count != 0 || nativeRenzokukenProcesses.Count != 0 || nativeDuelProcesses.Count != 0;

    private bool CanExplicitlyAdvanceTurn => Outcome == BattleOutcome.Active && !HasPendingExpandedTerminal && deferredExpandedTerminalOutcome is null && !HasExpandedHostedGuardianFormEntry && NativeEntryReady && !HasGuardianForceTimeBoundary && !nativeScriptState.HasWaitCounter() && !NativeScriptAllocationPaused && BattleClockUi is { PauseDE9: false } && nativeBattleClock is { Active: 1 } && !ExpandedTimedLimitOwnsInput;

    private bool CanAdvanceTurnBasedTime => Outcome == BattleOutcome.Active && !HasPendingExpandedTerminal && NativeEntryReady && !HasPendingTurn && !HasGuardianForceTimeBoundary && BattleClockUi is { PauseDE9: false } && nativeBattleClock is { } clock && NativeBattleClockRules.AllowsAtb(clock, true, false, NativeScriptAllocationPaused);

    private bool CanAutomaticallyAdvanceTurn => Mode == BattleAtbMode.TurnBased && CanAdvanceTurnBasedTime && nativeShotProcesses.Count == 0 && nativeDuelProcesses.Count == 0 && nativeRenzokukenProcesses.Count == 0 && HasAutomaticTurnWaiter;

    private bool HasAutomaticTurnWaiter => diagnosticReadinessActor is { } selected ? CanNativeBattleActorAct(selected) && !selected.IsBusy && !selected.IsReady : !combatants.Any(actor => actor.IsReady) && combatants.Any(actor => IsNativeBattleCapable(actor) && !actor.Suspended);

    private void DispatchTurnBasedFrame()
    {
        BattlePresentationProcess process = Presentation ?? throw new InvalidOperationException("A live battle requires its initialized presentation process.");
        DispatchExpandedPresentationFrame(process);
    }

    private void DispatchTurnBasedFrameCore()
    {
        if (HasExpandedHostedGuardianFormEntry)
        {
            DispatchGuardianFormTransitions();
            CompleteBattleIfNeeded();
            return;
        }
        AdvanceNativeEscapeFrame();
        if (HasPendingExpandedTerminal)
        {
            return;
        }
        bool realTime = UsesRealTimeBattleClock;
        if (realTime)
        {
            StopTurnAdvance();
        }
        bool timeAdvanced = !realTime && ContinueTurnAdvance();
        if (!realTime && !timeAdvanced && CanAutomaticallyAdvanceTurn)
        {
            for (int count = 1; count <= MaximumAdvanceFrames; count++)
            {
                AdvanceTurnBasedTime();
                timeAdvanced = true;
                if (!CanAutomaticallyAdvanceTurn || HasGuardianForceTimeBoundary)
                {
                    break;
                }
                if (count == MaximumAdvanceFrames)
                {
                    throw new TimeoutException($"No combatant became ready within {MaximumAdvanceFrames} battle time steps.");
                }
            }
        }
        FlushNativeStatusRefreshes();
        if (WaitingForTurnBasedDecision && !HasExpiredGuardianForm && !HasPendingTurn && !combatants.Any(actor => actor.IsReady && (!actor.IsPlayer || RequiresNativeCompelledCommand(actor))))
        {
            DispatchNativeScriptTasks();
            CompleteBattleIfNeeded();
        }
        else
        {
            DispatchFrame(!timeAdvanced);
        }
    }

    public int AdvanceTurn(int maxFrames = MaximumAdvanceFrames)
    {
        RequireNoPendingSlotsDeal();
        BattlePresentationProcess process = Presentation ?? throw new InvalidOperationException("Turn advance requires the current battle presentation process.");
        if (Mode != BattleAtbMode.TurnBased)
        {
            throw new InvalidOperationException("Advance Turn requires Turn-Based mode.");
        }
        if (maxFrames is < 1 or > MaximumAdvanceFrames)
        {
            throw new ArgumentOutOfRangeException(nameof(maxFrames));
        }
        if (expandedHostedEvent is not null || !CanExplicitlyAdvanceTurn)
        {
            return 0;
        }
        if (DetermineOutcome() != BattleOutcome.Active)
        {
            CompleteBattleIfNeeded();
            return 0;
        }
        HashSet<string> waiting = combatants.Where(actor => IsNativeBattleCapable(actor) && !actor.Suspended && (!actor.IsBusy || actor.AirborneTicks.HasValue || guardianForceCasts.ContainsKey(actor.Id) && (actor.NativeCombatantFlags & 0x400) == 0) && !actor.IsReady).Select(actor => actor.Id).ToHashSet(StringComparer.Ordinal);
        if (waiting.Count == 0)
        {
            return 0;
        }
        // Logical time runs on owned state so a bounded failure cannot publish partially advanced gauges or effects.
        BattleSession candidate = Restore(Capture());
        candidate.deferExpandedHostedTerminal = true;
        candidate.stagingExpandedHostedGuardianForms = true;
        candidate.expandedTurnClockObservation = BattleClockUi ?? throw new InvalidDataException("Hosted turn advance requires its initialized UI services.");

        candidate.StopTurnAdvance();
        return BoundedBattleAdvance.Run<BattleSession, int>(candidate, maxFrames,
            (next, count) =>
            {
                bool waiterReady = next.AdvanceTurnBasedTime(waiting);
                return !next.CanExplicitlyAdvanceTurn || waiterReady || next.HasReadyWaiter(waiting) || next.HasGuardianForceTimeBoundary || next.HasPendingExpandedDoom ? count : null;
            },
            (next, count) =>
            {
                next.AwaitAdvancedEnemyTurn(waiting, maxFrames - count);
                PreparedHostedGuardianFormChange? form = PrepareStagedHostedGuardianForm(process, next);
                if (next.deferredExpandedTerminalOutcome is BattleOutcome outcome)
                {
                    BattlePresentationProcess.PreparedTerminal preparation = process.PrepareTerminal(outcome, EscapeFlags, form);
                    PublishAdvanceTurnCandidateWithTerminal(next, process, preparation);
                    return;
                }
                if (form is not null)
                {
                    process.ValidatePreparedGuardianFormChange(form);
                    PublishValidatedCandidate(next, null, () =>
                    {
                        process.CommitGuardianFormChange(form);
                        PublishHostedGuardianFormAudio(form);
                    });
                    return;
                }
                PublishCandidate(next);
            },
            $"No living unready combatant became ready within {maxFrames} dispatched battle frames.");
    }

    private bool HasReadyWaiter(HashSet<string> waiting)
    {
        foreach (BattleCombatant actor in combatants)
        {
            if (waiting.Contains(actor.Id) && actor.IsReady)
            {
                return true;
            }
        }
        return false;
    }

    public void QueueAttack(string actorId, string targetId)
    {
        RequireNoPendingSlotsDeal();
        RequireNativeEntryReady();
        RequireNormalGuardianFormCommands(actorId);
        BattleCombatant actor = GetActor(actorId);
        BattleCombatant target = GetActor(targetId);
        if (Outcome != BattleOutcome.Active || actor.IsPlayer && (ExpandedTimedLimitOwnsInput || RequiresNativeCompelledCommand(actor)) || !IsReadyForCommand(actor) || !CanNativeBattleActorAct(actor) || !target.IsActive || !target.IsAlive || target.Untargetable || !actor.Abilities.Contains(BattleAbility.Attack))
        {
            throw new InvalidOperationException("Attack requires a ready living actor with Attack and a living target in an active battle.");
        }
        EnqueueAttack(actor, target);
    }

    public void InstantVictory()
    {
        AdmitDebugOutcome(BattleOutcome.Victory);
    }

    public void InstantDefeat()
    {
        AdmitDebugOutcome(BattleOutcome.Defeat);
    }

    public BattleDefinition ReadDefinition() => CloneDefinition(definition);

    public BattleSnapshot Capture()
    {
        RequireEncounterAllocationCaptureBoundary();
        return NativeBattleStorageSnapshots.Capture(CaptureState());
    }

    private BattleSnapshot CaptureState(OwnedBattleDefinition? ownedDefinition = null)
    {
        RequireEncounterDamagePublicationBoundary();
        ownedDefinition?.RequireIdentity(definition);
        return new BattleSnapshot
        {
            DiagnosticTerminalHold = DiagnosticTerminalHold,
            OriginalStockDrawOperations = originalStockDrawOperations.ToArray(),
            TurnAdvance = turnAdvance,
            PendingNativeStatusRefreshes = pendingNativeStatusRefreshes.IsEmpty ? null : pendingNativeStatusRefreshes.ToArray(),
            Escape = nativeEscape,
            Definition = ownedDefinition?.Definition ?? CloneDefinition(definition),
            GuardianForms = CaptureGuardianForms(),
            MagicVitals = ownedDefinition is null ? magicVitals?.DeepCopy() : magicVitals,
            NativeEntryAdvantage = NativeEntryAdvantage,
            NativeTimedAction = CaptureNativeTimedAction(),
            NativeReactionOrder = nativeReactionOrder,
            NativePartyStatusMirrors = nativePartyStatusMirrors,
            NativeAiLocals = CapturePhysicalAiLocals(),
            NativeVibrationProcess = NativeVibrationProcess,
            NativeGlobalSoundProcess = NativeGlobalSoundProcess,
            NativeMusicProcess = NativeMusicProcess,
            NativeActionMemory = nativeActionMemory,
            NativePresentationStatusMemory = nativePresentationStatusMemory,
            NativeActionScratch = CaptureWeaponSetupMemory(),
            NativeElementAttack = nativeElementAttack,
            ChocoboRewards = chocoboRewards,
            NativeCards = nativeCards?.DeepCopy(),
            NativeCrtRandom = nativeCrtRandom,
            NativeBattleUiRandom = nativeBattleUiRandom,
            NativeGlobalRandom = nativeGlobalRandom,
            NativeGlobalRandomCalls = nativeGlobalRandomCalls,
            Difficulty = Difficulty,
            Mode = Mode,
            GunbladeMode = GunbladeMode,
            Frame = Frame,
            NativeHostCallbacks = NativeHostCallbacks,
            NativeExamTimer = NativeExamTimer,
            Outcome = Outcome,
            DebugOutcome = DebugOutcome,
            Combatants = combatants.Select(actor => new BattleCombatantSnapshot(actor.Id, actor.HumanHitPoints, actor.Atb) { Gauge = actor.Gauge, AirborneTicks = actor.AirborneTicks, MagicPoints = actor.MagicPoints?.Current, GroupMagicUses = actor.MagicPoints?.GroupUses, MagicUses = actor.MagicPoints?.Uses, MagicRepeatUses = actor.MagicPoints?.RepeatUses, NativeAtb = actor.NativeAtb, NativeRearFacingFreeze = actor.NativeRearFacingFreeze, LimitTurnCrisis = actor.LimitTurnCrisis, ReceivedInvincibility = actor.ReceivedInvincibility, AutoReviveState = actor.AutoReviveState, GuardianForceCompatibility = actor.GuardianForceCompatibility?.ToArray(), NativeMagicInventory = actor.NativeMagicInventory.ToArray(), NativeDrawSlots = actor.NativeDrawSlots.ToArray(), DrawnMagicIds = actor.DrawnMagicIds.ToArray(), NativeParticipant = CaptureNativeParticipant(actor), NativeStatus = CaptureNativeStatus(actor) }).ToArray(),
            NativeAllocations = CaptureNativeAllocations(),
            PartyOccupancyChanges = PartyOccupancyChanges,
            PendingPartyReplacements = pendingPartyReplacements,
            EncounterAllocation = encounterAllocation,
            EncounterPolicies = encounterPolicies,
            EncounterNativeEvents = CaptureEncounterNativeEvents(),
            QueuedActions = actions.ToArray(),
            ActiveAction = ActiveAction,
            Events = events.ToArray(),
            NativeItemInventory = nativeItems.ToArray(),
            TechniqueDebits = techniqueInventory.Spent,
            NativeGil = nativeGil,
            NativeScannedModels = nativeScannedModels,
            StrategicActionUses = strategicActionUses,
            StrategicSelfBerserk = strategicSelfBerserk,
            ScanKnowledge = scanKnowledge,
            NativeKnownMagic = nativeKnownMagic,
            NativeSupport = nativeSupport?.Capture(),
            PendingEnemyDraw = pendingEnemyDraw,
            NativeClock = nativeBattleClock,
            EnemyDefeats = enemyDefeats.ToArray(),
            Random = random,
            NativeAiVariables = combatants.Any(actor => actor.NativeAi is not null) ? nativeAiVariables.ToArray() : null,
            PersistentAiVariables = persistentAiVariables?.ToArray(),
            ScriptedRewards = scriptedRewards.ToArray(),
            NativeRewardItems = nativeRewardItems.ToArray(),
            NativeVictoryOnlyRewardItemPositions = nativeVictoryOnlyRewardItemPositions.Count == 0 ? null : nativeVictoryOnlyRewardItemPositions.Order().ToArray(),
            EnemyVariants = enemyVariantState,
            Taunts = new(taunts, StringComparer.Ordinal),
            NativeLimits = CaptureNativeLimits(),
            PendingSlotsDeal = PendingSlotsDeal,
            GuardianForces = GuardianForces.ToArray(),
            GuardianForceCasts = GuardianForceCasts.ToArray(),
            SummonedGuardianForceMask = summonedGuardianForceMask,
            NativeLastAllocatedTarget = nativeLastAllocatedTarget,
            NativeScriptState = NativeScriptState
        };
    }

    public static BattleSession Restore(BattleSnapshot snapshot)
    {
        BattleSession session = RestoreSnapshot(snapshot, null);
        session.RestoredPresentationEventCount = session.Events.Count;
        return session;
    }

    private static BattleSession RestoreSnapshot(BattleSnapshot snapshot, HostedCandidateProof? hostedProof, OwnedBattleDefinition? ownedDefinition = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ownedDefinition?.RequireIdentity(snapshot.Definition);
        var completion = hostedProof as HostedEventCompletionCandidateProof;
        var duel = hostedProof as HostedDuelCandidateProof;
        var renzokuken = hostedProof as HostedRenzokukenCandidateProof;
        var aiRecompute = hostedProof as HostedAiRecomputeCandidateProof;
        if (duel is not null)
        {
            ValidateExpandedHostedDuelProof(snapshot, duel);
        }
        if (renzokuken is not null)
        {
            ValidateExpandedHostedRenzokukenProof(snapshot, renzokuken);
        }
        if (completion is not null && (!ReferenceEquals(snapshot, completion.Snapshot) || snapshot.Outcome != BattleOutcome.Active ||
            completion.Event.CompletionToken != completion.Receipt.Token || completion.Event.Callback != completion.Receipt.Callback || completion.Event.Command.ActorId != completion.Receipt.ActorId))
        {
            throw new InvalidDataException("A hosted completion candidate requires its exact pending logical event and retired callback.");
        }
        if (aiRecompute is not null && (!ReferenceEquals(snapshot, aiRecompute.Snapshot) || snapshot.Outcome != BattleOutcome.Active ||
            aiRecompute.Event is not { LogicallyComplete: false, CompletionOwner: not null, Command.ExpandedAiCallback: not null } ||
            !ReferenceEquals(snapshot.ActiveAction, aiRecompute.Event.ActivePresentation)))
        {
            throw new InvalidDataException("A hosted AI recompute candidate requires its exact pending logical event.");
        }
        try
        {
            BattleDefinition snapshotDefinition = snapshot.Definition;
            snapshotDefinition.Tuning?.RequireCurrentBattleStatusRules();
            BattlePresentationSnapshot? presentation = snapshot.PresentationContinuation;
            BattleLogicalContinuation? continuation = snapshot.LogicalContinuation;
            snapshot = NativeBattleStorageSnapshots.Restore(snapshot with { Definition = null!, PresentationContinuation = null, LogicalContinuation = null }) with
            {
                Definition = snapshotDefinition,
                PresentationContinuation = presentation,
                LogicalContinuation = continuation
            };
            if ((snapshot.Definition.MagicVitals is not null) != (snapshot.MagicVitals is not null))
            {
                throw new InvalidDataException("A battle checkpoint with magic rules requires its authoritative banks and reservations.");
            }
            BattleSession session = new(snapshot.Definition, snapshot.Mode, false, ownedDefinition);
            session.InitializeBattleMagic(snapshot.MagicVitals, false, alreadyOwned: ownedDefinition is not null);
            session.RestorePartyOccupancy(snapshot);
            session.RestoreNativeAllocations(snapshot.NativeAllocations);
            session.RestoreNativeEntry(snapshot);
            session.expandedHostedEvent = completion?.Event ?? duel?.Event ?? renzokuken?.Event ?? aiRecompute?.Event ?? snapshot.LogicalContinuation?.Event;
            session.RestoreValidated(snapshot, (hostedProof as HostedTerminalCandidateProof)?.Terminal ?? snapshot.LogicalContinuation?.Terminal, renzokuken?.Trigger ?? snapshot.PresentationContinuation?.Native.NativeGraphics?.PendingTrigger);
            BattleActionPresentation? settledRecovery = completion is null ? null : snapshot.ActiveAction;
            string? settledReservation = completion?.Event.Command.MagicReservationId;
            if (completion is null && presentation is not null && continuation?.Event is
                {
                    Command: { Ability: BattleAbility.Magic, MagicReservationId: string reservation } cast,
                    ActivePresentation: { Phase: BattleActionPhase.Recovery, MagicReservationId: null } recovery
                } && ReferenceEquals(snapshot.ActiveAction, recovery) && recovery.ActorId == cast.ActorId && recovery.ActionId == cast.ActionId &&
                session.magicVitals?.MagicSystem.CommittedActionIds.Contains(reservation, StringComparer.Ordinal) == true &&
                (cast.MagicCasts.Length > 1 || continuation.Operations.Operations.OfType<ExpandedHostedInvocation>().Any(invocation => invocation.Command is { Ability: BattleAbility.Magic, FreeNativeMagic: false, NativeAction: { Command: 2 } native } source &&
                    source.ActorId == cast.ActorId && source.ActionId == cast.ActionId && source.MagicReservationId == reservation && invocation.Header.Command == 2 && invocation.Header.Action == native.ActionId && (cast.NativeAction?.ActionId ?? cast.ActionId) == native.ActionId)))
            {
                settledRecovery = recovery;
                settledReservation = reservation;
            }
            session.ValidateRestoredMagicActions(settledRecovery, settledReservation);
            session.expandedHostedEvent = null;
            session.RefreshPreparedPresentation();
            return session;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NullReferenceException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid battle snapshot.", error);
        }
    }

    private void DispatchFrame(bool advanceFrame)
    {
        try
        {
            DispatchFrameCore(advanceFrame);
        }
        finally
        {
            RefreshNativeSlotsDeal();
        }
    }

    private void DispatchFrameCore(bool advanceFrame)
    {
        if (HasPendingExpandedTerminal)
        {
            return;
        }
        if (advanceFrame)
        {
            Frame = checked(Frame + 1);
        }
        if (DispatchNativeWaits())
        {
            AdmitNativeBattleClock(true, true);
            DispatchNativeScriptTasks();
            return;
        }
        bool clockAdmitted = UsesRealTimeBattleClock && !ExpandedTimedLimitOwnsInput && nativeBattleClock is { AtbAdmitted: 1 };
        if (clockAdmitted)
        {
            AdvanceGuardianFormTime();
            AdvanceTechniqueTime();
        }
        CancelDeadActions();
        CompleteBattleIfNeeded();
        if (Outcome != BattleOutcome.Active || HasPendingExpandedTerminal)
        {
            return;
        }
        DispatchGuardianFormTransitions();
        DispatchNativeCompelledActors();
        PublishNativeRegisteredCallbacks4847B0();
        DispatchAction();
        FlushEncounterCounterCommands();
        if (clockAdmitted)
        {
            DispatchNativeStatusTimers();
        }
        DispatchNativePeriodicSupport();
        DispatchNativeScriptTasks();
        CancelDeadActions();
        CompleteBattleIfNeeded();
    }

    private void DispatchAction()
    {
        if (HasPendingPartyReplacement || HasExpandedHostedGuardianFormEntry || nativeDuelProcesses.Values.Any(duel => duel.Phase == BattleNativeDuelPhase.Ready))
        {
            return;
        }
        // A model control can claim the presentation process between windup and publication.
        if (Presentation is { HasPendingDispatch: true })
        {
            return;
        }
        if (ActiveAction is { } action)
        {
            AdvanceExpandedAction(action);
            return;
        }
        if (TryDispatchPendingExpandedDoom() || !TryTakeQueuedCommand(out BattleAttackCommand command))
        {
            return;
        }
        if (command.ExpandedAiCallback is { } expandedCallback)
        {
            DispatchExpandedAiCallback(command, expandedCallback);
            return;
        }
        if (command.RosterOperation is { } operation)
        {
            DispatchQueuedRosterOperation(command, operation);
            return;
        }
        BattleCombatant actor = byId[command.ActorId];
        if (command.NativeRenzokuken is not null)
        {
            PrepareAndPublishExpandedHostedRenzokuken(actor, command, Presentation!);
        }
        else if (command.NativeDuel is not null)
        {
            StartExpandedDuelInvocation(actor, command);
        }
        else
        {
            StartExpandedAction(actor, command);
        }
    }

    private void CompleteActionPresentation(BattleActionPresentation action, string message, bool completeActiveAction = true)
    {
        if (completeActiveAction && action.FollowUp is { } next && CanNativeBattleActorAct(byId[action.ActorId]) && ActionHasValidTarget(next.TargetRequest, null))
        {
            EnqueueSelectedAction(byId[action.ActorId], next);
            PrepareQueuedEffectResources(byId[action.ActorId].NativeAttack!.MagicId);
        }
        byId[action.ActorId].IsBusy = CompleteNativeDuelAction(action) || CompleteNativeShotAction(action) || QueuedActions.Any(command => command.ActorId == action.ActorId) || !completeActiveAction && ActiveAction?.ActorId == action.ActorId;
        if (action.NativeAction is { Command: 7, AttackType: 19 } || action.NativeQueuedCommand == 7)
        {
            RecordWeaponSetupMemory(WeaponSetupMemory with { DevourPublication = 0 });
        }
        if (action.NativeDraw is { } draw)
        {
            PresentNativeDrawResult(GetActor(action.ActorId), GetActor(action.TargetId), draw, action.DrawCast);
        }
        if (completeActiveAction)
        {
            CompleteExpandedHostedActionPause();
            ActiveAction = null;
        }
        if (action.GuardianFormInvocation is { Mode: GuardianFormInvocationMode.FinisherWithoutEntry } invocation && GetGuardianForm(action.ActorId) is { Phase: BattleGuardianFormPhase.Finishing } form && form.InvocationId == invocation.Id)
        {
            ReturnGuardianForm(byId[action.ActorId], false);
        }
        if (GetGuardianForm(action.ActorId) is { Phase: BattleGuardianFormPhase.Returning })
        {
            ReturnGuardianForm(byId[action.ActorId], (NativeSavedStatusBits(byId[action.ActorId]) & 1) != 0);
        }
        Log("ActionComplete", action.ActorId, action.TargetId, 0, message);
        CompleteEncounterPolicyPresentation(action);
    }

    private void EnqueueAttack(BattleCombatant actor, BattleCombatant target)
    {
        byte physical = actor.IsPlayer && PhysicalCommand(actor) == 12 ? (byte)12 : (byte)1;
        BattleNativeAction? native = physical == 12 ? FindNativeCommandAction(actor, 12, 0) : null;
        StopTurnAdvance();
        OnNativePlayerCommandSubmitted(actor, physical);
        nativeLimitLevels.Remove(actor.Id);
        actor.Atb = 0;
        actor.IsBusy = true;
        BattleTargetRequest request = SelectBattleTarget(target, eligibility: BattleTargetEligibility.Living);
        BattleAttackCommand command = new(actor.Id, target.Id, request) { NativeQueuedCommand = physical, NativeAction = native };
        actions.Enqueue(command);
        Log("Queued", actor.Id, target.Id, 0, $"{actor.Name}: Attack queued.");
    }

    private void ApplyDamage(BattleCombatant? actor, BattleCombatant target, int amount, string source, bool counterEligible = true, bool publishDamage = true, bool bypassDamageLimit = false, EncounterHpCause cause = EncounterHpCause.Damage)
    {
        if (!bypassDamageLimit)
        {
            amount = Math.Min(amount, definition.Tuning.MaximumDamage);
        }
        bool ownsTransaction = nativeActionCommitDepth == 0;
        if (ownsTransaction)
        {
            if (nativeProductionContext is null)
            {
                BeginNativeReactionBatch();
            }
            nativeActionCommitDepth++;
        }
        try
        {
            if (!TryApplyEncounterDamage(actor, target, amount, source, counterEligible, publishDamage, cause))
            {
                ApplyDamageCore(actor, target, amount, source, counterEligible, publishDamage);
            }
            if (nativeContactWorking is not null)
            {
                RefreshNativePresentationStatus(target);
            }
        }
        finally
        {
            if (ownsTransaction)
            {
                nativeActionCommitDepth--;
                    FlushExpandedEnemyReactions();
            }
        }
    }

    private void ApplyDamageCore(BattleCombatant? actor, BattleCombatant target, int amount, string source, bool counterEligible, bool publishDamage)
    {
        if (!target.IsActive)
        {
            return;
        }
        if (nativeContactWorking?.CommittingSecondary != true)
        {
            StoreNativeHealing(target, amount == 0 ? (byte)1 : (byte)0);
        }
        NoteNativeContactCommit(target);
        if (target.CurrentHp == 0 && target.AiDeathHandled && target == nativeContactWorking?.Actor &&
            resolvingNativeAction is { NativeAiCallbackStage: 3, TargetRequest.DeathCallbackSelf: { } deathSource } && deathSource == TargetActorReference(target))
        {
            return;
        }
        if (ApplyGuardianForceShield(target, amount))
        {
            return;
        }
        //48FE20 passes its original action actor as494410.a5 for both halves.
        //Return Damage consumes formula magnitude before HP/KO clamping.
        BattleCombatant? nativeSource = nativeContactWorking?.Actor ?? actor;
        CommitNativeReturnDamage(target, amount, healing: false);
        if (ApplyGuardianFormDamage(actor, target, amount, source, counterEligible, publishDamage))
        {
            return;
        }
        int applied = (int)Math.Min(unchecked((uint)target.CurrentHp), checked((uint)amount));
        bool nativeDeath = (NativeSavedStatusBits(target) & 1) != 0 || (NativeBattleStatusBits(target) & 0x10000) != 0 || applied == target.CurrentHp;
        bool finalizeDeath = nativeDeath && NativeDeathContactAllowed(target);
        ushort? deathCount = target.IsPlayer && finalizeDeath ? NextNativePlayerDeathCount(target) : null;
        int diagnosticBeforeHp = target.CurrentHp;
        target.CurrentHp = nativeDeath ? 0 : unchecked(target.CurrentHp - applied);
        UpdateDamageGauge(nativeSource, target, applied);
        ObserveDiagnosticResolution("damage", actor, target, amount, diagnosticBeforeHp, target.CurrentHp);
        if (target.CurrentHp == 0 && finalizeDeath)
        {
            target.NativeStatus0 |= 1;
        }
        bool storeNativeMemory = nativeContactWorking is null || target.CurrentHp != 0 && NativeSurvivingContactStoresMemory(target) || finalizeDeath && !target.IsPlayer && (target.NativeCombatantFlags & 0x20) != 0 && (NativeBattleStatusBits(target) & 0x10000) == 0;
        if (storeNativeMemory && actor is not null && (resolvingNativeAction ?? ActiveAction) is { } activeAction)
        {
            RecordNativeActionMemory(nativeSource ?? actor, target, activeAction);
        }
        if (publishDamage)
        {
            Log("Damage", actor?.Id, target.Id, applied, $"{source}: {target.Name} takes {applied} damage.");
        }
        if (!target.IsAlive && finalizeDeath)
        {
            // 494410 clears removable statuses before publishing ordinary KO. Enemy Death AI owns its own transition.
            if (target.IsPlayer || (target.NativeCombatantFlags & 0x20) == 0)
            {
                RemoveNativeStatuses(target, 0x37E, 0x38E7FFF);
            }
            MarkNativeContactDeath(target);
            if (target.IsPlayer)
            {
                target.NativeDeathCount = deathCount;
                if (target.AutoRevive && target.AutoReviveState == BattleAutoReviveState.Ready &&
                    (NativeBattleStatusBits(target) & 0x10000) == 0 && (definition.NativeFieldBattleRules.GetValueOrDefault() & (byte)NativeCommandSeal.Resurrection) == 0)
                {
                    target.AutoReviveState = BattleAutoReviveState.Pending;
                }
            }
            ObserveEnemyDefeat(actor, target);
            if (target.IsPlayer && ShouldRunNativePlayerDeathSupport(target, actor))
            {
                if (actor is not null && (resolvingNativeAction ?? ActiveAction) is { } deathAction)
                {
                    RecordNativeActionMemory(nativeSource ?? actor, target, deathAction);
                }
                QueueNativeReaction(target, 3);
            }
            if (target.NativeAi is not null && !target.AiDeathHandled && (target.NativeCombatantFlags & 0x20) != 0 && (NativeBattleStatusBits(target) & 0x10000) == 0)
            {
                QueueNativeReaction(target, 3);
                RunEncounterImmediateCounter(target, death: true);
            }
                //TODO(TD-009): Components without the graphical bank still project493840 at logical death; raw contacts reset readiness only when493D80 presents them.
                target.Atb = 0;
                target.IsBusy = false;
            Log("Defeated", actor?.Id, target.Id, 0, $"{target.Name} is defeated.");
        }
        else if (target.IsAlive && (target.IsPlayer || target.NativeAi is not null))
        {
            if (counterEligible && actor is not null)
            {
                QueueNativeReaction(target, 2);
            }
            if (counterEligible && actor is not null && !target.IsPlayer && NativeImmediateCounterAllowed(target) && (target.NativeCombatantFlags & 0x10) != 0)
            {
                RunEncounterImmediateCounter(target);
            }
        }
    }

    private void ApplyHealing(BattleCombatant actor, int amount, string source)
    {
        if (TryDeferEncounterHealing(actor, amount, source))
        {
            return;
        }
        if (nativeContactWorking?.CommittingSecondary != true)
        {
            StoreNativeHealing(actor, 1);
        }
        if (!actor.IsAlive)
        {
            return;
        }
        CommitNativeReturnDamage(actor, 0, healing: true);
        if (actor.GuardianFormVitals is not null)
        {
            MarkGuardianFormContact(actor);
        }
        int applied = Math.Min(actor.MaximumHp - actor.CurrentHp, amount);
        int diagnosticBeforeHp = actor.CurrentHp;
        actor.SetRecoveredHitPoints(actor.CurrentHp + applied);
        ObserveDiagnosticResolution("healing", null, actor, amount, diagnosticBeforeHp, actor.CurrentHp);
        if (applied != 0)
        {
            Log("Healing", actor.Id, actor.Id, applied, $"{source}: {actor.Name} recovers {applied} HP.");
        }
    }

    private void CancelDeadActions()
    {
        ReconcileExpandedShot();
        ReconcileExpandedDuel();
        if (expandedHostedEvent is null && ActiveAction is { } active && (!CanRetainBattleActionActor(byId[active.ActorId], active.NativePlayerReaction, active.NativeAiCallbackStage, active.TargetRequest) || active.Phase == BattleActionPhase.Windup && active.MagicCasts.IsDefaultOrEmpty && active.AngelWingCasts.IsEmpty && !CanRetainTargets(active.ActorId, active.TargetId, active.Ability, active.ActionId, active.NativeAction, active.TargetRequest, active.NativeGraphic, active.NativeLimitCallback, active.DrawCast, active.SmartAttack is null)))
        {
            RefundCancelledNativeItem(active);
            CompleteExpandedHostedActionPause();
            byId[active.ActorId].IsBusy = false;
            ActiveAction = null;
            Log("Cancelled", active.ActorId, active.TargetId, 0, "Defeated actor cannot complete an action.");
        }
        CancelIneligibleQueuedActions();
    }

    private void CancelIneligibleQueuedActions()
    {
        BattleAttackCommand[] pending = actions.ToArray();
        actions.Clear();
        foreach (BattleAttackCommand command in pending)
        {
            if (command.RosterOperation is not null)
            {
                actions.Enqueue(command);
                continue;
            }
            if (command.ExpandedAiCallback is { } callback)
            {
                if (CanDispatchExpandedAiCallback(ValidateExpandedAiCallback(command, callback), callback))
                {
                    actions.Enqueue(command);
                }
                continue;
            }
            BattleCombatant actor = byId[command.ActorId];
            if (CanRetainBattleActionActor(actor, command.NativePlayerReaction, command.NativeAiCallbackStage, command.TargetRequest) && (!command.MagicCasts.IsDefaultOrEmpty || !command.AngelWingCasts.IsEmpty || command.NativeRenzokuken is not null || (command.NativeDuel is not null || command.SmartAttack is not null || RequiresExpandedCompelledReplacement(actor, command)) || CanRetainTargets(command.ActorId, command.TargetId, command.Ability, command.ActionId, command.NativeAction, command.TargetRequest, command.NativeGraphic, command.NativeLimitCallback, command.DrawCast)))
            {
                actions.Enqueue(command);
            }
            else
            {
                RefundCancelledNativeItem(command);
                if (command.Ability == BattleAbility.Technique)
                {
                    actor.AirborneTicks = null;
                }
                byId[command.ActorId].IsBusy = false;
                Log("Cancelled", command.ActorId, command.TargetId, 0, "The queued action has no eligible actor or target.");
            }
        }
        BattleActionPresentation? busyAction = expandedHostedEvent is { LogicallyComplete: true } completed &&
            ReferenceEquals(ActiveAction, completed.ActivePresentation) ? null : ActiveAction;
        foreach (BattleCombatant actor in combatants)
        {
            bool enteringForm = HasExpandedHostedGuardianFormEntry && GetGuardianForm(actor.Id) is { Phase: BattleGuardianFormPhase.Entering };
            actor.IsBusy = (actor.IsAlive || RetainsDefeatedActor(actor)) && (nativeTimedAction?.Command.ActorId == actor.Id || nativeShotProcesses.ContainsKey(actor.Id) || nativeDuelProcesses.ContainsKey(actor.Id) || guardianForceCasts.ContainsKey(actor.Id) || enteringForm || busyAction?.ActorId == actor.Id || HasQueuedActorCommand(actor.Id));
        }
    }

    private bool HasQueuedActorCommand(string actorId)
    {
        foreach (BattleAttackCommand command in actions)
        {
            if (command.RosterOperation is null && command.ActorId == actorId)
            {
                return true;
            }
        }
        return false;
    }

    private bool RetainsDefeatedActor(BattleCombatant actor)
    {
        if (ActiveAction is { } support && support.ActorId == actor.Id && IsNativeSupportInvocation(support.NativePlayerReaction) ||
            HasExpandedEnemyDeathAction(actor) ||
            ActiveAction?.ExpandedAiCallback is { Stage: 3 } callback && callback.Actor == TargetActorReference(actor))
        {
            return true;
        }
        foreach (BattleAttackCommand command in actions)
        {
            if (command.ActorId == actor.Id && IsNativeSupportInvocation(command.NativePlayerReaction) ||
                command.ExpandedAiCallback is { Stage: 3 } request && request.Actor == TargetActorReference(actor))
            {
                return true;
            }
        }
        return false;
    }

    private bool CanRetainTargets(string actorId, string targetId, BattleAbility ability, int actionId, BattleNativeAction? native, BattleTargetRequest request, BattleNativeGraphicCommand? graphic, NativeLimitCallback? callback, bool drawCast, bool allowDrawRetarget = true)
    {
        if (IsShotCallback(callback))
        {
            return nativeShotProcesses.ContainsKey(actorId);
        }
        if (IsDuelCallback(callback))
        {
            return nativeDuelProcesses.ContainsKey(actorId);
        }
        BattleCombatant actor = GetActor(actorId);
        if (allowDrawRetarget && ability == BattleAbility.Draw && actionId < 64)
        {
            (targetId, request) = ResolvePlayerDrawTarget(actor, GetActor(targetId), request, actionId, drawCast);
        }
        return CanPresentTargetlessAction(callback) || graphic is not null || ExpandedActionTargets(actor, targetId, ability, actionId, request, native).Length != 0;
    }

    private BattleOutcome DetermineOutcome()
    {
        if (nativeEscape.Completed)
        {
            return BattleOutcome.Escaped;
        }
        if (DebugOutcome is BattleOutcome requested)
        {
            return requested;
        }
        if (definition is { EncounterId: not null, NativeEntry: not null } && expandedPresentationProcess is null && Frame == 0 && NativeHostCallbacks == 0)
        {
            return BattleOutcome.Active;
        }
        if (!NativeEntryReady || NativeScriptAllocationPending || HasPendingPartyReplacement || nativeTimedAction is not null || IsNativeSupportInvocation(ActiveAction?.NativePlayerReaction) || IsNativeReturnDamageAction(ActiveAction?.NativeAction) ||
            expandedHostedEvent is not null || HasPendingOutcomeCommand() || nativeShotProcesses.Count != 0 || nativeDuelProcesses.Count != 0 || IsShotCallback(ActiveAction?.NativeLimitCallback))
        {
            return BattleOutcome.Active;
        }
        if (nativeScriptState.ScriptedExitRequested)
        {
            if (ActiveAction is not null || nativeActionCommitDepth != 0)
            {
                return BattleOutcome.Active;
            }
            return BattleOutcome.ScriptedExit;
        }
        if (encounterPolicies?.TerminalReached == true)
        {
            return BattleOutcome.Victory;
        }
        if (HasPendingExpandedEncounterNativeTerminal() || allies.Any(member => member.AutoReviveState == BattleAutoReviveState.Pending))
        {
            return BattleOutcome.Active;
        }
        if (!allies.Any(IsNativeBattleCapable))
        {
            return BattleOutcome.Defeat;
        }
        return enemies.Any(actor => IsNativeBattleCapable(actor)) ? BattleOutcome.Active : BattleOutcome.Victory;
    }

    private bool HasPendingOutcomeCommand()
    {
        foreach (BattleAttackCommand command in actions)
        {
            if (IsNativeReturnDamageAction(command.NativeAction) || IsNativeSupportInvocation(command.NativePlayerReaction) ||
                command.RosterOperation is not null || command.ExpandedAiCallback is not null || IsShotCallback(command.NativeLimitCallback))
            {
                return true;
            }
        }
        if (ActiveAction is not null || actions.Count != 0)
        {
            foreach (BattleCombatant enemy in enemies)
            {
                if (HasExpandedEnemyDeathAction(enemy))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private void ResolvePendingAutoRevives()
    {
        // Let all hits and their KO reactions settle before checking a party wipe.
        if (ActiveAction is not null || nativeActionCommitDepth != 0 || DebugOutcome is not null)
        {
            return;
        }
        foreach (BattleCombatant member in allies)
        {
            if (member.AutoReviveState != BattleAutoReviveState.Pending)
            {
                continue;
            }
            member.AutoReviveState = BattleAutoReviveState.Spent;
            if (!member.IsActive || member.CurrentHp != 0 || (NativeSavedStatusBits(member) & 5) != 1)
            {
                continue;
            }
            int hp = RevivedHp(NativePhoenixRevivalAction(), member.MaximumHp);
            RemoveNativeStatuses(member, 1, 0);
            member.SetRecoveredHitPoints(hp);
            RefreshNativePresentationStatus(member);
            if (!pendingNativeStatusRefreshes.Contains(member.Id))
            {
                pendingNativeStatusRefreshes = pendingNativeStatusRefreshes.Add(member.Id);
            }
            Log("Healing", member.Id, member.Id, hp, $"Auto-Revive: {member.Name} recovers {hp} HP.");
        }
    }

    private void CompleteBattleIfNeeded()
    {
        ResolvePendingAutoRevives();
        ObserveStrategicPhoenixWipe();
        if (HasPendingExpandedTerminal || deferredExpandedTerminalOutcome is not null)
        {
            return;
        }
        RefillAssistedParty();
        CleanupDefeatedEncounterAllocations();
        CleanupEncounterPoliciesAtTerminal();
        if (OwnsExpandedHostedInvocation && HasPendingEncounterRetirements)
        {
            return;
        }
        BattleOutcome outcome = DetermineOutcome();
        if (outcome == BattleOutcome.Active)
        {
            return;
        }
        // A latched diagnostic decision must not repeat the natural Phoenix admission or its RNG.
        if (DiagnosticTerminalHold is { Phase: BattleDiagnosticTerminalHoldPhase.Held } held && outcome == held.Declaration.Candidate && DeferDiagnosticTerminalOutcome(outcome))
        {
            return;
        }
        if (outcome == BattleOutcome.Victory && DeferDiagnosticTerminalOutcome(outcome))
        {
            return;
        }
        if (DebugOutcome is null && ActiveAction is not null)
        {
            return;
        }
        StopTurnAdvance();
        if (DebugOutcome is null && outcome == BattleOutcome.Defeat)
        {
            if (nativeActionCommitDepth != 0)
            {
                return;
            }
            bool recoveryAlreadyConsidered = DiagnosticTerminalHold is { } recoveryHold && recoveryHold.Sequence > recoveryHold.Rearms &&
                recoveryHold.Phase is BattleDiagnosticTerminalHoldPhase.Held or BattleDiagnosticTerminalHoldPhase.Released or BattleDiagnosticTerminalHoldPhase.Expired;
            if (!recoveryAlreadyConsidered && TryQueueExpandedPhoenixRecovery())
            {
                return;
            }
            if (DeferDiagnosticTerminalOutcome(BattleOutcome.Defeat))
            {
                return;
            }
            if (TryRunEncounterNativeDefeatTerminal())
            {
                return;
            }
        }
        if (DebugOutcome is null && OwnsExpandedTerminal)
        {
            AdmitExpandedHostedTerminal(outcome);
            return;
        }
        FinalizeBattleOutcome(outcome);
    }

    private void FinalizeBattleOutcome(BattleOutcome outcome)
    {
        expandedInvocationProgress = null;
        if (guardianForms is not null)
        {
            foreach (string actorId in guardianForms.Keys.ToArray())
            {
                BattleCombatant actor = GetActor(actorId);
                ReturnGuardianForm(actor, (NativeSavedStatusBits(actor) & 1) != 0 || (NativeBattleStatusBits(actor) & 0x10000) != 0);
            }
        }
        Outcome = outcome;
        CompleteExpandedHostedActionPause();
        if (OwnsExpandedBattleClock && nativeBattleClock is not null)
        {
            SetNativeBattleClockActive(false);
        }
        foreach (BattleAttackCommand queued in actions)
        {
            RefundCancelledNativeItem(queued);
        }
        if (ActiveAction is { } pending)
        {
            RefundCancelledNativeItem(pending);
        }
        actions.Clear();
        ActiveAction = null;
        if (guardianForms is not null)
        {
            foreach (string actorId in guardianForms.Keys.ToArray())
            {
                BattleCombatant actor = GetActor(actorId);
                ReturnGuardianForm(actor, (NativeSavedStatusBits(actor) & 1) != 0 || (NativeBattleStatusBits(actor) & 0x10000) != 0);
            }
        }
        guardianForceCasts.Clear();
        foreach (BattleCombatant actor in combatants)
        {
            actor.IsBusy = false;
            actor.NativeStatus1 &= 0x7FFFFFFF;
        }
        Log("Outcome", null, null, 0, outcome.ToString());
    }

    private BattleCombatant GetActor(string id)
    {
        if (id is null || !byId.TryGetValue(id, out BattleCombatant? actor))
        {
            throw new ArgumentException("Unknown battle combatant.", nameof(id));
        }
        return actor;
    }

    private void Log(string kind, string? actorId, string? targetId, int amount, string message, BattleActionPresentation? actionContext = null, bool deferredImpact = false, int? drawnMagicId = null, int? stolenItemId = null, int? devourEffectId = null)
    {
        BattleActionPresentation? presented = actionContext ?? resolvingNativeAction ?? ActiveAction;
        BattleAbility ability = presented is not null && presented.ActorId == actorId ? presented.Ability : BattleAbility.Attack;
        events.Add(new BattleEvent(Frame, kind, actorId, targetId, amount, message, ability)
        {
            NativeSequence = presented is not null && presented.ActorId == actorId ? presented.NativeSequence : null,
            NativeGraphicMagicId = presented?.NativeGraphic?.MagicId,
            DrawnMagicId = drawnMagicId,
            StolenItemId = stolenItemId,
            DevourEffectId = devourEffectId,
            DeferredImpact = deferredImpact || deferringExpandedImpacts && (kind is "Damage" or "Healing"),
            ProtectMitigatesDamage = kind == "Damage" && amount > 0 && nativeContactWorking is { ProtectMitigatesDamage: true, CommittingSecondary: false },
            ShellMitigatesDamage = kind == "Damage" && amount > 0 && nativeContactWorking is { ShellMitigatesDamage: true, CommittingSecondary: false }
        });
    }

    private static void ValidateMode(BattleAtbMode mode)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }
    }

    private static int CalculateAtbGain(int speed, int ratePercent)
    {
        return Math.Max(1, checked(speed * ratePercent / 100));
    }

    public static BattleDefinition CloneDefinition(BattleDefinition source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(source.Combatants);
        return source with { MagicVitals = source.MagicVitals?.DeepCopy(), NativeScanNames = source.NativeScanNames.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()), NativeScanActorNames = source.NativeScanActorNames.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()), NativeCards = source.NativeCards?.DeepCopy(), NativeDevourEffects = source.NativeDevourEffects.ToArray(), NativeCardNames = source.NativeCardNames.ToArray(), NativeItemNames = source.NativeItemNames.ToArray(), NativeGlobalMessages = source.NativeGlobalMessages.ToArray(), NativeCommandNames = source.NativeCommandNames.ToArray(), NativeCommandVariants = source.NativeCommandVariants?.ToArray(), NativeExamTimerAtEntry = source.NativeExamTimerAtEntry is { } timer ? timer with { Alternatives = timer.Alternatives.ToArray() } : null, PersistentAiVariables = source.PersistentAiVariables?.ToArray(), Combatants = source.Combatants.Select(CloneCombatantDefinition).ToArray(), PartyReplacementCandidates = source.PartyReplacementCandidates.ToImmutableDictionary(pair => pair.Key, pair => CloneCombatantDefinition(pair.Value)), GuardianForces = source.GuardianForces.ToArray(), Items = source.Items.ToArray(), NativeItemInventory = source.NativeItemInventory?.ToArray(), NativeActions = source.NativeActions.ToArray(), ActionDefinitions = source.ActionDefinitions.Select(action => action with { Statuses = action.Statuses?.ToArray() }).ToArray() };
    }

    private static BattleCombatantDefinition CloneCombatantDefinition(BattleCombatantDefinition actor)
    {
        return actor with { NativeLimitFamilies = actor.NativeLimitFamilies?.ToArray(), NativeStatusResistances = actor.NativeStatusResistances.ToArray(), GuardianForceCompatibility = actor.GuardianForceCompatibility?.ToArray(), EquipmentIds = actor.EquipmentIds.ToArray(), Abilities = actor.Abilities.ToArray(), MagicStocks = actor.MagicStocks.ToArray(), NativeMagicInventory = actor.NativeMagicInventory?.ToArray(), NativeDrawSlots = actor.NativeDrawSlots?.ToArray(), DrawSpells = actor.DrawSpells.ToArray(), DrawGuardianForces = actor.DrawGuardianForces.ToArray(), ElementDefenses = actor.ElementDefenses.ToArray(), NativeAi = CloneNativeAi(actor.NativeAi), NativeTemplate = CloneNativeTemplate(actor.NativeTemplate) };
    }

    private void ValidateDefinition(BattleDefinition source)
    {
        source.LevelRules.Validate();
        if (!Enum.IsDefined(source.BattleAssist))
        {
            throw new InvalidDataException("Invalid Battle Assist mode.");
        }
        int enemyCount = source.Combatants.Count(actor => !actor.IsPlayer);
        int addedCount = source.AddedEnemySources?.Count ?? 0;
        int enemySlotCount = source.EnemySlotCount;
        int activeEnemyCount = source.Combatants.Count(actor => !actor.IsPlayer && actor.InitialActive);
        BattleCombatantDefinition[] explicitlyPlaced = source.Combatants.Where(actor => actor.InitialOriginalEnemyOrdinal.HasValue).ToArray();
        if (explicitlyPlaced.Length != 0 && (!source.UsesOriginalEnemySlots ||
            explicitlyPlaced.Any(actor => actor.IsPlayer || !actor.InitialActive || IsAddedEnemy(actor) || actor.InitialOriginalEnemyOrdinal is < 0 or >= NativeBattleSlots.EnemyCount) ||
            explicitlyPlaced.Length != source.Combatants.Count(actor => !actor.IsPlayer && actor.InitialActive && !IsAddedEnemy(actor)) ||
            explicitlyPlaced.Select(actor => actor.InitialOriginalEnemyOrdinal).Distinct().Count() != explicitlyPlaced.Length))
        {
            throw new InvalidDataException("Explicit physical aliases require a distinct authored ordinal for each initially allocated original enemy.");
        }
        bool validRoster = source.UsesOriginalEnemySlots && activeEnemyCount == 0
            ? enemyCount > 0 && source.Combatants.Length - enemyCount is >= 1 and <= ExpandedBattleFormation.MaximumAllies
            : ExpandedBattleFormation.SupportsRoster(source.Combatants.Length - enemyCount, activeEnemyCount);
        if (!validRoster || source.Combatants.Any(actor => !actor.InitialActive && (actor.IsPlayer || !source.UsesOriginalEnemySlots)))
        {
            throw new NotSupportedException("Battle requires a supported actor roster and authored inactive enemy slots.");
        }
        foreach (BattleCombatantDefinition actor in source.Combatants)
        {
            if (actor.NativeLimitFamilies is not { } families)
            {
                continue;
            }
            if (!actor.IsPlayer || families.Any(entry => entry is null || !Enum.IsDefined(entry.Family) || entry.Definition is null || entry.Definition.CharacterId != BattleLimitFamilyRules.SourceCharacter(entry.Family)) || families.Select(entry => entry.Family).Distinct().Count() != families.Length || families.Length != 0 && actor.NativeLimit is null)
            {
                throw new InvalidDataException("Assigned Limit families require distinct recognized families, their original source definitions and the recipient readiness profile.");
            }
            foreach (BattleNativeLimitFamilyDefinition family in families)
            {
                family.Definition.Validate();
            }
        }
        if (source.UsesOriginalEnemySlots)
        {
            BattleCombatantDefinition[] enemyDefinitions = source.Combatants.Where(actor => !actor.IsPlayer).ToArray();
            BattleCombatantDefinition[] originalEnemies = enemyDefinitions.Where(actor => !IsAddedEnemy(actor)).ToArray();
            int activeOriginalEnemies = originalEnemies.Count(actor => actor.InitialActive);
            if (originalEnemies.Length == 0 || activeOriginalEnemies > NativeBattleSlots.EnemyCount ||
                originalEnemies.Any(actor => actor.SceneSlot is null or < 0 or >= NativeBattleSlots.FormationSlotCount || actor.NativeTemplate is null || actor.RewardSlot >= NativeBattleSlots.FormationSlotCount) ||
                originalEnemies.Select(actor => actor.SceneSlot).Distinct().Count() != originalEnemies.Length)
            {
                throw new InvalidDataException("Original enemy slots require unique formation prototypes, native templates and at most four initial enemy allocations.");
            }
            BattleCombatantDefinition[] addedEnemies = enemyDefinitions.Where(IsAddedEnemy).ToArray();
            if (addedEnemies.Length != addedCount || addedEnemies.Select(actor => actor.SceneSlot).Distinct().Count() != addedCount ||
                addedEnemies.Any(actor => actor.Rewards is not null && actor.RewardSlot != actor.SceneSlot ||
                    !actor.InitialActive && (actor.NativeTemplate is null || source.AddedEnemySources![actor.SceneSlot!.Value] is not { Group: not null, OriginalEnemyOrdinal: null })))
            {
                throw new InvalidDataException("Battle additions require unique placements and authored source facts for dormant enemies.");
            }
        }
        if (source.AddedEnemySources is { } added)
        {
            int authoredCount = enemyCount - added.Count;
            int firstAddedSlot = source.UsesOriginalEnemySlots ? NativeBattleSlots.FormationSlotCount : authoredCount;
            if (added.Count > ExpandedBattleFormation.MaximumAddedEnemies ||
                !added.Keys.SequenceEqual(Enumerable.Range(firstAddedSlot, added.Count)) ||
                !source.UsesOriginalEnemySlots && (authoredCount is < 1 or > NativeBattleSlots.EnemyCount ||
                    !source.Combatants.Where(actor => !actor.IsPlayer).Select(actor => actor.RewardSlot).SequenceEqual(Enumerable.Range(0, enemyCount).Select(slot => (int?)slot))))
            {
                throw new InvalidDataException("Added enemy provenance does not match the ordered battle roster.");
            }
            foreach (BattleEnemyRosterSource sourcePlacement in added.Values)
            {
                (sourcePlacement ?? throw new InvalidDataException("Added enemy provenance requires its source formation placement.")).Validate();
            }
        }
        if (source.FixedEnemyLevels is { } fixedLevels && fixedLevels.Any(item => !NativeBattleEnemyLevelRules.IsValidModelLevel(item.Key, item.Value)))
        {
            throw new InvalidDataException("Fixed levels require addressable enemy models and levels in the supported range.");
        }
        if (source.ExpandedEnemyLevels is { } levelProfiles)
        {
            if (!levelProfiles.Keys.ToHashSet().SetEquals(source.Combatants.Where(actor => !actor.IsPlayer).Select(actor => actor.ModelId)))
            {
                throw new InvalidDataException("Expanded level projections require an installed profile for every enemy model.");
            }
            foreach (ExpandedEnemyLevelProfile profile in levelProfiles.Values)
            {
                if (profile is null || profile.Levels.IsDefault || profile.Levels.Length != source.LevelRules.MaximumEnemyLevel || profile.DrawBands.IsDefault || profile.DrawBands.Length != 3 ||
                    profile.Levels.Any(level => level is null || level.MaximumHp <= 0 || level.BaseStatistics.IsDefault || level.BaseStatistics.Length != 6 || level.AiLevelBand is < 0 or > 2))
                {
                    throw new InvalidDataException("Expanded level projections require every configured enemy level and three Draw banks.");
                }
                foreach (var band in profile.DrawBands)
                {
                    if (band.IsDefault)
                    {
                        throw new InvalidDataException("Expanded level projections lack an original Draw bank.");
                    }
                    BattleCombatant.ValidateDrawSlots(band.ToArray());
                }
            }
        }
        source.Tuning.Validate();
        source.GuardianForceGrowth?.Validate();
        source.RefinementUnlockNotification?.Validate();
        source.DevourRules?.Validate();
        source.GuardianBoostProfile?.Validate();
        source.EnemyVariantAdmission?.Validate(source.EncounterId);
        source.MagicVitals?.Validate();
        source.MagicVitals?.ValidateMagicSystemConsistency();
        if (!source.PartyReplacementCandidates.IsEmpty && (source.EncounterId != 511 || source.MagicVitals is not { } replacementVitals ||
            source.PartyReplacementCandidates.Any(pair => pair.Key >= NativeCharacterVitals.NativeRecordCount || pair.Value is not { IsPlayer: true, InitialActive: true } candidate ||
                candidate.MagicRecordId != pair.Key || candidate.Id != $"party-{pair.Key}" || candidate.ModelId != replacementVitals.Records[pair.Key].CharacterId)))
        {
            throw new InvalidDataException("Party replacement candidates require their saved character identity and installed encounter.");
        }
        if (source.Combatants.Any(actor => actor.MagicRecordId is int row && ((uint)row >= (source.MagicVitals?.Records.Length ?? NativeCharacterVitals.NativeRecordCount) || !actor.IsPlayer)) || source.Combatants.Where(actor => actor.IsPlayer && actor.MagicRecordId is not null).Select(actor => actor.MagicRecordId).Distinct().Count() != source.Combatants.Count(actor => actor.IsPlayer && actor.MagicRecordId is not null))
        {
            throw new InvalidDataException("Battle magic banks require distinct stable physical player record identities.");
        }
        source.NativeGlobalSoundProcess?.Validate();
        source.NativeMusicProcess?.Validate();
        source.NativeScannedModels?.Validate();
        BattleDropHistory.Validate(source.KnownDrops);
        source.NativeKnownMagic?.Validate();
        source.NativeExamTimerAtEntry?.Validate();
        source.NativePocketStation?.Validate();
        if (source.NativeEffectCatalog.IsDefault || !source.NativeEffectCatalog.IsEmpty && (source.NativeEffectCatalog.Length != 400 || source.NativeEffectCatalog.Select(binding => binding?.Effect).Order().Where((effect, index) => effect != index + 1).Any()))
        {
            throw new InvalidDataException("Native effect catalog requires all400 unique original effect IDs when present.");
        }
        if (source.PersistentAiVariables is { Length: not 8 })
        {
            throw new InvalidDataException("Native persistent battle AI bank requires all eight executed DWORDs.");
        }
        int maximumCombatants = ExpandedBattleFormation.MaximumAllies + (source.UsesOriginalEnemySlots ? ExpandedBattleFormation.MaximumRewardSlots : ExpandedBattleFormation.MaximumEnemies);
        if (string.IsNullOrWhiteSpace(source.Name) || source.StageId < 0 || source.EncounterId < 0 || source.Combatants.Length < 2 || source.Combatants.Length > maximumCombatants || !source.Combatants.Any(actor => actor.IsPlayer) || !source.Combatants.Any(actor => !actor.IsPlayer))
        {
            throw new ArgumentException($"Battle requires a name and both player and enemy combatants (2Ã¢â‚¬â€œ{maximumCombatants} total).");
        }
        HashSet<string> ids = new(StringComparer.Ordinal);
        HashSet<int> rewardSlots = [];
        foreach (BattleCombatantDefinition actor in source.Combatants)
        {
            ValidateNativeAi(actor, enemySlotCount, source.LevelRules.MaximumEnemyLevel);
            if (actor.ExpandedEnemyBaseStatistics is { } baseStatistics && (actor.IsPlayer || baseStatistics.Length != 6))
            {
                throw new InvalidDataException("Expanded enemy statistics require exactly six original values on an expanded enemy.");
            }
            if (actor.Luck is < 0 or > 255 || actor.Hit is < 0 or > 255 || actor.Evasion is < 0 or > 255)
            {
                throw new ArgumentException("Native hit, luck and evasion statistics require their BYTE widths.");
            }
            bool invalidName = actor.Name is null || (actor.IsPlayer || actor.NativeTemplate is null) && string.IsNullOrWhiteSpace(actor.Name);
            bool invalidModel = actor.ModelId < -1 || actor.IsPlayer && actor.ModelId < 0 || actor.ModelId == -1 && (source.EncounterId is not null || actor.WeaponId is not null || actor.Costume != 0);
            // Both native enemy projections carry the original HP DWORD.
            bool hasNativeHpProjection = actor.NativeTemplate is not null || actor.ExpandedEnemyBaseStatistics.HasValue;
            if (string.IsNullOrWhiteSpace(actor.Id) || !ids.Add(actor.Id) || invalidName || invalidModel || actor.Costume < 0 || actor.MaximumHp < 0 || !hasNativeHpProjection && actor.MaximumHp > 1_000_000 || actor.MaximumHp == 0 && (actor.InitialActive || actor.NativeTemplate is null) || actor.CurrentHp < 0 || actor.CurrentHp > actor.MaximumHp || actor.Speed is < 1 or > AtbMaximum || actor.Attack is < 0 or > 1_000_000 || actor.Defense is < 0 or > 1_000_000 || actor.InitialAtb is < 0 or > AtbMaximum || actor.WeaponId < 0 || actor.EquipmentIds.Any(id => id < 0) || actor.Level < 0 || actor.Level > (actor.IsPlayer ? source.LevelRules.MaximumCharacterLevel : source.LevelRules.MaximumEnemyLevel) || actor.Magic is < 0 or > 255 || actor.Spirit is < 0 or > 255 || actor.PhysicalPower is < 0 or > 255 || actor.ElementAttack is < 0 or > 255 || actor.ElementAttackPercent is < 0 or > 255 || actor.DrainPercent is < 0 or > 255 || actor.ElementDefenses.Length != 8 || actor.ElementDefenses.Any(value => value is < 0 or > 2550) || actor.DrawSpells.Any(spell => spell.Id is < 1 or >= 64 || spell.Resistance is < 0 or > 255) || actor.DrawSpells.Select(spell => spell.Id).Distinct().Count() != actor.DrawSpells.Length)
            {
                throw new ArgumentException($"Battle combatant '{actor.Id}' has invalid identity, vitals, stats or equipment.");
            }
            if (actor.Abilities.Length == 0 || actor.Abilities.Any(ability => !Enum.IsDefined(ability)) || actor.Abilities.Distinct().Count() != actor.Abilities.Length)
            {
                throw new NotSupportedException("Battle command list contains an unsupported or duplicate command.");
            }
            ValidateStocks(actor.MagicStocks, 32);
            if (actor.NativeMagicInventory is { } nativeMagic)
            {
                BattleCombatant.ValidateMagicInventory(nativeMagic);
            }
            if (actor.Rewards is { } rewards)
            {
                rewards.Validate();
                if (actor.IsPlayer || actor.RewardSlot is not int slot || (uint)slot >= enemySlotCount || !rewardSlots.Add(slot) || actor.Level == 0 && actor.InitialActive)
                {
                    throw new InvalidDataException("Enemy reward definitions require their unique original formation slots and actual levels.");
                }
            }
            else if (actor.RewardSlot is not null)
            {
                throw new InvalidDataException("An enemy reward slot requires its original reward definition.");
            }
            HashSet<BattleStatusKind> statusKinds = [];
        }
        if (source.ActionDefinitions.Any(action => !Enum.IsDefined(action.Ability) || !Enum.IsDefined(action.Effect) || action.Id < 0 || string.IsNullOrWhiteSpace(action.Name) || action.Power < 0 || action.GuardianForceSummonDamageLimit is int limit && (limit <= 0 || action.Ability != BattleAbility.GuardianForce) || action.Statuses?.Any(kind => !Enum.IsDefined(kind)) == true) || source.ActionDefinitions.GroupBy(action => (action.Ability, action.Id)).Any(group => group.Count() != 1))
        {
            throw new InvalidDataException("Invalid or unsupported battle action catalog.");
        }
        if (source.NativePrimaryDamageLimit is < 1 or > ushort.MaxValue)
        {
            throw new InvalidDataException("The selected primary damage limit must be between 1 and 65535.");
        }
        source.FormulaRules?.Validate();
        source.NativeDamageStages?.Validate();
        source.NativeWeaponDamage?.Validate();
        if (source.NativeCommandVariants is { } variants)
        {
            if (variants.Length == 0 || variants.Any(row => row is null) || variants.Select(row => row.Command).Distinct().Count() != variants.Length)
            {
                throw new InvalidDataException("Native command variants require a distinct selector for each command slot.");
            }
            foreach (NativeBattleCommandVariant variant in variants)
            {
                variant.Validate();
            }
        }
    }

    private void RestoreValidated(BattleSnapshot snapshot, HostedBattleTerminal? preparedTerminal, NativeBattleTriggerReceipt? preparedRenzokukenTrigger)
    {
        DiagnosticRestoreCount++;
        if (snapshot.Version != 1 || snapshot.Frame < 0 || !Enum.IsDefined(snapshot.Difficulty) || !Enum.IsDefined(snapshot.Outcome) || snapshot.Combatants is null || snapshot.Combatants.Length != combatants.Count || snapshot.QueuedActions is null || snapshot.Events is null)
        {
            throw new InvalidDataException("Invalid battle snapshot envelope.");
        }
        if (snapshot.NativeHostCallbacks < 0)
        {
            throw new InvalidDataException("Native host callback ledger cannot be negative.");
        }
        // Outcome validation must distinguish the saved callback from a fresh native entry.
        Frame = snapshot.Frame;
        NativeHostCallbacks = snapshot.NativeHostCallbacks;

        nativeScriptState = snapshot.NativeScriptState?.DeepCopy() ?? throw new InvalidDataException("Native battle script state is missing.");
        nativePartyStatusMirrors = snapshot.NativePartyStatusMirrors ?? throw new InvalidDataException("Native party prior-status mirrors are missing; explicitly migrate the standalone snapshot.");
        nativePartyStatusMirrors.Validate();
        snapshot.NativeAiLocals?.Validate();
        nativeAiVacantLocals = snapshot.NativeAiLocals;
        snapshot.NativeVibrationProcess?.Validate();
        NativeVibrationProcess = snapshot.NativeVibrationProcess;
        snapshot.NativeGlobalSoundProcess?.Validate();
        NativeGlobalSoundProcess = snapshot.NativeGlobalSoundProcess;
        snapshot.NativeMusicProcess?.Validate();
        NativeMusicProcess = snapshot.NativeMusicProcess;
        RestoreNativeActionMemory(snapshot.NativeActionMemory);
        RestoreNativePresentationStatusMemory(snapshot.NativePresentationStatusMemory);
        nativeActionScratch = snapshot.NativeActionScratch ?? throw new InvalidDataException("Native action scratch owner is missing; explicitly migrate the standalone snapshot.");
        nativeActionScratch.Validate();
        HashSet<string> restored = new(StringComparer.Ordinal);
        foreach (BattleCombatantSnapshot saved in snapshot.Combatants)
        {
            BattleCombatant actor = GetActor(saved.Id);
            NativeBattleParticipantSnapshot participant = saved.NativeParticipant ?? throw new InvalidDataException("Battle checkpoint lacks its current participant binding.");
            if (actor.IsPlayer && (actor.Slot != participant.OccupiedSlot || actor.NativeActorIndex != participant.OriginalSlot?.Offset))
            {
                throw new InvalidDataException("Saved party model binding disagrees with the admitted row occupancy.");
            }
            RestoreNativeParticipant(actor, participant);
            actor.RestoreMagicInventory(saved.NativeMagicInventory ?? throw new InvalidDataException("Battle snapshot lacks its physical magic inventory; migrate it explicitly."));
            actor.RestoreGauge(saved.Gauge);
            actor.AirborneTicks = saved.AirborneTicks;
            actor.RestoreMagicPoints(saved.MagicPoints, saved.GroupMagicUses, saved.MagicUses, saved.MagicRepeatUses);
            actor.RestoreDrawnMagic(saved.DrawnMagicIds);
            actor.RestoreDrawSlots(saved.NativeDrawSlots ?? throw new InvalidDataException("Battle snapshot lacks its physical Draw bank; migrate it explicitly."));
            actor.ReprojectNativePlayerStatistics();
            bool deferredTimedRecipient = nativeActionScratch.DeferredEffectsE00 == true && (snapshot.NativeTimedAction?.Command.TargetId == saved.Id || snapshot.NativeLimits?.Any(limit => limit?.Duel is { } duel && ReadExpandedDuelTarget(duel) == saved.Id) == true);
            bool preservedEntryGauge = actor.IsPlayer && actor.SourceDefinition.CurrentHp == 0 && snapshot.NativeEntryAdvantage is 1 or 2
                && saved.Atb == InitialDisadvantagedPartyGauge(actor);
            bool invalidHp = actor.NativeAi is null && (saved.CurrentHp < 0 || saved.CurrentHp > actor.MaximumHp || saved.CurrentHp == 0 && saved.Atb != 0 && !deferredTimedRecipient && !preservedEntryGauge);
            if (!restored.Add(saved.Id) || invalidHp || saved.Atb is < 0 or > AtbMaximum)
            {
                throw new InvalidDataException("Invalid battle combatant state.");
            }

            if (saved.GuardianForceCompatibility is { Length: < 16 or > NativeCharacterVitals.MaximumGuardianForceCount })
            {
                throw new InvalidDataException("Saved GF compatibility requires sixteen native WORDs.");
            }
            actor.MutableGuardianForceCompatibility = saved.GuardianForceCompatibility?.ToArray() ?? actor.MutableGuardianForceCompatibility;
            actor.CurrentHp = saved.CurrentHp;
            RestoreNativeStatus(actor, saved.NativeStatus);
            RestoreNativeAtb(actor, saved.NativeAtb, saved.Atb);
            RestoreNativeRearFacingFreeze(actor, saved.NativeRearFacingFreeze);
            if (saved.LimitTurnCrisis is > 4 || saved.LimitTurnCrisis is not null && (!definition.EffectiveLimitOncePerTurn || !actor.IsPlayer || actor.NativeLimit is null))
            {
                throw new InvalidDataException("Saved turn Limit result has invalid character ownership or crisis level.");
            }
            actor.LimitTurnCrisis = saved.LimitTurnCrisis;
            actor.ReceivedInvincibility = saved.ReceivedInvincibility || actor.IsPlayer && (NativeBattleStatusBits(actor) & ActiveInvincibilityMask) != 0;
            if (!Enum.IsDefined(saved.AutoReviveState) || saved.AutoReviveState != BattleAutoReviveState.Ready && (!actor.IsPlayer || !actor.AutoRevive))
            {
                throw new InvalidDataException("A saved Auto-Revive use requires the equipped character ability.");
            }
            actor.AutoReviveState = saved.AutoReviveState;
            ValidateStocks(saved.MagicStocks, 32);
        }
        ValidateRestoredRoster(snapshot);
        RestoreNativeElementAttack(snapshot.NativeElementAttack);
        (snapshot.NativeScriptState ?? throw new InvalidDataException("Native battle script state is missing.")).Validate();
        NativeBattleScriptTasks savedTasks = snapshot.NativeScriptState.Tasks;
        if (Enumerable.Range(0, savedTasks.Slots.Length).Any(index => savedTasks.Allocated(index) && savedTasks.Slots[index].ReadDword(0) == 0x48E620))
        {
            throw new NotSupportedException("Saved native GF task requires scoped migration to its canonical guardian charge.");
        }
        RestoreGuardianForces(snapshot);
        RestoreGuardianForms(snapshot.GuardianForms, snapshot.Outcome);
        RestoreNativeSupport(snapshot.NativeSupport);
        RestoreExpandedEnemyDraw(snapshot.PendingEnemyDraw);
        RestoreNativeBattleClock(snapshot.NativeClock);
        ValidateNativeSupportEntryOwner();
        HashSet<string> busy = new(StringComparer.Ordinal);
        HashSet<string>? queuedCallbackOwners = null;
        foreach (BattleAttackCommand command in snapshot.QueuedActions)
        {
            if (command.ExpandedAiCallback is { } callback)
            {
                BattleCombatant owner = ValidateExpandedAiCallback(command, callback);
                if (!CanDispatchExpandedAiCallback(owner, callback))
                {
                    throw new InvalidDataException("Queued expanded AI callback has no current eligible actor.");
                }
                (queuedCallbackOwners ??= new(StringComparer.Ordinal)).Add(owner.Id);
                actions.Enqueue(command);
                continue;
            }
            if (command.RosterOperation is { } operation)
            {
                _ = ValidateQueuedRosterOperation(command, operation);
                actions.Enqueue(command);
                continue;
            }
            ValidateGuardianFormCommand(command);
            ValidateNativeAiCommandStage(GetActor(command.ActorId), command.Ability, command.NativeAiCallbackStage);
            ValidateAngelWingCasts(command.ActorId, command.TargetId, command.Ability, command.ActionId, command.FreeNativeMagic, command.AngelWingCasts);
            ValidateExpandedMagicTargets(command.ActorId, command.TargetId, command.Ability, command.ActionId, command.MagicCasts, command.NativeMagicCastMode, command.NativeAction, command.NativeSlots);
            ValidateNativeDrawPacket(command.Ability, command.ActionId, command.DrawCast, command.DrawCastTargetId, command.NativeDraw, false, command.NativeAction, command.TargetRequest);
            if (command.IndependentGuardian is not null)
            {
                throw new InvalidDataException("Queued GF item cannot already own a dispatched invocation.");
            }
            if (command.NativeSpecial is not null)
            {
                throw new InvalidDataException("Queued expanded commands prepare their special action at impact.");
            }
            ValidateDevourCrisis(command.NativeAction, command.DevourCrisisLevel);
            ValidateSavedAction(command.ActorId, command.TargetId, busy, command.Ability, command.ActionId, !command.MagicCasts.IsDefaultOrEmpty || !command.AngelWingCasts.IsEmpty || command.SmartAttack is not null, command.NativeAction, command.TargetRequest, command.NativeGraphic, command.NativeRenzokuken, command.NativePlayerReaction, duel: command.NativeDuel, slots: command.NativeSlots, nativeQueuedCommand: command.NativeQueuedCommand, aiCallbackStage: command.NativeAiCallbackStage, limitCallback: command.NativeLimitCallback, guardianFormLearnedAbility: command.GuardianFormLearnedAbility, guardianFormAction: command.GuardianFormAction, angelWingTactics: !command.AngelWingCasts.IsEmpty);
            ValidateNativeActionInventory(byId[command.ActorId], command.Ability, command.NativeAction, command.ReservedNativeItemSlot, command.FreeNativeMagic);
            ValidateNativeMultiItemFollowup(command.ActorId, command.Ability, command.NativeQueuedCommand, command.ReservedNativeItemSlot, command.NativeItemFollowup);
            actions.Enqueue(command);
        }
        if (snapshot.ActiveAction is { ExpandedAiCallback: { } activeCallback } callbackAction)
        {
            busy.Add(ValidateExpandedAiCallbackPresentation(callbackAction, activeCallback).Id);
        }
        else if (snapshot.ActiveAction is { } action)
        {
            ValidateGuardianFormPresentation(action);
            ValidateNativeAiCommandStage(GetActor(action.ActorId), action.Ability, action.NativeAiCallbackStage);
            ValidateAngelWingCasts(action.ActorId, action.TargetId, action.Ability, action.ActionId, action.FreeNativeMagic, action.AngelWingCasts);
            ValidateExpandedMagicTargets(action.ActorId, action.TargetId, action.Ability, action.ActionId, action.MagicCasts, action.NativeMagicCastMode, action.NativeAction, action.NativeSlots);
            ValidateNativeDrawPacket(action.Ability, action.ActionId, action.DrawCast, action.DrawCastTargetId, action.NativeDraw, action.Phase == BattleActionPhase.Recovery, action.NativeAction, action.TargetRequest);
            ValidateNativeActionInventory(byId[action.ActorId], action.Ability, action.NativeAction, action.ReservedNativeItemSlot, action.FreeNativeMagic);
            ValidateNativeMultiItemFollowup(action.ActorId, action.Ability, action.NativeQueuedCommand, action.ReservedNativeItemSlot, action.NativeItemFollowup);
            if (!Enum.IsDefined(action.Phase))
            {
                throw new InvalidDataException("Invalid battle action admission state.");
            }
            bool committedShot = expandedHostedEvent is { Callback: 0x47E120, CompletionToken: not null } closing && ReferenceEquals(closing.ActivePresentation, action) && OwnsHostedShotClosing(closing, action.ActorId);
            bool committedPresentation = IsRetainedGuardianFormReturn(action) || committedShot;
            ValidateDevourCrisis(action.NativeAction, action.DevourCrisisLevel);
            ValidateSavedAction(action.ActorId, action.TargetId, busy, action.Ability, action.ActionId, !action.MagicCasts.IsDefaultOrEmpty || !action.AngelWingCasts.IsEmpty || action.Phase == BattleActionPhase.Recovery, action.NativeAction, action.TargetRequest, action.NativeGraphic, action.NativeRenzokuken, reaction: action.NativePlayerReaction, duel: action.NativeDuel, slots: action.NativeSlots, nativeQueuedCommand: action.NativeQueuedCommand, aiCallbackStage: action.NativeAiCallbackStage, limitCallback: action.NativeLimitCallback, guardianFormLearnedAbility: action.GuardianFormLearnedAbility, guardianFormAction: action.GuardianFormAction, committedPresentation: committedPresentation, angelWingTactics: !action.AngelWingCasts.IsEmpty);
            ValidateIndependentGuardianInvocation(byId[action.ActorId], action);
            if (action.NativeSpecial is not null)
            {
                throw new InvalidDataException("Saved Card/Devour presentation disagrees with its host's invocation timing.");
            }
            if (action.GunbladeTriggerTiming is short timing && (timing != 1 && timing is not (>= 20 and <= 32) || !IsGunbladeAction(byId[action.ActorId], action)))
            {
                throw new InvalidDataException("Invalid saved gunblade trigger input.");
            }
        }
        // A native callback can wait in the FIFO behind the same actor's selected command.
        if (queuedCallbackOwners is not null)
        {
            busy.UnionWith(queuedCallbackOwners);
        }
        nativeReactionOrder = snapshot.NativeReactionOrder;
        ActiveAction = snapshot.ActiveAction;
        RestoreNativeTimedAction(snapshot.NativeTimedAction, expandedHostedEvent);
        nativeEscape = snapshot.Escape;
        nativeEscape.Validate();
        RestoreDebugOutcome(snapshot, preparedTerminal);
        Outcome = snapshot.Outcome;
        RestoreDiagnosticTerminalHold(snapshot);
        RestoreEncounterPolicies(snapshot.EncounterPolicies);
        BattleOutcome expectedOutcome = DetermineOutcome();
        bool awaitingDiagnosticRearm = DiagnosticTerminalHold is { Phase: BattleDiagnosticTerminalHoldPhase.Held } heldOutcome && snapshot.Outcome == BattleOutcome.Active && expectedOutcome == heldOutcome.Declaration.Candidate;
        bool awaitingExpandedShotEnding = snapshot.Outcome == BattleOutcome.Active && expectedOutcome == BattleOutcome.Victory && snapshot.NativeLimits?.Any(limit => limit?.Shot is { Phase: BattleNativeShotPhase.Ready } shot && ReadExpandedShotTarget(shot) is not null) == true;
        bool awaitingExpandedDuelEnding = snapshot.Outcome == BattleOutcome.Active && expectedOutcome == BattleOutcome.Victory && snapshot.NativeLimits?.Any(limit => limit?.Duel is { } duel && ReadExpandedDuelTarget(duel) is not null) == true;
        // The privately validated Advance Turn candidate can reach a terminal roster before the hosted graphics run.
        bool awaitingPreparedHostedTerminal = preparedTerminal is { } terminal && snapshot.Outcome == BattleOutcome.Active && expectedOutcome == terminal.Outcome;
        if ((!awaitingDiagnosticRearm && !awaitingExpandedShotEnding && !awaitingExpandedDuelEnding && !awaitingPreparedHostedTerminal && snapshot.Outcome != expectedOutcome) || (snapshot.Outcome != BattleOutcome.Active && busy.Count != 0))
        {
            throw new InvalidDataException("Battle outcome contradicts living actors or outstanding actions.");
        }
        long previousFrame = 0;
        foreach (BattleEvent item in snapshot.Events)
        {
            item.NativeSoundGain?.Validate();
            item.NativeFileAudio?.Validate();
            if (item.NativeModuleSound is { Allocation: not null } sound)
            {
                _ = sound.ReadCommittedVoice();
            }
            if (item.Frame < previousFrame || item.Frame > snapshot.Frame || string.IsNullOrWhiteSpace(item.Kind) || item.Message is null || item.Amount < 0 || (item.ActorId is not null && !byId.ContainsKey(item.ActorId)) || (item.TargetId is not null && !byId.ContainsKey(item.TargetId)))
            {
                throw new InvalidDataException("Invalid battle event log.");
            }
            previousFrame = item.Frame;
        }
        foreach (string id in busy)
        {
            byId[id].IsBusy = true;
        }
        NativeExamTimer = snapshot.NativeExamTimer;
        NativeExamTimer?.Validate();
        if (NativeExamTimer is not null && (definition.NativeExamTimerAtEntry is null || NativeHostCallbacks is null))
        {
            throw new InvalidDataException("Native timer snapshot lacks its declared graphical entry and executed host-callback owners.");
        }
        SetDifficulty(snapshot.Difficulty);
        SetGunbladeMode(snapshot.GunbladeMode);
        Outcome = snapshot.Outcome;
        events.AddRange(snapshot.Events);
        RestoreOriginalStockDrawOperations(snapshot.OriginalStockDrawOperations);
        ValidateStocks(snapshot.Items, 198);
        techniqueInventory = techniqueInventory.Restore(snapshot.TechniqueDebits);
        ValidateAirborneActors();
        RestoreNativeItems(snapshot.NativeItemInventory ?? throw new InvalidDataException("Battle snapshot requires its physical native item inventory."));
        RestoreNativeGil(snapshot.NativeGil);
        RestoreEnemyDefeats(snapshot.EnemyDefeats);
        if ((snapshot.PersistentAiVariables is null) != (definition.PersistentAiVariables is null) || snapshot.PersistentAiVariables is { Length: not 8 })
        {
            throw new InvalidDataException("Battle snapshot persistent AI owner disagrees with its explicit entry bank.");
        }
        persistentAiVariables = snapshot.PersistentAiVariables?.ToArray();
        if (combatants.Any(actor => actor.NativeAi is not null))
        {
            if (snapshot.NativeAiVariables is null || snapshot.NativeAiVariables.Length != 8)
            {
                throw new InvalidDataException("Battle snapshot lacks its native shared AI DWORD bank.");
            }
            snapshot.NativeAiVariables.CopyTo(nativeAiVariables, 0);
        }
        ValidateStocks(snapshot.ScriptedRewards, 198);
        scriptedRewards.AddRange(snapshot.ScriptedRewards);
        BattleStock[] rewardItems = snapshot.NativeRewardItems ?? (snapshot.ScriptedRewards.Length == 0 && snapshot.EnemyDefeats.All(defeat => defeat.DropSelection < 0) ? [] : throw new InvalidDataException("Battle snapshot requires an explicitly migrated ordered native item reward bank; prior drop/script ordering cannot be inferred."));
        NativeBattleRewardDistribution.ValidateItemBank(rewardItems);
        nativeRewardItems.AddRange(rewardItems);
        foreach (int position in snapshot.NativeVictoryOnlyRewardItemPositions ?? [])
        {
            if ((uint)position >= rewardItems.Length || !nativeVictoryOnlyRewardItemPositions.Add(position) ||
                definition.DevourRules is null || !definition.DevourRules.Enemies.Values.Any(rule => rule.RewardItem == rewardItems[position].Id && rule.RewardQuantity == rewardItems[position].Count))
            {
                throw new InvalidDataException("A saved victory-only reward requires a distinct bank position and an installed reward rule.");
            }
        }
        RestoreEnemyVariants(snapshot.EnemyVariants);
        random = snapshot.Random ?? throw new InvalidDataException("Battle snapshot lacks its owned native RNG.");
        random.Validate();
        nativeLastAllocatedTarget = snapshot.NativeLastAllocatedTarget;
        ValidateNativeSavedBattleFlagEffects();
        RestoreTaunts(snapshot.Taunts);
        RestoreNativeLimits(snapshot.NativeLimits ?? throw new InvalidDataException("Saved Limit selection is missing."), expandedHostedEvent, preparedRenzokukenTrigger);
        ValidateNativeDuelControlOwners();
        RestoreNativeBattleUiRandom(snapshot.NativeBattleUiRandom);
        ValidateGuardianFormOwners();
        RestoreNativeScannedModels(snapshot.NativeScannedModels);
        strategicActionUses = snapshot.StrategicActionUses;
        if (snapshot.StrategicSelfBerserk?.Any(actor => !byId.TryGetValue(actor, out BattleCombatant? combatant) || !combatant.IsPlayer) == true)
        {
            throw new InvalidDataException("Saved voluntary Berserk requires an original player actor.");
        }
        strategicSelfBerserk = snapshot.StrategicSelfBerserk;
        RestoreScanKnowledge(snapshot.ScanKnowledge);
        RestoreEncounterAllocation(snapshot.EncounterAllocation, snapshot.LogicalContinuation, snapshot.PresentationContinuation);
        RestoreEncounterNativeEvents(snapshot.EncounterNativeEvents);
        RestoreNativeKnownMagic(snapshot.NativeKnownMagic);
        RestoreNativeSpecialOwners(snapshot);
        RestoreNativeGlobalRandom(snapshot);
        RestoreNativeSlotsDeal(snapshot.PendingSlotsDeal);
        RestoreTurnAdvance(snapshot.TurnAdvance);
        RestorePendingNativeStatusRefreshes(snapshot.PendingNativeStatusRefreshes);
        ValidateOriginalMaximumHitPoints(snapshot);
    }

    private void ValidateSavedAction(string actorId, string targetId, HashSet<string> busy, BattleAbility ability, int actionId, bool allowDefeatedTarget, BattleNativeAction? nativeAction, BattleTargetRequest targetRequest, BattleNativeGraphicCommand? graphic = null, BattleNativeRenzokukenInvocation? renzokuken = null, BattleNativePlayerReaction? reaction = null, BattleNativeDuelInvocation? duel = null, BattleNativeSlotsRoll? slots = null, byte? nativeQueuedCommand = null, byte? aiCallbackStage = null, NativeLimitCallback? limitCallback = null, int? guardianFormLearnedAbility = null, BattleGuardianFormAction? guardianFormAction = null, bool committedPresentation = false, bool angelWingTactics = false)
    {
        BattleCombatant actor = GetActor(actorId);
        BattleCombatant target = GetActor(targetId);
        ArgumentNullException.ThrowIfNull(targetRequest);
        bool compelled = targetRequest.Eligibility == BattleTargetEligibility.CompelledAction;
        if (compelled && (!actor.IsPlayer || aiCallbackStage is not null || reaction is not null ||
            (ability, nativeQueuedCommand) is not ((BattleAbility.Attack, 1 or 12) or (BattleAbility.Magic, 2) or (BattleAbility.Item, 4)) ||
            (nativeAction is null ? nativeQueuedCommand != 1 : nativeAction.Command != nativeQueuedCommand || nativeAction.ActionId != actionId) ||
            (ability == BattleAbility.Attack ? actionId != 0 : nativeAction is null || !ExpandedBattleActionRules.SupportsCompelledAction(ability, nativeAction)) ||
            !MatchesExpandedCompelledTargets(targetRequest, target, ability == BattleAbility.Attack ? null : nativeAction?.TargetFlags)))
        {
            throw new InvalidDataException("Saved compelled command lacks its player action and target selection.");
        }
        if ((targetRequest.Selection is BattleTargetSelection.Explicit selection && selection.Actors.Any(owner => FindTargetActor(owner) is null)) ||
            (targetRequest.DeathCallbackSelf is { } self && (aiCallbackStage != 3 || self != TargetActorReference(actor) || targetRequest.Selection is BattleTargetSelection.RandomOnSide)))
        {
            throw new InvalidDataException("Saved action has invalid canonical target ownership.");
        }
        if (targetRequest.Eligibility == BattleTargetEligibility.DrawnMagic && aiCallbackStage is not null &&
            (nativeQueuedCommand != 2 || nativeAction is null || !ExpandedBattleActionRules.SupportsDrawnEnemyMagic(nativeAction)))
        {
            throw new InvalidDataException("Saved expanded AI command has an invalid drawn-magic target policy.");
        }
        if (ability == BattleAbility.Technique && (nativeAction == null || (uint)actionId >= actor.Techniques.Length ||
            !actor.Technique(actionId).Targets.CanSelect(actor == target, actor.IsPlayer == target.IsPlayer)))
        {
            throw new InvalidDataException("A saved technique must match the caster's command and target side.");
        }
        if (ability == BattleAbility.Magic && actor.MagicPoints is { } pool && !pool.Spells.ContainsKey(actionId))
        {
            throw new InvalidDataException("The selected spell does not belong to the saved caster.");
        }
        bool native = nativeAction is not null || graphic is not null || renzokuken is not null || duel is not null;
        bool installedNativeAction = native || HasInstalledNativeAction(actor, new(actorId, targetId, targetRequest, ability, actionId) { NativeAction = nativeAction, NativeGraphic = graphic });
        allowDefeatedTarget |= installedNativeAction && CanPresentTargetlessAction(limitCallback);
        ValidateNativePlayerReaction(actor, ability, nativeAction, reaction);
        if (reaction == BattleNativePlayerReaction.AutomaticGuardian &&
            (!IsExpandedAutomaticGuardian(nativeAction, reaction) || nativeQueuedCommand != 245 || actionId != nativeAction!.ActionId ||
                target.IsPlayer || actor != NativeSupportActor() || !allowDefeatedTarget && ExpandedAutomaticGuardianTargets().Length == 0))
        {
            throw new InvalidDataException("Saved expanded automatic guardian lacks its installed actor, action, or logical target side.");
        }
        if (reaction == BattleNativePlayerReaction.PhoenixRevival &&
            (actor != target || actor != NativeSupportActor() || nativeQueuedCommand != 0 || actionId != 8 || targetRequest != SelectPhoenixRevivalTargets()))
        {
            throw new InvalidDataException("Saved independent Phoenix revival must retain its original party KO selection and support owner.");
        }
        if (reaction is BattleNativePlayerReaction.AngeloRush or BattleNativePlayerReaction.AngeloRecover or BattleNativePlayerReaction.AngeloReverse or BattleNativePlayerReaction.AngeloPeriodic &&
            (!IsExpandedAngeloAction(nativeAction) || nativeQueuedCommand != 240 || actionId != nativeAction!.ActionId ||
                (reaction == BattleNativePlayerReaction.AngeloPeriodic ? actor != NativeSupportActor() : reaction != BattleNativePlayerReaction.AngeloRush && actor != target) ||
                !allowDefeatedTarget && !IsExpandedAngeloTarget(target, nativeAction)))
        {
            throw new InvalidDataException("Saved expanded Angelo lacks its installed actor, action, or logical target.");
        }
        ValidateNativeMenuInvocation(actor, ability, actionId, nativeAction, duel, slots);
        if (renzokuken is not null && (nativeAction is not null || graphic is not null || ability != BattleAbility.LimitBreak || actionId != 5 << 16 || actor.NativeLimit?.Command != 5 || renzokuken.CrisisLevel is < 1 or > 4))
        {
            throw new InvalidDataException("Native Renzokuken control packet contradicts its character or original command.");
        }
        if (graphic is not null && (nativeAction is not null || ability != BattleAbility.EnemyAbility || actionId != 1 ||
            (actor.IsPlayer || nativeQueuedCommand != 252 || aiCallbackStage is null or > 4)))
        {
            throw new InvalidDataException("Native graphical packet requires executable command252/id1 without kernel action metadata.");
        }
        if (!native && ability == BattleAbility.EnemyAbility)
        {
            throw new InvalidDataException("Saved native action lacks its exact installed command/action metadata.");
        }
        BattleNativeCommandBinding? learnedBinding = guardianFormLearnedAbility is int learned ? FindGuardianFormLearnedBinding(LearnedCommandGuardian(actor, nativeQueuedCommand), learned) : null;
        if (nativeAction is not null)
        {
            BattleNativeAction installed = ability == BattleAbility.Technique ? actor.TechniqueAction(actionId).NativeAction ?? throw new InvalidDataException("A saved technique has no host operation.")
                : guardianFormAction is { } formAction && GetGuardianForm(actorId) is { } form
                ? ResolveGuardianFormAction(form, ReadGuardianFormBinding(form, formAction)).NativeAction!
                : learnedBinding is not null ? ResolveGuardianFormLearnedAction(actor, learnedBinding, nativeAction).NativeAction!
                : nativeAction.PresentationOnly ? ValidateEncounterSummonControl(actor, targetId, ability, actionId, targetRequest) : nativeAction is { Command: 241, ActionId: 65530 or 65532 } ? ValidateNativeDuelControl241(actor, nativeAction) : FindNativeCommandAction(actor, nativeAction.Command, nativeAction.ActionId, nativeAction.CrisisLevel, learnedBinding);
            if (!installed.MatchesInstalledContract(nativeAction))
            {
                throw new InvalidDataException("Queued native action differs from its installed kernel contract.");
            }
        }
        bool expandedShot = IsShotCallback(limitCallback) && IsExpandedShotAction(nativeAction) && actor.NativeLimit?.Command == 14;
        bool expandedSlots = nativeAction is not null && slots is not null && CanCastSlots(nativeAction, slots) && actor.NativeLimit?.Command == 16;
        bool expandedRenzokuken = renzokuken is not null && nativeQueuedCommand == 5 && actor.IsPlayer && !target.IsPlayer;
        bool expandedDuel = actor is { IsPlayer: true, NativeLimit.Command: 11 } && !target.IsPlayer &&
            (duel is not null && nativeAction is null && nativeQueuedCommand == 11 || IsDuelCallback(limitCallback) && IsExpandedDuelMove(nativeAction) && nativeQueuedCommand == nativeAction!.Command && actionId == (nativeAction.Command << 16 | nativeAction.ActionId));
        bool assignedLimitAction = nativeAction is not null && IsAssignedLimitAction(actor, nativeAction);
        if (ability == BattleAbility.LimitBreak && !expandedRenzokuken && !expandedDuel && (nativeAction is null || !SupportsPlayerLimitSelection(actorId) || !expandedShot && !expandedSlots && !assignedLimitAction && (!SupportsExpandedLimit(nativeAction) || actor.NativeLimit?.Command != nativeAction.Command) || nativeQueuedCommand != nativeAction.Command || actionId != (nativeAction.Command << 16 | nativeAction.ActionId) || !allowDefeatedTarget && !expandedShot && ExpandedActionTargets(actor, targetId, ability, actionId, targetRequest, nativeAction).Length == 0))
        {
            throw new InvalidDataException("Saved expanded Limit lacks its installed command or logical recipients.");
        }
        if (ability == BattleAbility.EnemyAbility && actor.IsPlayer && nativeAction?.Command == 2 &&
            (nativeQueuedCommand != 2 || actionId != nativeAction.ActionId ||
                (angelWingTactics ? !NativeBattleAngelWingRules.SupportsTacticSpell(nativeAction) : !MatchesExpandedAngelWingSpell(actor, target, nativeAction, targetRequest)) ||
                !allowDefeatedTarget && ExpandedActionTargets(actor, targetId, ability, actionId, targetRequest, nativeAction).Length == 0))
        {
            throw new InvalidDataException("Saved expanded Angel Wing spell lacks its installed command or logical recipient.");
        }
        if (ability == BattleAbility.NativeCommand && (nativeAction is null || !actor.IsPlayer || !SupportsExpandedOrdinaryCommand(actor, nativeAction, guardianForm: learnedBinding is not null) ||
            learnedBinding is null && !HasRetainedReservedCommand(actor, nativeAction.Command) && !actor.NativeCommands.Any(binding => binding.Command == nativeAction.Command && NativeBindingActionId(binding) == nativeAction.ActionId) ||
            nativeQueuedCommand != nativeAction.Command || actionId != (nativeAction.Command << 16 | nativeAction.ActionId) ||
            IsExpandedMiniMogAction(nativeAction) && !target.IsPlayer ||
            !allowDefeatedTarget && ExpandedActionTargets(actor, targetId, ability, actionId, targetRequest, nativeAction).Length == 0))
        {
            throw new InvalidDataException("Saved expanded equipped command lacks its installed binding or logical recipients.");
        }
        bool formEntry = ability == BattleAbility.GuardianForce && actorId == targetId && GetGuardianForm(actorId) is { Phase: BattleGuardianFormPhase.Charging };
        bool validTargetSide = native || formEntry || ability == BattleAbility.Attack || (ability == BattleAbility.Draw ? actor.IsPlayer != target.IsPlayer : CanSelectEitherTargetSide(FindAction(ability, actionId)) || (actor.IsPlayer == target.IsPlayer) == FindAction(ability, actionId).Allies);
        if (ability == BattleAbility.Magic && actor.MagicPoints?.Spells.GetValueOrDefault(actionId)?.Targets is { } targets)
        {
            validTargetSide = targets.CanSelect(actorId == targetId, actor.IsPlayer == target.IsPlayer);
        }
        bool unique = busy.Add(actorId);
        bool defeatedStockDonor = ability == BattleAbility.Draw && actionId < 64 && nativeQueuedCommand == 6 && !target.IsAlive &&
            targetRequest.Selection is BattleTargetSelection.Explicit drawSelection && drawSelection.Actors.Length == 1 && drawSelection.Actors[0] == TargetActorReference(target);
        bool validTarget = renzokuken is not null || graphic is not null || allowDefeatedTarget || defeatedStockDonor || FindInvincibilityItem(ability, actionId) is not null || ActionHasValidTarget(targetRequest, graphic);
        if (ability == BattleAbility.GuardianForce && !allowDefeatedTarget)
        {
            validTarget = ExpandedActionTargets(actor, targetId, ability, actionId, targetRequest).Length != 0;
        }
        //4842B0 grows DWORD20 despite pending flags4/8; only the native clock/status/80 gates stop it.
        //Ordinary Attack/Magic resolve installed metadata through the actor/action catalog and legitimately leave nativeAction null.
        //48E620's successful GF branch queues its FE input without494A60; its already-grown gauge survives before48E830.
        //Expanded native-clock actors retain this gauge between their ID-based queue and action pause.
        // Authored AI can refill ATB with opcode 36 after queueing its logical command.
        bool retainedExpandedAiGauge = !actor.IsPlayer && actor.NativeAi is not null && ability == BattleAbility.EnemyAbility &&
            !compelled && aiCallbackStage is <= 4 && (nativeAction is not null || graphic is not null);
        bool retainedExpandedClockGauge = definition.NativeClockRules is not null && actor.NativeAtb is not null && installedNativeAction;
        bool retainedNativeGauge = retainedExpandedAiGauge || retainedExpandedClockGauge;
        if (aiCallbackStage == 3 && !IsExpandedEnemyDeathAction(actor, aiCallbackStage, targetRequest) || !committedPresentation && !CanRetainBattleActionActor(actor, reaction, aiCallbackStage, targetRequest) || actor.Atb != 0 && reaction is null && !retainedNativeGauge || !native && !validTargetSide || !validTarget || !unique && !native || !native && !actor.Abilities.Contains(ability) && !HasRetainedReservedCommand(actor, ability, nativeQueuedCommand))
        {
            throw new InvalidDataException("Invalid queued or active battle action.");
        }
    }

    private bool HasRetainedReservedCommand(BattleCombatant actor, BattleAbility ability, byte? nativeQueuedCommand)
    {
        byte command = (ability, nativeQueuedCommand) switch
        {
            (BattleAbility.Magic, 2) => 2,
            (BattleAbility.GuardianForce, 3 or 254) => 3,
            (BattleAbility.Item, 4) => 4,
            (BattleAbility.Draw, 6) => 6,
            _ => 0
        };
        return command != 0 && HasRetainedReservedCommand(actor, command);
    }

    private bool HasRetainedReservedCommand(BattleCombatant actor, byte command)
    {
        return actor.IsPlayer && actor.NativeCommandSlots.Length == 4 && !actor.NativeCommandSlots.Contains(command) && actor.LoadoutRow is int row && definition.MagicVitals is { } vitals && (uint)row < vitals.Records.Length && vitals.GetReservedBattleCommand(row) == command;
    }

    private void PublishAdvanceTurnCandidateWithTerminal(BattleSession candidate, BattlePresentationProcess process, BattlePresentationProcess.PreparedTerminal preparation)
    {
        if (!ReferenceEquals(expandedPresentationProcess, process) || candidate.deferredExpandedTerminalOutcome != preparation.Terminal.Outcome)
        {
            throw new InvalidOperationException("The prepared terminal result differs from its logical candidate.");
        }
        process.ValidateTerminal(preparation);
        if (preparation.GuardianForm is { } form)
        {
            PublishValidatedCandidate(candidate, new HostedTerminalCandidateProof(preparation.Terminal), () =>
            {
                PublishExpandedHostedTerminal(process, preparation);
                PublishHostedGuardianFormAudio(form);
            });
            return;
        }
        PublishValidatedCandidate(candidate, new HostedTerminalCandidateProof(preparation.Terminal));
        PublishExpandedHostedTerminal(process, preparation);
    }

    private void PublishCandidate(BattleSession candidate)
    {
        PublishValidatedCandidate(candidate, null);
    }

    private void PublishValidatedCandidate(BattleSession candidate, HostedCandidateProof? hostedProof, Action? commitGraphics = null)
    {
        BattleSnapshot candidateSnapshot = candidate.Capture();
        candidate = RestoreSnapshot(candidateSnapshot, hostedProof);
        DiagnosticResetCount++;
        ResetDiagnosticCounterOwners();
        CopyCandidateState(candidate);
        commitGraphics?.Invoke();
        RefreshPreparedPresentation();
    }

    private void CopyCandidateState(BattleSession candidate, bool preparedExpandedAction = false)
    {
        magicVitals = candidate.magicVitals?.DeepCopy();
        foreach (BattleCombatant actor in allies)
        {
            BattleCombatant replacement = candidate.GetActor(actor.Id);
            if (actor.Slot != replacement.Slot || actor.NativeActorIndex != replacement.NativeActorIndex)
            {
                actor.BindRosterSlot(replacement.Slot, replacement.NativeActorIndex is not null);
            }
        }
        foreach (BattleCombatant actor in candidate.allies.Where(actor => !byId.ContainsKey(actor.Id)))
        {
            _ = AddPartyReplacementActor(actor.SourceDefinition, actor.Slot ?? throw new InvalidDataException("Prepared party admission has no occupied slot."), actor.NativeActorIndex is not null);
        }
        PartyOccupancyChanges = candidate.PartyOccupancyChanges;
        pendingPartyReplacements = candidate.pendingPartyReplacements;
        expandedPartyPresentation = candidate.expandedPartyPresentation ?? expandedPartyPresentation;
        expandedPartyReadyStatusMirrors = candidate.expandedPartyReadyStatusMirrors ?? expandedPartyReadyStatusMirrors;
        nativeActionMemory = candidate.nativeActionMemory;
        nativePresentationStatusMemory = candidate.nativePresentationStatusMemory;
        foreach (NativeBattleEnemyAllocation allocation in candidate.nativeAllocations.Skip(nativeAllocations.Count))
        {
            CreateNativeAllocation(allocation);
            nativeAllocations.Add(allocation);
        }
        nativeAllocations.Clear();
        nativeAllocations.AddRange(candidate.nativeAllocations);
        foreach (BattleCombatant actor in combatants)
        {
            BattleCombatant replacement = candidate.byId[actor.Id];
            RestoreNativeParticipant(actor, CaptureNativeParticipant(replacement));
            actor.MutableGuardianForceCompatibility = replacement.GuardianForceCompatibility?.ToArray();
            actor.GuardianFormVitals = null;
            actor.HumanHitPoints = replacement.HumanHitPoints;
            RestoreNativeStatus(actor, CaptureNativeStatus(replacement));
            actor.NativeAtb = replacement.NativeAtb;
            actor.NativeRearFacingFreeze = replacement.NativeRearFacingFreeze;
            if (replacement.NativeAtb is null)
            {
                actor.Atb = replacement.Atb;
            }
            actor.LimitTurnCrisis = replacement.LimitTurnCrisis;
            actor.ReceivedInvincibility = replacement.ReceivedInvincibility;
            actor.AutoReviveState = replacement.AutoReviveState;
            actor.IsBusy = replacement.IsBusy;
            actor.RestoreMagicInventory(replacement.NativeMagicInventory);
            actor.RestoreGauge(replacement.Gauge);
            actor.AirborneTicks = replacement.AirborneTicks;
            actor.RestoreMagicPoints(replacement.MagicPoints?.Current, replacement.MagicPoints?.GroupUses, replacement.MagicPoints?.Uses, replacement.MagicPoints?.RepeatUses);
            actor.RestoreDrawnMagic(replacement.DrawnMagicIds.ToArray());
            actor.RestoreDrawSlots(replacement.NativeDrawSlots.ToArray());
            actor.ReprojectNativePlayerStatistics();
        }
        actions.Clear();
        foreach (BattleAttackCommand command in candidate.actions)
        {
            actions.Enqueue(command);
        }
        if (!preparedExpandedAction)
        {
            events.Clear();
            events.AddRange(candidate.events);
        }
        Frame = candidate.Frame;
        NativeHostCallbacks = candidate.NativeHostCallbacks;
        NativeExamTimer = candidate.NativeExamTimer;
        DiagnosticTerminalHold = candidate.DiagnosticTerminalHold;
        NativeEntryAdvantage = candidate.NativeEntryAdvantage;
        Difficulty = candidate.Difficulty;
        Mode = candidate.Mode;
        GunbladeMode = candidate.GunbladeMode;
        nativeEscape = candidate.nativeEscape;
        Outcome = candidate.Outcome;
        DebugOutcome = candidate.DebugOutcome;
        ActiveAction = candidate.ActiveAction;
        RestoreNativeItems(candidate.nativeItems);
        techniqueInventory = candidate.techniqueInventory;
        nativeGil = candidate.nativeGil;
        chocoboRewards = candidate.chocoboRewards;
        nativeScannedModels = candidate.nativeScannedModels;
        strategicActionUses = candidate.strategicActionUses;
        strategicSelfBerserk = candidate.strategicSelfBerserk;
        scanKnowledge = candidate.scanKnowledge;
        nativeKnownMagic = candidate.nativeKnownMagic;
        random = candidate.random;
        candidate.nativeAiVariables.CopyTo(nativeAiVariables, 0);
        persistentAiVariables = candidate.persistentAiVariables?.ToArray();
        scriptedRewards.Clear();
        scriptedRewards.AddRange(candidate.scriptedRewards);
        nativeRewardItems.Clear();
        nativeRewardItems.AddRange(candidate.nativeRewardItems);
        nativeVictoryOnlyRewardItemPositions.Clear();
        nativeVictoryOnlyRewardItemPositions.UnionWith(candidate.nativeVictoryOnlyRewardItemPositions);
        enemyVariantState = candidate.enemyVariantState;
        enemyDefeats.Clear();
        enemyDefeats.AddRange(candidate.enemyDefeats);
        nativeLastAllocatedTarget = candidate.nativeLastAllocatedTarget;
        encounterAllocation = candidate.encounterAllocation;
        encounterAllocationRollback = candidate.encounterAllocationRollback;
        hostedEncounterLoadAdmissions = candidate.hostedEncounterLoadAdmissions;
        encounterPolicies = candidate.encounterPolicies;
        RestoreEncounterNativeEvents(candidate.CaptureEncounterNativeEvents());
        nativeScriptState = candidate.nativeScriptState.DeepCopy();
        nativeReactionOrder = candidate.nativeReactionOrder;
        nativePartyStatusMirrors = candidate.nativePartyStatusMirrors;
        nativeAiVacantLocals = candidate.nativeAiVacantLocals;
        nativeElementAttack = candidate.nativeElementAttack;
        NativeVibrationProcess = candidate.NativeVibrationProcess;
        NativeGlobalSoundProcess = candidate.NativeGlobalSoundProcess;
        NativeMusicProcess = candidate.NativeMusicProcess;
        nativeActionScratch = candidate.nativeActionScratch;
        RestoreNativeTimedAction(candidate.CaptureNativeTimedAction(), preparedExpandedAction ? candidate.expandedHostedEvent : null);
        RestoreTaunts(candidate.taunts);
        RestoreNativeLimits(candidate.CaptureNativeLimits(), preparedExpandedAction ? candidate.expandedHostedEvent : null);
        nativeCards = candidate.nativeCards?.DeepCopy();
        nativeCrtRandom = candidate.nativeCrtRandom;
        nativeBattleUiRandom = candidate.nativeBattleUiRandom;
        nativeGlobalRandom = candidate.nativeGlobalRandom;
        nativeGlobalRandomCalls = candidate.nativeGlobalRandomCalls;
        pendingSlotsDeal = candidate.pendingSlotsDeal;
        RestoreGuardianForces(candidate.GuardianForces, candidate.GuardianForceCasts, candidate.summonedGuardianForceMask, candidate.nativeScriptState, candidate.Outcome);
        RestoreGuardianForms(candidate.CaptureGuardianForms(), candidate.Outcome);
        RestoreNativeSupport(candidate.nativeSupport?.Capture());
        RestoreExpandedEnemyDraw(candidate.pendingEnemyDraw);
        RestoreNativeBattleClock(candidate.nativeBattleClock);
        turnAdvance = candidate.turnAdvance;
        pendingNativeStatusRefreshes = candidate.pendingNativeStatusRefreshes;
        RestoreOriginalStockDrawOperations(candidate.originalStockDrawOperations.ToArray());
    }
}
