using Memoria.FF8.Runtime;

using Memoria.FF8.Events;

namespace Memoria.FF8;

internal enum AutoPlayStopBoundary
{
    AfterCurrentBattle,
    Immediately
}

internal sealed record AutoPlayBattleEntryProgress(byte Lifecycle, byte GatePhase, byte BarrierCompletion, int ModelLoads, byte? StageResource, string QueuedDescriptors, string ActiveTasks);

internal sealed partial class AutoPlayController
{
    private readonly bool? requestedBattlePolicy;
    private bool stopAfterCurrentBattle;
    private (string Occurrence, string Path)? battleRecovery;

    internal string? CombatLossCheckpoint { get; private set; }
    internal BattleStrategicPhoenixProgress? LastStrategicPhoenixRecovery { get; private set; }
    internal NativeLastBattle? LastStrategicPhoenixBattleResult { get; private set; }

    internal bool WaitingToStopAfterBattle => stopAfterCurrentBattle;
    internal bool StopBeforeBattle { get; init; }
    internal ushort? StopBeforeBattleFormation { get; init; }
    internal bool FleeRandomEncounters { get; init; }
    internal bool StrategicCombat { get; init; }
    internal BattleAtbMode? RequestedStrategicBattleAtbMode { get; init; }
    internal int? RequestedStrategicBattleSpeedMultiplier { get; init; }
    internal BattleAtbMode EffectiveBattleAtbMode => run.StrategicBattleAtbMode ?? session.State.GameplayPreferences.AtbMode;
    internal int? StrategicBattleSpeedMultiplier => StrategicCombatEnabled ? run.StrategicBattleSpeedMultiplier : null;
    private bool StrategicCombatEnabled => StrategicCombat || run.StrategicCombat;

    private void ConfigureStrategicBattlePacing(AutoPlayRunState state)
    {
        state.StrategicBattleAtbMode = RequestedStrategicBattleAtbMode ?? state.StrategicBattleAtbMode;
        state.StrategicBattleSpeedMultiplier = RequestedStrategicBattleSpeedMultiplier ?? state.StrategicBattleSpeedMultiplier;
        if (state.StrategicBattleAtbMode is BattleAtbMode mode && !Enum.IsDefined(mode) || state.StrategicBattleSpeedMultiplier is < 1 or > 10 ||
            !state.StrategicCombat && (state.StrategicBattleAtbMode is not null || state.StrategicBattleSpeedMultiplier is not null))
        {
            throw new InvalidDataException("Invalid strategic battle mode or speed in the autoplay run configuration.");
        }
    }

    private void ApplyBattlePolicy(GameWorld world)
    {
        if ((StrategicCombatEnabled ? true : run.FullBattlePlaythroughOverride) is not bool fullCombat)
        {
            return;
        }
        bool pendingInteractive = world.Events.PendingInteractiveBattle is not null || world.Events.PendingMenuBattle is not null || session.State.RandomEncounters?.Pending is not null;
        if ((session.State.FullBattlePlaythrough == true) != fullCombat || !fullCombat && pendingInteractive && world.Battle is null)
        {
            world.ApplyBattleInput(new(BattleInputKind.ConfigurePlaythrough, FullCombat: fullCombat));
            ResetIdleDeadline();
        }
    }

