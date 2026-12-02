using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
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
                StartRenderedAutoPlay(request);
                break;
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

    private void StartRenderedAutoPlay(ControlRequest request)
    {
        if (autoPlay is not null)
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
        if (snapshotPath is not null)
        {
            RestorePlayerState(AutoPlayCheckpointStore.Load(snapshotPath));
        }
        string output = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.SavePath))!, "autoplay");
        autoPlay = new AutoPlayController(session, () => world ??= CreateWorld(), RestorePlayerState, output, createColdProcess: () => resourceHost!.CreateColdSession(), fullBattlePlaythroughOverride: true)
        {
            PlayMovies = true,
            StrategicCombat = options.StrategicCombat,
            ForwardOnlyDialogue = options.AutoPlayForwardOnlyDialogue,
            StoryGoalHints = options.StrategicCombat ? AutoPlayGoalHints.Load(options.AutoPlayGoalHintsPath) : null,
            RequestedStrategicBattleAtbMode = options.StrategicBattleAtbMode,
            RequestedStrategicBattleSpeedMultiplier = options.StrategicBattleSpeedMultiplier,
            RetainPreparationCheckpoints = options.StrategicCombat,
            StopBeforeBattle = stopBeforeBattle,
            StopBeforeBattleFormation = request.Selection is int formation ? checked((ushort)formation) : null
        };
        renderedAutoPlay = true;
        EnterAchievementToolSession();
        gameMenus!.Close();
        try
        {
            if (snapshotPath is not null)
            {
                autoPlay.StartFromCurrentState(snapshotPath);
            }
            else if (manifest is null)
            {
                autoPlay.Start();
            }
            else
            {
                autoPlay.ResumeFrom(manifest);
            }
        }
        catch (Exception exception)
        {
            autoPlayHostError = exception.Message;
            autoPlay.Stop();
            ShowAutoPlayFailure();
            throw;
        }
    }
}
