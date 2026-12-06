using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private DiagnosticBattleDriver? diagnosticDriver;
    private DiagnosticPresentationGate? diagnosticPresentation;
    private bool diagnosticPresentationAtbPrepared;
    private BattleDiagnosticEffectDispatch? diagnosticVisualDispatch;
    private DateTimeOffset? diagnosticVisualDispatchUtc;
    private bool diagnosticVisualStartedPublished;
    private double diagnosticDriverStartedSeconds;

    private bool DiagnosticPresentationHeld => diagnosticDriver?.Stage is DiagnosticDriverStage.AwaitPresentation or DiagnosticDriverStage.PresentationHold;
    private Exception? diagnosticBattleFault;
    private DiagnosticBattleDriverRecipe? diagnosticDriverRecipe;
    private BattleSession? diagnosticDriverBattle;
    private DiagnosticLiveTelemetry? diagnosticTelemetry;
    private EffectComponentHeldScreenBlendTracker? diagnosticHeldScreenBlend;
    private GpuTriangleRenderer? diagnosticRenderer;
    private bool diagnosticTargetVerified;
    private bool diagnosticHostWasActive = true;
    private long diagnosticPresentedFrames;
    private int diagnosticProgressSequence;
    private int diagnosticProgressHeartbeatAttempts;
    private int diagnosticProgressTransitionAttempts;
    private string? diagnosticLastStage;
    private DiagnosticDriverStage? diagnosticLastDriverStage;
    private long diagnosticProgressTimestamp;
    private long diagnosticProgressCallback = -1;
    private readonly List<string> diagnosticCompletedStages = [];
    private readonly List<BattleDiagnosticLimitSelectionReceipt> diagnosticLimitSelections = [];
    private readonly List<long> diagnosticGunbladeTriggers = [];
    private readonly List<BattleDiagnosticRepairReceipt> diagnosticRepairs = [];
    private readonly List<BattleDiagnosticEnemySubmission> diagnosticEnemySubmissions = [];
    private readonly List<BattleDiagnosticEnemyTriggerReceipt> diagnosticEnemyTriggers = [];
    private DiagnosticMountedReserveReceipt? diagnosticMountedReserve;
    private DiagnosticAllocatedEnemyFocusReceipt? diagnosticAllocatedFocus;
    private bool diagnosticFreshEntryInitializationPublished;
    private readonly List<BattleDiagnosticCompletionGate> diagnosticCompletionGates = [];

    private static readonly string[] DiagnosticCampaignStages = ["initialization", "action_one", "cleanup_rearm", "action_two", "teardown"];

    private void StartDiagnosticDriver(DiagnosticBattleDriverRecipe recipe)
    {
        if (options.CaptureFramePath is not null)
        {
            throw new NotSupportedException("Scored live diagnostics require captures in a separate evidence replay.");
        }
        diagnosticHostWasActive = IsActive;
        diagnosticBattleFault = null;
        diagnosticDriverRecipe = recipe;
        diagnosticPresentation = recipe.Presentation is { } presentation ? new(presentation, recipe.ExpectedEffect) : null;
        diagnosticPresentationAtbPrepared = false;
        diagnosticFreshEntryInitializationPublished = false;
        diagnosticProgressHeartbeatAttempts = 0;
        diagnosticProgressTransitionAttempts = 0;
        diagnosticDriverBattle = world?.Battle ?? throw new InvalidOperationException("Diagnostic driver requires its published live battle.");
        diagnosticVisualDispatch = null;
        diagnosticVisualDispatchUtc = null;
        diagnosticVisualStartedPublished = false;
        if (recipe.Presentation?.VisualSignalPath is not null)
        {
            diagnosticDriverBattle.ArmDiagnosticVisualEntry(recipe.Input.ActorId!, recipe.ExpectedNativeCommand!.Value, checked((ushort)recipe.ExpectedNativeAction!.Value), recipe.ExpectedEffect, AdmitDiagnosticVisualPresentation);
        }
        diagnosticEnemySubmissions.Clear();
        diagnosticEnemyTriggers.Clear();
        diagnosticSlotsAdmissions.Clear();
        diagnosticDriverStartedSeconds = Stopwatch.GetElapsedTime(presentationClockStarted).TotalSeconds;
        diagnosticDriver = new(recipe, diagnosticDriverStartedSeconds);
        diagnosticHeldScreenBlend = null;
        diagnosticTelemetry = new(diagnosticDriverBattle, world!.DiagnosticReceipt!.BattleInstanceId, recipe.ExpectedEffect, recipe.SlotsAdmission is not null ? (byte)16 : recipe.ShotCycle is not null ? (byte)237 : recipe.CounterCycle is not null ? (byte)8 : null, recipe.SlotsAdmission is not null ? world.DiagnosticReceipt.SlotsSource : null);
        diagnosticCounterPreparationRepair = null;
        SubscribeDiagnosticCounter(diagnosticDriverBattle);
        diagnosticDriverBattle.DiagnosticEffectDispatched += ObserveDiagnosticDriverDispatch;
        if (recipe.PassiveNativeSupport)
        {
            diagnosticRenderer = battleGpu ?? throw new NotSupportedException("Passive support measurement requires the current GPU renderer.");
            diagnosticTelemetry.Begin(Stopwatch.GetTimestamp(), diagnosticPresentedFrames, diagnosticRenderer.PresentationVersion, diagnosticRenderer.TelemetryOwnerId.ToString());
        }
        if (recipe.ShotCycle is not null)
        {
            diagnosticDriverBattle.DiagnosticEventPublished += ObserveDiagnosticShotImpact;
            diagnosticDriverBattle.DiagnosticShotClosingObserved += ObserveDiagnosticShotClosing;
        }
        diagnosticDriverBattle.DiagnosticDuelClosingObserved += ObserveDiagnosticDuelClosing;
        diagnosticMountedReserve = null;
        diagnosticAllocatedFocus = null;
        if (world.DiagnosticReceipt.Preparation.Roster?.MountedReserveSceneSlot is not null)
        {
            diagnosticDriverBattle.DiagnosticEventPublished += ObserveDiagnosticMountedReserveActivation;
        }
        if (recipe.FreshEntry is not null)
        {
            diagnosticCompletionGates.Clear();
            if (Environment.GetEnvironmentVariable("MEMORIA_DIAGNOSTIC_COMPLETION_GATES") == "1")
            {
                diagnosticDriverBattle.DiagnosticCompletionGateObserved += ObserveDiagnosticCompletionGate;
            }
            diagnosticDriverBattle.DiagnosticInvocationReleased += ObserveDiagnosticInvocationRelease;
            diagnosticDriverBattle.DiagnosticInvocationFocalRetired += ObserveDiagnosticInvocationFocalRetired;
            diagnosticDriverBattle.DiagnosticInvocationFollowupReleased += ObserveDiagnosticInvocationFollowupRelease;
            diagnosticDriverBattle.ConfigureDiagnosticInvocationCompletion(recipe.ExpectedEffect, recipe.Input.ActorId!, recipe.ExpectedNativeCommand, recipe.ExpectedNativeAction ?? recipe.Input.ActionId);
        }
        PublishDiagnosticDriverProgress();
    }

    private void AdmitDiagnosticVisualPresentation(BattleDiagnosticVisualEntryBoundary boundary)
    {
        DiagnosticBattleDriver driver = diagnosticDriver ?? throw new InvalidOperationException("Visual entry lost its diagnostic driver.");
        try
        {
            driver.HoldVisualPresentation();
            diagnosticPresentation!.VisualReady(boundary.Callback, diagnosticPresentedFrames, DateTimeOffset.UtcNow, boundary);
            PublishDiagnosticDriverProgress();
            double remaining = diagnosticDriverRecipe!.OverallTimeoutSeconds - (Stopwatch.GetElapsedTime(presentationClockStarted).TotalSeconds - diagnosticDriverStartedSeconds);
            diagnosticPresentation.WaitForVisualRelease(TimeSpan.FromSeconds(Math.Max(0, remaining)));
            driver.ReleaseVisualPresentation(Stopwatch.GetElapsedTime(presentationClockStarted).TotalSeconds);
            ResetElapsedTime();
        }
        catch (Exception exception)
        {
            throw new InvalidOperationException("Visual presentation admission failed before the native effect entry.", exception);
        }
    }

    private void ObserveDiagnosticInvocationRelease(BattleDiagnosticInvocationRelease release)
    {
        DiagnosticBattleDriver driver = diagnosticDriver ?? throw new InvalidOperationException("Focal release lost its live driver.");
        if (release.LifecycleId != diagnosticDriverBattle!.DiagnosticLifecycleId)
        {
            throw new InvalidDataException("Focal release changed its actual battle lifecycle.");
        }
        driver.ObserveInvocationRelease(release);
        diagnosticTelemetry!.SealInvocation(release);
    }

    private void ObserveDiagnosticInvocationFocalRetired(BattleDiagnosticInvocationRelease release)
    {
        diagnosticTelemetry!.SealFollowupFocalRetirement(release);
    }

    private void ObserveDiagnosticInvocationFollowupRelease(BattleDiagnosticInvocationFollowupRelease release)
    {
        DiagnosticBattleDriver driver = diagnosticDriver ?? throw new InvalidOperationException("Follow-up release lost its live driver.");
        if (release.FinalDrain.LifecycleId != diagnosticDriverBattle!.DiagnosticLifecycleId)
        {
            throw new InvalidDataException("Follow-up release changed its actual battle lifecycle.");
        }
        driver.ObserveInvocationFollowupRelease(release);
        diagnosticTelemetry!.SealFollowupRelease(release);
    }

    private void ObserveDiagnosticCompletionGate(BattleDiagnosticCompletionGate gate)
    {
        if (diagnosticCompletionGates.Count >= 4 || options.ControlDirectory is not { } control)
        {
            return;
        }
        diagnosticCompletionGates.Add(gate);
        WriteDiagnosticJson(Path.Combine(control, "completion-gates.json"), new { schema_version = 1, gates = diagnosticCompletionGates.ToArray() });
    }

    private void AdvanceDiagnosticDriver(TimeSpan now)
    {
        if (diagnosticDriver is not { } driver)
        {
            return;
        }
        if (driver.Finished)
        {
            FinalizeDiagnosticDriver(driver);
            return;
        }
        diagnosticHostWasActive &= IsActive;
        diagnosticPresentedFrames++;
        long presentedTimestamp = Stopwatch.GetTimestamp();
        try
        {
            if ((diagnosticDriverRecipe!.LimitSelection is not null || diagnosticDriverRecipe.CounterCycle is not null) && diagnosticDriverBattle!.TriggerDiagnosticGunbladeWindow())
            {
                if (diagnosticGunbladeTriggers.Count >= 1024)
                {
                    throw new InvalidOperationException("Diagnostic timed-input observation capacity exceeded.");
                }
                diagnosticGunbladeTriggers.Add(diagnosticDriverBattle.NativeHostCallbacks ?? diagnosticDriverBattle.Frame);
            }
            diagnosticTelemetry!.Presented(presentedTimestamp, diagnosticPresentedFrames, driver.Stage.ToString(), battleGpu?.PresentationVersion ?? 0, battleGpu?.FrameDrawCalls ?? 0, battleGpu?.FrameTextureUploads ?? 0);
            if (!ReferenceEquals(diagnosticDriverBattle, world?.Battle))
            {
                driver.Fail("BATTLE_SESSION_REPLACED");
            }
            else if (fieldFaulted || fieldRenderFaulted)
            {
                world!.AbandonFaultedDiagnosticBattle();
                driver.Fail($"GRAPHICAL_HOST_FAULTED: {diagnosticBattleFault?.ToString() ?? error ?? "No host error detail was retained."}");
            }
            else
            {
                BattleSession active = diagnosticDriverBattle!;
                if (driver.FocalRelease?.TerminalTextures?.Hold.Phase == BattleDiagnosticTerminalHoldPhase.Armed && driver.TerminalTextureAdmission is null && active.DiagnosticTerminalHold is { Phase: BattleDiagnosticTerminalHoldPhase.Held, Sequence: 1, Rearms: 0, Receipts.Length: 1 } admittedHold)
                {
                    BattleDiagnosticTerminalHoldReceipt admission = admittedHold.Receipts[0];
                    driver.ObserveTerminalTextureAdmission(admission);
                    diagnosticTelemetry!.ObserveTerminalTextureAdmission(admission);
                }
                if (active.LastDiagnosticTerminalTextureAttempt is { } textureAttempt)
                {
                    driver.ObserveTerminalTextureAttempt(textureAttempt);
                    if (driver.Finished)
                    {
                        return;
                    }
                }
                string[] blockers = active.NativeEntryReady ? active.ObserveDiagnosticDrainBlockers().ToArray() : ["native-entry"];
                if (active.NativeEntryReady && blockers.Length == 0 && !diagnosticTargetVerified)
                {
                    diagnosticTargetVerified = world!.VerifyDiagnosticTarget() is not null;
                }
                if (diagnosticRenderer is not null && !ReferenceEquals(diagnosticRenderer, battleGpu))
                {
                    throw new InvalidOperationException("Diagnostic renderer owner was replaced during an uninterrupted battle.");
                }
                AdvanceDiagnosticShot(active, driver, blockers.Length == 0);
                AdvanceDiagnosticDuel(active, driver, blockers.Length == 0);
                if (driver.CounterWorkWithinDeadline(now.TotalSeconds))
                {
                    AdvanceDiagnosticCounter(active, driver, blockers.Length == 0);
                }
                if (diagnosticDriverRecipe.CounterCycle is not null)
                {
                    blockers = active.NativeEntryReady ? active.ObserveDiagnosticDrainBlockers().ToArray() : ["native-entry"];
                }
                if (!diagnosticPresentationAtbPrepared && diagnosticDriverRecipe is { Presentation.FillSelectedActorAtb: true, EnemyAbility: null } && active.NativeEntryReady && blockers.Length == 0)
                {
                    active.PrepareDiagnosticPlayerReadiness(diagnosticDriverRecipe.Input.ActorId!);
                    diagnosticPresentationAtbPrepared = true;
                }
                bool ready = active.NativeEntryReady && (world!.DiagnosticReceipt?.Preparation.Target is null || diagnosticTargetVerified) && DiagnosticCommandReady(active, diagnosticDriverRecipe!);
                if (diagnosticDriverRecipe!.FreshEntry is not null && ready && blockers.Length == 0 && driver.Stage == DiagnosticDriverStage.Readiness && !diagnosticFreshEntryInitializationPublished)
                {
                    string output = Environment.GetEnvironmentVariable("MEMORIA_FF8_OUTPUT_DIRECTORY") ?? throw new InvalidDataException("Fresh entry requires an owned output directory for its independent initialization receipt.");
                    if (!WriteDiagnosticJson(Path.Combine(output, "fresh-entry-initialization.json"), world!.DiagnosticReceipt!, false))
                    {
                        throw new IOException("Fresh entry could not retain its immutable initialization receipt before admission.");
                    }
                    diagnosticFreshEntryInitializationPublished = true;
                }
                BattleComponentHeldScreenBlendCertificate? heldBlend = ObserveDiagnosticHeldScreenBlend(active, driver, blockers, presentedTimestamp);
                DiagnosticDriverObservation observation = new(now.TotalSeconds, active.NativeHostCallbacks ?? throw new NotSupportedException("Diagnostic driver requires the live callback ledger."), diagnosticPresentedFrames, ready, blockers.Length == 0, active.Outcome != BattleOutcome.Active, blockers, heldBlend, diagnosticTelemetry.AftercarePresentationTail);
                if (diagnosticVisualDispatch is { } visualDispatch && !diagnosticVisualStartedPublished)
                {
                    diagnosticPresentation!.Write("visual-started", observation.Callback, diagnosticPresentedFrames, DateTimeOffset.UtcNow, nativeIdentity: visualDispatch, dispatchUtc: diagnosticVisualDispatchUtc);
                    diagnosticVisualStartedPublished = true;
                }
                DiagnosticDriverStage previousStage = driver.Stage;
                bool presentationReleased = driver.Stage == DiagnosticDriverStage.AwaitPresentation && diagnosticPresentation!.Released(DateTimeOffset.UtcNow);
                if (driver.Advance(observation, presentationReleased))
                {
                    diagnosticRenderer ??= battleGpu ?? throw new NotSupportedException("Scored diagnostic execution requires the GPU renderer.");
                    if (diagnosticDriverRecipe!.EnemyTrigger is { } trigger)
                    {
                        diagnosticEnemyTriggers.Add(trigger.Prepare(active));
                    }
                    if (!diagnosticTelemetry.Active)
                    {
                        diagnosticTelemetry.Begin(presentedTimestamp, diagnosticPresentedFrames, diagnosticRenderer.PresentationVersion, diagnosticRenderer.TelemetryOwnerId.ToString());
                    }
                    if (diagnosticDriverRecipe!.CounterCycle is not null)
                    {
                        BeginDiagnosticCounter(active, driver);
                    }
                    else if (diagnosticDriverRecipe.EnemyAbility is { } enemySelection)
                    {
                        if (diagnosticEnemySubmissions.Count >= Math.Max(2, enemySelection.MaximumTurnAttempts ?? 1))
                        {
                            throw new InvalidOperationException("Diagnostic enemy submission evidence exceeded its declared execution bound.");
                        }
                        active.SubmitDiagnosticEnemyAbility(diagnosticDriverRecipe.Input.ActorId!, enemySelection, diagnosticDriverRecipe.ExpectedEffect);
                        BattleDiagnosticEnemySubmission submission = active.LastDiagnosticEnemySubmission ?? throw new InvalidOperationException("Successful diagnostic enemy submission did not retain its actual native selection receipt.");
                        diagnosticEnemySubmissions.Add(submission);
                    }
                    else
                    {
                        BattleDiagnosticLimitSelectionReceipt? selectedLimit = null;
                        if (diagnosticDriverRecipe.LimitSelection is { } limitSelection)
                        {
                            BattleDiagnosticLimitSelectionReceipt selection = active.SelectDiagnosticLimit(diagnosticDriverRecipe.Input.ActorId!, limitSelection);
                            diagnosticLimitSelections.Add(selection);
                            selectedLimit = selection;
                            if (!selection.Accepted)
                            {
                                throw new NotSupportedException("The bounded ordinary native selections did not reach the declared Limit crisis range.");
                            }
                        }
                        if (diagnosticDriverRecipe.ShotCycle is not null)
                        {
                            BeginDiagnosticShot(active, driver, selectedLimit ?? throw new InvalidDataException("Shot cycle did not select its real Limit."));
                        }
                        if (diagnosticDriverRecipe.DuelCycle is not null)
                        {
                            BeginDiagnosticDuel(active, driver, selectedLimit ?? throw new InvalidDataException("Duel cycle did not select its real Limit."));
                        }
                        if (diagnosticDriverRecipe.SlotsAdmission is not null)
                        {
                            AdmitDiagnosticSlots(active, driver, selectedLimit ?? throw new InvalidDataException("Slots admission did not select its real Limit."));
                        }
                        else
                        {
                            ApplyBattleCommand(diagnosticDriverRecipe.Input);
                        }
                        if (diagnosticDriverRecipe.ShotCycle is not null)
                        {
                            driver.ShotCycle!.Opened(ObserveDiagnosticShot(active));
                        }
                    }
                    diagnosticPresentation?.Write("started", observation.Callback, diagnosticPresentedFrames, DateTimeOffset.UtcNow);
                }
                if (driver.Stage == DiagnosticDriverStage.AwaitPresentation)
                {
                    diagnosticPresentation!.Ready(observation.Callback, diagnosticPresentedFrames, DateTimeOffset.UtcNow);
                }
                if (previousStage != DiagnosticDriverStage.PresentationHold && driver.Stage == DiagnosticDriverStage.PresentationHold)
                {
                    diagnosticPresentation!.Write("completed", observation.Callback, diagnosticPresentedFrames, DateTimeOffset.UtcNow);
                }
                if (diagnosticDriverRecipe.FreshEntry is null && previousStage == DiagnosticDriverStage.Drain && driver.Stage == DiagnosticDriverStage.Tail)
                {
                    diagnosticTelemetry.MarkEffectCompleted(presentedTimestamp);
                }
                if (previousStage == DiagnosticDriverStage.Drain && driver.Stage == DiagnosticDriverStage.Completed && driver.FocalFollowupRelease?.QuiescentTextures is not null)
                {
                    diagnosticTelemetry.Complete(diagnosticPresentedFrames, true, diagnosticDriverRecipe.TailFrames, null);
                }
                if (heldBlend is not null && driver.Stage == DiagnosticDriverStage.Completed)
                {
                    diagnosticTelemetry.MarkEffectCompleted(diagnosticHeldScreenBlend!.BoundaryTimestamp!.Value);
                    diagnosticTelemetry.Complete(diagnosticPresentedFrames, true, checked((int)heldBlend.TailPresentedFrames), null, heldBlend);
                }
                if (previousStage == DiagnosticDriverStage.Tail && driver.Stage is DiagnosticDriverStage.Readiness or DiagnosticDriverStage.Completed or DiagnosticDriverStage.PresentationHold)
                {
                    diagnosticTelemetry.Complete(diagnosticPresentedFrames, true, diagnosticDriverRecipe!.TailFrames, null);
                    if (driver.Stage == DiagnosticDriverStage.Readiness && diagnosticDriverRecipe.Repairs.Length > 0)
                    {
                        BattleDiagnosticRepairReceipt repair = active.ApplyDiagnosticCombatRepairs(diagnosticDriverRecipe.Repairs, active.NativeHostCallbacks ?? active.Frame);
                        diagnosticRepairs.Add(repair);
                        if (diagnosticDriverRecipe.CounterCycle is not null)
                        {
                            diagnosticCounterPreparationRepair = repair;
                        }
                        if (active.DiagnosticTerminalHold?.Phase == BattleDiagnosticTerminalHoldPhase.Held)
                        {
                            active.RearmDiagnosticTerminalHold(active.NativeHostCallbacks ?? active.Frame);
                        }
                    }
                    if (driver.Stage == DiagnosticDriverStage.Completed)
                    {
                        ReleaseDiagnosticTerminalHold(active);
                    }
                }
            }
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or InvalidDataException or ArgumentException or IOException or JsonException or KeyNotFoundException or FormatException)
        {
            driver.Fail($"DRIVER_PREREQUISITE: {exception.GetType().Name}: {exception.Message}");
        }
        if (driver.Finished)
        {
            FinalizeDiagnosticDriver(driver);
        }
        else
        {
            PublishDiagnosticDriverProgress();
        }
    }

    private BattleComponentHeldScreenBlendCertificate? ObserveDiagnosticHeldScreenBlend(BattleSession active, DiagnosticBattleDriver driver, string[] blockers, long timestamp)
    {
        if (active.EncounterId != 796 || driver.HeldScreenBlendDispatch is not { } dispatch)
        {
            return null;
        }
        DiagnosticBattleDriverRecipe recipe = diagnosticDriverRecipe!;
        diagnosticHeldScreenBlend ??= new();
        BattleComponentHeldScreenBlendObservation? blend = blockers is ["effect-or-auxiliary-task"] &&
            active.Combatants.Any(actor => !actor.IsPlayer && actor.ModelId == 113 && actor.SceneSlot == 1 && actor.NativeActorIndex == 4)
            ? active.ObserveComponentHeldScreenBlend(recipe.ExpectedEffect) : null;
        if (!diagnosticHeldScreenBlend.Observe(blend, diagnosticPresentedFrames, timestamp, recipe.TailFrames))
        {
            return null;
        }
        return diagnosticHeldScreenBlend.Certificate(recipe.ExpectedEffect, recipe.EnemyTrigger!.ScriptSha256, dispatch, null);
    }

    private void FinalizeDiagnosticDriver(DiagnosticBattleDriver driver)
    {
        WriteDiagnosticFinalizationStage("begin");
        try
        {
            FinalizeDiagnosticDriverCore(driver);
        }
        catch (Exception exception)
        {
            DiagnosticHostFailure.Write(exception, Environment.GetEnvironmentVariable("MEMORIA_FF8_OUTPUT_DIRECTORY"), Console.Error);
            throw;
        }
    }

    private void FinalizeDiagnosticDriverCore(DiagnosticBattleDriver driver)
    {
        if (driver.Stage == DiagnosticDriverStage.Blocked)
        {
            diagnosticPresentation?.Write("blocked", diagnosticDriverBattle?.NativeHostCallbacks ?? -1, diagnosticPresentedFrames, DateTimeOffset.UtcNow, driver.Blocker);
        }
        ReleaseDiagnosticTerminalHold(diagnosticDriverBattle!);
        PublishDiagnosticDriverProgress();
        diagnosticTelemetry!.Complete(diagnosticPresentedFrames, false, 0, driver.Blocker);
        DisposeDiagnosticBattleImage();
        WriteDiagnosticFinalizationStage("telemetry-completed");
        PublishDiagnosticCandidate();
        WriteDiagnosticFinalizationStage("candidate-published");
        diagnosticTelemetry.Dispose();
        diagnosticDriverBattle!.DiagnosticEffectDispatched -= ObserveDiagnosticDriverDispatch;
        diagnosticDriverBattle.DiagnosticEventPublished -= ObserveDiagnosticShotImpact;
        diagnosticDriverBattle.DiagnosticShotClosingObserved -= ObserveDiagnosticShotClosing;
        diagnosticDriverBattle.DiagnosticDuelClosingObserved -= ObserveDiagnosticDuelClosing;
        diagnosticDriverBattle.DiagnosticEventPublished -= ObserveDiagnosticMountedReserveActivation;
        diagnosticDriverBattle.DiagnosticInvocationReleased -= ObserveDiagnosticInvocationRelease;
        diagnosticDriverBattle.DiagnosticInvocationFocalRetired -= ObserveDiagnosticInvocationFocalRetired;
        diagnosticDriverBattle.DiagnosticInvocationFollowupReleased -= ObserveDiagnosticInvocationFollowupRelease;
        diagnosticDriverBattle.DiagnosticCompletionGateObserved -= ObserveDiagnosticCompletionGate;
        UnsubscribeDiagnosticCounter(diagnosticDriverBattle);
        if (world?.IsDiagnosticBattle == true)
        {
            world.EndDiagnosticBattle();
            ClearBattlePresentation();
        }
        diagnosticDriver = null;
        WriteDiagnosticFinalizationStage("exit-requested");
        ExitGame();
    }

    private void WriteDiagnosticFinalizationStage(string stage)
    {
        DiagnosticHostFailure.WriteStage(Environment.GetEnvironmentVariable("MEMORIA_FF8_OUTPUT_DIRECTORY"), stage, diagnosticDriverBattle?.NativeHostCallbacks, diagnosticDriverBattle?.Frame);
    }

    private void PublishDiagnosticDriverProgress()
    {
        DiagnosticBattleDriver driver = diagnosticDriver!;
        DiagnosticBattleDriverRecipe recipe = diagnosticDriverRecipe!;
        string stage = driver.CampaignStage;
        long callback = diagnosticDriverBattle?.NativeHostCallbacks ?? -1;
        bool publishTransition = stage != diagnosticLastStage || diagnosticLastDriverStage != driver.Stage || driver.Finished;
        if (!publishTransition && (recipe.SuppressProgressHeartbeat || callback <= diagnosticProgressCallback || Stopwatch.GetElapsedTime(diagnosticProgressTimestamp).TotalSeconds < 1))
        {
            return;
        }
        long timestamp = Stopwatch.GetTimestamp();
        int position = Array.IndexOf(DiagnosticCampaignStages, stage);
        diagnosticCompletedStages.Clear();
        diagnosticCompletedStages.AddRange(DiagnosticCampaignStages.Take(position));
        diagnosticLastStage = stage;
        diagnosticLastDriverStage = driver.Stage;
        diagnosticProgressTimestamp = timestamp;
        diagnosticProgressCallback = callback;
        diagnosticProgressSequence++;
        if (options.ControlDirectory is { } control)
        {
            if (publishTransition)
            {
                diagnosticProgressTransitionAttempts++;
            }
            else
            {
                diagnosticProgressHeartbeatAttempts++;
            }
            NativeBattleGraphicsState? graphics = diagnosticDriverBattle?.Presentation?.Graphics;
            if (Environment.GetEnvironmentVariable("MEMORIA_DIAGNOSTIC_COMPLETION_GATES") == "1")
            {
                BattleDiagnosticInvocationRelease? completion = diagnosticDriverBattle?.LastDiagnosticInvocationCompletion;
                WriteDiagnosticJson(Path.Combine(control, "completion-gates.json"), new
                {
                    schema_version = 1,
                    gates = diagnosticCompletionGates.ToArray(),
                    pending_owners = diagnosticDriverBattle?.LastDiagnosticInvocationPendingOwners,
                    completion_state = diagnosticDriverBattle?.ObserveDiagnosticInvocationCompletionState(),
                    completion = completion is null ? null : new { completion.Boundary, completion.CompletionToken, completion.Callback, completion.NativeEventCompleted, completion.PresentationAcknowledged, completion.HeaderCapturedBeforeReset, completion.CurrentCompletionPacketGuaranteedRemoval, completion.PacketRemoved, completion.Blockers }
                });
            }
            WriteDiagnosticJson(Path.Combine(control, "progress.json"), new { stage, sequence = diagnosticProgressSequence, completed_stages = diagnosticCompletedStages.ToArray(), driver_phase = driver.Stage.ToString(), execution = driver.Execution, callback, frame = diagnosticDriverBattle?.Frame, native_graphics_callback = graphics?.Callback, native_ui_pause = graphics?.UiServices?.PauseDE9, native_effect = graphics?.OriginalEffect?.RequestedEffect, returned_descriptor = graphics?.OriginalEffect?.ReturnedDescriptor, pending_contacts = graphics?.PendingContacts.Length, module_tasks = graphics?.ModuleEffects.PublishedCount, descriptor_tasks = graphics?.Descriptors.Tasks.Where(task => (task.Flags & 1) != 0).Select(task => new { task.Kind, task.State }).ToArray(), terminal_hold_phase = diagnosticDriverBattle?.DiagnosticTerminalHold?.Phase.ToString(), drain_blockers = driver.LastDrainBlockers, loop_metrics = metrics.Latest, texture_decoding = battleScene?.TextureDecoding, presentation_pacing = diagnosticTelemetry?.PresentationPacingProgress() });
            if (diagnosticTelemetry is { Active: true } telemetry)
            {
                WriteDiagnosticJson(Path.Combine(control, "presentation-progress.json"), telemetry.PresentationProgress(diagnosticProgressSequence));
            }
        }
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_OUTPUT_DIRECTORY");
        string? receipt = recipe.ProgressPath ?? (string.IsNullOrWhiteSpace(output) ? null : Path.Combine(output, "diagnostic-driver.json"));
        if (receipt is not null && (stage != diagnosticLastReceiptStage || driver.Stage != diagnosticLastReceiptDriverStage || driver.Finished))
        {
            if (WriteDiagnosticJson(receipt, new { Status = driver.Stage == DiagnosticDriverStage.Completed ? "CANDIDATE_COMPLETED" : driver.Finished ? "BLOCKED" : "RUNNING", Coverage = "LIVE_DIAGNOSTIC", Stage = driver.Stage.ToString(), driver.Execution, driver.Blocker, driver.LastDrainBlockers, Dispatches = driver.Dispatches, Initialization = world?.DiagnosticReceipt, Callback = callback, Frame = diagnosticDriverBattle?.Frame }))
            {
                diagnosticLastReceiptStage = stage;
                diagnosticLastReceiptDriverStage = driver.Stage;
            }
        }
    }

    private string? diagnosticLastReceiptStage;
    private DiagnosticDriverStage? diagnosticLastReceiptDriverStage;

    internal static bool DiagnosticCommandReady(BattleSession active, DiagnosticBattleDriverRecipe recipe)
    {
        if (active.DiagnosticTerminalHold?.Phase == BattleDiagnosticTerminalHoldPhase.Held)
        {
            return false;
        }
        return recipe.PassiveNativeSupport || (recipe.EnemyAbility is { } enemy ? active.CanSubmitDiagnosticEnemyAbility(recipe.Input.ActorId!, enemy) : active.CanChoosePlayerCommand(recipe.Input.ActorId!));
    }

    private static void ReleaseDiagnosticTerminalHold(BattleSession active)
    {
        if (active.DiagnosticTerminalHold?.Phase is BattleDiagnosticTerminalHoldPhase.Armed or BattleDiagnosticTerminalHoldPhase.Held)
        {
            active.ReleaseDiagnosticTerminalHold(active.NativeHostCallbacks ?? active.Frame);
        }
    }

    private void PublishDiagnosticCandidate()
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_OUTPUT_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(output))
        {
            DiagnosticLiveTelemetry telemetry = diagnosticTelemetry!;
            string telemetryPath = Path.Combine(output, "telemetry-report.json");
            bool fixtureVerified = diagnosticTargetVerified && world?.DiagnosticReceipt?.Preparation.Target is not null;
            WriteDiagnosticFinalizationStage("invocation-owners-begin");
            object? invocationOwners = diagnosticDriverBattle?.ObserveDiagnosticOwners();
            WriteDiagnosticFinalizationStage("invocation-owners-completed");
            object report = new
            {
                schema_version = 1,
                fresh_entry = diagnosticDriverRecipe!.FreshEntry,
                battle_instance_id = world?.DiagnosticReceipt?.BattleInstanceId,
                timestamp_frequency = Stopwatch.Frequency,
                expected_effect = diagnosticDriverRecipe!.ExpectedEffect,
                input = diagnosticDriverRecipe.Input,
                expected_native_action = diagnosticDriverRecipe.ExpectedNativeAction,
                expected_native_command = diagnosticDriverRecipe.ExpectedNativeCommand,
                slots_admission = diagnosticDriverRecipe.SlotsAdmission,
                slots_admissions = diagnosticSlotsAdmissions.ToArray(),
                shot_cycle = diagnosticDriverRecipe.ShotCycle,
                shot_cycles = diagnosticDriver!.ShotReceipts,
                duel_cycle = diagnosticDriverRecipe.DuelCycle,
                duel_cycles = diagnosticDriver.DuelReceipts,
                counter_cycle = diagnosticDriverRecipe.CounterCycle,
                counter_cycles = diagnosticDriver.CounterReceipts,
                supporting_effects = diagnosticDriverRecipe.SupportingEffects,
                supporting_invocations = diagnosticDriverRecipe.SupportingInvocations,
                declared_repairs = diagnosticDriverRecipe.Repairs,
                declared_terminal_hold = diagnosticDriverRecipe.TerminalHold,
                initialization_verified = world?.DiagnosticReceipt is not null,
                fixture_verified = fixtureVerified,
                fixture_blockers = fixtureVerified ? Array.Empty<string>() : new[] { "DECLARED_TARGET_NOT_VERIFIED" },
                diagnostic_progress = new { heartbeat_suppressed = diagnosticDriverRecipe.SuppressProgressHeartbeat, heartbeat_attempts = diagnosticProgressHeartbeatAttempts, transition_attempts = diagnosticProgressTransitionAttempts },
                environment = new { renderer = GraphicsDevice.Adapter.Description, width = GraphicsDevice.Viewport.Width, height = GraphicsDevice.Viewport.Height, gpu = diagnosticRenderer is not null, real_time = !options.ControlStep, active = diagnosticHostWasActive },
                audio = new { entry_receipts = world?.Events.Scene.NativeBattleMusicEntry is null ? 0 : 1, dispatch_receipts = telemetry.Executions.Sum(execution => execution.Events.Count(entry => entry.NativeModuleSound is not null || entry.NativeMusicCommand is not null)), enabled = options.AudioEnabled, audibility_verified = false },
                blocker = diagnosticDriver!.Blocker,
                host_status = new { active = IsActive, update_faulted = fieldFaulted, render_faulted = fieldRenderFaulted, error },
                coverage = telemetry.Coverage,
                instrumentation_blind_spots = NativeBattleTelemetry.KnownBlindSpots,
                executions = telemetry.Executions,
                initialization = world?.DiagnosticReceipt,
                diagnostic_capabilities = world?.DiagnosticCapabilities,
                limit_selections = diagnosticLimitSelections.ToArray(),
                enemy_submissions = diagnosticEnemySubmissions.ToArray(),
                enemy_trigger = diagnosticEnemyTriggers.ToArray(),
                mounted_reserve = diagnosticMountedReserve,
                allocated_focus = diagnosticAllocatedFocus,
                gunblade_triggers = diagnosticGunbladeTriggers.ToArray(),
                repairs = diagnosticRepairs.ToArray(),
                terminal_holds = diagnosticDriverBattle?.DiagnosticTerminalHoldReceipts.ToArray(),
                invocation_owners = invocationOwners
            };
            WriteDiagnosticFinalizationStage("report-write-begin");
            WriteDiagnosticJson(telemetryPath, report, false);
            WriteDiagnosticFinalizationStage("report-write-completed");
            string hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(telemetryPath)));
            WriteDiagnosticJson(Path.Combine(output, "candidate.json"), new { status = diagnosticDriver.Blocker is null ? "CANDIDATE_COMPLETED" : "ERROR", reason = diagnosticDriver.Blocker, coverage = "LIVE_DIAGNOSTIC", telemetry_report = "telemetry-report.json", telemetry_sha256 = hash, execution_count = diagnosticDriver.Dispatches.Count, battle_instance_id = world?.DiagnosticReceipt?.BattleInstanceId }, false);
        }
    }

    private static bool WriteDiagnosticJson(string path, object value, bool replace = true)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(value, DiagnosticBattleJson);
        bool published = DiagnosticJsonPublication.Publish(path, bytes, progress: replace);
        NativeBattleTelemetry.Record(2005, NativeBattleTrafficKind.DiagnosticOutput, bytes.Length);
        return published;
    }
}