    private async ValueTask<bool> TryPlayBattle(GameWorld world, Action<BattleSession>? advanceBattlePresentation, Func<GameWorld, BattleAtbMode, byte, ValueTask>? prepareBattleEntry)
    {
        if (world.Battle is null && (stopAfterCurrentBattle || world.Events.PendingInteractiveBattle is null && world.Events.PendingMenuBattle is null && session.State.RandomEncounters?.Pending is null))
        {
            return false;
        }
        run.SettleFrames = 0;
        bool flee = !StrategicCombatEnabled && FleeRandomEncounters && session.State.FullBattlePlaythrough == true && session.State.RandomEncounters?.Pending is not null;
        if (world.Battle is null)
        {
            if (session.State.FullBattlePlaythrough != true)
            {
                return false;
            }
            if (StopBeforeBattle && !flee && (StopBeforeBattleFormation is null || session.State.PendingBattleEncounter?.Formation == StopBeforeBattleFormation))
            {
                Status = StatusFormat("pending-battle", "Pending battle at field {0}, frame {1}.", session.State.FieldId, world.NextTrigger.Frame);
                SaveAndStop(AutoPlayStopBoundary.Immediately);
                return true;
            }
            if (StrategicCombatEnabled && session.State.CharacterVitals?.GuardianForces.Any(guardian => (guardian.Flags & 1) != 0) != true)
            {
                throw new InvalidOperationException("Strategic combat requires an acquired Guardian Force so the party can equip Magic and Draw. Acquire the starting Guardian Forces through the native field interaction before entering combat.");
            }
            RetainPreparationCheckpoint("before-first-battle", () => CaptureState(world));
            if (StrategicCombatEnabled && run.InputSearch is { Closed: false } && session.State.PendingBattleEncounter is { } occurrence)
            {
                RetainCombatRecovery(world, occurrence);
            }
            // The exploration seed also makes the submitted encounter seed reproducible.
            byte seed = checked((byte)run.Seed);
            if (prepareBattleEntry is null)
            {
                world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: EffectiveBattleAtbMode, NativeSeed: seed));
            }
            else
            {
                using IDisposable suspended = idleDeadline.Suspend();
                await prepareBattleEntry(world, EffectiveBattleAtbMode, seed);
            }
            ResetIdleDeadline();
            return true;
        }
        // Native world event fights share the world random shell. Only the movement-owned field request proves an optional encounter here.
        bool optionalFieldEncounter = session.State.RandomEncounters?.Pending is { Scene: SceneKind.Field } request &&
            world.Events.Scene.NativeRandomFieldBattle is { Result: null } fieldBattle && fieldBattle.Request == request &&
            session.State.PendingBattleEncounter is { ScriptedOwner: null };
        bool timedWithdrawal = PreferTimedFieldWithdrawal(optionalFieldEncounter, session.State.ExamTimer);
        bool sealedOptionalFieldEncounter = optionalFieldEncounter && session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Resurrection) == true;
        bool avoidOptionalSealedCombat = sealedOptionalFieldEncounter && (WantsCastlePrisonExperience || WantsCastlePrisonLoadout || WantsCastlePrisonBahamut || run.CastlePrisonSupportWorldCourse || WantsCastlePrisonSupportCourse || WantsCastlePrisonSupportRecovery || WantsCastlePrisonRelic(world) ||
            WantsCastleResurrection(world, VisitKey()) && world.ReadAutoPlayFieldProgramHash(570) == AutoPlayTraversalPolicy.SphinxMagicProgram);
        bool optionalWorldEncounter = session.State.RandomEncounters?.Pending is { Scene: SceneKind.WorldMap } worldRequest &&
            session.State.PendingBattleEncounter is { SourceScene: SceneKind.WorldMap, ScriptedOwner: null } worldOccurrence &&
            world.Events.PendingMenuBattle is null && worldOccurrence.Formation == worldRequest.Formation && worldOccurrence.SourceFrame == worldRequest.Frame &&
            worldOccurrence.SourceHash == worldRequest.SourceHash && session.State.SavedWorld?.FootReturn is { WorldMode: 3 } departure &&
            departure.SourceWorldFrame == worldRequest.Frame;
        bool prisonExperienceEncounter = optionalWorldEncounter && WantsCastlePrisonExperience && run.CastlePrisonExperienceReachedIsland && !CastlePrisonExperienceGoalReached;
        int preferredMugItem = prisonExperienceEncounter && CastlePrisonMedicineCourse &&
            world.WorldScene is { } coast && IsCastlePrisonMedicineTerrain(coast.State) ? 70 : 0;
        bool trainingEncounter = optionalWorldEncounter && (run.CastlePrisonSupportWorldCourse && NeedsCastlePrisonSupportWorldCourse || run.CastleWardTraining && !run.CastleWardTrainingComplete);
        bool preparedSphinx = run.CastleWardLoadoutPrepared && world.Events.PendingInteractiveBattle is
            { FieldId: 570, ObjectId: 6, ScriptId: 27, Operation: 124, Encounter: 363, ProgramHash: AutoPlayTraversalPolicy.SphinxMagicProgram };
        bool castleFinale = world.Events.PendingInteractiveBattle is
            { FieldId: 573, ObjectId: 7, ScriptId: 36, Operation: 334, Encounter: 511, ProgramHash: CastleFinalBattleProgram };
        bool preparedPrison = run.CastlePrisonMedicinePrepared && world.Events.PendingInteractiveBattle is
            { FieldId: 572, ObjectId: 9, Encounter: 441, ProgramHash: AutoPlayTraversalPolicy.CastleResurrectionPrisonProgram } prison &&
            (prison.ScriptId, prison.Operation) is (52, 343) or (54, 404);
        bool preparedGallery = world.Events.PendingInteractiveBattle is
            { FieldId: 557, ObjectId: 6, ScriptId: 27, Operation: 126, Encounter: 431, ProgramHash: CastleGalleryProgram };
        for (int callback = 0; callback < 30; callback++)
        {
            BattleSession? active = world.Battle;
            if (active is null)
            {
                return true;
            }
            Status = stopAfterCurrentBattle
                ? StatusFormat("finishing-encounter", "Finishing current battle {0} before saving and stopping.", active.EncounterId)
                : StatusFormat("battle-progress", "Battle {0} · frame {1} · {2} steps", active.EncounterId, active.Frame, run.Steps);
            if (StrategicCombatEnabled && active.StrategicAutoPlayCompletedUses.Count != 0)
            {
                (run.StrategicCombatActions ??= []).UnionWith(active.StrategicAutoPlayCompletedUses);
            }
            BattleInput input = StrategicCombatEnabled ? active.PlanStrategicAutoPlayInput(run.StrategicCombatActions, IsAuthoredWithdrawal(world.Events.PendingInteractiveBattle), allowSoloPetrifyWithdrawal: optionalFieldEncounter || optionalWorldEncounter, allowGroupEmergencyWithdrawal: optionalWorldEncounter || sealedOptionalFieldEncounter, preferOptionalWithdrawal: timedWithdrawal || avoidOptionalSealedCombat || prisonExperienceEncounter && active.HasStrategicCompoundDisableThreat(), preferElementalSequence: UseCellarElementalTactics(world), deferOrdinaryStock: trainingEncounter && !run.CastlePrisonArmorTraining || preparedSphinx || castleFinale || preparedGallery || preparedPrison, protectGuardianForces: trainingEncounter ? run.CastlePrisonEnduranceTraining ? CastlePrisonEnduranceGuardians : run.CastlePrisonDefenseTraining ? CastlePrisonDefenseGuardians : CastleWardGuardians : null, preferFinaleSupport: castleFinale || preparedGallery || preparedPrison, preferredMugItem: preferredMugItem, preserveHealthJunctions: prisonExperienceEncounter) : PlanBattleInput(active);
            if (StrategicCombatEnabled && input.Kind == BattleInputKind.Return)
            {
                run.StrategicCombatLastEncounter = active.ReadStrategicAutoPlayProgress();
            }
            if (flee && active.Outcome == BattleOutcome.Active)
            {
                if (!active.EscapeDisabled)
                {
                    active.PublishNativeEscapeButtons(3);
                    input = new(BattleInputKind.Tick);
                }
                else if (StopBeforeBattle && active.NativeEntryReady)
                {
                    StopAtLastDurableCheckpoint($"Random encounter {active.EncounterId} does not allow escape.");
                    return true;
                }
            }
            if (!StrategicCombatEnabled && !stopAfterCurrentBattle && session.State.FullBattlePlaythrough != true && active.Outcome == BattleOutcome.Active)
            {
                input = new(active.CanAdmitDebugOutcome ? BattleInputKind.InstantVictory : BattleInputKind.Tick);
            }
            var before = BattleProgress(active);
            string? occurrenceId = session.State.PendingBattleEncounter?.OccurrenceId;
            bool renderTick = input.Kind == BattleInputKind.Tick && advanceBattlePresentation is not null;
            if (!renderTick)
            {
                world.ApplyBattleInput(input);
            }
            bool attemptedPresentation = false;
            if (ReferenceEquals(world.Battle, active) && advanceBattlePresentation is not null &&
                (renderTick || input.Kind != BattleInputKind.Tick && StrategicBattleSpeedMultiplier is > 1 && active.Outcome == BattleOutcome.Active))
            {
                advanceBattlePresentation(active);
                attemptedPresentation = true;
            }
            if (!ReferenceEquals(world.Battle, active))
            {
                if (active.StrategicPhoenixProgress is { } phoenix)
                {
                    LastStrategicPhoenixRecovery = phoenix;
                    LastStrategicPhoenixBattleResult = session.State.LastNativeBattle is { } result && result.OccurrenceId == occurrenceId ? result : null;
                }
                if (active.ReturnsAfterVictoryWithoutResults && StrategicCombatEnabled)
                {
                    run.StrategicCombatLastEncounter = active.ReadStrategicAutoPlayProgress();
                }
                if (input.Kind == BattleInputKind.Return || active.ReturnsAfterVictoryWithoutResults)
                {
                    SaveBattleReturn(world, active.Outcome);
                }
                run.LastProgressStep = run.Steps;
                ResetIdleDeadline();
                return true;
            }
            TrackBattleProgress(active, before != BattleProgress(active), attemptedPresentation);
            if (input.Kind != BattleInputKind.Tick && !battleCallbackDeadline.Active)
            {
                ResetIdleDeadline();
            }
            if (renderTick || input.Kind != BattleInputKind.Tick || active.Outcome != BattleOutcome.Active)
            {
                return true;
            }
        }
        return true;
    }

    internal static NativeBattleAbandonment? ReadFreshCombatDefeat(GameState state)
    {
        if (state.Scene != SceneKind.Field || state.Battle is not null || state.PendingBattleEncounter is not null ||
            state.FieldLoadContext is not { Origin: NativeFieldLoadOrigin.BattleDefeat, DefeatBranch: { } branch } load || load.FieldId != state.FieldId ||
            state.AbandonedNativeBattles is not { Length: > 0 } abandonments || state.LastNativeBattle is not { Result: 1 } last)
        {
            return null;
        }

        NativeBattleAbandonment loss = abandonments[^1];
        if (loss.Branch != branch || last.OccurrenceId != loss.Encounter.OccurrenceId || last.Formation != loss.Encounter.Formation ||
            !state.AppliedBattleResultIds.Contains(last.OccurrenceId, StringComparer.Ordinal))
        {
            throw new InvalidDataException("The native combat defeat does not match its committed encounter and field allocation.");
        }
        loss.Validate();
        return loss;
    }

    private bool TryStopAtNativeCombatDefeat()
    {
        if ((!StrategicCombatEnabled && !stopAfterCurrentBattle) || session.HasActiveBattle || ReadFreshCombatDefeat(session.State) is not { } loss)
        {
            return false;
        }

        string? source = battleRecovery is { } recovery && recovery.Occurrence == loss.Encounter.OccurrenceId ? recovery.Path : null;
        string result = $"Native combat ended in defeat at formation {loss.Encounter.Formation} ({loss.Encounter.OccurrenceId}).";
        StopAtLastDurableCheckpoint(result);
        ReproductionPath = source ?? ReproductionPath;
        if (source is not null)
        {
            Status = StatusFormat("encounter-checkpoint", "{0} Resume from the saved pending encounter.", result);
        }
        PreserveCombatLoss(source);
        return true;
    }

    private void TrackBattleProgress(BattleSession battle, bool progressed, bool attemptedPresentation)
    {
        if ((attemptedPresentation || battleCallbackDeadline.Active) && StrategicCombatEnabled && battle.Presentation?.Graphics is { } graphics)
        {
            battleCallbackDeadline.Observe(battle, graphics.Callback, progressed, attemptedPresentation);
        }
        if (progressed)
        {
            run.LastProgressStep = run.Steps;
            ResetIdleDeadline();
        }
    }

    internal static bool PreferTimedFieldWithdrawal(bool optionalFieldEncounter, NativeExamTimerState? timer)
    {
        return optionalFieldEncounter && timer is { TimerMemoryActivated: true, DisplayEnabled: true, Event182Mask4: true, Event183Mask1: false };
    }

    internal static bool IsAuthoredWithdrawal(NativeBattleCompletion? request)
    {
        // NG-138. The first Dollet chase asks the party to escape when the machine falls.
        return request is { FieldId: 308, Encounter: 26, Backend: NativeBattleBackend.Interactive, ReturnFrame: null,
            ProgramHash: "8D301BFFACE5BA34C2C101DFC7FB3A813A6C9B59EE1B2558F4B92993EB00C917" };
    }

    private void SaveBattleReturn(GameWorld world, BattleOutcome outcome)
    {
        bool retained = outcome == BattleOutcome.Victory && RetainPreparationCheckpoint("after-first-battle", () => CaptureState(world));
        if (StrategicCombatEnabled && !retained && !session.HasActiveBattle && session.State.NativeGameOver is null && ReadFreshCombatDefeat(session.State) is null &&
            session.State.Scene is SceneKind.Field or SceneKind.WorldMap)
        {
            SaveBundle($"battle-return-{run.Steps:D10}", CaptureState(world));
        }
    }

    internal static BattleInput PlanBattleInput(BattleSession active)
    {
        bool paused = active.Presentation?.UiState.Paused != false;
        bool canChoose = !active.CanReturnToField && active.Outcome == BattleOutcome.Active && active.NativeEntryReady && !paused;
        BattleCombatant[] actors = canChoose ? active.ReadyPlayerCommandOrder.ToArray() : [];
        BattleCombatant[] targets = canChoose ? active.Combatants.ToArray() : [];
        AutoPlayBattleDecision decision = AutoPlayBattlePolicy.Choose(active.CanReturnToField, active.Outcome == BattleOutcome.Active, active.Outcome.ToString(), active.NativeEntryReady, paused,
            actors.Select(actor => new AutoPlayBattleActor(active.CanChoosePlayerCommand(actor.Id), actor.IsReady, actor.CanAct, actor.IsBusy, actor.Abilities.Contains(BattleAbility.Attack))).ToArray(),
            targets.Select(target => new AutoPlayBattleTarget(!target.IsPlayer, target.IsActive, target.IsAlive, target.Untargetable)).ToArray());
        return decision.Kind switch
        {
            AutoPlayBattleDecisionKind.Return => new(BattleInputKind.Return),
            AutoPlayBattleDecisionKind.Attack => new(BattleInputKind.Action, ActorId: actors[decision.ActorIndex].Id, TargetId: targets[decision.TargetIndex].Id, Ability: BattleAbility.Attack),
            _ => new(BattleInputKind.Tick)
        };
    }

    internal static AutoPlayBattleEntryProgress? ReadBattleEntryProgress(NativeBattleGraphicsState? graphics)
    {
        if (graphics is null || graphics.EntryReady)
        {
            return null;
        }

        NativeBattleDescriptorState descriptors = graphics.Descriptors;
        string queue = string.Join('|', descriptors.Queue.Select(slot =>
        {
            NativeBattleDescriptorPacket packet = descriptors.Packets[slot];
            return $"{slot}:{packet.Serial}:{packet.Command}:{packet.PriorityState}";
        }));
        string tasks = string.Join('|', descriptors.Tasks.Where(task => task.Flags != 0 && task.Kind != NativeBattleDescriptorTaskKind.Pump500CC0).Select(task => $"{task.Kind}:{task.PacketSlot}:{task.Phase}"));
        return new(graphics.EntryLifecycle, graphics.EntryGatePhase, graphics.EntryBarrierCompletion, graphics.ModelLoadCount, graphics.StageResourceIndex98990, queue, tasks);
    }

    private static (bool EntryReady, AutoPlayBattleEntryProgress? Entry, BattleOutcome Outcome, BattleActionPhase? ActionPhase, byte? NativeActionPhase, BattleStrategicHostedProgress? Hosted, ushort? QuezacotlPhase, ushort? PhoenixAge, BattleStrategicScanProgress? Scan, int ScanCount, string Actors) BattleProgress(BattleSession active)
    {
        byte? nativeActionPhase = active.Presentation?.Graphics.Descriptors.Tasks.FirstOrDefault(task => task is { Flags: not 0, Kind: NativeBattleDescriptorTaskKind.Action104 })?.Phase;
        return (active.NativeEntryReady, ReadBattleEntryProgress(active.Presentation?.Graphics), active.Outcome, active.ActiveAction?.Phase, nativeActionPhase, active.ReadStrategicAutoPlayHostedProgress(), active.StrategicAutoPlayQuezacotlPhase, active.StrategicAutoPlayPhoenixAge, active.ReadStrategicAutoPlayScanProgress(), active.ScanKnowledge.Observations.Length, string.Join('|', active.Combatants.Select(actor => $"{actor.Id}:{actor.CurrentHp}:{actor.CanAct}:{actor.IsAlive}:{actor.NativeCombatantFlags}")));
    }
}
