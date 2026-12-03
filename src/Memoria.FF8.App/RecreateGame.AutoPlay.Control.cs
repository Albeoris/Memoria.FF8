using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private sealed record RenderedAutoPlaySource(AutoPlayController.PreparedResume? Resume, GameState? Snapshot, EventEngine.PreparedFieldRestore? FieldRestore = null);
    private sealed record RenderedAutoPlayLoad(AutoPlayController Controller, Task<RenderedAutoPlaySource> Preparation, TaskCompletionSource<object> Receipt, string? SnapshotPath);

    private RenderedAutoPlayLoad? renderedAutoPlayLoad;
    private string? renderedAutoPlayLoadSource;
    private string? renderedAutoPlayLoadRequestId;

    private object DispatchRenderedAutoPlay(ControlRequest request)
    {
        if (!options.ControlExclusive || options.ControlStep || options.SoftwareRenderer || options.IsDiagnosticGraphicalHost)
        {
            throw new InvalidOperationException("Rendered autoplay requires an isolated real-time GPU control host.");
        }

        switch (request.Name?.ToLowerInvariant())
        {
            case "status":
                break;
            case "start":
            case "start-before-battle":
            case "start-snapshot":
            case "start-snapshot-before-battle":
            case "load":
            case "load-before-battle":
                return BeginRenderedAutoPlay(request);
            case "stop":
                if (autoPlay?.Running == true)
                {
                    try
                    {
                        autoPlay.SaveAndStop();
                    }
                    finally
                    {
                        WriteTerminalRenderedAutoPlayProfile();
                    }
                }
                break;
            default:
                throw new ArgumentException("Unknown rendered autoplay control.");
        }

        return ReadRenderedAutoPlayStatus();
    }

    private object ReadRenderedAutoPlayStatus()
    {
        GameState state = session.State;
        BattleSession? battle = ActiveBattle;
        BattleActionPresentation? action = battle?.ActiveAction;
        return new
        {
            Ready = startup.Active == false && resourceHost?.Mods.Catalog.Generation > 0,
            Startup = startup.Stage,
            StartupSeconds = startup.Elapsed.TotalSeconds,
            Status = autoPlay?.Status,
            Running = autoPlay?.Running == true,
            LoadPending = renderedAutoPlayLoad is not null,
            BattleAdmissionPending = autoPlayBattleEntryPreparation is not null,
            FieldRestorePending = autoPlay?.FieldRestorePending == true,
            LastBattleAdmissionPreparationMilliseconds = lastAutoPlayBattleAdmissionMilliseconds,
            LoadSource = renderedAutoPlayLoadSource,
            LoadRequestId = renderedAutoPlayLoadRequestId,
            CapturePending = autoPlay?.CapturePending == true,
            CaptureAuditPending = autoPlay?.CaptureAuditPending == true,
            CaptureAuditMilliseconds = autoPlay?.CaptureAuditMilliseconds,
            CaptureCapacityPending = autoPlay?.CaptureCapacityPending == true,
            MaximumSynchronousCaptureMilliseconds = autoPlay?.MaximumSynchronousCaptureMilliseconds,
            MaximumCurrentCheckpointVerificationMilliseconds = autoPlay?.MaximumCurrentCheckpointVerificationMilliseconds,
            Ending = autoPlay?.State.ReachedEnding == true,
            CreditsSkipped = state.Ff8Completion?.CreditsSkipped,
            Error = autoPlayHostError ?? autoPlay?.Error ?? (startupFaulted || fieldRenderFaulted ? error : null),
            Checkpoint = autoPlay?.ReproductionPath,
            LatestCheckpoint = autoPlay?.LatestCheckpoint,
            CombatLossCheckpoint = autoPlay?.CombatLossCheckpoint,
            Diagnostic = autoPlay?.DiagnosticFailurePath,
            Steps = autoPlay?.State.Steps,
            state.Scene,
            state.FieldId,
            state.FieldName,
            KernelSha256 = state.CharacterVitals?.KernelSha256,
            FullCombat = state.FullBattlePlaythrough == true,
            RandomEncounters = state.RandomEncounters?.Enabled,
            ScanSeeded = autoPlay?.State.StrategicScanSeeded == true,
            Story = state.WorldEntryMemory?.StoryWord ?? state.EventMemory.KnownValues.GetValueOrDefault(256),
            Frame = state.Scene == SceneKind.WorldMap ? state.World?.Frame : world?.Events.Frame,
            Movie = state.Scene == SceneKind.Movie ? state.MovieIndex : (int?)null,
            MovieFrame = state.MoviePlayback?.FrameIndex,
            MoviePresented = movie?.HasFrame == true,
            PendingEncounter = state.RandomEncounters?.Pending?.Formation ?? world?.Events.PendingInteractiveBattle?.Encounter,
            Encounter = battle?.EncounterId,
            BattleMode = (battle?.Mode ?? autoPlay?.EffectiveBattleAtbMode)?.ToString(),
            BattleSpeedMultiplier = autoPlay?.StrategicBattleSpeedMultiplier,
            BattleFrame = battle?.Frame,
            BattleEntry = AutoPlayController.ReadBattleEntryProgress(battle?.Presentation?.Graphics),
            BattleGraphicsCallback = battle?.Presentation?.Graphics.Callback,
            BattleClockOverflowMilliseconds = ReadAcceleratedBattleClockOverflow(battle),
            BattleSwirlCounter = battleEntryTransition?.Counter,
            BattleActionPhase = action?.Phase,
            BattleAction = action is null ? null : new { action.ActorId, action.TargetId, action.Ability, action.ActionId, action.NativeQueuedCommand, Command = action.NativeAction?.Command, MagicId = action.NativeAction?.MagicId },
            QuezacotlPhase = battle?.StrategicAutoPlayQuezacotlPhase,
            PhoenixAge = battle?.StrategicAutoPlayPhoenixAge,
            PhoenixRecovery = battle?.StrategicPhoenixProgress,
            LastPhoenixRecovery = autoPlay?.LastStrategicPhoenixRecovery,
            LastPhoenixBattleResult = autoPlay?.LastStrategicPhoenixBattleResult,
            ScanProgress = battle?.ReadStrategicAutoPlayScanProgress(),
            HostedBattleProgress = battle?.ReadStrategicAutoPlayHostedProgress(),
            StrategicCombatProgress = options.StrategicCombat ? battle?.ReadStrategicAutoPlayProgress() ?? autoPlay?.State.StrategicCombatLastEncounter : null,
            DistinctTechniques = autoPlay?.State.StrategicCombatActions?.Count ?? 0,
            Renderer = GraphicsHostReadiness.Backend,
            RenderWidth = GraphicsDevice.Viewport.Width,
            RenderHeight = GraphicsDevice.Viewport.Height,
            Audio = options.AudioEnabled,
            Focused = HasWindowInputFocus(),
            Packages = resourceHost?.Mods.Catalog.Packages.Select(package => new { package.Id, package.Status }).ToArray()
        };
    }

    private Task<object> BeginRenderedAutoPlay(ControlRequest request)
    {
        if (autoPlay is not null || renderedAutoPlayLoad is not null)
        {
            throw new InvalidOperationException("This host already owns an autoplay run.");
        }
        if (startup.Active || resourceHost?.Mods.Catalog.Generation is null or 0)
        {
            throw new InvalidOperationException("Wait for startup and its resource publication to finish.");
        }

        bool resume = request.Name!.StartsWith("load", StringComparison.OrdinalIgnoreCase);
        bool snapshot = request.Name.StartsWith("start-snapshot", StringComparison.OrdinalIgnoreCase);
        bool stopBeforeBattle = request.Name.EndsWith("-before-battle", StringComparison.OrdinalIgnoreCase);
        if (request.Selection is int requestedFormation && (!stopBeforeBattle || requestedFormation is < 0 or > ushort.MaxValue))
        {
            throw new ArgumentException("A formation selector requires a valid native ID and a stop-before-battle command.");
        }
        string? manifest = resume ? Path.GetFullPath(request.Path ?? throw new ArgumentException("Load requires a standalone autoplay manifest.")) : null;
        string? snapshotPath = snapshot ? Path.GetFullPath(request.Path ?? throw new ArgumentException("Starting from a snapshot requires a standalone save.")) : null;
        string output = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.SavePath))!, "autoplay");
        AutoPlayController controller = new(session, () => world ??= CreateWorld(), RestorePlayerState, output, createColdProcess: () => resourceHost!.CreateColdSession(), fullBattlePlaythroughOverride: true)
        {
            PlayMovies = true,
            BackgroundCaptureEnabled = true,
            ObserveCapturePhase = frameCosts is null ? null : diagnosticHostPhaseTiming.Record,
            AdoptPreparedFieldRestore = RestorePreparedAutoPlayField,
            StrategicCombat = options.StrategicCombat,
            ForwardOnlyDialogue = options.AutoPlayForwardOnlyDialogue,
            StoryGoalHints = options.StrategicCombat ? AutoPlayGoalHints.Load(options.AutoPlayGoalHintsPath) : null,
            RequestedStrategicBattleAtbMode = options.StrategicBattleAtbMode,
            RequestedStrategicBattleSpeedMultiplier = options.StrategicBattleSpeedMultiplier,
            RetainPreparationCheckpoints = options.StrategicCombat,
            StopBeforeBattle = stopBeforeBattle,
            StopBeforeBattleFormation = request.Selection is int formation ? checked((ushort)formation) : null
        };
        autoPlayHostError = null;
        renderedAutoPlayLoadSource = manifest ?? snapshotPath;
        renderedAutoPlayLoadRequestId = request.Id;
        Task<RenderedAutoPlaySource> preparation = Task.Run(() =>
        {
            if (manifest is not null)
            {
                return new RenderedAutoPlaySource(controller.PrepareResume(manifest), null);
            }
            GameState? standalone = snapshotPath is null ? null : AutoPlayCheckpointStore.Load(snapshotPath, controller.ObserveCheckpointVerification);
            controller.PrepareStartCapture(snapshotPath);
            return new RenderedAutoPlaySource(null, standalone, standalone is null ? null : controller.PrepareFieldRestore(standalone));
        });
        TaskCompletionSource<object> receipt = new(TaskCreationOptions.RunContinuationsAsynchronously);
        renderedAutoPlayLoad = new(controller, preparation, receipt, snapshotPath);
        return receipt.Task;
    }

    private void PollRenderedAutoPlayLoad()
    {
        if (renderedAutoPlayLoad is not { } pending || !pending.Preparation.IsCompleted)
        {
            return;
        }

        try
        {
            if (autoPlay is null)
            {
                using DiagnosticHostPhaseTiming.Scope apply = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.AutoPlayApplyPreparedRun);
                RenderedAutoPlaySource prepared = pending.Preparation.GetAwaiter().GetResult();
                autoPlay = pending.Controller;
                renderedAutoPlay = true;
                EnterAchievementToolSession();
                gameMenus!.Close();
                if (prepared.Resume is { } resume)
                {
                    autoPlay.CompleteResume(resume);
                }
                else if (prepared.Snapshot is { } snapshot)
                {
                    if (prepared.FieldRestore is { } field)
                    {
                        RestorePreparedAutoPlayField(snapshot, field);
                    }
                    else
                    {
                        RestorePlayerState(snapshot);
                    }
                    autoPlay.StartFromCurrentState(pending.SnapshotPath, captureSessionPrepared: true);
                }
                else
                {
                    autoPlay.Start(captureSessionPrepared: true);
                }
            }

            if (autoPlay.Error is { } error)
            {
                throw new IOException(error);
            }
            if (autoPlay.LatestCheckpoint is null)
            {
                return;
            }
            renderedAutoPlayLoad = null;
            pending.Receipt.SetResult(ReadRenderedAutoPlayStatus());
        }
        catch (Exception exception)
        {
            renderedAutoPlayLoad = null;
            autoPlayHostError = exception.Message;
            pending.Controller.Stop();
            if (autoPlay is null)
            {
                pending.Controller.Dispose();
            }
            else
            {
                ShowAutoPlayFailure();
            }
            pending.Receipt.SetException(exception);
        }
    }

    private void AbandonRenderedAutoPlayPreparation()
    {
        if (renderedAutoPlayLoad is not { } pending || ReferenceEquals(autoPlay, pending.Controller))
        {
            return;
        }

        renderedAutoPlayLoad = null;
        _ = pending.Preparation.ContinueWith(completed =>
        {
            _ = completed.Exception;
            pending.Controller.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private static bool AllowsPendingRenderedAutoPlayObservation(ControlRequest request)
    {
        return request.Command.Equals("status", StringComparison.OrdinalIgnoreCase) ||
            request.Command.Equals("autoplay", StringComparison.OrdinalIgnoreCase) && string.Equals(request.Name, "status", StringComparison.OrdinalIgnoreCase);
    }

    private static bool AllowsPendingAutoPlayBattleControl(ControlRequest request)
    {
        return AllowsPendingRenderedAutoPlayObservation(request) ||
            request.Command.Equals("autoplay", StringComparison.OrdinalIgnoreCase) && string.Equals(request.Name, "stop", StringComparison.OrdinalIgnoreCase);
    }
}
