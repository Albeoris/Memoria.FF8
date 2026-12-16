using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Events;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayRunState
{
    public List<AutoPlayRecentAction> RecentActions { get; set; } = [];
    public int Version { get; set; } = 1;
    public int Seed { get; set; } = 1;
    public bool? FullBattlePlaythroughOverride { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StrategicCombat { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ForwardOnlyDialogue { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleAtbMode? StrategicBattleAtbMode { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? StrategicBattleSpeedMultiplier { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool StrategicScanSeeded { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HashSet<int>? StrategicCombatActions { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BattleStrategicAutoPlayProgress? StrategicCombatLastEncounter { get; set; }
    public long Steps { get; set; }
    public AutoPlayPlannerState Coverage { get; set; } = new();
    public string? ActiveVisit { get; set; }
    public string? ActiveNavigationKey { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AutoPlayNavigationEventSource? ActiveNavigationSource { get; set; }
    public string? ActiveEvent { get; set; }
    public int ActiveField { get; set; }
    public int? ActiveStory { get; set; }
    public int ActiveObjectId { get; set; } = -1;
    public string? ActiveConditionSignature { get; set; }
    public List<AutoPlayChoiceSelection>? ActiveSelections { get; set; } = [];
    public AutoPlayEventRoute? ActiveTravelRoute { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActiveTravelArrivalVisit { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ActiveTravelForwarded { get; set; }
    public AutoPlayTravelGoal? ActiveTravelGoal { get; set; }
    public int? TravelStory { get; set; }
    public HashSet<AutoPlayJourneyHop> JourneyHops { get; set; } = [];
    public HashSet<AutoPlayTravelGoal> ResumedJourneyGoals { get; set; } = [];
    public bool TravelAfterBalambAdmission { get; set; }
    public string? ActiveBeforeCheckpoint { get; set; }
    public string? ActiveTargetId { get; set; }
    public string? ActiveAbsenceGuardKey { get; set; }
    public string? ActiveAvailabilityFingerprint { get; set; }
    public ScriptedInputMetadata? ActiveObservedInput { get; set; }
    public bool ObserveContactInput { get; set; }
    public bool ObservedControlLoss { get; set; }
    public int SettleFrames { get; set; }
    public long SceneFrames { get; set; }
    public List<string> SceneChoices { get; set; } = [];
    public string? PrimaryContinuation { get; set; }
    public int PrimaryStory { get; set; }
    public int PrimaryFrontier { get; set; }
    public bool PrimaryConditionsChanged { get; set; }
    public List<AutoPlayChoiceSelection>? PrimarySelections { get; set; }
    public string? Snapshot { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SnapshotIndexSha256 { get; set; }
    public string? Error { get; set; }
    public bool ReachedEnding { get; set; }
    public AutoPlayDirectCodeEntryState DirectCodeEntry { get; set; } = new();
    public Dictionary<string, int> ScriptedInputs { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, ScriptedInputMetadata> ScriptedChoiceInputs { get; set; } = new(StringComparer.Ordinal);
    public AutoPlayInputSearch? InputSearch { get; set; }
    public List<AutoPlayInputSearch> InputSearchHistory { get; set; } = [];
    public HashSet<string> InputSearchChoiceKeys { get; set; } = new(StringComparer.Ordinal);
    public int ScriptedInputSteps { get; set; }
    public Dictionary<string, int> DialogueSelections { get; set; } = new(StringComparer.Ordinal);
    public long LastProgressStep { get; set; }
    public int LastProgressScore { get; set; }
    public HashSet<string> ObservedScenes { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> ObservedMessages { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> ConfirmedCutsceneMessages { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, NativePlayerAbsenceReceipt> UnavailabilityGuards { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, AutoPlayWorldAbsenceReceipt> WorldUnavailabilityGuards { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, AutoPlayVisitGuard> VisitGuards { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, AutoPlayNavigationReceipt> NavigationReceipts { get; set; } = new(StringComparer.Ordinal);
    public List<AutoPlayContactInterruption> ContactInterruptions { get; set; } = [];
    public List<AutoPlayWalkRejection> WalkRejections { get; set; } = [];
    public AutoPlayPendingWalkInterruption? PendingWalkInterruption { get; set; }
    public HashSet<string> InspectedVisitsSinceProgress { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> ExhaustedSurveyInspections { get; set; } = new(StringComparer.Ordinal);
    public AutoPlayExhaustedSurveyRequest? PendingExhaustedSurvey { get; set; }
    public string? RefreshTargetVisit { get; set; }
    public AutoPlaySurveyBaseline? SurveyBaseline { get; set; }
    public bool SurveyInvalidationUnknown { get; set; }
    public string? SurveyProgressBeforeInitialization { get; set; }
    public bool ParticipantPolicyDiagnosticOnly { get; set; }
    public string? ParticipantPolicyResumeChoice { get; set; }
}

/// <summary>The graphics host and command line drive this same autonomous, deterministic controller.</summary>
internal sealed partial class AutoPlayController : IDisposable
{
    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static readonly JsonSerializerOptions BeforeSnapshotJsonOptions = new(JsonOptions) { WriteIndented = false };
    private GameSession session;
    private readonly Func<GameWorld> getWorld;
    private readonly Func<GameSession> createColdProcess;
    private readonly Func<GameState, EventEngine.PreparedFieldRestore?, ValueTask> restore;
    internal Action<GameState, EventEngine.PreparedFieldRestore>? AdoptPreparedFieldRestore { get; init; }
    internal bool FieldRestorePending { get; private set; }
    private readonly string outputDirectory;
    private readonly TimeProvider time;
    private readonly AutoPlayIdleDeadline idleDeadline;
    private readonly AutoPlayBattleCallbackDeadline battleCallbackDeadline;
    private readonly AutoPlayPerformanceProfile performance = new();
    private string? latestBundleManifest;
    private AutoPlayRunState run = new() { WorldTravelObservationVersion = CurrentWorldTravelObservationVersion };
    private AutoPlayPlanner planner = new();
    private string? runDirectory;
    private readonly HashSet<GameWorld> watchedWorlds = [];
    private bool advancing;
    internal static readonly TimeSpan MaximumIdleTime = TimeSpan.FromSeconds(10);
    internal bool PlayMovies { get; init; }
    internal bool ForwardOnlyDialogue { get; init; }
    private const string ForwardDialogueCompleted = "A successful dialogue already returned native control.";

    public AutoPlayController(GameSession session, Func<GameWorld> getWorld, Action<GameState> restore, string outputDirectory, TimeProvider? time = null, TimeProvider? deadlineTime = null, Func<GameSession>? createColdProcess = null, bool? fullBattlePlaythroughOverride = null)
    {
        this.session = session;
        requestedBattlePolicy = fullBattlePlaythroughOverride;
        idleDeadline = new(deadlineTime ?? TimeProvider.System, MaximumIdleTime);
        battleCallbackDeadline = new(idleDeadline, MaximumIdleTime);
        this.createColdProcess = createColdProcess ?? (() => GameSession.CreateColdProcess());
        Func<bool> strategicPartyEnabled = () => Running && StrategicCombatEnabled;
        this.getWorld = () =>
        {
            using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("World.Get");
            GameWorld world = getWorld();
            world.ReadStrategicAutoPlayPartyEnabled = strategicPartyEnabled;
            world.Events.AutoPlayCodeEntry = advancing ? request =>
            {
                int answer = AutoPlayDirectCodeEntry.Answer(run.DirectCodeEntry, request);
                ResetIdleDeadline();
                return answer;
            } : null;
            world.Events.AutoPlayTrainRetryPending = advancing && run.DirectCodeEntry.TrainRetryCheckpoint is not null;
            if (advancing && watchedWorlds.Add(world))
            {
                world.Events.OperationCompleted += CheckIdleDeadline;
                world.Events.OperationCompleted += ObserveSurveyOperation;
                world.Events.BeforeNativePartyActionRequest += ObserveParticipantAction;
                world.BeforeFieldAllocation += ObserveSurveySegmentChanges;
                world.BeforeFieldAllocation += ObserveTravelForwarding;
                world.BeforeWorldEntry += ObserveWorldEntry;
            }
            if (advancing)
            {
                ObserveSurveyInitialization(world);
            }
            return world;
        };
        this.restore = async (state, prepared) =>
        {
            if ((StrategicCombatEnabled ? true : requestedBattlePolicy ?? run.FullBattlePlaythroughOverride) is bool fullCombat)
            {
                state = state with { FullBattlePlaythrough = fullCombat ? true : null };
            }
            if (StrategicCombatEnabled)
            {
                state = state with { RandomEncounters = EnableStrategicRandomEncounters(state.RandomEncounters) };
            }
            using IDisposable suspended = idleDeadline.Suspend();
            if (advancing && prepared is null && ReadFieldRestoreSource(state) is JsonElement fieldSource)
            {
                long epoch = captureEpoch;
                FieldRestorePending = true;
                try
                {
                    prepared = await Task.Run(() => EventEngine.PrepareFieldRestore(fieldSource));
                    if (epoch != captureEpoch || !Running)
                    {
                        throw new OperationCanceledException("The automatic field recovery session has closed.");
                    }
                }
                finally
                {
                    FieldRestorePending = false;
                }
            }
            using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Restore");
            GameWorld? current = advancing ? this.getWorld() : null;
            if (advancing && run.SurveyBaseline is not null)
            {
                ObserveSurveySegmentChanges(current!);
            }
            ResetSurveySegment();
            string? boundary = null;
            if (current is not null && current.TryRestoreAutoPlayFieldSnapshot(state, out boundary, prepared))
            {
                performance.Count("Restore.CachedField");
                return;
            }
            performance.Count("Restore.NewHost:" + boundary);
            if (prepared is not null && AdoptPreparedFieldRestore is { } adopt)
            {
                adopt(state, prepared);
            }
            else
            {
                restore(state);
            }
        };
        this.outputDirectory = Path.GetFullPath(outputDirectory);
        this.time = time ?? TimeProvider.System;
        ResetIdleDeadline();
    }

    private JsonElement? ReadFieldRestoreSource(GameState state)
    {
        if (AdoptPreparedFieldRestore is null)
        {
            return null;
        }
        return state.Scene switch
        {
            SceneKind.Field when state.DepartingFieldState is null => state.EventState,
            SceneKind.WorldMap => state.DepartingFieldState ?? state.EventState,
            _ => null
        };
    }

    internal EventEngine.PreparedFieldRestore? PrepareFieldRestore(GameState state) =>
        ReadFieldRestoreSource(state) is JsonElement source ? EventEngine.PrepareFieldRestore(source) : null;

    public bool Running { get; private set; }
    internal void BindSession(GameSession replacement)
    {
        session = replacement;
        watchedWorlds.Clear();
    }
    public bool Paused { get; private set; }
    internal Func<string, string, string>? LocalizeStatus { get; init; }

    private string StatusText(string key, string fallback) => LocalizeStatus?.Invoke("debug.autoplay.status." + key, fallback) ?? fallback;

    private string StatusFormat(string key, string fallback, params object?[] values) => SystemTextCatalog.Format(StatusText(key, fallback), fallback, values);

    public string Status { get; private set; } = "Ready; fixed native cold-process seed 1.";
    public string? Error { get; private set; }
    public string? ReproductionPath { get; private set; }
    public string? ResumeCommand => ReproductionPath is null ? null : $"--auto-play --resume \"{ReproductionPath}\"" +
        (StrategicCombatEnabled ? " --strategic-combat" : string.Empty) +
        (run.ForwardOnlyDialogue ? " --autoplay-forward-only-dialogue" : string.Empty) +
        (CaptureBudgetMiB == DefaultCaptureBudgetMiB ? string.Empty : $" --capture-budget-mib {CaptureBudgetMiB}");
    internal AutoPlayRunState State => run;
    internal string? LatestCheckpoint => latestBundleManifest;
    internal void WritePerformanceProfile() => performance.Write();

    internal void WriteRenderedTerminalPerformanceProfile()
    {
        try
        {
            performance.WriteTerminalReport(destination => ReadFailureCaptureBudget(runDirectory ?? destination, destination));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Console.Error.WriteLine($"Could not write the rendered autoplay performance profile: {exception.Message}");
        }
    }

    public void Start() => Start(captureSessionPrepared: false);

    internal void Start(bool captureSessionPrepared)
    {
        GameSession cold = createColdProcess();
        cold.StartNewGame();
        restore(cold.State, null).GetAwaiter().GetResult();
        StartRun(cold.State, StatusText("starting", "Starting New Game; seed 1."), captureSessionPrepared: captureSessionPrepared);
    }

    public void StartFromCurrentState() => StartFromCurrentState(null);

    internal void StartFromCurrentState(string? snapshotPath, bool captureSessionPrepared = false)
    {
        if (session.State.Scene == SceneKind.Title)
        {
            throw new InvalidOperationException("Automatic exploration from a standalone snapshot requires a live game.");
        }
        StartRun(session.State, StatusText("starting-snapshot", "Starting from the loaded standalone snapshot; fresh exploration coverage."), preserveStrategicStock: true, snapshotPath, captureSessionPrepared);
    }

    internal void PrepareStartCapture(string? snapshotPath)
    {
        BeginCaptureSession(time.GetUtcNow().ToString("yyyyMMdd-HHmmss-fffffff"), standaloneSnapshot: snapshotPath);
    }

    private void StartRun(GameState initial, string status, bool preserveStrategicStock = false, string? snapshotPath = null, bool captureSessionPrepared = false)
    {
        RequireDurableAutoPlayState(initial);
        stopAfterCurrentBattle = false;
        bool? policy = StrategicCombat ? true : requestedBattlePolicy ?? run.FullBattlePlaythroughOverride;
        run = new() { WorldTravelObservationVersion = CurrentWorldTravelObservationVersion, FullBattlePlaythroughOverride = policy, StrategicCombat = StrategicCombat, ForwardOnlyDialogue = ForwardOnlyDialogue, StrategicScanSeeded = StrategicCombat && preserveStrategicStock };
        ConfigureStrategicBattlePacing(run);
        if (policy is bool fullCombat)
        {
            session.SetFullBattlePlaythrough(fullCombat);
            initial = initial with { FullBattlePlaythrough = fullCombat ? true : null };
        }
        if (StrategicCombat)
        {
            RandomEncounterSessionState encounters = EnableStrategicRandomEncounters(initial.RandomEncounters);
            session.SetRandomEncounters(encounters);
            initial = initial with { RandomEncounters = encounters };
        }
        planner = new(run.Coverage, (visit, item) => AutoPlayTraversalPolicy.PhaseOrder(visit.Region, item.Order), ProgressionEntryOrder);
        if (!captureSessionPrepared)
        {
            BeginCaptureSession(time.GetUtcNow().ToString("yyyyMMdd-HHmmss-fffffff"), standaloneSnapshot: snapshotPath);
        }
        if (campaignSource is not null && run.ForwardOnlyDialogue)
        {
            campaignSourceResults = initial.AppliedBattleResultIds.ToArray();
        }
        latestBundleManifest = null;
        captureDirty = false;
        ResetCaptureRoots();
        Running = true;
        Paused = false;
        Error = null;
        ReproductionPath = null;
        Status = status;
        ResetIdleDeadline();
        // This initial standalone also reproduces field allocation failures.
        SaveBundle("start", initial);
    }

    private static RandomEncounterSessionState EnableStrategicRandomEncounters(RandomEncounterSessionState? encounters)
    {
        return encounters is null ? new(true, NativeRandomEncounterState.FromColdProcess(), null) : encounters with { Enabled = true };
    }

    public void Pause()
    {
        if (Paused)
        {
            return;
        }
        Paused = true;
        Status = StatusFormat("paused", "Paused. {0}", Status);
    }

    public void Resume()
    {
        if (Error is null)
        {
            Running = true;
            Paused = false;
            ResetIdleDeadline();
        }
    }

    public void Stop()
    {
        Running = false;
        Paused = false;
        stopAfterCurrentBattle = false;
        Status = StatusFormat("stopped", "Stopped. {0}", Status);
    }

    public void SaveAndStop(AutoPlayStopBoundary boundary = AutoPlayStopBoundary.AfterCurrentBattle)
    {
        if (!pendingAdvance.IsCompleted)
        {
            requestedCaptureStop = boundary;
            return;
        }
        if (Running && TryStopAtNativeCombatDefeat())
        {
            return;
        }
        if (session.HasActiveBattle)
        {
            if (boundary == AutoPlayStopBoundary.AfterCurrentBattle && Running)
            {
                stopAfterCurrentBattle = true;
                Paused = false;
                ResetIdleDeadline();
                Status = StatusText("finishing-battle", "Finishing current battle before saving and stopping.");
                return;
            }
            StopAtLastDurableCheckpoint("The run stopped during a battle.");
            return;
        }
        SaveCompletedStop();
    }

    private void SaveCompletedStop()
    {
        if (waitingForCaptureStop)
        {
            return;
        }
        string manifest = SaveBundle($"stopped-{run.Steps:D10}", CaptureState());
        if (UseBackgroundCapture)
        {
            waitingForCaptureStop = true;
            Status = StatusText("saving-stop", "Saving the final checkpoint before stopping.");
            return;
        }
        ReproductionPath = manifest;
        Stop();
        MaintainCapture();
    }

    private void StopAtLastDurableCheckpoint(string reason)
    {
        ReproductionPath = latestBundleManifest ?? ReproductionPath;
        Status = ReproductionPath is null ? StatusFormat("no-checkpoint", "{0} No durable checkpoint is available.", reason) : StatusFormat("battle-checkpoint", "{0} Resume from the last saved checkpoint before the battle.", reason);
        Stop();
    }

    public void ReplayFailure()
    {
        ResumeFrom(ReproductionPath ?? throw new InvalidOperationException("No failure reproduction has been saved."));
    }

    public void ReportHostFailure(Exception exception)
    {
        if (!Running)
        {
            return;
        }
        Fail(exception);
    }

    internal sealed record PreparedResume(string Manifest, GameState State, EventEngine.PreparedFieldRestore? FieldRestore);

    public void ResumeFrom(string manifest)
    {
        CompleteResume(PrepareResume(manifest));
    }

    // Rendered control prepares a new, unattached controller on a worker; no game-world
    // callbacks or session mutations are allowed before CompleteResume.
    internal PreparedResume PrepareResume(string manifest)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("ResumeAndImport");
        manifest = Path.GetFullPath(manifest);
        string json = AutoPlayCampaignStore.ReadManifest(manifest).Json;
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(json, JsonOptions) ?? throw new InvalidDataException("Empty automatic play manifest.");
        RejectDiagnosticFailureManifest(saved, manifest);
        if (saved.BattleLossRecoveryManifest is { } battleRecoveryManifest)
        {
            if (battleRecoveryManifest != Path.GetFileName(battleRecoveryManifest) || !battleRecoveryManifest.EndsWith(".run.json", StringComparison.Ordinal))
            {
                throw new InvalidDataException("The native combat loss recovery manifest must be local to its terminal snapshot.");
            }
            throw new NotSupportedException($"This terminal snapshot records a native combat defeat. Resume from the saved pending encounter {battleRecoveryManifest}.");
        }
        if (saved.ParticipantPolicyDiagnosticOnly)
        {
            throw new NotSupportedException("This participant-policy bundle preserves a diagnostic callback boundary. Resume the separately saved authentic pre-choice or pre-event return bundle.");
        }
        using JsonDocument document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty(nameof(AutoPlayRunState.ActiveSelections), out _) && saved.ActiveEvent is not null)
        {
            saved.ActiveSelections = null;
        }
        if (!document.RootElement.TryGetProperty(nameof(AutoPlayRunState.ActiveConditionSignature), out _) && saved.ActiveVisit is string activeVisit && saved.ActiveEvent is string activeEvent)
        {
            saved.ActiveConditionSignature = saved.Coverage.Visits.SingleOrDefault(visit => visit.Visit.Key == activeVisit)?.Events.SingleOrDefault(item => item.Event.Id == activeEvent)?.Conditions?.ActiveEntry;
        }
        if (saved.Version != 1 || saved.Seed != 1 || saved.Snapshot is null)
        {
            throw new InvalidDataException("Unsupported automatic play manifest or seed.");
        }
        RecoverWorldTravelObservations(saved);
        saved.StrategicCombat |= StrategicCombat;
        saved.ForwardOnlyDialogue |= ForwardOnlyDialogue;
        ConfigureStrategicBattlePacing(saved);
        foreach (AutoPlayChoiceCoverage choice in saved.Coverage.Choices.Where(choice => choice.SupersededInputDomain is not null))
        {
            HashSet<string> chain = [choice.Key];
            AutoPlayChoiceCoverage current = choice;
            while (current.SupersededInputDomain is string replacement)
            {
                if (!chain.Add(replacement) || saved.Coverage.Choices.SingleOrDefault(candidate => candidate.Key == replacement) is not { } next || !saved.ScriptedChoiceInputs.TryGetValue(replacement, out ScriptedInputMetadata? input) || !input.ObservedQueriesProven)
                {
                    throw new InvalidDataException("A superseded scripted input domain requires its retained observed replacement without a cycle.");
                }
                current = next;
            }
        }
        string directory = Path.GetDirectoryName(manifest)!;
        if (saved.SnapshotIndexSha256 is not null && saved.Snapshot != Path.GetFileName(saved.Snapshot))
        {
            throw new InvalidDataException("A named checkpoint index must be local to its run manifest.");
        }
        using (performance.Measure("Resume.VerifySnapshotBinding"))
        {
            AutoPlayCheckpointStore.VerifyBundleSnapshot(Path.Combine(directory, saved.Snapshot), saved.SnapshotIndexSha256);
        }
        latestBundleManifest = null;
        captureDirty = false;
        ResetCaptureRoots();
        using (performance.Measure("Resume.OpenCaptureSession"))
        {
            BeginCaptureSession(time.GetUtcNow().ToString("yyyyMMdd-HHmmss-fffffff") + "-resume", manifest, json, resume: saved);
        }
        AutoPlayCheckpointStore.Importer? checkpointImporter = null;
        Dictionary<string, string> imported = new(StringComparer.OrdinalIgnoreCase);
        string? ImportCheckpoint(string? checkpoint)
        {
            if (checkpoint is null)
            {
                return null;
            }
            if (campaignStore is { } store && campaignSource is not null)
            {
                return store.RequireLocalName(checkpoint);
            }
            string source = Path.GetFullPath(checkpoint, directory);
            if (imported.TryGetValue(source, out string? existing))
            {
                return existing;
            }
            string filename = NewCaptureName("import-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source))).ToLowerInvariant() + ".json");
            string destination = Path.Combine(runDirectory!, filename);
            checkpointImporter ??= ReadOwnedCaptureConfiguration() is { } owned
                ? new(runDirectory!, owned.Ceiling, ReadOwnedCaptureBudget(runDirectory!, owned))
                : new(runDirectory!);
            checkpointImporter.Import(source, destination);
            imported.Add(source, filename);
            return filename;
        }
        ImportInputSearch(saved, directory, ImportCheckpoint, document.RootElement);
        RetireExhaustedForwardInputChoices(saved, saved.InputSearch is { } inputSearch ? saved.InputSearchHistory.Append(inputSearch) : saved.InputSearchHistory);
        RetireClosedForwardInputChoiceCheckpoints(saved);
        foreach (AutoPlayChoiceCoverage choice in saved.Coverage.Choices)
        {
            foreach (string scope in choice.PolicyCheckpoints.Keys.ToArray())
            {
                AutoPlayPolicyChoiceCheckpoint checkpoint = choice.PolicyCheckpoints[scope];
                choice.PolicyCheckpoints[scope] = checkpoint with { BeforeCheckpoint = ImportCheckpoint(checkpoint.BeforeCheckpoint), ContinuationCheckpoint = ImportCheckpoint(checkpoint.ContinuationCheckpoint) };
                if (checkpoint.BeforeContext is { } policyContext)
                {
                    policyContext.BeforeCheckpoint = ImportCheckpoint(policyContext.BeforeCheckpoint);
                }
            }
            if (choice.Finished)
            {
                choice.BeforeCheckpoint = null;
                choice.ContinuationCheckpoint = null;
                choice.BeforeContext = null;
            }
            else
            {
                choice.BeforeCheckpoint = ImportCheckpoint(choice.BeforeCheckpoint);
                choice.ContinuationCheckpoint = ImportCheckpoint(choice.ContinuationCheckpoint);
                if (choice.BeforeContext is { } beforeContext)
                {
                    beforeContext.BeforeCheckpoint = ImportCheckpoint(beforeContext.BeforeCheckpoint);
                }
            }
        }
        saved.PrimaryContinuation = ImportCheckpoint(saved.PrimaryContinuation);
        saved.ActiveBeforeCheckpoint = ImportCheckpoint(saved.ActiveBeforeCheckpoint);
        ReconcileRestoredTravelVariant(saved);
        saved.DirectCodeEntry.TrainRetryCheckpoint = ImportCheckpoint(saved.DirectCodeEntry.TrainRetryCheckpoint);
        if (saved.DirectCodeEntry.TrainRetryContext is { } directRetryContext)
        {
            directRetryContext.BeforeCheckpoint = ImportCheckpoint(directRetryContext.BeforeCheckpoint);
        }
        if (saved.StrategicCombat && (requestedBattlePolicy == false || FleeRandomEncounters))
        {
            throw new ArgumentException("This strategic combat save requires playing all battles through their native outcomes.");
        }
        saved.FullBattlePlaythroughOverride = saved.StrategicCombat ? true : requestedBattlePolicy ?? saved.FullBattlePlaythroughOverride;
        run.FullBattlePlaythroughOverride = saved.FullBattlePlaythroughOverride;
        GameState restoredState;
        using (performance.Measure("Resume.LoadSelectedState"))
        {
            restoredState = AutoPlayCheckpointStore.Load(Path.Combine(directory, saved.Snapshot), ObserveCheckpointVerification);
        }
        run = saved;
        restoredState = RecoverAdvancedContinuation(restoredState);
        RequireDurableAutoPlayState(restoredState, checkCurrentBattle: false);
        if (!document.RootElement.TryGetProperty(nameof(AutoPlayRunState.SurveyBaseline), out _) && run.ActiveEvent is not null)
        {
            run.SurveyInvalidationUnknown = true;
        }
        return new(manifest, restoredState, PrepareFieldRestore(restoredState));
    }

    internal void CompleteResume(PreparedResume prepared)
    {
        using (performance.Measure("Resume.GameThreadRestore"))
        {
            RecoverNativeTravelArrival(run, prepared.State);
            restore(prepared.State, prepared.FieldRestore).GetAwaiter().GetResult();
        }
        stopAfterCurrentBattle = false;
        run.Error = null;
        run.LastProgressStep = run.Steps;
        foreach (AutoPlayNavigationVisit visit in run.Coverage.NavigationVisits.Where(visit => visit.VisitKey.StartsWith("world:", StringComparison.Ordinal)))
        {
            RefreshWalkingSearchRevision(run, visit.Key, WorldWalkingSearchRevision);
        }
        planner = new(run.Coverage, (visit, item) => AutoPlayTraversalPolicy.PhaseOrder(visit.Region, item.Order), ProgressionEntryOrder);
        Running = true;
        Paused = false;
        Error = null;
        ReproductionPath = prepared.Manifest;
        Status = StatusFormat("resumed", "Resumed at step {0}.", run.Steps);
        ResetIdleDeadline();
        if (campaignSource is not null && run.ForwardOnlyDialogue)
        {
            campaignSourceStep = run.Steps;
            campaignSourceResults = session.State.AppliedBattleResultIds.ToArray();
        }
        SaveBundle("resume-start", session.State);
        MaintainCapture(deferWhileHeadroom: campaignCollectionDeferred);
    }

    /// <summary>Advances the native run within the interactive host work budget.</summary>
    public void Advance(int stepBudget = 256, Action<BattleSession>? advanceBattlePresentation = null, Action<float, float>? advanceMoviePresentation = null, Func<GameWorld, BattleAtbMode, byte, ValueTask>? prepareBattleEntry = null, Func<ValueTask>? yieldFieldWork = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(stepBudget, 1);
        PollBackgroundCapture();
        if (!pendingAdvance.IsCompleted || !Running || Paused || CaptureBackpressure)
        {
            if (!pendingAdvance.IsCompleted || CaptureBackpressure)
            {
                ResetIdleDeadline();
            }
            return;
        }
        pendingAdvance.GetAwaiter().GetResult();
        pendingAdvance = default;
        if (requestedCaptureStop is { } stopBoundary)
        {
            requestedCaptureStop = null;
            SaveAndStop(stopBoundary);
            if (!Running || waitingForCaptureStop)
            {
                return;
            }
        }
        bool waitingForDisplay = false;
        Memoria.AutoPlay.AutoPlayScheduler.Advance(stepBudget, () => Running && !Paused && !waitingForDisplay && !CaptureBackpressure && pendingAdvance.IsCompleted, () =>
        {
            pendingAdvance.GetAwaiter().GetResult();
            pendingAdvance = AdvanceStep();
        });

        async ValueTask AdvanceStep()
        {
            try
            {
                using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Controller.Step");
                advancing = true;
                GameState location = session.State;
                if (TryStopAtNativeCombatDefeat())
                {
                    return;
                }
                CheckIdleDeadline();
                await Tick(advanceBattlePresentation is null ? null : active =>
                {
                    advanceBattlePresentation(active);
                    waitingForDisplay = true;
                }, advanceMoviePresentation is null ? null : (horizontal, vertical) =>
                {
                    advanceMoviePresentation(horizontal, vertical);
                    if (location.MoviePlayback != session.State.MoviePlayback || EnteredLocation(location, session.State))
                    {
                        ResetIdleDeadline();
                        run.LastProgressStep = run.Steps;
                    }
                    if (location is { FieldId: 74, MovieIndex: 30 } && session.State.MoviePlayback is { Completed: true, Skipped: false })
                    {
                        RetainPreparationCheckpoint("after-opening", () => CaptureState());
                    }
                    waitingForDisplay = true;
                }, prepareBattleEntry, yieldFieldWork);
                if (TryStopAtNativeCombatDefeat())
                {
                    run.Steps++;
                    return;
                }
                if (!session.HasActiveBattle && battleRecovery is { } recovery && session.State.AppliedBattleResultIds.Contains(recovery.Occurrence, StringComparer.Ordinal))
                {
                    ReleaseCombatRecovery();
                }
                if (stopAfterCurrentBattle)
                {
                    run.Steps++;
                    if (session.State.NativeGameOver is not null)
                    {
                        StopAtLastDurableCheckpoint("The current battle ended in defeat.");
                    }
                    else if (!session.HasActiveBattle)
                    {
                        SaveCompletedStop();
                    }
                    return;
                }
                await RecoverNativeInputSearchLoss();
                run.Steps++;
                if (Running && EnteredLocation(location, session.State))
                {
                    pendingLocationCheckpoint = true;
                }
                MaintainCapture(deferWhileHeadroom: true);
                int score = ProgressScore(run);
                if (score != run.LastProgressScore)
                {
                    run.LastProgressScore = score;
                    run.LastProgressStep = run.Steps;
                    ResetIdleDeadline();
                }
                else if (Running && run.Steps - run.LastProgressStep > 10000)
                {
                    throw new TimeoutException("No new location, event or choice coverage in 10000 controller steps. A reproducible loop was preserved.");
                }
            }
            catch (AutoPlayWorldAbsenceException exception)
            {
                try
                {
                    await DeferUnavailableWorldEntry(exception.Request, exception.Receipt);
                    run.Steps++;
                }
                catch (Exception failure)
                {
                    Fail(failure);
                }
            }
            catch (AutoPlayParticipantPolicyException exception)
            {
                try
                {
                    await DeferParticipantAction(exception.Request);
                    run.Steps++;
                }
                catch (Exception failure)
                {
                    Fail(failure);
                }
            }
            catch (OperationCanceledException) when (!Running)
            {
                // Disposal or a failed writer can cancel an outstanding recovery read.
            }
            catch (Exception exception)
            {
                Fail(exception);
            }
            finally
            {
                advancing = false;
                foreach (GameWorld watched in watchedWorlds)
                {
                    watched.Events.OperationCompleted -= CheckIdleDeadline;
                    watched.Events.AutoPlayCodeEntry = null;
                    watched.Events.AutoPlayTrainRetryPending = false;
                    watched.Events.OperationCompleted -= ObserveSurveyOperation;
                    watched.Events.BeforeNativePartyActionRequest -= ObserveParticipantAction;
                    watched.BeforeFieldAllocation -= ObserveSurveySegmentChanges;
                    watched.BeforeFieldAllocation -= ObserveTravelForwarding;
                    watched.BeforeWorldEntry -= ObserveWorldEntry;
                }
                watchedWorlds.Clear();
            }
        }
    }

    internal static int CountParticipantDeferrals(AutoPlayRunState state)
    {
        int deferred = 0;
        foreach (var visit in state.Coverage.Visits)
        {
            foreach (var item in visit.Events)
            {
                deferred = checked(deferred + item.ParticipantPolicyDeferrals.Count);
            }
        }
        return deferred;
    }

    internal static int ProgressScore(AutoPlayRunState state)
    {
        int score = state.ObservedScenes.Count + state.ObservedMessages.Count + state.Coverage.Visits.Count + state.Coverage.NavigationVisits.Count + state.Coverage.NavigationRoutes.Count + state.Coverage.NavigationRetirements.Count + state.Coverage.Choices.Count + state.WalkRejections.Count + state.ContactInterruptions.Count;
        foreach (var visit in state.Coverage.Visits)
        {
            foreach (var item in visit.Events)
            {
                if (item.Completed)
                {
                    score++;
                }
                score += item.UnavailableAttempts.Count + item.ParticipantPolicyDeferrals.Count + (item.Conditions?.ConsumedEntries.Count ?? 0);
            }
        }
        foreach (var choice in state.Coverage.Choices)
        {
            score += choice.CompletedOptions.Count;
        }
        return score;
    }

    internal void ResetIdleDeadline()
    {
        idleDeadline.Reset();
    }

    private bool ObserveSceneProgress()
    {
        GameState state = session.State;
        int movie = state.Scene == SceneKind.Movie ? state.MovieIndex : -1;
        return run.ObservedScenes.Add($"{state.Scene}:{state.FieldId}:{ReadStoryWord(state)}:{movie}");
    }

    internal void CheckIdleDeadline()
    {
        if (battleCallbackDeadline.Active && session.HasActiveBattle)
        {
            battleCallbackDeadline.Check(StrategicBattleSpeedMultiplier ?? 1);
            return;
        }
        battleCallbackDeadline.Clear();
        if (Running && ObserveSceneProgress())
        {
            ResetIdleDeadline();
        }
        if (idleDeadline.Expired)
        {
            throw new TimeoutException("Automatic play made no new scene, dialogue, event or branch progress for 10 seconds. Resume from the last location checkpoint.");
        }
    }

    internal GameState CaptureState(GameWorld? currentWorld = null)
    {
        if (!UseBackgroundCapture)
        {
            return CaptureNativeState(currentWorld);
        }
        long start = Stopwatch.GetTimestamp();
        try
        {
            return CaptureNativeState(currentWorld);
        }
        finally
        {
            ObserveSynchronousCapture(start, DiagnosticHostPhase.AutoPlayCaptureState);
        }
    }

    private GameState CaptureNativeState(GameWorld? currentWorld)
    {
        RequireDurableAutoPlayState(session.State);
        using IDisposable suspended = idleDeadline.Suspend();
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Snapshot.Capture");
        GameWorld world = currentWorld ?? getWorld();
        bool preparedField = session.State.Scene is SceneKind.Field or SceneKind.Movie && world.HasCurrentFieldAllocation;
        bool preparedWorld = session.State.Scene == SceneKind.WorldMap && world.WorldScene is not null && world.Events.HasFieldProgram;
        if (world.Field is not null && (preparedField || preparedWorld))
        {
            // These allocations already capture the retained field VM in GameWorld.PrepareSnapshot.
            GameState snapshot;
            using (performance.Measure("Snapshot.Capture.Prepare"))
            {
                snapshot = session.PrepareSnapshot();
            }
            using (performance.Measure("Snapshot.Capture.Publish"))
            {
                session.SetEventState(snapshot.EventState);
            }
            return snapshot;
        }
        if (world.Field is not null)
        {
            if (session.State.Scene == SceneKind.WorldMap || world.HasCurrentFieldAllocation)
            {
                session.SetEventState(world.Events.Capture());
            }
            else
            {
                session.SetDepartingFieldState(world.Events.Capture());
            }
        }
        return session.PrepareSnapshot();
    }

    private async ValueTask Tick(Action<BattleSession>? advanceBattlePresentation, Action<float, float>? advanceMoviePresentation, Func<GameWorld, BattleAtbMode, byte, ValueTask>? prepareBattleEntry, Func<ValueTask>? yieldFieldWork = null)
    {
        GameWorld world;
        bool preparesGalleryGuardian;
        bool preparesItemGuardian;
        bool preparesPrisonGuardian;
        using (idleDeadline.Suspend())
        using (performance.Measure("World.Prepare"))
        {
            world = getWorld();
            if (ShouldObserveWorldSurvey(session.State.Scene, world.Battle?.Outcome))
            {
                ObserveSurveySegmentChanges(world);
            }
            world.EnsureField();
            RetainClassroomPreparationCheckpoint(world);
            bool keepsFinalLoadout = (world.Events.FieldId is 583 or 573 || world.Events.FieldId is >= 556 and <= 596 && run.CastleRecovery is { ForFinalReserves: true }) &&
                CanPrepareCastleFinalMagic(world);
            int? summoningStation = ReadCastleSummoningGuardianStation(world);
            preparesItemGuardian = WantsCastleItemGuardian(world);
            preparesPrisonGuardian = world.Events.FieldId is >= 556 and <= 595 && WantsCastlePrisonGuardian(world, VisitKey());
            bool keepsSummoningLoadout = world.Events.FieldId == 586 && summoningStation == 8 ||
                run.CastleRecovery is { ReturnedInside: true } && summoningStation is not null;
            preparesGalleryGuardian = summoningStation is null && !preparesItemGuardian && !preparesPrisonGuardian && world.Events.FieldId is 557 or 582 && WantsCastleGallery(world) && CastleGalleryPuzzleComplete(world) &&
                !world.HasStrategicCastlePartyKnockouts(1) && !CastleGalleryShouldSwitchParties();
            if (StrategicCombatEnabled && !stopAfterCurrentBattle && !KeepsCellarLoadout && !run.CastleWardTraining && !KeepsCastleWardLoadout && !keepsFinalLoadout && !keepsSummoningLoadout && !preparesGalleryGuardian && !preparesItemGuardian && !preparesPrisonGuardian && run.CastleRecovery is not { ReturnedInside: false } &&
                world.Battle is null && session.State.Scene != SceneKind.Title && world.PrepareStrategicAutoPlayParty(!run.StrategicScanSeeded, run.StrategicCombatActions, CastlePhysicalStatusPreference(world)))
            {
                run.StrategicScanSeeded = true;
            }
        }
        if (!stopAfterCurrentBattle)
        {
            ApplyBattlePolicy(world);
        }
        if (await TryPlayBattle(world, advanceBattlePresentation, prepareBattleEntry))
        {
            return;
        }
        if (stopAfterCurrentBattle)
        {
            return;
        }
        if (TryPrepareCastlePrisonExperience(world) || TryPrepareCastlePrisonLoadout(world) || TryPrepareCastlePrisonBahamut(world) || PrepareCastlePrisonSupportWorldCourse(world) || TryDriveCastlePrisonChocoboForest(world) || TryDriveCastlePrisonSupportCourse(world) || TryPrepareCastlePrisonSupportBattle(world) || TryDriveCastlePrisonOrgan(world))
        {
            return;
        }
        if (StrategicCombatEnabled && TryPrepareCastleCellar(world))
        {
            ResetIdleDeadline();
            return;
        }
        if (StrategicCombatEnabled && PrepareCastleWardTraining(world))
        {
            ResetIdleDeadline();
            return;
        }
        bool preparesSummoningGuardian = world.Events.FieldId == 586 && ReadCastleSummoningGuardianStation(world) == 8 ||
            run.CastleRecovery is { ReturnedInside: true } && ReadCastleSummoningGuardianStation(world) is not null ||
            run.CastleRecovery is { ReturnedInside: false } && StopBeforeBattleFormation == 372 && world.Events.FieldId == 596 &&
            world.ReadAutoPlayFieldProgramHash(586) == CastleSummoningGuardianProgram;
        if (preparesSummoningGuardian && world.Events.CanOpenFieldMenu && world.TryPrepareStrategicChandelierGuardianLoadout())
        {
            ResetIdleDeadline();
            return;
        }
        if (preparesPrisonGuardian && world.Events.CanOpenFieldMenu && world.TryPrepareStrategicPrisonGuardian())
        {
            ResetIdleDeadline();
            return;
        }
        bool restoringCastleParty = world.Events.FieldId == 596 && (run.CastleRecovery is { ReturnedInside: false, FromFinalAntechamber: true } ||
            run.CastleWardLoadoutPrepared && KeepsCastleWardLoadout || run.CastleRecovery is { ReturnedInside: false } && WantsCastleGallery(world));
        bool maintainsCastleParty = restoringCastleParty || world.Events.FieldId is >= 556 and <= 595 && run.CastleRecovery is { FromFinalAntechamber: true } &&
            session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Magic) == false;
        bool preparesFinalMagic = world.Events.FieldId == 583 && CanPrepareCastleFinalMagic(world);
        bool preparesFinalReserves = restoringCastleParty && !preparesSummoningGuardian && (run.CastleRecovery is { ForFinalReserves: true } || WantsCastleGallery(world));
        if ((preparesFinalMagic || preparesFinalReserves || preparesGalleryGuardian) && world.Events.CanOpenFieldMenu &&
            world.TryPrepareStrategicFinalMagic(includeReserves: preparesFinalMagic || preparesFinalReserves))
        {
            ResetIdleDeadline();
            return;
        }
        // NG-082: Recover before entering the fight where a party wipe also endangers the captive.
        bool approachingAdel = world.Events.FieldId is 352 or 369 or 348 or 349 && ReadStoryWord(session.State) == 3860;
        bool preparingPrisonEntry = preparesPrisonGuardian && world.Events.FieldId == 572;
        if (run.CastlePrisonMedicinePrepared && preparesPrisonGuardian && world.Events.FieldId is 568 or 572 && world.TryTransferStrategicPrisonBattleMagic(afterTraining: true))
        {
            ResetIdleDeadline();
            return;
        }
        if (StrategicCombatEnabled && (world.TryApplyStrategicFieldRecovery(preparingPrisonEntry ? 100 : approachingAdel || restoringCastleParty || preparesFinalMagic || preparesGalleryGuardian || preparesSummoningGuardian || preparesItemGuardian ? 96 : world.Events.FieldId == 596 && WantsCastleResurrection(world, VisitKey()) ? 90 : 50,
                restoreCombatReadiness: maintainsCastleParty || preparesFinalMagic || preparesGalleryGuardian || preparesSummoningGuardian || preparesItemGuardian || preparingPrisonEntry,
                includeFinalReserves: preparesFinalReserves || preparesSummoningGuardian && world.Events.FieldId == 596 || preparesFinalMagic || preparesGalleryGuardian) || world.TryTransferStrategicRecoveryMagic()))
        {
            ResetIdleDeadline();
            return;
        }
        if (TryDeclineCardGame(world))
        {
            return;
        }
        AutoPlayDirectCodeEntryState direct = run.DirectCodeEntry;
        if (session.State.NativeGameOver is not null && direct.TrainRetryCheckpoint is not null)
        {
            direct.TrainNativeLosses++;
            throw new NotSupportedException("Automatic train traversal reached a native loss; the unchanged checkpoint will not be retried indefinitely.");
        }
        int trainCodeCount = session.State.FieldId == 902 ? 3 : 5;
        bool trainField = session.State.Scene == SceneKind.Field && session.State.FieldId is 902 or 903;
        if (trainField && direct.TrainRetryCheckpoint is not null && world.Events.EventMemory.Read(1038, 1).RequireExact() == trainCodeCount)
        {
            direct.TrainCodeSequencesCompleted++;
            direct.TrainRetryCheckpoint = null;
            direct.TrainRetryContext = null;
            direct.TrainRetrySelections = null;
        }
        if (trainField && !world.Events.IsUserControlEnabled && direct.TrainRetryCheckpoint is null && world.Events.EventMemory.Read(1038, 1).RequireExact() < trainCodeCount)
        {
            direct.TrainRetryCheckpoint = NewCaptureName($"direct-train-before-{run.Steps:D10}.json");
            direct.TrainRetryContext = CaptureInputSearchContext();
            direct.TrainRetrySelections = run.ActiveSelections?.ToList();
            SaveGame(Path.Combine(runDirectory!, direct.TrainRetryCheckpoint), CaptureState());
            world.Events.AutoPlayTrainRetryPending = true;
        }
        if (await RecoverNativeInputSearchLoss())
        {
            return;
        }
        if (world.Events.LastFault is { } directEntryFault)
        {
            throw new EventScriptException(directEntryFault.Message);
        }
        if (world.Events.TryApplyAutoPlayDirectCodeEntry())
        {
            return;
        }
        if ((world.Events.HasDirectAutoPlayCodeScene && !world.Events.IsUserControlEnabled || session.State.FieldId == 75 && direct.TrainRetryCheckpoint is not null) && world.CurrentDialogue?.CanConfirm != true)
        {
            if (ObserveSceneProgress())
            {
                ResetIdleDeadline();
            }
            int directField = session.State.FieldId;
            void ObservePatrolWait(ScriptCommand command)
            {
                if (command is { FieldId: 903, Name: "WAIT" } && command.Arguments.Count == 1 && (command.ObjectId, command.ScriptId, command.Operation, command.Arguments[0]) is (3, 28, 471, 360) or (4, 34, 588, 660))
                {
                    ResetIdleDeadline();
                }
            }
            if (directField == 903)
            {
                world.Events.CommandExecuted += ObservePatrolWait;
            }
            try
            {
                for (int callback = 0; callback < 256 && session.State.Scene == SceneKind.Field && session.State.FieldId == directField && (directField == 75 || !world.Events.IsUserControlEnabled) && world.CurrentDialogue?.CanConfirm != true && session.State.NativeGameOver is null; callback++)
                {
                    AdvanceInputFrame(world);
                    if (world.Events.LastFault is { } directStepFault)
                    {
                        throw new EventScriptException(directStepFault.Message);
                    }
                }
            }
            finally
            {
                if (directField == 903)
                {
                    world.Events.CommandExecuted -= ObservePatrolWait;
                }
            }
            return;
        }
        ObserveSurveyInitialization(world);
        if (run.ParticipantPolicyResumeChoice is string policyChoice)
        {
            ResumeParticipantChoice(policyChoice);
            return;
        }
        if (!world.Events.IsUserControlEnabled && run.ActiveEvent is not null)
        {
            run.ObservedControlLoss = true;
        }
        bool observedProgress = ObserveSceneProgress();
        if (world.CurrentDialogue is { } observed)
        {
            observedProgress |= run.ObservedMessages.Add($"{VisitKey()}:{observed.ObjectId}:{observed.ScriptId}:{observed.Operation}:{observed.MessageId}");
        }
        if (observedProgress)
        {
            ResetIdleDeadline();
        }
        if (world.Events.LastFault is { } fault)
        {
            throw new EventScriptException(fault.Message);
        }
        if (session.State.FieldId == 76 && IsEnding(session.State))
        {
            run.ReachedEnding = true;
            string manifest = SaveBundle($"ending-{run.Steps:D10}", CaptureState());
            if (UseBackgroundCapture)
            {
                waitingForCaptureStop = true;
                Status = StatusText("saving-ending", "Saving the ending checkpoint.");
                return;
            }
            ReproductionPath = manifest;
            Running = false;
            Status = StatusText("ending", "Ending reached. Inspect coverage for conditional or unreachable events.");
            return;
        }
        int deferred = CountParticipantDeferrals(run);
        string location = session.State.World is { } overworld && session.State.Scene == SceneKind.WorldMap
            ? StatusFormat("world", "world:{0} ({1}, {2}) · frame {3}", session.State.Variables.GetValueOrDefault(256), overworld.X, overworld.Z, overworld.Frame)
            : StatusFormat("field", "{0}:{1} · frame {2}", session.State.FieldId, session.State.FieldName, world.Events.Frame);
        Status = deferred == 0
            ? StatusFormat("progress", "{0} · {1} visits · {2} steps", location, run.Coverage.Visits.Count, run.Steps)
            : StatusFormat("progress-deferred", "{0} · {1} visits · {2} steps · {3} deferred", location, run.Coverage.Visits.Count, run.Steps, deferred);
        if (world.PendingEntityName is not null)
        {
            Apply(new(PlayerActionKind.EnterName));
            return;
        }
        if (session.State.Scene == SceneKind.Movie && ((!PlayMovies && !InteractiveFieldMovies.RequiresPlayerInput(session.State)) || world.CurrentDialogue is not { CanConfirm: true } movieDialogue || !world.Events.CanReceiveDialogueInput(movieDialogue)))
        {
            run.SettleFrames = 0;
            if (TryDriveCurrentLadderInput(world, advanceMoviePresentation))
            {
                return;
            }
            if (TryDriveAirborneRescueMovie(advanceMoviePresentation))
            {
                return;
            }
            // NG-020: the bridge collapse checks Squall's position after the controllable movie.
            if (InteractiveFieldMovies.IsPrisonBridgeCollapse(session.State))
            {
                var axes = world.Events.AutoPlayMovementAxes(new(-1, 0));
                bool canMove = world.Events.CanAcceptMovementInput;
                if (advanceMoviePresentation is not null)
                {
                    advanceMoviePresentation(canMove ? axes.X : 0, canMove ? axes.Y : 0);
                }
                else
                {
                    Apply(canMove ? new(PlayerActionKind.Move, Horizontal: axes.X, Vertical: axes.Y, Frames: 120) : new(PlayerActionKind.Wait));
                }
            }
            else if (advanceMoviePresentation is not null)
            {
                advanceMoviePresentation(0, 0);
            }
            else if (PlayMovies)
            {
                Apply(new(PlayerActionKind.Wait, Frames: 600));
            }
            else
            {
                Apply(new(PlayerActionKind.SkipMovie));
            }
            return;
        }
        if (world.Events.Scene.NativeTutorial is not null || world.Events.Scene.NativeMenuTutorial is not null)
        {
            run.SettleFrames = 0;
            Apply(new(world.Tutorial is null ? PlayerActionKind.Cancel : PlayerActionKind.Confirm, Frames: 300));
            return;
        }
        if (world.CurrentDialogue is { CanConfirm: true } dialogue)
        {
            run.ActiveObservedInput = null;
            run.ObserveContactInput = false;
            run.SettleFrames = 0;
            if (session.State.Scene == SceneKind.Field && !world.Events.CanReceiveDialogueInput(dialogue))
            {
                AdvanceInputFrame(world);
                return;
            }
            await HandleDialogue(dialogue);
            return;
        }
        if (session.State.Scene == SceneKind.Field && world.Events.HasConfirmableAutomaticDialogue)
        {
            if (PrepareScriptedInput(true) && world.Events.HasConfirmableAutomaticDialogue && world.CurrentDialogue?.FirstChoice is null)
            {
                ushort confirm = (session.State.InputConfiguration ?? throw new NotSupportedException("Automatic message confirmation requires its saved input mapping.")).RawForMappedPulse(64);
                try
                {
                    Apply(new(PlayerActionKind.FieldButtons, confirm));
                    AdvanceInputFrame(world);
                }
                finally
                {
                    if (session.State.FieldButtonInput is { } sampler)
                    {
                        session.SetFieldButtonInput(sampler with { PhysicalHeld = 0 });
                    }
                }
            }
            run.SettleFrames = 0;
            return;
        }
        if (world.Events.PartyMenu is not null)
        {
            run.SettleFrames = 0;
            Apply(PlanCastlePrisonSupportParty(world.Events.PartyMenu) ?? GameWorld.PlanAutoPlayPartyInput(world.Events.PartyMenu));
            return;
        }
        if (session.State.Scene == SceneKind.WorldMap)
        {
            await ExploreWorld(world);
            return;
        }
        if (world.Events.PlayerActor is null && run.ActiveField != session.State.FieldId && await TryBacktrackNativeUnavailable(world))
        {
            return;
        }
        if (!world.Events.IsUserControlEnabled && session.State.FieldButtonInput is { PhysicalHeld: 0 } buttons && (buttons.PendingPulse != 0 || buttons.RawHeld != 0))
        {
            AdvanceInputFrame(world);
            return;
        }
        if (TryDriveAirborneRescueInput(world))
        {
            return;
        }
        if (TryDriveRubyDragonDuel(world))
        {
            return;
        }
        if (TryDriveEstharStationReunion(world))
        {
            return;
        }
        if (TryWaitForEstharCountdown(world))
        {
            return;
        }
        if (TryWaitForLunarCorridor(world))
        {
            return;
        }
        if (TryDriveLunarRescue(world))
        {
            return;
        }
        if (TryDriveCurrentLadderInput(world))
        {
            return;
        }
        if (TryDriveMissileBaseInput(world))
        {
            return;
        }
        if (TryDriveStrategicStarterPanel(world))
        {
            return;
        }
        if (run.ActiveObservedInput is { Masks.Count: > 0 } observedInput && run.ActiveField == session.State.FieldId)
        {
            run.ActiveObservedInput = null;
            run.ObserveContactInput = false;
            if (observedInput.ObservedQueriesProven)
            {
                await DriveScriptedInput(observedInput, world.Events.IsUserControlEnabled);
            }
            else
            {
                await DriveWhenQueried(observedInput, world.Events.IsUserControlEnabled, run.ActiveObjectId >= 0 ? run.ActiveObjectId : null);
            }
            return;
        }
        if (world.Events.IsUserControlEnabled && run.ActiveField == session.State.FieldId && world.Events.HasPendingAutoPlayInteraction(run.ActiveObjectId) && world.Events.DiscoverScriptedInput(run.ActiveObjectId) is { Masks.Count: > 0 } controlledInput)
        {
            await DriveWhenQueried(controlledInput, true, run.ActiveObjectId);
            return;
        }
        if (!world.Events.IsUserControlEnabled && world.Events.DiscoverScriptedInput() is { Masks.Count: > 0 } input)
        {
            await DriveWhenQueried(input, false, null);
            return;
        }
        bool fadeBlocksMovement = world.Events.FieldFade?.Physical.Mode == 4;
        bool physicalMovement = world.Events.PlayerActor is { NativeScriptMovement: { Active: true, Suspended: false } } or { NativeJump.Active: true } or { NativeLadder.Active: true } or { NativeLadderMode3.Active: true };
        bool awaitingHeldContact = run.ObserveContactInput && !run.ObservedControlLoss && run.ActiveEvent is not null && run.ActiveField == session.State.FieldId && world.Events.HasAutoPlayHeldContact(run.ActiveObjectId);
        bool awaitingTalkAnimation = run.ActiveEvent is not null && run.ActiveField == session.State.FieldId && world.Events.HasAutoPlayTalkAnimationPending(run.ActiveObjectId);
        if (world.NextTrigger.Kind != PlayerTriggerKind.Playable || !world.Events.IsUserControlEnabled || fadeBlocksMovement || physicalMovement || awaitingHeldContact || awaitingTalkAnimation || !run.ObservedControlLoss && run.ActiveField == session.State.FieldId && world.Events.HasPendingAutoPlayInteraction(run.ActiveObjectId) || run.PendingWalkInterruption is { } interrupted && interrupted.Source.FieldId == session.State.FieldId && world.Events.HasPendingAutoPlayInteraction(interrupted.Guard.ObjectId))
        {
            run.SettleFrames = 0;
            if (run.SceneFrames > 180000)
            {
                throw new TimeoutException("No control-return boundary within 180000 simulation frames. Inspect the saved wait/input contract.");
            }
            run.SceneFrames += Apply(new(PlayerActionKind.Wait, Frames: fadeBlocksMovement || physicalMovement || awaitingHeldContact || awaitingTalkAnimation ? 1 : 300, WaitWhilePlayable: true)).FramesAdvanced;
            return;
        }
        if (run.SettleFrames < 4)
        {
            Apply(new(PlayerActionKind.Wait));
            run.SettleFrames++;
            return;
        }
        await YieldFieldWork(yieldFieldWork);
        run.SceneFrames = 0;
        run.ScriptedInputSteps = 0;
        FinishWalkInterruption(world);
        if (TryContinueRequiredPurchaseSalary(world))
        {
            return;
        }
        string visit = VisitKey();
        string currentNavigation = CurrentNavigationKey(world, visit);
        // Preserve the executed source observation before a same-component
        // return replaces its conditions with the newly observed predicates.
        bool recordedLocalReturn = run.ActiveVisit == visit && run.ActiveEvent is not null && run.ActiveNavigationKey == currentNavigation;
        if (recordedLocalReturn)
        {
            RecordActiveControlReturn();
            // A new return route can make the field require a stateful navigation key.
            if (run.NavigationReceipts[currentNavigation].StateFingerprint is null && UsesStatefulNavigation(world.Events.FieldId))
            {
                currentNavigation = CurrentNavigationKey(world, visit);
            }
        }
        IReadOnlyList<AutoPlayTarget> targets = world.DiscoverAutoPlayTargets();
        if (run.ContactInterruptions.Count != 0)
        {
            targets = FilterInterruptedContactTargets(world, visit, currentNavigation, targets);
        }
        IReadOnlySet<int>? avoidedLines = FindAvoidedWalkLines(world, visit, currentNavigation);
        targets = FilterRejectedWalkTargets(world, visit, currentNavigation, targets, avoidedLines);
        targets = FilterRepeatedWalkApproaches(world, currentNavigation, targets);
        planner.Observe(new(visit, world.AutoPlayRegion), targets.GroupBy(target => target.CoverageId).Select(group =>
        {
            AutoPlayTarget target = group.First();
            return new AutoPlayEvent(target.CoverageId, target.Kind == AutoPlayTargetKind.Gateway || target.DestinationField is not null ? AutoPlayEventKind.Transition : AutoPlayEventKind.Interaction, ChangesStory: target.ChangesStory, Order: target.Order, ConditionSignature: world.ReadAutoPlayConditions(target.CoverageId, target.ObjectId).Fingerprint, Variants: group.Select(variant => variant.Id).Order(StringComparer.Ordinal).ToArray());
        }).ToArray());
        string navigation = ObserveNavigation(world, visit);
        RefreshUnavailable(world);
        RefreshParticipantPolicies(world);
        InspectSurveyVisit(navigation);
        RefreshWalkingSearchRevision(run, navigation);
        if (await FinishChoices(recordedLocalReturn))
        {
            return;
        }
        AutoPlayTravelGoal? preferredGoal = run.ActiveTravelGoal;
        if (run.ActiveVisit is not null && run.ActiveEvent is not null)
        {
            if (!recordedLocalReturn)
            {
                RecordActiveControlReturn();
            }
            run.ActiveVisit = null;
            run.ActiveNavigationKey = null;
            run.ActiveNavigationSource = null;
            run.ActiveEvent = null;
            run.ActiveStory = null;
            run.ActiveObservedInput = null;
            run.ObserveContactInput = false;
            run.ActiveTravelRoute = null;
            run.ActiveBeforeCheckpoint = null;
            run.ActiveTargetId = null;
            run.ActiveAbsenceGuardKey = null;
            run.ActiveAvailabilityFingerprint = null;
        }
        SaveLocationEntry();
        if (visit == "735:388" && TryWalkNativePositionGate(world))
        {
            return;
        }
        AutoPlayVisitGuard? currentVisitGuard = world.CaptureAutoPlayVisitGuard(targets);
        if (currentVisitGuard is { } guard)
        {
            navigationGuardsChanged |= !run.VisitGuards.TryGetValue(navigation, out AutoPlayVisitGuard? previousGuard) || guard.Fingerprint != previousGuard.Fingerprint || !guard.Reads.SequenceEqual(previousGuard.Reads);
            run.VisitGuards[navigation] = guard;
            SeedExhaustedSurveyInspection(run, navigation, guard);
        }
        var (resumedWalk, skippedWalkVariant) = ResumeInterruptedWalk(world, navigation, targets);
        Func<AutoPlayPlanStep, bool>? canTravel = TravelAdmission(navigation);
        AutoPlayPlanStep? next = resumedWalk?.Plan;
        if (RagnarokGoal(world) is > 0 and int ragnarokGoal)
        {
            if (RagnarokTravel(world, ragnarokGoal) is string nativePassage)
            {
                AutoPlayEventCoverage? passage = run.Coverage.Visits.Single(item => item.Visit.Key == visit).Events.FirstOrDefault(item => item.Event.Id == nativePassage && item.Available && !item.Unavailable && item.BlockedReason is null);
                if (passage is not null && next?.Event.Id != nativePassage)
                {
                    next = new(visit, passage.Event, false);
                    resumedWalk = null;
                }
            }
            else if (world.Events.FieldId == ragnarokGoal && TryApproachPropagator(world, ragnarokGoal))
            {
                return;
            }
        }
        int timberPhase = (visit.EndsWith(":270", StringComparison.Ordinal) || visit.EndsWith(":285", StringComparison.Ordinal)) && world.Events.EventMemory.Read(528, 2).Values is [int phase] ? phase : 0;
        int sewerRoute = visit.EndsWith(":388", StringComparison.Ordinal) && world.Events.EventMemory.Read(340, 1).Values is [int nativeSewerRoute] ? nativeSewerRoute : -1;
        bool CanApproach(string eventId)
        {
            return AvailableProgressionPassage(visit, eventId) is not null && targets.Any(target => target.CoverageId == eventId && run.NavigationReceipts[navigation].ReachableTriangles.Contains(target.ApproachTriangle ?? target.Triangle));
        }
        AutoPlayAuthoredWalkRetry? ReadAuthoredRetry(string eventId)
        {
            AutoPlayEventCoverage? item = run.Coverage.Visits.Single(coverage => coverage.Visit.Key == visit).Events.FirstOrDefault(item => item.Event.Id == eventId);
            if (item is null)
            {
                return null;
            }
            string? ReadCondition(AutoPlayTarget target) => world.ReadAutoPlayConditions(target.CoverageId, target.ObjectId).Fingerprint;
            AutoPlayAuthoredWalkRetry? retry = ReadAuthoredWalkRetry(run, visit, navigation, currentVisitGuard, item, targets, skippedWalkVariant, ReadCondition);
            int? castleContactDestination = run.CastleWardTraining && world.Events.Scene.PreviousFieldWord84 == 571 && eventId is "569:line:11" or "569:line-action:11" ? 596 : null;
            int? savedLanding = session.State.FieldArrival is { Triangle: >= 0 } arrival && arrival.FieldId == world.Events.FieldId ? arrival.Triangle : null;
            bool lowerCastleExit = world.Events.Scene.PreviousFieldWord84 == 571 && world.Events.PlayerActor is { Z: -3 } && IsCastleTrainingExitContact(world, eventId);
            return retry ?? (AutoPlayPlanner.IsSoftWalkingBlock(item) && (lowerCastleExit || item.Event.Id.Contains(":gateway:", StringComparison.Ordinal))
                ? ReadGatewayLandingRetry(run, visit, navigation, currentVisitGuard, world.ReadAutoPlayGatewayLanding(), item, targets, ReadCondition, authoredContact: lowerCastleExit) : null) ??
                (WantsCastleResurrection(world, visit) && world.Events.PlayerActor is { } player
                ? ReadObservedGatewayRetry(run, visit, navigation, currentVisitGuard, savedLanding ?? player.WalkmeshTriangle, item, targets, ReadCondition, castleContactDestination) : null);
        }
        bool CanApproachAuthored(string eventId) => CanApproach(eventId) || ReadAuthoredRetry(eventId) is not null;

        if (TryEarnRequiredPurchase(world, visit, targets, out AutoPlayPlanStep? purchaseStep))
        {
            return;
        }
        next = purchaseStep ?? next;

        string? sewerPassage = sewerRoute < 0 ? null : AutoPlayTraversalPolicy.DelingSewerPassage(visit, sewerRoute, CanApproachAuthored);
        string? prisonPassage = AutoPlayTraversalPolicy.PrisonReunionPassage(visit, CanApproachAuthored);
        string? openingPassage = null;
        if (StrategicCombatEnabled)
        {
            bool quistisPresent = IsQuistisInOpeningParty();
            openingPassage = AutoPlayTraversalPolicy.GardenOpeningPassage(visit, quistisPresent, CanApproachAuthored);
            if (openingPassage is null && AutoPlayTraversalPolicy.WantsFireCavernEntrance(ReadStoryWord(session.State), quistisPresent))
            {
                openingPassage = AutoPlayTraversalPolicy.FireCavernExamPassage(world.Events.FieldId, ReadStoryWord(session.State), world.Events.ExamTimer, targets, CanApproachAuthored);
            }
        }
        string? forwardPassage = run.ForwardOnlyDialogue && visit is "736:223" or "717:223" or "893:255" or "892:255" ? AutoPlayTraversalPolicy.ForwardStoryPassage(visit, world.ReadAutoPlayFieldProgramHash(world.Events.FieldId), ReadForwardTrainPhase(world), CanApproachAuthored) : null;
        string? castlePassage = CastlePreparationPassage(world, visit, targets, CanApproachAuthored);
        string? departure = openingPassage ?? forwardPassage ?? castlePassage ?? AutoPlayTraversalPolicy.GardenExamPassage(visit, world.Events.PlayerActor?.Y) ?? AutoPlayTraversalPolicy.BalambStationPassage(visit) ?? AutoPlayTraversalPolicy.OrphanageDeparturePassage(visit) ?? AutoPlayTraversalPolicy.TimberBroadcastPassage(visit, timberPhase) ?? AutoPlayTraversalPolicy.GalbadiaGardenPassage(visit, session.State.Economy is { Gil: >= 3000 }) ?? AutoPlayTraversalPolicy.CarawayTourPassage(visit) ?? AutoPlayTraversalPolicy.DelingRescuePassage(visit) ?? sewerPassage ?? prisonPassage;
        AutoPlayPlanStep? progressionPassage = purchaseStep ?? StrategicStarterDeskPassage(visit, world) ?? AvailableProgressionPassage(visit, departure);
        AutoPlayAuthoredWalkRetry? authoredRetry = null;
        if (progressionPassage is null && departure is not null && next?.Event.Id != departure && ReadAuthoredRetry(departure) is { } retry)
        {
            authoredRetry = retry;
            AutoPlayEventCoverage item = run.Coverage.Visits.Single(coverage => coverage.Visit.Key == visit).Events.Single(item => item.Event.Id == departure);
            progressionPassage = new(visit, item.Event, false);
        }
        if (progressionPassage is not null && next?.Event.Id != progressionPassage.Event.Id)
        {
            next = progressionPassage;
            resumedWalk = null;
        }
        if (next is null)
        {
            string? ReadVisitFingerprint(AutoPlayVisitGuard guard) => world.ReadAutoPlayFieldProgramHash(guard.FieldId) == guard.ProgramHash ? world.Events.ReadPersistentSurveyFingerprint(guard.Reads) : null;
            var storyGoalPreference = CreateStoryGoalPreference(world, visit, navigation, targets, skippedWalkVariant, ReadVisitFingerprint);
            var gatewayOrder = world.Events.PlayerActor is { } walker ? OrderOrdinaryGatewayFrontiers(targets, run.Coverage.Visits.Select(item => item.Visit.Key), ReadStoryWord(session.State), new(walker.X, walker.Y, walker.Z)) : null;
            next = PlanRequiredReloadChoice(world, visit, navigation, targets, CanApproach, canTravel, discover: false) ??
                PlanDeclinedChoice(world, visit, navigation, CanApproach, canTravel, ReadVisitFingerprint, phaseChoice: true) ??
                PlanWithExhaustedSurvey(run, planner, navigation, candidate => NeedsVisitRefresh(world, candidate), vertex => IsNavigationResourceCurrent(world, vertex), ReadVisitFingerprint, canTravel, preferredGoal, storyGoalPreference, gatewayOrder) ??
                PlanDeclinedChoice(world, visit, navigation, CanApproach, canTravel, ReadVisitFingerprint, phaseChoice: false) ??
                PlanRequiredReloadChoice(world, visit, navigation, targets, CanApproach, canTravel, discover: true);
        }
        if (resumedWalk is null && session.State.WorldEntryMemory?.StoryWord == 894)
        {
            int keys = session.State.EventMemory.Read(343, 1).RequireExact() & 0x70;
            AutoPlayEventCoverage? route = run.Coverage.Visits.Single(item => item.Visit.Key == visit).Events.FirstOrDefault(item => item.Available && !item.Unavailable && item.BlockedReason is null && AutoPlayTraversalPolicy.GalbadiaKeyRouteOrder(keys, item.Event.Id) < 0 && (item.Event.Kind == AutoPlayEventKind.Transition || !item.Completed));
            if (route is not null && next?.Event.Id != route.Event.Id)
            {
                next = new(visit, route.Event, false);
            }
        }
        if (next is null)
        {
            run.ActiveTravelGoal = null;
            WaitForNativeFrontier();
            return;
        }
        await YieldFieldWork(yieldFieldWork);
        RecordRecentAction($"Plan {next.Event.Id}: destination={next.Route?.DestinationVisitKey}; refresh={next.RefreshVisitKey}");
        AutoPlayEventCoverage currentEvent = run.Coverage.Visits.Single(item => item.Visit.Key == visit).Events.Single(item => item.Event.Id == next.Event.Id);
        IReadOnlyList<AutoPlayTarget> plannedTargets = targets;
        AutoPlayAuthoredWalkRetry? awaitingGatewayRetry = null;
        if (authoredRetry is not null && ReferenceEquals(next, progressionPassage))
        {
            plannedTargets = authoredRetry.Approaches;
            if (authoredRetry.AwaitNativeOutcome)
            {
                awaitingGatewayRetry = authoredRetry;
            }
            else
            {
                RememberAuthoredWalkRetry(run, authoredRetry);
            }
            RecordRecentAction($"Reinspect authored contact {next.Event.Id}");
        }
        AutoPlayTarget[] variants = OrderAutoPlayWalkingVariants(plannedTargets.Where(item => item.CoverageId == next.Event.Id && item.Id != skippedWalkVariant && !currentEvent.UnavailableVariants.Contains(item.Id) && !currentEvent.PolicyDeferredVariants.Contains(item.Id)), resumedWalk?.Source.Target.Id ?? next.Route?.TargetId);
        AutoPlayTarget target = variants.FirstOrDefault() ?? throw new InvalidDataException("Planned event is no longer available in the current field.");
        Func<ValueTask>? yieldApproach = yieldFieldWork is null ? null : () => YieldFieldWork(yieldFieldWork);
        int variantAttempt = 0;
        string BeforeVariant()
        {
            BeginSurveySegment(world);
            return StageAttempt($"event-{run.Steps:D10}-attempt-{++variantAttempt}.json", CaptureState());
        }
        void ActivateTarget(AutoPlayTarget selected, string checkpoint, AutoPlayContactSource source)
        {
            planner.BeginEvent(visit, selected.CoverageId);
            run.ActiveVisit = visit;
            run.ActiveNavigationKey = navigation;
            run.ActiveNavigationSource = new(navigation, selected.CoverageId, source.ConditionSignature, selected.Id);
            run.ActiveEvent = selected.CoverageId;
            run.ActiveField = source.FieldId;
            run.ActiveStory = source.Story;
            run.ActiveObjectId = selected.ObjectId;
            run.ActiveConditionSignature = source.ConditionSignature;
            run.ActiveSelections = [];
            run.ActiveTravelRoute = next is { IsNavigationProbe: true, Route.Selections.Count: > 0 } ? null : TravelRouteForTarget(next.Route, selected.Id);
            run.ActiveTravelArrivalVisit = null;
            run.ActiveTravelForwarded = false;
            run.ActiveTravelGoal = next.Goal;
            run.ActiveBeforeCheckpoint = checkpoint;
            run.ActiveTargetId = selected.Id;
            run.ActiveAbsenceGuardKey = null;
            run.ActiveAvailabilityFingerprint = source.AvailabilityFingerprint;
            run.ActiveObservedInput = null;
            run.ObserveContactInput = selected.Kind != AutoPlayTargetKind.Talk;
            run.ObservedControlLoss = false;
            run.SettleFrames = 0;
        }
        if (target.Kind == AutoPlayTargetKind.Talk)
        {
            bool accepted = false;
            bool skippedInterruptedVariant = false;
            void PauseTalkWalk(AutoPlayWalkAttempt attempt, AutoPlayWalkResult walk)
            {
                if (BattleOwnsFieldInput(world))
                {
                    interruptedWalk = new(next, attempt.Source, attempt.Position, 0, ResumeWithoutMovement: true);
                    return;
                }
                BeginWalkInterruption(attempt, walk);
                RecordWalkApproachInterruption(world, attempt.Source, walk);
                if (walk.GatewayIndex is int gateway)
                {
                    RecordContactInterruption(world, attempt.Source, gateway);
                }
                Apply(new(PlayerActionKind.Wait));
            }
            bool Interact(AutoPlayTarget variant, string checkpoint, AutoPlayContactSource source)
            {
                if (!world.Apply(new(PlayerActionKind.Interact, variant.ObjectId)).Accepted)
                {
                    return false;
                }
                ActivateTarget(variant, checkpoint, source);
                return true;
            }
            foreach (AutoPlayTarget variant in variants)
            {
                RefreshUnavailable(world);
                if (CaptureContactSourceIfCurrent(world, visit, navigation, variant) is not { } source)
                {
                    return;
                }
                if (IsContactInterrupted(source, run.ContactInterruptions))
                {
                    skippedInterruptedVariant = true;
                    continue;
                }
                await YieldFieldWork(yieldFieldWork);
                string checkpoint = BeforeVariant();
                AutoPlayWalkAttempt attempt = CaptureWalkAttempt(world, source, targets);
                if (world.PrepareAutoPlayBridgeLift(variant, ResetIdleDeadline) is { } preparation)
                {
                    RecordRecentAction($"Prepare lift {variant.Id}: {preparation}");
                    if (preparation.Interrupted)
                    {
                        PauseTalkWalk(attempt, preparation);
                        return;
                    }
                    if (!preparation.Arrived)
                    {
                        continue;
                    }
                    if (CaptureContactSourceIfCurrent(world, visit, navigation, variant) is not { } preparedSource)
                    {
                        return;
                    }
                    source = preparedSource;
                    attempt = CaptureWalkAttempt(world, source, targets);
                }
                int? selectedActor = world.Events.SelectInteractionTarget();
                if (selectedActor != variant.ObjectId && world.IsAutoPlayTalkInReach(variant.ObjectId))
                {
                    AutoPlayWalkResult turn = world.FaceAutoPlayActor(variant.ObjectId);
                    if (turn.Interrupted)
                    {
                        PauseTalkWalk(attempt, turn);
                        return;
                    }
                    selectedActor = world.Events.SelectInteractionTarget();
                    if (CaptureContactSourceIfCurrent(world, visit, navigation, variant) is not { } turnedSource)
                    {
                        return;
                    }
                    source = turnedSource;
                    attempt = CaptureWalkAttempt(world, source, targets);
                }
                if (selectedActor == variant.ObjectId && Interact(variant, checkpoint, source))
                {
                    RecordRecentAction("Talk from current position " + variant.Id);
                    accepted = true;
                    break;
                }
                RecordRecentAction("Walk " + variant.Id);
                await YieldFieldWork(yieldFieldWork);
                AutoPlayWalkResult walk = await world.WalkAutoPlayApproach(variant, ResetIdleDeadline, idleDeadline, avoidedLines, requiredGateway: null, yieldApproach);
                RecordRecentAction($"Approach {variant.Id}: {walk}; position={world.Events.Scene.NativePlayerPosition}");
                if (walk.Interrupted)
                {
                    PauseTalkWalk(attempt, walk);
                    return;
                }
                if (!walk.Arrived)
                {
                    continue;
                }
                if (CaptureContactSourceIfCurrent(world, visit, navigation, variant) is not { } approachedSource)
                {
                    return;
                }
                attempt = CaptureWalkAttempt(world, approachedSource, targets);
                AutoPlayWalkResult facing = world.FaceAutoPlayTarget(variant);
                if (facing.Interrupted)
                {
                    PauseTalkWalk(attempt, facing);
                    return;
                }
                if (CaptureContactSourceIfCurrent(world, visit, navigation, variant) is not { } facingSource)
                {
                    return;
                }
                if (Interact(variant, checkpoint, facingSource))
                {
                    accepted = true;
                    break;
                }
            }
            if (!accepted)
            {
                if (!skippedInterruptedVariant)
                {
                    planner.Block(visit, target.CoverageId, "No native walking approach reached and selected this actor with the ordinary talk query.", AutoPlayBlockKind.Walking);
                }
                run.ActiveVisit = null;
                run.ActiveNavigationKey = null;
                run.ActiveNavigationSource = null;
                run.ActiveEvent = null;
                run.ActiveStory = null;
                run.ActiveBeforeCheckpoint = null;
                run.ActiveTargetId = null;
            }
        }
        else
        {
            bool triggered = false;
            bool skippedInterruptedVariant = skippedWalkVariant is not null;
            foreach (AutoPlayTarget variant in variants)
            {
                RefreshUnavailable(world);
                if (CaptureContactSourceIfCurrent(world, visit, navigation, variant) is not { } source)
                {
                    return;
                }
                if (IsContactInterrupted(source, run.ContactInterruptions))
                {
                    skippedInterruptedVariant = true;
                    continue;
                }
                await YieldFieldWork(yieldFieldWork);
                string checkpoint = BeforeVariant();
                RecordRecentAction("Walk " + variant.Id);
                AutoPlayWalkAttempt attempt = CaptureWalkAttempt(world, source, targets);
                int? requiredGateway = castlePassage == variant.CoverageId
                    ? variant.Kind switch
                    {
                        AutoPlayTargetKind.Gateway => int.Parse(variant.CoverageId.Split(':')[2], System.Globalization.CultureInfo.InvariantCulture),
                        AutoPlayTargetKind.Contact when run.CastleWardTraining => -1,
                        _ => null
                    }
                    : null;
                await YieldFieldWork(yieldFieldWork);
                AutoPlayWalkResult walk = await world.WalkAutoPlayApproach(variant, ResetIdleDeadline, idleDeadline, avoidedLines, requiredGateway, yieldApproach);
                RecordRecentAction($"Approach {variant.Id}: {walk}; position={world.Events.Scene.NativePlayerPosition}");
                bool canFaceDoor = !walk.Interrupted && variant.RequiresConfirm && world.Events.IsAutoPlayDoorActionNearby(variant.ObjectId);
                // A native proposal can activate held contact before the mesh
                // rejects its final displacement. Let the ordinary contact
                // executor test a nearby line even if its approach sample is unreachable.
                if (!walk.Interrupted && !walk.Arrived && !canFaceDoor && !(variant.Kind == AutoPlayTargetKind.Contact && world.Events.IsAutoPlayHeldContactNearby(variant.ObjectId)))
                {
                    continue;
                }
                if (!walk.Interrupted)
                {
                    if (CaptureContactSourceIfCurrent(world, visit, navigation, variant) is not { } approachedSource)
                    {
                        return;
                    }
                    source = approachedSource;
                    attempt = CaptureWalkAttempt(world, source, targets);
                    ActivateTarget(variant, checkpoint, source);
                    await YieldFieldWork(yieldFieldWork);
                    walk = canFaceDoor ? world.FaceAutoPlayTarget(variant) : world.WalkAutoPlayContact(variant, ResetIdleDeadline);
                    RecordRecentAction($"Contact {variant.Id}: {walk}; position={world.Events.Scene.NativePlayerPosition}");
                }
                await YieldFieldWork(yieldFieldWork);
                bool contacted = walk.ContactTriggered || walk.GatewayIndex is int actualGateway && IsPlannedGateway(variant, actualGateway);
                if (contacted && run.ActiveTargetId != variant.Id)
                {
                    ActivateTarget(variant, checkpoint, source);
                }
                bool interruptedApproach = walk.Interrupted && !contacted;
                if (variant.RequiresConfirm && !interruptedApproach)
                {
                    if (BattleOwnsFieldInput(world))
                    {
                        return;
                    }
                    int? talkOwner = world.Events.SelectInteractionTarget();
                    PlayerActionResult confirmation = Apply(new(PlayerActionKind.Confirm));
                    contacted = confirmation.Accepted && world.Events.HasPendingAutoPlayInteraction(variant.ObjectId);
                    if (!contacted && confirmation.Accepted && talkOwner is int owner && owner != variant.ObjectId && world.Events.HasPendingAutoPlayInteraction(owner))
                    {
                        walk = new(false, true, InterruptingObjectId: owner);
                        interruptedApproach = true;
                    }
                }
                if (interruptedApproach)
                {
                    BeginWalkInterruption(attempt, walk);
                    RecordWalkApproachInterruption(world, source, walk);
                    // Settle the native callback, then reconsider the original
                    // approach from the resulting position before reversing course.
                    int resumes = resumedWalk?.Resumes ?? 0;
                    if (variant.Kind is AutoPlayTargetKind.Gateway or AutoPlayTargetKind.Contact && walk.GatewayIndex is null && walk.InterruptingObjectId is not null && resumes < 8)
                    {
                        interruptedWalk = new(next, source, attempt.Position, resumes + 1);
                    }
                    run.ActiveVisit = null;
                    run.ActiveNavigationKey = null;
                    run.ActiveNavigationSource = null;
                    run.ActiveEvent = null;
                    run.ActiveStory = null;
                    run.ActiveBeforeCheckpoint = null;
                    run.ActiveTargetId = null;
                    run.ActiveObjectId = -1;
                    run.ActiveObservedInput = null;
                    run.ObserveContactInput = false;
                    if (walk.GatewayIndex is int interruptedGateway)
                    {
                        RecordContactInterruption(world, source, interruptedGateway);
                        if (awaitingGatewayRetry is not null)
                        {
                            RememberAuthoredWalkRetry(run, awaitingGatewayRetry);
                        }
                    }
                    if (!BattleOwnsFieldInput(world))
                    {
                        Apply(new(PlayerActionKind.Wait));
                    }
                    return;
                }
                if (contacted)
                {
                    if (awaitingGatewayRetry is not null)
                    {
                        RememberAuthoredWalkRetry(run, awaitingGatewayRetry);
                    }
                    triggered = true;
                    break;
                }
            }
            if (!triggered)
            {
                if (!skippedInterruptedVariant)
                {
                    int? landing = target.Kind == AutoPlayTargetKind.Gateway || IsCastleTrainingExitContact(world, target.CoverageId) ? world.ReadAutoPlayGatewayLanding() : null;
                    if (awaitingGatewayRetry is not null)
                    {
                        RememberAuthoredWalkRetry(run, awaitingGatewayRetry);
                    }
                    planner.Block(visit, target.CoverageId, "No native walking approach activated the intended contact callback.", AutoPlayBlockKind.Walking, WalkingSearchRevision(target.CoverageId), WalkingBlockContext(navigation, target.CoverageId, currentEvent.Event.ConditionSignature, currentVisitGuard, landing));
                }
                run.ActiveVisit = null;
                run.ActiveNavigationKey = null;
                run.ActiveNavigationSource = null;
                run.ActiveEvent = null;
                run.ActiveStory = null;
                run.ActiveBeforeCheckpoint = null;
                run.ActiveTargetId = null;
                run.ActiveObjectId = -1;
            }
            await YieldFieldWork(yieldFieldWork);
            if (!BattleOwnsFieldInput(world))
            {
                Apply(new(PlayerActionKind.Wait));
            }
        }
    }

    private bool BattleOwnsFieldInput(GameWorld world) => session.HasActiveBattle || world.Events.HasPendingBattle;

    private async ValueTask YieldFieldWork(Func<ValueTask>? yieldFieldWork)
    {
        if (yieldFieldWork is null)
        {
            return;
        }
        ValueTask frame = yieldFieldWork();
        if (frame.IsCompletedSuccessfully)
        {
            frame.GetAwaiter().GetResult();
            return;
        }
        using IDisposable suspended = idleDeadline.Suspend();
        await frame;
    }

    internal static AutoPlayTarget[] OrderAutoPlayWalkingVariants(IEnumerable<AutoPlayTarget> targets, string? preferredTarget)
    {
        return targets.OrderBy(target => target.Id == preferredTarget ? 0 : 1).ThenBy(target => target.Order).ThenBy(target => target.Id, StringComparer.Ordinal).ToArray();
    }

    private PlayerActionResult ApplyContactInput(PlayerAction action)
    {
        GameWorld world = getWorld();
        int field = session.State.FieldId;
        void ObserveQuery(ScriptCommand command)
        {
            if (run.ObserveContactInput && run.ActiveEvent is not null && run.ActiveField == field && command.ObjectId == run.ActiveObjectId && world.Events.IsAutoPlayHeldContactReturn(command))
            {
                // A held callback with no input query still proves that the native
                // handler ran; idle settle frames alone do not prove that.
                run.ObserveContactInput = false;
            }
            if (run.ObserveContactInput && run.ActiveEvent is not null && run.ActiveField == field && command.ObjectId == run.ActiveObjectId && command.Name is "KEYSCAN" or "KEYSCAN2" or "KEYON" or "KEYON2")
            {
                // Continuous contact callbacks can query and return in one frame, leaving no active fiber at the next controller tick.
                if (command.Arguments.Count == 1 && world.Events.DiscoverObservedScriptedInput([new(command.ObjectId, command.ScriptId, command.Operation, command.Name, unchecked((ushort)command.Arguments[0]))], command.ObjectId) is { Masks.Count: > 0 } input)
                {
                    run.ActiveObservedInput = input;
                    run.ObserveContactInput = false;
                }
            }
        }
        world.Events.CommandExecuted += ObserveQuery;
        try
        {
            return world.Apply(action);
        }
        finally
        {
            world.Events.CommandExecuted -= ObserveQuery;
        }
    }

    private bool TryWalkNativePositionGate(GameWorld world)
    {
        if (world.Events.DiscoverAutoPlayPositionGate() is not { } gate || !world.WalkToAutoPlayPositionGate(gate, ResetIdleDeadline, idleDeadline))
        {
            return false;
        }
        RecordRecentAction($"Walk into native position gate for actor {gate.OwnerObjectId}");
        return true;
    }

    private void WaitForNativeFrontier()
    {
        GameWorld world = getWorld();
        if (world.Events.FindAutoPlayMoveBlockedByPlayer() is { } move && world.StepAsideForAutoPlay(move))
        {
            RecordRecentAction($"Step aside for native MOVE {move.ScriptId}:{move.Operation}");
            ResetIdleDeadline();
            return;
        }
        if (TryWalkNativePositionGate(world))
        {
            return;
        }
        if (BattleOwnsFieldInput(world))
        {
            return;
        }
        int field = session.State.FieldId;
        ScriptedInputMetadata? observedInput = null;
        int observedObject = -1;
        void ObserveQuery(ScriptCommand command)
        {
            if (observedInput is null && command.Name is "KEYSCAN" or "KEYSCAN2" or "KEYON" or "KEYON2" && command.Arguments.Count == 1 && world.Events.DiscoverObservedScriptedInput([new(command.ObjectId, command.ScriptId, command.Operation, command.Name, unchecked((ushort)command.Arguments[0]))], command.ObjectId) is { Masks.Count: > 0 } input)
            {
                observedInput = input;
                observedObject = command.ObjectId;
            }
        }
        world.Events.CommandExecuted += ObserveQuery;
        PlayerActionResult result;
        try
        {
            result = Apply(new(PlayerActionKind.Wait, Frames: 300, WaitWhilePlayable: true));
        }
        finally
        {
            world.Events.CommandExecuted -= ObserveQuery;
        }
        if (result.NativeInputObserved && session.State.Scene == SceneKind.Field && session.State.FieldId == field && world.CurrentDialogue is not { CanConfirm: true })
        {
            run.ActiveObservedInput = observedInput ?? throw new NotSupportedException("The native frontier wait sampled a scripted input query without supported physical-input metadata.");
            run.ActiveField = field;
            run.ActiveObjectId = observedObject;
            run.ActiveSelections = [];
        }
    }

    private async ValueTask DriveWhenQueried(ScriptedInputMetadata input, bool allowControlled, int? objectId)
    {
        var (current, preparedCheckpoint) = await ProbeScriptedInput(input, allowControlled, objectId);
        if (current is not null)
        {
            await DriveScriptedInput(current, allowControlled, prepared: true, preparedCheckpoint);
        }
        else if (run.ActiveEvent is not null && run.ActiveField == session.State.FieldId && objectId == run.ActiveObjectId && getWorld().Events.HasAutoPlayHeldContact(run.ActiveObjectId))
        {
            // Neutral preparation can finish the current held callback before
            // its next query. Keep the event owner until a later callback is sampled.
            run.ObserveContactInput = true;
        }
    }

    internal static bool HasSameProbeDialogueOwner(DialogueState? current, DialogueState? expected)
    {
        return current is null ? expected is null : expected is not null && current.Channel == expected.Channel && current.MessageId == expected.MessageId && current.Text == expected.Text && current.X == expected.X && current.Y == expected.Y && current.FirstChoice == expected.FirstChoice && current.LastChoice == expected.LastChoice && current.InitialChoice == expected.InitialChoice && current.CancelChoice == expected.CancelChoice && current.IsNamePrompt == expected.IsNamePrompt && current.ObjectId == expected.ObjectId && current.ScriptId == expected.ScriptId && current.Operation == expected.Operation && current.CanConfirm == expected.CanConfirm && current.NativeWindow?.Version == expected.NativeWindow?.Version;
    }

    private async ValueTask<(ScriptedInputMetadata? Input, GameState? State)> ProbeScriptedInput(ScriptedInputMetadata input, bool allowControlled, int? objectId)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Input.Probe");
        GameWorld world = getWorld();
        int field = session.State.FieldId;
        Apply(new(PlayerActionKind.FieldButtons, 0));
        if (!HasNeutralScriptedInput(session.State.FieldButtonInput, field, world.Events.Frame))
        {
            AdvanceInputFrame(world);
            return default;
        }
        GameState checkpoint = CaptureState();
        bool controlled = world.Events.IsUserControlEnabled;
        int? player = world.Events.PlayerActor?.ObjectId;
        bool? pendingInteraction = objectId is int owner ? world.Events.HasPendingPlayerInteraction(owner) : null;
        // A held line can retire its current callback before starting another one with the same input query.
        bool heldContact = controlled && input.ObservedQueriesProven && objectId is int source && world.Events.HasAutoPlayHeldContact(source);
        DialogueState? dialogue = world.CurrentDialogue;
        ScriptCommand? matchedQuery = null;
        List<ScriptedInputQuery> observedQueries = [];
        bool queried = false;
        int callbacks = 0;
        long queryBeforeFrame = world.Events.Frame;
        bool HasProbeOwner()
        {
            return HasScriptedInputOwner(world, field, allowControlled) && world.Events.FieldId == field && world.HasCurrentFieldAllocation && world.Events.IsUserControlEnabled == controlled && world.Events.PlayerActor?.ObjectId == player && (objectId is null || (heldContact ? world.Events.HasAutoPlayHeldContact(objectId.Value) : world.Events.HasPendingPlayerInteraction(objectId.Value) == pendingInteraction)) && HasSameProbeDialogueOwner(world.CurrentDialogue, dialogue) && world.CurrentDialogue is not { CanConfirm: true } && world.PendingEntityName is null && !world.Events.HasPendingBattle && world.Events.PendingTripleTriad is null && world.Events.LastFault is null && world.NextTrigger.Kind is not (PlayerTriggerKind.Faulted or PlayerTriggerKind.Unloaded or PlayerTriggerKind.Movie or PlayerTriggerKind.FieldTransition or PlayerTriggerKind.WorldMap or PlayerTriggerKind.Battle);
        }
        bool HasMatchedQueryOwner()
        {
            return HasScriptedInputOwner(world, field, allowControlled) && world.Events.FieldId == field && world.HasCurrentFieldAllocation && world.Events.IsUserControlEnabled == controlled && world.Events.PlayerActor?.ObjectId == player && world.CurrentDialogue is not { CanConfirm: true } && world.PendingEntityName is null && !world.Events.HasPendingBattle && world.Events.PendingTripleTriad is null && world.Events.LastFault is null;
        }
        void ObserveQuery(ScriptCommand command)
        {
            if (command.FieldId == field && command.Name is "KEYSCAN" or "KEYSCAN2" or "KEYON" or "KEYON2" or "KEYOFF")
            {
                queried = true;
                if (matchedQuery is null && (objectId is null || command.ObjectId == objectId) && input.Queries.Any(query => query.ObjectId == command.ObjectId && query.ScriptId == command.ScriptId && query.Operation == command.Operation && query.Opcode == command.Name))
                {
                    matchedQuery = command;
                }
                if ((objectId is null || command.ObjectId == objectId) && command.Name != "KEYOFF" && command.Arguments.Count == 1 && input.Queries.Any(query => query.ObjectId == command.ObjectId && query.ScriptId == command.ScriptId && query.Operation == command.Operation && query.Opcode == command.Name))
                {
                    ScriptedInputQuery observed = new(command.ObjectId, command.ScriptId, command.Operation, command.Name, unchecked((ushort)command.Arguments[0]));
                    if (!observedQueries.Contains(observed))
                    {
                        observedQueries.Add(observed);
                    }
                }
            }
        }
        world.Events.CommandExecuted += ObserveQuery;
        try
        {
            while (callbacks < 300 && HasProbeOwner())
            {
                queryBeforeFrame = world.Events.Frame;
                AdvanceInputFrame(world);
                callbacks++;
                if (queried || !HasProbeOwner())
                {
                    break;
                }
            }
        }
        finally
        {
            world.Events.CommandExecuted -= ObserveQuery;
        }
        if (matchedQuery is not null && HasMatchedQueryOwner())
        {
            // Replay only the proven neutral prefix so the actual query's before-state owns its choice checkpoint.
            await restore(checkpoint, null);
            world = getWorld();
            world.EnsureField();
            queried = false;
            world.Events.CommandExecuted += ObserveQuery;
            try
            {
                for (int callback = 1; callback < callbacks; callback++)
                {
                    if (!HasProbeOwner())
                    {
                        throw new InvalidOperationException("The native neutral input prefix changed its owner during checkpoint replay.");
                    }
                    AdvanceInputFrame(world);
                    if (queried || !HasProbeOwner())
                    {
                        throw new InvalidOperationException("The native neutral input prefix changed its query or ownership boundary during checkpoint replay.");
                    }
                }
            }
            finally
            {
                world.Events.CommandExecuted -= ObserveQuery;
            }
            ScriptedInputMetadata? current = world.Events.DiscoverObservedScriptedInput(observedQueries, objectId);
            if (!HasProbeOwner() || world.Events.Frame != queryBeforeFrame || current is not { Masks.Count: > 0 } || !current.Queries.Any(query => query.ObjectId == matchedQuery.ObjectId && query.ScriptId == matchedQuery.ScriptId && query.Operation == matchedQuery.Operation && query.Opcode == matchedQuery.Name))
            {
                throw new NotSupportedException($"The observed native input query has no supported metadata at its exact replayed before-callback checkpoint: field {field}, query {matchedQuery.ObjectId}/{matchedQuery.ScriptId}/{matchedQuery.Operation}/{matchedQuery.Name}, sampled masks [{string.Join(",", observedQueries.Select(query => query.Mask))}], replay frame {world.Events.Frame}/{queryBeforeFrame}, owner {HasProbeOwner()}, reconstructed queries {current?.Queries.Count ?? 0}, physical alternatives {current?.Masks.Count ?? 0}.");
            }
            return (current, callbacks == 1 ? checkpoint : CaptureState());
        }
        return default;
    }

    internal static bool HasNeutralScriptedInput(NativeFieldButtonInput? input, int field, long frame)
    {
        return input is { PhysicalHeld: 0, RawHeld: 0, RawPressed: 0, PendingPulse: 0, Held: 0, Pressed: 0 } && input.SampledFieldId == field && input.SampledFrame == frame;
    }

    private bool TryDriveCurrentLadderInput(GameWorld world, Action<float, float>? advanceMoviePresentation = null)
    {
        if (!world.Events.IsUserControlEnabled || world.Events.PlayerActor is not { NativeMovementCompletion542: 1 } player)
        {
            return false;
        }
        if (player.NativeLadder is { Active: true, AutomaticCompletion: false } ladder)
        {
            return TryDriveOwnedLadderInput(world, player, ladder, advanceMoviePresentation);
        }
        return player.NativeLadderMode3 is { Active: true } owner &&
            DriveLadderInput(world, player, owner.Up, () => player.NativeLadderMode3 is { Active: true } current && current.FiberSequence == owner.FiberSequence && current.ScriptId == owner.ScriptId && current.Operation == owner.Operation && current.Up == owner.Up, advanceMoviePresentation);
    }

    private bool TryDriveOwnedLadderInput(GameWorld world, ActorState player, NativeLadderState owner, Action<float, float>? advanceMoviePresentation)
    {
        return !owner.AutomaticCompletion && DriveLadderInput(world, player, owner.Up, () => player.NativeLadder is { Active: true, AutomaticCompletion: false } current && current.FiberSequence == owner.FiberSequence && current.ScriptId == owner.ScriptId && current.Operation == owner.Operation && current.Up == owner.Up, advanceMoviePresentation);
    }

    private bool DriveLadderInput(GameWorld world, ActorState player, bool up, Func<bool> ownsLadder, Action<float, float>? advanceMoviePresentation = null)
    {
        int field = world.Events.FieldId;
        bool HasOwner()
        {
            return session.State.Scene is SceneKind.Field or SceneKind.Movie && session.State.FieldId == field && world.Events.FieldId == field && world.Events.IsUserControlEnabled && ReferenceEquals(world.Events.PlayerActor, player) && player.NativeMovementCompletion542 == 1 && ownsLadder() && world.CurrentDialogue is null && world.PendingEntityName is null && world.Events.PartyMenu is null && !world.Events.HasPendingBattle && world.Events.PendingTripleTriad is null && world.Events.Scene.NativeTutorial is null && world.Events.Scene.NativeMenuTutorial is null;
        }
        if (!HasOwner())
        {
            return false;
        }
        ushort direction = up ? (ushort)0x1000 : (ushort)0x4000;
        ushort physical = (session.State.InputConfiguration ?? throw new NotSupportedException("Controlled native ladder input requires its actual saved input mapping.")).RawForMappedPulse(direction);
        bool driven = false;
        try
        {
            for (int callback = 0; callback < 16 && HasOwner(); callback++)
            {
                Apply(new(PlayerActionKind.FieldButtons, physical));
                if (session.State.Scene == SceneKind.Movie)
                {
                    if (advanceMoviePresentation is not null)
                    {
                        advanceMoviePresentation(0, 0);
                        return true;
                    }
                    Apply(new(PlayerActionKind.Wait));
                }
                else
                {
                    AdvanceInputFrame(world);
                }
                driven = true;
            }
        }
        finally
        {
            // Release the input device without inventing a sampled callback or button edge.
            if (session.State.FieldButtonInput is { } input)
            {
                session.SetFieldButtonInput(input with { PhysicalHeld = 0 });
            }
        }
        return driven;
    }

    private async ValueTask DriveScriptedInput(ScriptedInputMetadata input, bool allowControlled, bool prepared = false, GameState? preparedCheckpoint = null)
    {
        if (input.ObservedQueriesProven && run.ActiveTravelRoute is null && run.InputSearch is null or { Closed: true } && TryDriveNativeRepeatedPress(input, allowControlled))
        {
            return;
        }
        if (!prepared && input.ObservedQueriesProven && run.ActiveTravelRoute is null)
        {
            await DriveWhenQueried(input, allowControlled, allowControlled && run.ActiveObjectId >= 0 ? run.ActiveObjectId : null);
            return;
        }
        if (!prepared && !PrepareScriptedInput(allowControlled))
        {
            return;
        }
        if (++run.ScriptedInputSteps > 10000)
        {
            throw new NotSupportedException("Scripted input exploration exceeded 10000 attempts without a control-return boundary.");
        }
        if (input.ObservedQueriesProven && run.ActiveTravelRoute is null)
        {
            // NG-042: A single mapped confirmation ends the original music audition.
            if (session.State.FieldId == 633 && session.State.Variables.GetValueOrDefault(256) == 692 &&
                input.Queries.Count == 1 && input.Queries[0] == new ScriptedInputQuery(2, 12, 88, "KEYSCAN", ushort.MaxValue))
            {
                ushort confirm = (session.State.InputConfiguration ?? throw new NotSupportedException("The audition requires its saved input mapping.")).RawForMappedPulse(64);
                PulseScriptedInput(confirm, input, allowControlled, prepared: true);
                return;
            }
            await DriveInputSearchBoundary(input, allowControlled, preparedCheckpoint: preparedCheckpoint);
            return;
        }
        int attempt = run.ScriptedInputs.GetValueOrDefault(input.Fingerprint);
        run.ScriptedInputs[input.Fingerprint] = attempt + 1;
        string key = $"input:{session.State.FieldId}:{input.Fingerprint}";
        run.ScriptedChoiceInputs.TryAdd(key, input);
        planner.ObserveChoice(key, input.Masks.Count);
        AutoPlayChoiceCoverage choice = run.Coverage.Choices.Single(item => item.Key == key);
        RefreshParticipantChoice(choice);
        int selection = attempt % input.Masks.Count;
        if (run.ActiveTravelRoute is not null && TrySelectTravelChoice(key, 0, input.Masks.Count - 1, out int recorded))
        {
            selection = recorded;
        }
        else if (choice.ActiveOption is null && !choice.Finished)
        {
            AutoPlayChoiceStep next = planner.PlanChoice(key);
            if (next.Kind == AutoPlayChoiceStepKind.SaveBeforeChoice)
            {
                RegisterChoiceSnapshot(key);
                choice.InputCheckpointPrepared = true;
                next = planner.PlanChoice(key);
            }
            if (next.Selection is int planned)
            {
                selection = planned;
                planner.BeginChoiceOption(key, selection);
                run.SceneChoices.Add(key);
            }
        }
        run.ActiveSelections?.Add(new(key, selection));
        PulseScriptedInput(input.Masks[selection], input, allowControlled, prepared: true);
    }

    private bool PrepareScriptedInput(bool allowControlled)
    {
        Apply(new(PlayerActionKind.FieldButtons, 0));
        GameWorld world = getWorld();
        int field = session.State.FieldId;
        for (int release = 0; release < 2 && HasScriptedInputOwner(world, field, allowControlled); release++)
        {
            AdvanceInputFrame(world);
        }
        return HasScriptedInputOwner(world, field, allowControlled);
    }

    private bool HasScriptedInputOwner(GameWorld world, int field, bool allowControlled)
    {
        return session.State.NativeGameOver is null && session.State.Scene == SceneKind.Field && session.State.FieldId == field && (allowControlled || !world.Events.IsUserControlEnabled) && world.Events.Scene.NativeTutorial is null && world.Events.Scene.NativeMenuTutorial is null && world.Events.PartyMenu is null;
    }

    private bool PulseScriptedInput(int mask, ScriptedInputMetadata input, bool allowControlled, bool prepared = false, Action<ScriptedInputQuery>? sampledQuery = null)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Input.Pulse");
        if (!prepared && !PrepareScriptedInput(allowControlled))
        {
            throw new NotSupportedException($"Scripted input {input.Fingerprint} lost its field owner before physical mask {mask} was sampled.");
        }
        GameWorld world = getWorld();
        int field = session.State.FieldId;
        bool HasOwner() => session.State.NativeGameOver is null && HasScriptedInputOwner(world, field, allowControlled);
        if (!HasOwner())
        {
            throw new NotSupportedException($"Scripted input {input.Fingerprint} lost its field owner before physical mask {mask} was sampled.");
        }
        bool sampled = false;
        void Observe(ScriptCommand command)
        {
            if (command.FieldId == field && command.Name is "KEYSCAN" or "KEYSCAN2" or "KEYON" or "KEYON2" && command.Arguments.Count == 1 && input.Queries.Any(query => query.ObjectId == command.ObjectId && query.ScriptId == command.ScriptId && query.Operation == command.Operation && query.Opcode == command.Name && (query.Mask is null || query.Mask == unchecked((ushort)command.Arguments[0]))))
            {
                NativeFieldButtonInput buttons = session.State.FieldButtonInput!;
                int value = command.Name == "KEYSCAN2" ? buttons.RawHeld : command.Name == "KEYON2" ? buttons.RawPressed : command.Name == "KEYON" ? buttons.Pressed ?? 0 : buttons.Held ?? 0;
                if ((buttons.PhysicalHeld & mask) == mask && (command.Arguments[0] & value) != 0)
                {
                    sampled = true;
                    sampledQuery?.Invoke(new(command.ObjectId, command.ScriptId, command.Operation, command.Name, unchecked((ushort)command.Arguments[0])));
                }
            }
        }
        world.Events.CommandExecuted += Observe;
        try
        {
            for (int hold = 1, callbacks = 0; callbacks < 256 && HasOwner() && !sampled; hold++)
            {
                if (hold > 1 || !prepared)
                {
                    Apply(new(PlayerActionKind.FieldButtons, 0));
                    AdvanceInputFrame(world);
                    callbacks++;
                    if (!HasOwner())
                    {
                        break;
                    }
                }
                Apply(new(PlayerActionKind.FieldButtons, mask));
                for (int held = 0; held < hold && callbacks < 256 && HasOwner() && !sampled; held++)
                {
                    AdvanceInputFrame(world);
                    callbacks++;
                }
            }
        }
        finally
        {
            world.Events.CommandExecuted -= Observe;
            // Physical release belongs to the process input device even when a callback changes scene.
            if (session.State.FieldButtonInput is { } sampler)
            {
                session.SetFieldButtonInput(sampler with { PhysicalHeld = 0 });
            }
        }
        if (!sampled && session.State.NativeGameOver is null)
        {
            throw new NotSupportedException($"Scripted input {input.Fingerprint} did not sample physical mask {mask} within 256 native callbacks; the alternative is not completed.");
        }
        run.SettleFrames = 0;
        run.SceneFrames = 0;
        return sampled;
    }

    private void RegisterChoiceSnapshot(string key)
    {
        AutoPlayChoiceCoverage choice = run.Coverage.Choices.Single(item => item.Key == key);
        string identity = choice.PolicyScope is null ? key : JsonSerializer.Serialize(new { key, choice.PolicyScope });
        string name = NewCaptureName("choice-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16].ToLowerInvariant() + ".json");
        SaveGame(Path.Combine(runDirectory!, name), CaptureState());
        planner.RegisterChoiceCheckpoint(key, name);
        choice.BeforeSelections = run.ActiveSelections?.ToList();
        choice.BeforeContext = CaptureInputSearchContext();
    }

    private const int WorldWalkingSearchRevision = 7;

    private async ValueTask ExploreWorld(GameWorld world)
    {
        WorldState current = session.State.World ?? throw new InvalidDataException("Automatic world exploration requires its current world owner.");
        int waitFrames = WorldControlWaitFrames(current);
        if (waitFrames > 0)
        {
            run.SceneFrames += Apply(new(PlayerActionKind.Wait, Frames: waitFrames)).FramesAdvanced;
            if (run.SceneFrames > 180000)
            {
                throw new TimeoutException("The native world owner did not return control within 180000 callbacks.");
            }
            return;
        }
        bool releaseConfirm = NeedsWorldConfirmRelease(session.State.WorldProcess?.InputHistory);
        if (TryFollowCastlePrisonExperience(world.WorldScene!, current, releaseConfirm) ||
            TryFollowCastlePrisonBahamutFlight(world.WorldScene!, current, releaseConfirm) ||
            TryFollowCastlePrisonMountedTravel(world.WorldScene!, current, releaseConfirm))
        {
            return;
        }

        if ((world.WorldScene!.PlanAutoPlayRagnarokFlight(releaseConfirm) ?? world.WorldScene.PlanAutoPlayGardenReboarding(releaseConfirm) ?? world.WorldScene.PlanAutoPlayGardenLanding(releaseConfirm)) is { } vehicleAction)
        {
            SaveLocationEntry();
            PlayerActionResult movement = Apply(vehicleAction);
            if (!movement.Accepted || movement.FramesAdvanced == 0)
            {
                throw new NotSupportedException($"The ordinary world vehicle control was rejected: {movement.Detail}");
            }
            run.SceneFrames += movement.FramesAdvanced;
            if (run.SceneFrames > 12000)
            {
                throw new TimeoutException("The world vehicle did not reach its native route boundary within 12000 callbacks.");
            }
            if (session.State.World is { } advanced && (advanced.X != current.X || advanced.Z != current.Z || advanced.BodyYaw != current.BodyYaw || advanced.NativeHeight != current.NativeHeight || advanced.NativeFootRuntime is not null))
            {
                ResetIdleDeadline();
            }
            return;
        }
        if (current.NativeCarRuntime is { EntityType: not 33 } car)
        {
            bool missionCar = WorldMapScene.IsAutoPlayMissileBaseCar(current, WorldEntryVariables.Read(session.State).StoryWord);
            if (car.Speed != 0 || car.CameraTransition is { Flags: not 0 } || NeedsWorldConfirmRelease(session.State.WorldProcess?.InputHistory) || missionCar && !WorldMapScene.IsAutoPlayCarStationary(car))
            {
                Apply(new(PlayerActionKind.Wait));
                return;
            }
            if (!missionCar)
            {
                ParkAutoPlayRental(world.WorldScene!);
                return;
            }
        }
        bool wardTraining = (run.CastleWardTraining || run.CastlePrisonSupportWorldCourse) && ReadStoryWord(session.State) == 4050;
        if (wardTraining && run.ActiveVisit is null && run.ActiveEvent is null)
        {
            FollowCastleWardTrainingWalk(world.WorldScene, current);
            return;
        }
        string visit = "world:" + session.State.Variables.GetValueOrDefault(256);
        string signature = WorldConditionSignature(session.State);
        IReadOnlyList<WorldAutoPlayTarget> targets;
        using (performance.Measure("World.Discovery"))
        {
            targets = world.DiscoverAutoPlayWorldTargets();
        }
        planner.Observe(new(visit, "world"), targets.Select(target => new AutoPlayEvent(target.Id, AutoPlayEventKind.Transition, Order: target.Order, ConditionSignature: signature)).ToArray());
        string navigation = ObserveNavigation(world, visit);
        RefreshUnavailable(world);
        InspectSurveyVisit(navigation);
        RefreshWalkingSearchRevision(run, navigation, WorldWalkingSearchRevision);
        if (await FinishChoices())
        {
            return;
        }
        AutoPlayTravelGoal? preferredGoal = run.ActiveTravelGoal;
        AutoPlayPlanStep? interruptedTraversal = null;
        if (IsInterruptedWorldTraversal(run))
        {
            interruptedTraversal = PlanInterruptedWorldTraversal(run, visit, signature, targets);
            ClearNativeUnavailableInteraction();
        }
        else if (run.ActiveVisit is not null && run.ActiveEvent is not null)
        {
            RecordActiveControlReturn();
        }
        run.WorldTravelPhase = null;
        run.ActiveVisit = null;
        run.ActiveNavigationKey = null;
        run.ActiveNavigationSource = null;
        run.ActiveEvent = null;
        run.ActiveStory = null;
        run.ActiveObservedInput = null;
        run.ObserveContactInput = false;
        run.ActiveTravelRoute = null;
        run.ActiveBeforeCheckpoint = null;
        run.ActiveTargetId = null;
        run.ActiveAbsenceGuardKey = null;
        run.ActiveAvailabilityFingerprint = null;
        run.SceneFrames = 0;
        SaveLocationEntry();
        if (wardTraining)
        {
            FollowCastleWardTrainingWalk(world.WorldScene, current);
            return;
        }
        AutoPlayPlanStep? cavern = StrategicCombatEnabled && AutoPlayTraversalPolicy.WantsFireCavernEntrance(ReadStoryWord(session.State), IsQuistisInOpeningParty())
            ? targets.Where(target => target.DestinationField == 136).Select(target => AvailableProgressionPassage(visit, target.Id)).FirstOrDefault(passage => passage is not null) : null;
        string? ReadWorldVisitFingerprint(AutoPlayVisitGuard guard) => world.ReadAutoPlayFieldProgramHash(guard.FieldId) == guard.ProgramHash ? world.Events.ReadPersistentSurveyFingerprint(guard.Reads) : null;
        AutoPlayPlanStep? phaseDecline = PlanDeclinedChoice(world, visit, navigation, _ => false, TravelAdmission(navigation), ReadWorldVisitFingerprint, phaseChoice: true);
        AutoPlayPlanStep next = interruptedTraversal ?? phaseDecline ?? cavern ?? AvailableProgressionPassage(visit, AutoPlayTraversalPolicy.GalbadiaGardenPassage(visit, session.State.Economy is { Gil: >= 3000 })) ?? planner.PlanNavigation(navigation, run.RefreshTargetVisit is null ? null : _ => false, run.RefreshTargetVisit, vertex => IsNavigationResourceCurrent(world, vertex), canTravel: TravelAdmission(navigation), preferredGoal: preferredGoal) ?? throw new NotSupportedException("Reachable world frontier exhausted before the ending.");
        UpdateExhaustedSurveyTarget(run, next.RefreshVisitKey);
        WorldAutoPlayTarget target = targets.Single(item => item.Id == next.Event.Id);
        string beforeCheckpoint = StageAttempt($"world-{run.Steps:D10}.json", CaptureState());
        BeginSurveySegment(world);
        planner.BeginEvent(visit, target.Id);
        run.ActiveVisit = visit;
        run.ActiveNavigationKey = navigation;
        run.ActiveNavigationSource = null;
        run.ActiveEvent = target.Id;
        run.ActiveField = session.State.FieldId;
        run.ActiveStory = session.State.Variables.GetValueOrDefault(256);
        run.ActiveObjectId = -1;
        run.ActiveConditionSignature = signature;
        run.ActiveSelections = [];
        run.ActiveTravelRoute = TravelRouteForTarget(next.Route, target.Id);
        run.ActiveTravelArrivalVisit = null;
        run.ActiveTravelForwarded = false;
        run.ActiveTravelGoal = next.Goal;
        run.ActiveBeforeCheckpoint = beforeCheckpoint;
        run.ActiveTargetId = target.Id;
        run.ActiveAbsenceGuardKey = null;
        run.ActiveAvailabilityFingerprint = run.Coverage.Visits.Single(item => item.Visit.Key == visit).Events.Single(item => item.Event.Id == target.Id).AvailabilityFingerprint;
        run.ObservedControlLoss = false;
        run.SettleFrames = 0;
        WorldAutoPlayTravelResult travel;
        run.WorldTravelPhase = AutoPlayWorldTravelPhase.Traversing;
        using (performance.Measure("World.Travel"))
        {
            travel = world.ExecuteAutoPlayWorldTarget(target, ResetIdleDeadline);
        }
        if (travel.MatchedTarget)
        {
            if (!HasExecutedWorldEntrance(travel, session.State))
            {
                throw new NotSupportedException("The world target has no executed native entrance or script-control witness.");
            }
            RecordWorldTraversalReturn(run, session.State.World?.Frame ?? travel.Action.Trigger.Frame);
        }
        RecordRecentAction($"World walk {target.Id}: {travel.Action.Trigger.Kind} field={travel.Action.Trigger.FieldId}; callbacks={travel.Action.FramesAdvanced}; {travel.Action.Detail}");
        if (!travel.MatchedTarget && !IsWorldTraversalBattleInterruption(travel, session.State.RandomEncounters?.Pending, session.State.PendingBattleEncounter))
        {
            if (!travel.Action.Accepted || travel.Action.Trigger.Kind == PlayerTriggerKind.FieldTransition)
            {
                planner.Block(visit, target.Id, travel.Action.Detail ?? "Ordinary world movement reached a different native entrance.", AutoPlayBlockKind.Walking, WorldWalkingSearchRevision);
            }
            ClearNativeUnavailableInteraction();
        }
    }

    private bool IsQuistisInOpeningParty()
    {
        return session.State.CharacterVitals is { } party && party.GetBattlePartyRows(3).Any(row => party.Records[row].CharacterId == 3);
    }

    private int ProgressionEntryOrder(AutoPlayVisit visit, AutoPlayEvent item)
    {
        int keys = session.State.WorldEntryMemory?.StoryWord == 894 ? session.State.EventMemory.Read(343, 1).RequireExact() & 0x70 : 0;
        bool hasIntroductionLetter = session.State.WorldEntryMemory?.StoryWord == 1350 && session.State.EventMemory.Read(390, 1).RequireExact() != 0;
        int laboratoryProgress = session.State.WorldEntryMemory?.StoryWord == 1750 ? session.State.EventMemory.Read(684, 1).RequireExact() : 0;
        bool sphinxDefeated = session.State.WorldEntryMemory?.StoryWord == 4050 && (session.State.EventMemory.Read(372, 1).RequireExact() & 1) != 0;
        bool inTrainingClothes = session.State.WorldEntryMemory?.StoryWord == 155 && session.State.EventMemory.Read(720, 1).Values is [0];
        bool admittedToOccupiedBalamb = visit.Key == "107:750" && HasOccupiedBalambAdmission(ReadStoryWord(session.State));
        return AutoPlayTraversalPolicy.ProgressionEntryOrder(visit, item, keys, hasIntroductionLetter, laboratoryProgress, sphinxDefeated, inTrainingClothes, admittedToOccupiedBalamb);
    }

    private AutoPlayPlanStep? AvailableProgressionPassage(string visit, string? departure)
    {
        if (departure is null)
        {
            return null;
        }
        AutoPlayEventCoverage? passage = run.Coverage.Visits.Single(item => item.Visit.Key == visit).Events.FirstOrDefault(item => item.Event.Id == departure && item.Available && !item.Unavailable && item.BlockedReason is null);
        return passage is null ? null : new(visit, passage.Event, false);
    }

    private bool WantsCastleResurrection(GameWorld world, string visit)
    {
        if (!StrategicCombatEnabled || !visit.EndsWith(":4050", StringComparison.Ordinal) ||
            world.Events.FieldId is not (>= 556 and <= 596 or 598))
        {
            return false;
        }
        return world.Events.FieldId is 596 or 598
            ? world.Events.EventMemory.Read(243, 1).Values is [int rules] && (rules & (byte)NativeCommandSeal.Resurrection) != 0
            : session.InputConfiguration?.CommandSeals.HasFlag(NativeCommandSeal.Resurrection) == true;
    }

    private static int? ReadForwardTrainPhase(GameWorld world)
    {
        return world.Events.FieldId is 892 or 893 && world.Events.EventMemory.Read(528, 2).Values is [int phase] ? phase : null;
    }

    private void ParkAutoPlayRental(WorldMapScene scene)
    {
        (int X, int Z)? target = null;
        HashSet<(int X, int Z)> rejected = [];
        (int X, int Z)? rejectedConfirm = null;
        for (int callback = 0; callback < 480; callback++)
        {
            WorldState current = scene.State;
            bool canPark = rejectedConfirm != (current.X, current.Z) && scene.IsAutoPlayRentalParkingTerrain();
            PlayerAction action;
            if (canPark)
            {
                action = current.NativeCarRuntime!.Speed != 0 || NeedsWorldConfirmRelease(session.State.WorldProcess?.InputHistory) ? new(PlayerActionKind.Wait) : new(PlayerActionKind.Confirm);
            }
            else
            {
                if (target is { } reached && scene.IsNearAutoPlayRentalParkingTarget(reached))
                {
                    rejected.Add(reached);
                    target = null;
                }
                target ??= scene.FindAutoPlayRentalParkingTerrain(rejected);
                if (target is not { } destination)
                {
                    break;
                }
                action = scene.SteerAutoPlayRental(destination.X, destination.Z);
            }
            PlayerActionResult result = Apply(action);
            if (session.State.Scene != SceneKind.WorldMap)
            {
                return;
            }
            if (scene.State.NativeFootRuntime?.ParkedCar is not null)
            {
                RecordRecentAction($"Native rental car disembark after {callback + 1} callbacks");
                return;
            }
            if (!result.Accepted)
            {
                throw new NotSupportedException($"Native rental parking input was rejected: {result.Detail}");
            }
            if (result.Trigger.Kind != PlayerTriggerKind.WorldMap || WorldControlWaitFrames(scene.State) > 0)
            {
                return;
            }
            if (action.Kind == PlayerActionKind.Confirm)
            {
                rejectedConfirm = (scene.State.X, scene.State.Z);
            }
        }
        throw new NotSupportedException("The native rental car could not reach an admitted parking place within the bounded approach.");
    }

    internal static int WorldControlWaitFrames(WorldState world)
    {
        if (world.NativeScriptedRuntime is not null || world.NativeTrainRuntime is not null)
        {
            return 300;
        }
        NativeWorldEventUi ui = world.EventUi ?? throw new NotSupportedException("Automatic world control requires its executed native UI state.");
        ui.Validate();
        int entryDelay = NativeWorldEntryControl.DelayAfterCallback(world.Frame, 0);
        if (entryDelay > 0)
        {
            return entryDelay;
        }
        return ui.ScriptMode != 0 || !ui.Windows.IsEmpty || world.NativeCarRuntime is { EntityType: 33 } car && !WorldMapScene.IsAutoPlayCarStationary(car) ? 1 : 0;
    }

    internal static void RecordWorldControlReturn(AutoPlayPlanner planner, string activeVisit, string eventId, string currentVisit, int? entryStory, int story, IReadOnlyList<AutoPlayChoiceSelection>? selections = null, string? entrySignature = null, bool hasChoiceOutcome = false, bool entrySignatureAuthoritative = false, string? entryAvailabilityFingerprint = null, bool availabilityFingerprintAuthoritative = false, string? targetId = null)
    {
        AutoPlayEventCoverage item = planner.State.Visits.Single(visit => visit.Visit.Key == activeVisit).Events.Single(item => item.Event.Id == eventId);
        if (activeVisit.StartsWith("world:", StringComparison.Ordinal) && !hasChoiceOutcome && selections is not { Count: > 0 } && item.Routes.Count == 0)
        {
            planner.Block(activeVisit, eventId, WorldReturnedWithoutEntry);
            return;
        }
        planner.Completed(activeVisit, eventId, activeVisit == currentVisit ? null : currentVisit, observedStoryChanged: ObserveStoryChange(entryStory, activeVisit, story), selections: selections, entrySignature: entrySignature, entrySignatureAuthoritative: entrySignatureAuthoritative, entryAvailabilityFingerprint: entryAvailabilityFingerprint, availabilityFingerprintAuthoritative: availabilityFingerprintAuthoritative, targetId: targetId);
    }

    internal static string WorldConditionSignature(GameState state)
    {
        NativeWorldEntryMemory entry = state.WorldEntryMemory ?? throw new NotSupportedException("World conditions require their typed native entry memory.");
        entry.Validate();
        NativeSavedWorldState saved = state.SavedWorld ?? throw new NotSupportedException("World conditions require their native saved-world owner.");
        saved.WorldEventFlags116?.Validate();
        WorldState world = state.World ?? throw new InvalidDataException("World conditions require their actual current entity owner.");
        var conditions = new
        {
            EntryBytes = entry.Bytes,
            saved.WorldEventFlags116,
            saved.WorldEventVariable124,
            saved.WorldEventVariable125,
            Slot4 = saved.Slot4.ShapeId,
            Slot5 = saved.Slot5.ShapeId,
            HasGardenPose = saved.GardenPose3 is not null,
            HasRagnarokPose = saved.RagnarokPose2 is not null,
            FootEntity = world.NativeFootRuntime?.EntityType,
            CarEntity = world.NativeCarRuntime?.EntityType,
            HasGardenOwner = world.NativeGardenRuntime is not null,
            HasRagnarokOwner = world.NativeRagnarokRuntime is not null,
            SavedFlag109 = WorldFlag109Domain(state.EventMemory)
        };
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(conditions)));
    }

    private static int[]? WorldFlag109Domain(NativeEventMemory memory)
    {
        foreach ((int address, NativeMemoryValue cell) in memory.Cells)
        {
            if (address <= 271 && 271 < address + cell.Width)
            {
                int shift = (271 - address) * 8;
                return cell.Value.Values.Select(value => (int)((uint)value >> shift & byte.MaxValue)).Distinct().Order().ToArray();
            }
        }
        return null;
    }

    private async ValueTask HandleDialogue(DialogueState dialogue)
    {
        if (session.State.Scene == SceneKind.WorldMap && dialogue.CanConfirm && dialogue.FirstChoice is null && !dialogue.IsNamePrompt && NeedsWorldConfirmRelease(session.State.WorldProcess?.InputHistory))
        {
            Apply(new(PlayerActionKind.Wait));
            return;
        }
        if (dialogue.IsNamePrompt)
        {
            Apply(new(PlayerActionKind.EnterName));
            return;
        }
        if (dialogue.FirstChoice is not int first || dialogue.LastChoice is not int last)
        {
            EventEngine events = getWorld().Events;
            bool cutscene = session.State.Scene == SceneKind.Field && !events.IsUserControlEnabled && dialogue.ObjectId >= 0;
            string? source = cutscene ? VisitKey() : null;
            int previousReceipts = events.DialogueOutcomes.Count;
            Apply(new(PlayerActionKind.Confirm));
            if (source is not null && events.DialogueOutcomes.Count > previousReceipts)
            {
                ObserveCutsceneConfirmation(source, dialogue, events.DialogueOutcomes[^1]);
            }
            return;
        }
        string key = $"{VisitKey()}:{dialogue.ObjectId}:{dialogue.ScriptId}:{dialogue.Operation}:{dialogue.MessageId}:{first}:{last}";
        if (TryChooseStrategicStarterPanelPower(dialogue, key))
        {
            return;
        }
        if (StrategicCombatEnabled && session.State is { Scene: SceneKind.Field, FieldId: 98 } && run.ActiveTravelRoute is null &&
            session.InputConfiguration?.CommandSeals is NativeCommandSeal seals &&
            getWorld().Events.EventMemory.Read(334, 1).Values is [int released] &&
            AutoPlayTraversalPolicy.CastleSealChoice(getWorld().ReadAutoPlayFieldProgramHash(98), dialogue, seals & ~(NativeCommandSeal)released) is int sealSelection)
        {
            run.DialogueSelections[key] = sealSelection;
            run.ActiveSelections?.Add(new(key, sealSelection));
            ApplyDialogueSelection(sealSelection);
            return;
        }
        if (StrategicCombatEnabled && session.State.Scene == SceneKind.Field && getWorld().Events.FindDrawPointChoiceWithNativeBody() is int drawSelection)
        {
            run.DialogueSelections[key] = drawSelection;
            run.ActiveSelections?.Add(new(key, drawSelection));
            ApplyDialogueSelection(drawSelection);
            return;
        }
        if (StrategicCombatEnabled && session.State.FieldId == 129 && dialogue is { ObjectId: 11, ScriptId: 66 } &&
            AutoPlayTraversalPolicy.StrategicFireCavernDialogueSelection(getWorld().ReadAutoPlayFieldProgramHash(129), dialogue) is int examSelection)
        {
            run.DialogueSelections[key] = examSelection;
            run.ActiveSelections?.Add(new(key, examSelection));
            Apply(new(PlayerActionKind.Choose, examSelection));
            return;
        }
        int? authoredSelection = AutoPlayTraversalPolicy.ProgressionDialogueSelection(key);
        if (run.ArmoryPreparation == CastleArmoryPreparation.CellarPrepared && session.State.FieldId == 576 &&
            dialogue is { ObjectId: 8, ScriptId: 88, Operation: 963, MessageId: 7, FirstChoice: 2 } &&
            getWorld().ReadAutoPlayFieldProgramHash(576) == CastleHatchProgram && session.EventMemory.Read(373, 1).Values is [int castleKeys] && (castleKeys & 16) != 0)
        {
            // NG-083: The native broken hatch's affirmative result opens the cellar.
            authoredSelection = 2;
        }
        if (run.ArmoryPreparation == CastleArmoryPreparation.CellarPrepared && session.State.FieldId == 583 &&
            dialogue is { ObjectId: 9, ScriptId: 70, Operation: 647, MessageId: 9, FirstChoice: 2 } &&
            CanPrepareCastleFinalMagic(getWorld()))
        {
            // NG-083: The selected partial-seal prompt accepts the first native row.
            authoredSelection = 2;
        }
        if (run.CastleRecovery is { ReturnedInside: false } && session.State.FieldId == 583 && getWorld().ReadAutoPlayFieldProgramHash(583) == CastleFinalDoorProgram &&
            dialogue is { ObjectId: 11, ScriptId: 85, Operation: 761, MessageId: 3, FirstChoice: 1, LastChoice: 2 })
        {
            // NG-083: The second native row leaves the castle for the unsealed exterior.
            authoredSelection = 2;
        }
        if (session.State.Scene == SceneKind.Field && CastleGalleryChoice(getWorld(), dialogue) is int gallerySelection)
        {
            authoredSelection = gallerySelection;
        }
        if (ReadCastleSummoningGuardianStation(getWorld()) is int krystaStation && CastleSummoningGuardianChoice(session.State.FieldId, krystaStation, dialogue) is int swapSelection)
        {
            authoredSelection = swapSelection;
        }
        if (session.State.Scene == SceneKind.Field && (CastlePrisonBahamutChoice(getWorld(), dialogue) ?? CastlePrisonSupportChocoboChoice(getWorld(), dialogue) ?? CastlePrisonSupportChoice(getWorld(), dialogue) ?? CastlePrisonRelicChoice(getWorld(), dialogue)) is int relicSelection)
        {
            authoredSelection = relicSelection;
        }
        if (session.State.FieldId is 582 or 585 && run.ActiveTravelRoute is null && (WantsCastleResurrection(getWorld(), VisitKey()) || WantsCastleGallery(getWorld())))
        {
            GameWorld world = getWorld();
            authoredSelection ??= AutoPlayTraversalPolicy.CastleResurrectionTransitChoice(key, world.ReadAutoPlayFieldProgramHash(572), world.ReadAutoPlayFieldProgramHash(session.State.FieldId));
        }
        if (run.ForwardOnlyDialogue && session.State.FieldId is 717 or 892)
        {
            GameWorld world = getWorld();
            authoredSelection ??= AutoPlayTraversalPolicy.ForwardStoryChoice(VisitKey(), world.ReadAutoPlayFieldProgramHash(session.State.FieldId), ReadForwardTrainPhase(world), dialogue);
        }
        if (run.ForwardOnlyDialogue && run.ActiveTravelRoute is null && session.State.Scene == SceneKind.Field)
        {
            GameWorld world = getWorld();
            authoredSelection ??= SelectRequiredPurchaseChoice(world, dialogue) ?? SelectRequiredReloadChoice(world, dialogue, key) ?? SelectUnvisitedTransfer(world, dialogue, key, first, last) ?? world.ReadAutoPlayDepartureChoice(dialogue)?.Depart ?? world.ReadAutoPlayPhaseChoice(dialogue)?.Selection;
        }
        if (key == "555:1740:0:4:104:3:1:4")
        {
            // NG-066: Read the actual tests already completed by the console.
            int tests = getWorld().Events.EventMemory.Read(489, 1).RequireExact();
            authoredSelection = (tests & 4) == 0 ? 1 : (tests & 8) == 0 ? 2 : 4;
        }
        if (run.ActiveTravelRoute is null && AutoPlayTraversalPolicy.ConcertInstrumentSlot(key) is int instrumentSlot)
        {
            EventEngine events = getWorld().Events;
            int[] accepted = Enumerable.Range(346, instrumentSlot).Select(address => events.EventMemory.Read(address, 1).RequireExact()).ToArray();
            authoredSelection = AutoPlayTraversalPolicy.ConcertInstrumentSelection(accepted);
        }
        if (run.ActiveTravelRoute is null && authoredSelection is int progressionSelection)
        {
            run.DialogueSelections[key] = progressionSelection;
            run.ActiveSelections?.Add(new(key, progressionSelection));
            ApplyDialogueSelection(progressionSelection);
            return;
        }
        if (run.InputSearch is { Closed: false } && run.ActiveTravelRoute is null)
        {
            await DriveInputSearchBoundary(null, false, dialogue, key);
            return;
        }
        planner.ObserveChoice(key, last - first + 1, first);
        AutoPlayChoiceCoverage coverage = run.Coverage.Choices.Single(item => item.Key == key);
        RefreshParticipantChoice(coverage);
        if (run.ActiveTravelRoute is not null && TrySelectTravelChoice(key, first, last, out int recorded))
        {
            run.DialogueSelections[key] = recorded;
            run.ActiveSelections?.Add(new(key, recorded));
            ApplyDialogueSelection(recorded);
            return;
        }
        if (run.ForwardOnlyDialogue && coverage.ReplayDeferredReason == ForwardDialogueCompleted && coverage.CompletedOptions.Count != 0)
        {
            int accepted = coverage.CompletedOptions.Min();
            run.DialogueSelections[key] = accepted;
            run.ActiveSelections?.Add(new(key, accepted));
            ApplyDialogueSelection(accepted);
            return;
        }
        if (coverage.ActiveOption is not null || coverage.Finished)
        {
            int previous = run.DialogueSelections.GetValueOrDefault(key, coverage.ActiveOption ?? first);
            int repeated = first + (previous - first + 1) % (last - first + 1);
            run.DialogueSelections[key] = repeated;
            run.ActiveSelections?.Add(new(key, repeated));
            ApplyDialogueSelection(repeated);
            return;
        }
        AutoPlayChoiceStep next = planner.PlanChoice(key);
        if (next.Kind == AutoPlayChoiceStepKind.SaveBeforeChoice)
        {
            RegisterChoiceSnapshot(key);
            next = planner.PlanChoice(key);
        }
        if (next.Selection is not int selection)
        {
            run.ActiveSelections?.Add(new(key, dialogue.CancelChoice ?? last));
            ApplyDialogueSelection(dialogue.CancelChoice ?? last);
            return;
        }
        planner.BeginChoiceOption(key, selection);
        run.SceneChoices.Add(key);
        run.DialogueSelections[key] = selection;
        run.ActiveSelections?.Add(new(key, selection));
        ApplyDialogueSelection(selection);
    }

    internal static int SelectRecordedTravelChoice(AutoPlayEventRoute route, IReadOnlyList<AutoPlayChoiceSelection>? executed, string key, int first, int last)
    {
        return AutoPlayTravelChoice.SelectRecordedSelection(route, executed, key, first, last);
    }

    internal static AutoPlayEventRoute? TravelRouteForTarget(AutoPlayEventRoute? route, string targetId)
    {
        return route is { TargetId: string recordedTarget } && recordedTarget != targetId ? null : route;
    }

    internal static void ReconcileRestoredTravelVariant(AutoPlayRunState state)
    {
        if (state.ActiveTravelRoute is { } route && state.ActiveTargetId is string target && TravelRouteForTarget(route, target) is null &&
            state.ActiveVisit is not null && state.ActiveEvent is string eventId && state.ActiveNavigationKey is string navigation && state.ActiveBeforeCheckpoint is not null &&
            state.ActiveNavigationSource == new AutoPlayNavigationEventSource(navigation, eventId, state.ActiveConditionSignature, target))
        {
            // Earlier runs carried the preferred variant's route into an alternate approach.
            state.ActiveTravelRoute = null;
        }
    }

    internal void ObserveCutsceneConfirmation(string visit, DialogueState opened, DialogueOutcome closed)
    {
        if ((closed.ObjectId, closed.ScriptId, closed.Operation, closed.MessageId) != (opened.ObjectId, opened.ScriptId, opened.Operation, opened.MessageId))
        {
            return;
        }
        string receipt = $"{visit}:{closed.ObjectId}:{closed.ScriptId}:{closed.Operation}:{closed.MessageId}";
        int limit = 2;
        if (run.InputSearch is { Closed: false, ActiveFrameId: string frameId } search &&
            search.Frames.SingleOrDefault(frame => frame.Id == frameId) is { Dialogue: not null, ActiveTrial: int active } owner &&
            owner.FieldId == closed.FieldId && owner.Context.Visit == visit &&
            owner.Trials[active] is { Sampled: true, Outcome: AutoPlayInputTrialOutcome.Pending } trial)
        {
            // A new proved choice can lead through the same authored briefing again.
            receipt = $"{receipt}:trial:{frameId}:{trial.Selection}";
            limit = 1;
        }
        int occurrences = run.ConfirmedCutsceneMessages.GetValueOrDefault(receipt);
        if (occurrences < limit)
        {
            run.ConfirmedCutsceneMessages[receipt] = occurrences + 1;
            ResetIdleDeadline();
        }
    }

    private bool TrySelectTravelChoice(string key, int first, int last, out int selection)
    {
        AutoPlayEventRoute route = run.ActiveTravelRoute ?? throw new InvalidOperationException("No active travel route.");
        if (route.Selections is null || run.ActiveSelections is null || run.ActiveSelections.Count > route.Selections.Count || !route.Selections.Take(run.ActiveSelections.Count).SequenceEqual(run.ActiveSelections))
        {
            selection = SelectRecordedTravelChoice(route, run.ActiveSelections, key, first, last);
            return true;
        }
        if (run.ActiveSelections.Count < route.Selections.Count && route.Selections[run.ActiveSelections.Count] is { } next && next.Key == key && next.Selection >= first && next.Selection <= last)
        {
            selection = SelectRecordedTravelChoice(route, run.ActiveSelections, key, first, last);
            return true;
        }
        if (run.ActiveVisit is not string visit || run.ActiveEvent is not string eventId || run.ActiveConditionSignature != route.ConditionSignature || run.ActiveTargetId != route.TargetId || run.ActiveBeforeCheckpoint is null)
        {
            throw new NotSupportedException("A changed travel choice lacks its authenticated source attempt.");
        }
        planner.RetireTravelRoute(visit, eventId, route, key, first, last, run.ActiveSelections);
        run.ActiveTravelRoute = null;
        UpdateExhaustedSurveyTarget(run, null);
        selection = default;
        return false;
    }

    internal static bool NeedsWorldConfirmRelease(NativeWorldInputHistory? history)
    {
        return history is null || (history.CurrentButtons & 0x40) != 0;
    }

    private void ApplyDialogueSelection(int selection)
    {
        bool cancel = session.State.Scene == SceneKind.Field && getWorld().CurrentDialogue?.CancelChoice == selection;
        Apply(cancel ? new(PlayerActionKind.Cancel) : new(PlayerActionKind.Choose, selection));
    }

    private async ValueTask<bool> FinishChoices(bool controlReturnRecorded = false)
    {
        AutoPlayInputSearch? returningInputSearch = run.InputSearch is { Closed: false } search ? search : null;
        CompleteInputSearchAtControlReturn(run);
        if (run.SceneChoices.Count != 0)
        {
            if (!controlReturnRecorded)
            {
                RecordActiveControlReturn();
            }
            string continuation = NewCaptureName($"continuation-{run.Steps:D10}.json");
            SaveGame(Path.Combine(runDirectory!, continuation), CaptureState());
            int story = session.State.Variables.GetValueOrDefault(256);
            int frontier = ContinuationFrontier();
            bool conditionsChanged = run.ActiveVisit is string sourceVisit && run.VisitGuards.TryGetValue(run.ActiveNavigationKey ?? sourceVisit, out AutoPlayVisitGuard? sourceGuard) && sourceGuard.Version == AutoPlayVisitGuard.CurrentVersion && getWorld().Events.ReadPersistentSurveyFingerprint(sourceGuard.Reads) is string currentConditions && currentConditions != sourceGuard.Fingerprint;
            if (run.PrimaryContinuation is null || story > run.PrimaryStory || story == run.PrimaryStory && (frontier > run.PrimaryFrontier || frontier == run.PrimaryFrontier && conditionsChanged && !run.PrimaryConditionsChanged))
            {
                run.PrimaryContinuation = continuation;
                run.PrimaryStory = story;
                run.PrimaryFrontier = frontier;
                run.PrimaryConditionsChanged = conditionsChanged;
                run.PrimarySelections = run.ActiveSelections?.ToList();
            }
            foreach (string key in run.SceneChoices)
            {
                planner.CompleteChoiceAtControlReturn(key, continuation);
            }
            run.SceneChoices.Clear();
        }
        if (returningInputSearch is { Closed: true })
        {
            RetireExhaustedForwardInputChoices(run, [returningInputSearch]);
        }
        if (KeepCurrentChoiceContinuation())
        {
            return false;
        }
        if (run.PrimaryContinuation is null)
        {
            return false;
        }
        foreach (AutoPlayChoiceCoverage choice in run.Coverage.Choices.Where(item => !item.Finished && !item.PolicyExhausted && item.SupersededInputDomain is null && item.ReplayDeferredReason is null && (run.InputSearch is null || run.InputSearch.Closed)))
        {
            AutoPlayChoiceStep next = planner.PlanChoice(choice.Key);
            if (next.Kind == AutoPlayChoiceStepKind.RestoreContinuation)
            {
                planner.FinishChoice(choice.Key);
                continue;
            }
            if (next.Kind == AutoPlayChoiceStepKind.Replay && next.Checkpoint is not null && next.Selection is int selection)
            {
                GameState choiceCheckpoint = await ReadCheckpointForStep(Path.Combine(runDirectory!, next.Checkpoint));
                if (EarlierProgressReason(choiceCheckpoint, session.State) is string reason)
                {
                    DeferChoiceReplay(choice, reason);
                    continue;
                }
                await restore(choiceCheckpoint, null);
                RestoreInputSearchContext(choice.BeforeContext ?? new() { Field = choiceCheckpoint.FieldId, ObjectId = -1 }, choice.BeforeSelections);
                run.SceneChoices.Clear();
                run.ActiveTravelGoal = null;
                if (choice.Key.StartsWith("input:", StringComparison.Ordinal))
                {
                    getWorld().EnsureField();
                    bool recoveringLegacyMetadata = !run.ScriptedChoiceInputs.ContainsKey(choice.Key);
                    ScriptedInputMetadata input = RestoreScriptedChoiceInput(choice);
                    if (recoveringLegacyMetadata && !input.ObservedQueriesProven)
                    {
                        await restore(choiceCheckpoint, null);
                        getWorld().EnsureField();
                    }
                    bool allowControlled = getWorld().Events.IsUserControlEnabled;
                    if (!input.ObservedQueriesProven)
                    {
                        if (!choice.InputCheckpointPrepared && !PrepareScriptedInput(allowControlled))
                        {
                            throw new NotSupportedException("The legacy scripted input checkpoint lost its native owner before its query domain could be observed.");
                        }
                        int? source = allowControlled && run.ActiveField == session.State.FieldId && run.ActiveObjectId >= 0 ? run.ActiveObjectId : null;
                        var (current, preparedCheckpoint) = await ProbeScriptedInput(input, allowControlled, source);
                        if (current is null)
                        {
                            throw new NotSupportedException("The legacy scripted input checkpoint has no observed native query domain; no old alternative was pressed or completed.");
                        }
                        string replacement = $"input:{session.State.FieldId}:{current.Fingerprint}";
                        await DriveScriptedInput(current, allowControlled, prepared: true, preparedCheckpoint);
                        choice.SupersededInputDomain = replacement;
                        return true;
                    }
                    await BeginPlannedInputSearchReplay(choice, selection, choiceCheckpoint, input, allowControlled);
                }
                else
                {
                    await BeginPlannedInputSearchReplay(choice, selection, choiceCheckpoint);
                }
                return true;
            }
        }
        GameState primary = await ReadCheckpointForStep(Path.Combine(runDirectory!, run.PrimaryContinuation));
        await restore(primary, null);
        ClearPrimaryContinuation(primary);
        return true;
    }

    private GameState RecoverAdvancedContinuation(GameState saved)
    {
        if (run.ForwardOnlyDialogue || run.PrimaryContinuation is not string checkpoint)
        {
            return saved;
        }
        GameState primary = ReadCheckpoint(Path.Combine(runDirectory!, checkpoint));
        if (EarlierProgressReason(saved, primary) is null && ReadStoryWord(primary) <= ReadStoryWord(saved))
        {
            return saved;
        }
        bool deferredReplay = false;
        foreach (AutoPlayChoiceCoverage choice in run.Coverage.Choices.Where(item => !item.Finished && item.ReplayDeferredReason is null && item.BeforeCheckpoint is not null))
        {
            if (EarlierProgressReason(ReadCheckpoint(Path.Combine(runDirectory!, choice.BeforeCheckpoint!)), primary) is string reason)
            {
                DeferChoiceReplay(choice, reason);
                deferredReplay = true;
            }
        }
        if (!deferredReplay)
        {
            return saved;
        }
        if (run.InputSearch is { Closed: false } search)
        {
            search.Closed = true;
        }
        ClearPrimaryContinuation(primary);
        return primary;
    }

    internal bool KeepCurrentChoiceContinuation()
    {
        if (!run.ForwardOnlyDialogue)
        {
            return false;
        }
        if (run.PrimaryContinuation is null)
        {
            RetireClosedForwardInputChoiceCheckpoints(run);
            return true;
        }
        foreach (AutoPlayChoiceCoverage choice in run.Coverage.Choices.Where(item => !item.Finished && !item.PolicyExhausted && item.ReplayDeferredReason is null && item.ActiveOption is null && item.CompletedOptions.Count > 0 && !item.Key.StartsWith("input:", StringComparison.Ordinal)))
        {
            if (choice.CompletedOptions.Count == choice.OptionCount)
            {
                choice.Finished = true;
                choice.BeforeContext = null;
            }
            else
            {
                DeferChoiceReplay(choice, ForwardDialogueCompleted);
            }
        }
        run.PrimaryContinuation = null;
        run.PrimaryConditionsChanged = false;
        RetireClosedForwardInputChoiceCheckpoints(run);
        return true;
    }

    private static string? EarlierProgressReason(GameState before, GameState continuation)
    {
        if (before.DiscProcess is { } source && continuation.DiscProcess is { } destination && source.Rule == destination.Rule && destination.CurrentDiscIndex > source.CurrentDiscIndex)
        {
            return "Choice replay would restore an earlier native disc.";
        }
        int story = ReadStoryWord(before);
        return before.FieldId != continuation.FieldId && story > 0 && ReadStoryWord(continuation) > story
            ? "Choice replay would restore an earlier story phase in another field."
            : null;
    }

    private static void DeferChoiceReplay(AutoPlayChoiceCoverage choice, string reason)
    {
        choice.ReplayDeferredReason = reason;
        choice.ActiveOption = null;
        choice.BeforeCheckpoint = null;
        choice.ContinuationCheckpoint = null;
        choice.BeforeContext = null;
        choice.PolicyCheckpoints.Clear();
    }

    private void ClearPrimaryContinuation(GameState primary)
    {
        RestoreInputSearchContext(new() { Field = primary.FieldId, ObjectId = -1 }, run.PrimarySelections);
        run.ActiveTravelGoal = null;
        run.PrimaryContinuation = null;
        run.PrimaryConditionsChanged = false;
    }

    private ScriptedInputMetadata RestoreScriptedChoiceInput(AutoPlayChoiceCoverage choice)
    {
        if (run.ScriptedChoiceInputs.TryGetValue(choice.Key, out ScriptedInputMetadata? saved))
        {
            if (saved.Masks.Count != choice.OptionCount || saved.Queries.Count == 0)
            {
                throw new InvalidDataException("The saved scripted choice metadata does not match its alternatives.");
            }
            return saved;
        }
        GameWorld world = getWorld();
        int field = session.State.FieldId;
        int? source = run.ActiveField == field && run.ActiveObjectId >= 0 ? run.ActiveObjectId : null;
        // Older manifests may precede retained query metadata. Continuous contact scripts can be between callbacks at the saved boundary.
        ScriptedInputMetadata? recovered = null;
        void ObserveQuery(ScriptCommand command)
        {
            if (command.Name is not ("KEYSCAN" or "KEYSCAN2" or "KEYON" or "KEYON2") || source is not null && command.ObjectId != source)
            {
                return;
            }
            ScriptedInputMetadata? input = world.Events.DiscoverScriptedInput(source);
            if (input is not null && $"input:{field}:{input.Fingerprint}" == choice.Key && input.Masks.Count == choice.OptionCount)
            {
                recovered = input;
            }
        }
        world.Events.CommandExecuted += ObserveQuery;
        try
        {
            for (int callback = 0; callback < 256 && recovered is null && session.State.Scene == SceneKind.Field && session.State.FieldId == field; callback++)
            {
                CheckIdleDeadline();
                AdvanceInputFrame(world);
            }
        }
        finally
        {
            world.Events.CommandExecuted -= ObserveQuery;
        }
        if (recovered is not null)
        {
            run.ScriptedChoiceInputs.Add(choice.Key, recovered);
            return recovered;
        }
        throw new InvalidDataException("The saved scripted input query cannot be recovered from the original callbacks.");
    }

    private int ContinuationFrontier()
    {
        string visit = session.State.Scene == SceneKind.WorldMap ? "world:" + session.State.Variables.GetValueOrDefault(256) : VisitKey();
        GameWorld world = getWorld();
        // Recording the control return can make the observed destination stateful.
        string navigation = ObserveNavigation(world, visit);
        return planner.ReachableNavigationFrontierCount(navigation, run.ActiveVisit, run.ActiveEvent, session.State.Scene == SceneKind.Field ? candidate => NeedsVisitRefresh(world, candidate, includeUnknown: false) : null, vertex => IsNavigationResourceCurrent(world, vertex));
    }

    private void RefreshUnavailable(GameWorld world)
    {
        if (session.State.Scene != SceneKind.Field)
        {
            return;
        }
        Dictionary<string, string> fingerprints = new(StringComparer.Ordinal);
        AutoPlayVisitCoverage[] visits = run.Coverage.Visits.Where(visit => visit.Events.Any(item => item.Available && item.UnavailableAttempts.Any(attempt => attempt.SourceConditionSignature == item.Event.ConditionSignature))).ToArray();
        foreach (string key in visits.SelectMany(visit => visit.Events.Where(item => item.Available).SelectMany(item => item.UnavailableAttempts.Where(attempt => attempt.SourceConditionSignature == item.Event.ConditionSignature))).Select(attempt => attempt.GuardKey).Distinct(StringComparer.Ordinal))
        {
            if (run.WorldUnavailabilityGuards.TryGetValue(key, out AutoPlayWorldAbsenceReceipt? worldReceipt))
            {
                fingerprints[key] = world.ReadAutoPlayWorldAbsenceFingerprint(worldReceipt);
                continue;
            }
            if (!run.UnavailabilityGuards.TryGetValue(key, out NativePlayerAbsenceReceipt? receipt))
            {
                throw new InvalidDataException("The native unavailable attempt lacks its persisted destination eligibility receipt.");
            }
            string program = world.ReadAutoPlayFieldProgramHash(receipt.FieldId);
            fingerprints[key] = ReadUnavailableGuard(receipt, program, world.Events.ReadPersistentPredicateFingerprint);
        }
        foreach (AutoPlayVisitCoverage visit in visits)
        {
            planner.RefreshUnavailable(visit.Visit.Key, fingerprints);
        }
    }

    private bool NeedsVisitRefresh(GameWorld world, AutoPlayVisit visit, bool includeUnknown = true)
    {
        // Refreshes are a finite survey between genuine coverage gains. INIT may legitimately
        // change persistent NPC flags; those changes must not starve already known frontiers.
        if (run.InspectedVisitsSinceProgress.Contains(visit.Key))
        {
            return false;
        }
        if (!int.TryParse(visit.Key.Split(':')[0], out int field))
        {
            return false;
        }
        if (!run.VisitGuards.TryGetValue(visit.Key, out AutoPlayVisitGuard? guard))
        {
            return includeUnknown;
        }
        if (guard.Version is not (1 or 2 or 3 or AutoPlayVisitGuard.CurrentVersion) || guard.FieldId != field)
        {
            throw new InvalidDataException("The visited field eligibility receipt has an unsupported version or field identity.");
        }
        if (guard.Version != AutoPlayVisitGuard.CurrentVersion)
        {
            return includeUnknown;
        }
        return world.ReadAutoPlayFieldProgramHash(field) != guard.ProgramHash || world.Events.ReadPersistentSurveyFingerprint(guard.Reads) != guard.Fingerprint;
    }

    private void InspectSurveyVisit(string visit)
    {
        bool firstInspection = run.InspectedVisitsSinceProgress.Add(visit);
        bool exhaustedInspection = CompleteExhaustedSurveyInspection(run, visit, guard => getWorld().Events.ReadPersistentSurveyFingerprint(guard.Reads));
        if (firstInspection || exhaustedInspection)
        {
            ResetIdleDeadline();
        }
        if (run.RefreshTargetVisit == visit)
        {
            UpdateExhaustedSurveyTarget(run, null);
        }
    }

    internal static string ReadUnavailableGuard(NativePlayerAbsenceReceipt receipt, string actualProgramHash, Func<IReadOnlyList<NativePersistentPredicateRead>, string?> readPersistent)
    {
        if (receipt.Version != 1)
        {
            throw new InvalidDataException("The destination eligibility receipt has an unsupported native proof version.");
        }
        return actualProgramHash != receipt.ProgramHash ? "changed-program:" + actualProgramHash : readPersistent(receipt.Reads) ?? throw new NotSupportedException("Destination eligibility dependencies cannot be read exactly from their persistent native owners.");
    }

    private async ValueTask<bool> TryBacktrackNativeUnavailable(GameWorld world)
    {
        NativePlayerAbsenceReceipt? receipt = world.Events.InspectNativePlayerAbsence();
        if (receipt is null)
        {
            return false;
        }
        ValidateNativeBacktrack(run);
        string sourceVisit = run.ActiveVisit!;
        string eventId = run.ActiveEvent!;
        string sourceSignature = run.ActiveConditionSignature!;
        string beforeCheckpoint = run.ActiveBeforeCheckpoint!;
        if (receipt.FieldId != session.State.FieldId || world.ReadAutoPlayFieldProgramHash(receipt.FieldId) != receipt.ProgramHash)
        {
            throw new InvalidDataException("Native unavailability does not identify the currently loaded original destination program.");
        }
        string guardKey = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(receipt, JsonOptions)));
        run.UnavailabilityGuards[guardKey] = receipt;
        run.ActiveAbsenceGuardKey = guardKey;
        GameState unavailable = CaptureState();
        string destinationVisit = VisitKey();
        GameState before = await ReadCheckpointForStep(Path.Combine(runDirectory!, beforeCheckpoint));
        try
        {
            await restore(before, null);
            GameWorld source = getWorld();
            source.EnsureField();
            if (session.State.Scene != SceneKind.Field || session.State.FieldId != run.ActiveField || VisitKey() != sourceVisit || !source.Events.CanAcceptMovementInput || run.Coverage.Visits.Single(visit => visit.Visit.Key == sourceVisit).Events.Single(item => item.Event.Id == eventId).Event.ConditionSignature != sourceSignature)
            {
                throw new NotSupportedException("The saved pre-event state does not retain the exact available source condition of the native unavailable attempt.");
            }
            if (!source.CanCacheAutoPlayUnavailableSource(eventId, run.ActiveObjectId))
            {
                throw new NotSupportedException("The source event contains native inputs not represented by the unavailable-attempt signature; automatic backtracking cannot suppress it.");
            }
            ValidateNativeBacktrackPredicates(sourceSignature, source.ReadAutoPlayConditions(eventId, run.ActiveObjectId), receipt.Fingerprint, source.Events.ReadPersistentPredicateFingerprint(receipt.Reads));
        }
        catch
        {
            await restore(unavailable, null);
            throw;
        }
        planner.MarkUnavailable(sourceVisit, eventId, new(sourceSignature, destinationVisit, guardKey, receipt.Fingerprint, run.ActiveTargetId));
        RefreshUnavailable(getWorld());
        ClearNativeUnavailableInteraction();
        Status = StatusText("destination-deferred", "Restored the actual pre-event checkpoint; the native unavailable destination is deferred under its observed conditions.");
        return true;
    }

    private void ClearNativeUnavailableInteraction()
    {
        run.WorldTravelPhase = null;
        run.ActiveVisit = null;
        run.ActiveNavigationKey = null;
        run.ActiveNavigationSource = null;
        run.ActiveEvent = null;
        run.ActiveStory = null;
        run.ActiveObjectId = -1;
        run.ActiveConditionSignature = null;
        run.ActiveSelections = [];
        run.ActiveTravelRoute = null;
        run.ActiveBeforeCheckpoint = null;
        run.ActiveTargetId = null;
        run.ActiveAbsenceGuardKey = null;
        run.ActiveAvailabilityFingerprint = null;
        run.ActiveObservedInput = null;
        run.ObserveContactInput = false;
        run.ObservedControlLoss = false;
        run.SettleFrames = 4;
        run.SceneFrames = 0;
        run.ScriptedInputSteps = 0;
    }

    internal static void ValidateNativeBacktrack(AutoPlayRunState state)
    {
        if (state.ActiveVisit is null || state.ActiveEvent is null || state.ActiveConditionSignature is null || state.ActiveBeforeCheckpoint is null || state.ActiveTargetId is null)
        {
            throw new NotSupportedException("Native unavailability requires its actual pre-event standalone checkpoint and exact source condition; legacy active attempts cannot be reconstructed.");
        }
        if (state.SceneChoices.Count != 0 || state.PrimaryContinuation is not null || state.Coverage.Choices.Any(choice => choice.ActiveOption is not null) || state.ActiveSelections is not { Count: 0 })
        {
            throw new NotSupportedException("Automatic native-unavailability backtracking currently requires a proved empty choice path; conditional alternatives are not completed or skipped.");
        }
    }

    internal static void ValidateNativeBacktrackPredicates(string sourceSignature, EventPredicateState source, string destinationGuard, string? sourceGuard)
    {
        if (source.DeferredOperations.Count != 0 || source.Fingerprint != sourceSignature)
        {
            throw new NotSupportedException("The pre-event source has unknown or changed native predicate inputs; automatic backtracking cannot suppress it.");
        }
        if (sourceGuard is null || sourceGuard != destinationGuard)
        {
            throw new NotSupportedException("Destination eligibility inputs are unknown or changed across the native event; automatic backtracking cannot suppress it.");
        }
    }

    internal void RecordActiveControlReturn()
    {
        if (run.ActiveVisit is not string source || run.ActiveEvent is not string eventId)
        {
            return;
        }
        DiscardUnsampledInputSelectionAtControlReturn(run);
        string destination = session.State.Scene == SceneKind.WorldMap ? "world:" + session.State.Variables.GetValueOrDefault(256) : VisitKey();
        bool changedDestination = run.ActiveTravelRoute is { } route && route.DestinationVisitKey != destination;
        bool forwarded = run.ActiveTravelForwarded || ForwardedWorldGateway(run, session.State);
        AutoPlayNativeStoryArrival storyArrival = changedDestination && !forwarded ? ReadNativeStoryArrival() : AutoPlayNativeStoryArrival.Unproved;
        if (changedDestination && !forwarded && storyArrival == AutoPlayNativeStoryArrival.Unproved && !CanCorrectNativeGatewayDestination())
        {
            throw new NotSupportedException("The executed native choices returned to a different destination than the recorded travel route.");
        }
        bool progressedFromProbe = storyArrival == AutoPlayNativeStoryArrival.RecordedField && CanRecordNativeProgressFromLocalProbe(run);
        if (!progressedFromProbe && run.ActiveTravelRoute is { } travelRoute)
        {
            AutoPlayTravelChoice.RequireComplete(travelRoute, run.ActiveSelections);
        }
        GameWorld world = getWorld();
        string destinationNavigation = CurrentNavigationKey(world, destination);
        if (changedDestination)
        {
            if (!forwarded && !progressedFromProbe && storyArrival != AutoPlayNativeStoryArrival.ProgressedFromLocalReturn)
            {
                planner.RetireObservedGatewayDestination(run.ActiveNavigationKey!, eventId, run.ActiveTravelRoute!, destinationNavigation);
            }
            RecordRecentAction($"Observe actual travel destination {eventId}: {run.ActiveTravelRoute!.DestinationVisitKey} -> {destination}");
        }
        if (run.SurveyInvalidationUnknown)
        {
            run.InspectedVisitsSinceProgress.Clear();
            UpdateExhaustedSurveyTarget(run, null);
            run.SurveyInvalidationUnknown = false;
        }
        ObserveSurveySegmentChanges(world);
        string? exitSignature = run.ActiveField == session.State.FieldId && session.State.Scene == SceneKind.Field ? world.ReadAutoPlayConditions(eventId, run.ActiveObjectId).Fingerprint : null;
        if (destination.StartsWith("world:", StringComparison.Ordinal))
        {
            RecordWorldControlReturn(planner, source, eventId, destination, run.ActiveStory, session.State.Variables.GetValueOrDefault(256), run.ActiveSelections, run.ActiveConditionSignature, run.SceneChoices.Count > 0, entrySignatureAuthoritative: true, entryAvailabilityFingerprint: run.ActiveAvailabilityFingerprint, availabilityFingerprintAuthoritative: true, targetId: run.ActiveTargetId);
        }
        else
        {
            bool sameNavigation = run.ActiveNavigationKey is null || run.ActiveNavigationKey == destinationNavigation;
            bool reobservedConnection = run.Coverage.Visits.Single(visit => visit.Visit.Key == source).Events.Single(item => item.Event.Id == eventId).Routes.Count != 0;
            planner.Completed(source, eventId, source == destination && sameNavigation && !reobservedConnection ? null : destination, exitSignature, ObserveStoryChange(run.ActiveStory, source, session.State.Variables.GetValueOrDefault(256)), run.ActiveSelections, run.ActiveConditionSignature, entrySignatureAuthoritative: true, entryAvailabilityFingerprint: run.ActiveAvailabilityFingerprint, availabilityFingerprintAuthoritative: true, targetId: run.ActiveTargetId);
        }
        RecordNavigationControlReturn(source, destination, eventId);
        RecordJourneyHop(destination, destinationNavigation);
    }

    private PlayerActionResult Apply(PlayerAction action)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Action.Apply");
        if (run.FullBattlePlaythroughOverride is not null)
        {
            ApplyBattlePolicy(getWorld());
        }
        RecordRecentAction(JsonSerializer.Serialize(action, BeforeSnapshotJsonOptions));
        PlayerActionResult result = run.ObserveContactInput ? ApplyContactInput(action) : ApplyWithWalkInterruption(getWorld(), action);
        if (!result.Accepted)
        {
            throw new NotSupportedException($"Automatic input {action.Kind} rejected: {result.Detail}");
        }
        session.SetDialogueDraft(null);
        return result;
    }

    internal static bool? ObserveStoryChange(int? entryStory, string entryVisit, int exitStory)
    {
        if (entryStory is null)
        {
            int separator = entryVisit.LastIndexOf(':');
            if (separator < 0 || !int.TryParse(entryVisit.AsSpan(separator + 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int recorded))
            {
                return null;
            }
            entryStory = recorded;
        }
        return entryStory.Value != exitStory;
    }

    private string VisitKey()
    {
        GameState state = session.State;
        return $"{state.FieldId}:{ReadStoryWord(state)}";
    }

    private static int ReadStoryWord(GameState state)
    {
        int native = state.WorldEntryMemory?.StoryWord ?? 0;
        return native != 0 ? native : state.EventMemory.KnownValues.GetValueOrDefault(256);
    }

    internal static bool IsEnding(GameState state)
    {
        return state.Ff8Completion is not null;
    }

    internal string SaveBundle(string name, GameState state)
    {
        using IDisposable suspended = idleDeadline.Suspend();
        MaterializeAttempt();
        string stem = NewCaptureName(name);
        string snapshot = stem + ".json";
        string manifest = Path.Combine(runDirectory!, stem + ".run.json");
        if (ReadOwnedCaptureConfiguration() is { } owned)
        {
            RequireDurableAutoPlayState(state, checkCurrentBattle: false);
            if (UseBackgroundCapture)
            {
                QueueOwnedBundle(name, snapshot, manifest, state, owned);
                return manifest;
            }
            using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Snapshot.Write");
            CaptureWriteBudget budget = ReadOwnedCaptureBudget(runDirectory!, owned);
            try
            {
                SaveOwnedBundle(runDirectory!, snapshot, manifest, state, budget);
            }
            catch (IOException) when (campaignCollectionDeferred && budget.Exhausted)
            {
                // The failed staged write has rolled back to the prior committed roots.
                // Reclaim with full verification and try the same publication once.
                MaintainCapture();
                SaveOwnedBundle(runDirectory!, snapshot, manifest, state, ReadOwnedCaptureBudget(runDirectory!, owned));
            }
        }
        else
        {
            SaveGame(Path.Combine(runDirectory!, snapshot), state, standalone: true);
            run.Snapshot = snapshot;
            run.SnapshotIndexSha256 = null;
            RetireClosedSearchSnapshots(run);
            string content = JsonSerializer.Serialize(run, BeforeSnapshotJsonOptions);
            AtomicWrite(manifest, content);
            AtomicWrite(Path.Combine(runDirectory!, "latest.run.json"), content);
        }
        PublishBundleReceipt(name, manifest, state, FreezeCaptureRoots(run), run.Steps);
        pendingLocationCheckpoint = false;
        captureDirty = true;
        return manifest;
    }

    private void PublishBundleReceipt(string name, string manifest, GameState state, CaptureRootSet roots, long step)
    {
        latestBundleManifest = manifest;
        bundleCaptureRoots = roots;
        latestBattleSource = state.PendingBattleEncounter is { } encounter ? (encounter.OccurrenceId, step, ReadBattleRecoveryFrame(state)) : null;
        RetainFireCavernRecovery(name, manifest, state, roots);
        // Only a published forward entry that preserves the earned result prefix supersedes the launch source.
        if (campaignSource is not null && run.ForwardOnlyDialogue && step > campaignSourceStep &&
            (name.StartsWith("entry-", StringComparison.Ordinal) || name.StartsWith("battle-return-", StringComparison.Ordinal)) &&
            state.AppliedBattleResultIds.Take(campaignSourceResults.Length).SequenceEqual(campaignSourceResults))
        {
            campaignSource = null;
            campaignSourceResults = [];
        }
    }

    private void Fail(Exception exception)
    {
        bool duringBattle = session.HasActiveBattle || stopAfterCurrentBattle && session.State.NativeGameOver is not null;
        Running = false;
        stopAfterCurrentBattle = false;
        Error = exception.ToString();
        Status = StatusFormat("failed", "Failed at step {0}: {1}", run.Steps, exception.Message);
        run.Error = Error;
        ReproductionPath = latestBundleManifest ?? ReproductionPath;
        PreserveFailureCapture(exception, duringBattle);
    }

    private void RequireDurableAutoPlayState(GameState state, bool checkCurrentBattle = true)
    {
        if (state.Battle is not null || checkCurrentBattle && session.HasActiveBattle)
        {
            throw new InvalidOperationException("Automatic exploration checkpoints require a field, movie or world boundary outside battle.");
        }
    }

    private GameState ReadCheckpoint(string path)
    {
        using IDisposable suspended = idleDeadline.Suspend();
        string name = Path.GetFileName(path);
        if (stagedAttempt is { } staged && name == staged.Name)
        {
            return staged.State;
        }
        return pendingCheckpointStates.TryGetValue(path, out GameState? pending) ? pending : AutoPlayCheckpointStore.Load(path);
    }

    private void SaveGame(string path, GameState state, bool standalone = false)
    {
        RequireDurableAutoPlayState(state, checkCurrentBattle: false);
        using IDisposable suspended = idleDeadline.Suspend();
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Snapshot.Write");
        captureDirty = true;
        if (!standalone && ReadOwnedCaptureConfiguration() is { } owned)
        {
            if (UseBackgroundCapture)
            {
                QueueOwnedCheckpoint(path, state, owned);
                return;
            }
            CaptureWriteBudget budget = ReadOwnedCaptureBudget(runDirectory!, owned);
            using MemoryStream compact = new();
            using Stream bounded = new CaptureWriteBudget(owned.Ceiling).Limit(compact);
            new GameSession(state).SaveCompactSnapshot(bounded);
            byte[] content = compact.GetBuffer();
            int length = checked((int)compact.Length);
            try
            {
                AutoPlayCheckpointStore.WriteStaged(new MemoryStream(content, 0, length, writable: false), path, budget, owned.Ceiling);
            }
            catch (IOException) when (campaignCollectionDeferred && budget.Exhausted)
            {
                MaintainCapture();
                AutoPlayCheckpointStore.WriteStaged(new MemoryStream(content, 0, length, writable: false), path, ReadOwnedCaptureBudget(runDirectory!, owned), owned.Ceiling);
            }
            return;
        }
        string temporary = path + ".tmp";
        try
        {
            new GameSession(state).Save(temporary, compact: true);
            if (standalone)
            {
                CommitCheckpointFile(temporary, path);
            }
            else
            {
                AutoPlayCheckpointStore.Write(temporary, path);
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private void AdvanceInputFrame(GameWorld world)
    {
        using AutoPlayPerformanceProfile.Scope measurement = performance.Measure("Input.Callback");
        world.AdvanceAutoPlayInputFrame();
    }

    private static void AtomicWrite(string path, string content)
    {
        File.WriteAllText(path + ".tmp", content);
        CommitCheckpointFile(path + ".tmp", path);
    }

    internal static void CommitCheckpointFile(string temporary, string path)
    {
        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                File.Move(temporary, path, true);
                return;
            }
            catch (Exception exception) when (IsCheckpointSharingConflict(exception, path) && Stopwatch.GetElapsedTime(started) < TimeSpan.FromMilliseconds(500))
            {
                // Windows readers may temporarily deny delete sharing while inspecting the previous checkpoint.
                // Keep both files intact until the atomic replacement succeeds or the bounded retry fails.
                Thread.Sleep(10);
            }
        }
    }

    private static bool IsCheckpointSharingConflict(Exception exception, string path)
    {
        return OperatingSystem.IsWindows() && (exception is IOException or UnauthorizedAccessException) && (exception.HResult & 0xffff) is 5 or 32 or 33 && File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReadOnly) == 0;
    }
}
