using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayControllerTests
{
    [Fact]
    public void BattleWatchdogSeparatesSlowNativeWorkFromAStalledCallbackOrAction()
    {
        ManualClock clock = new();
        TimeSpan idleLimit = AutoPlayController.MaximumIdleTime;
        AutoPlayBattleCallbackDeadline deadline = new(new AutoPlayIdleDeadline(clock, idleLimit), idleLimit);
        object encounter = new();
        deadline.Observe(encounter, 5000, progressed: true, attemptedPresentation: true);
        for (int index = 1; index <= 4; index++)
        {
            clock.Advance(TimeSpan.FromSeconds(5));
            deadline.Observe(encounter, 5000 + index * 20, progressed: false, attemptedPresentation: true);
            deadline.Check(multiplier: 6);
        }

        deadline.Observe(encounter, 5929, progressed: false, attemptedPresentation: true);
        deadline.Check(multiplier: 6);
        deadline.Observe(encounter, 5930, progressed: false, attemptedPresentation: true);
        Assert.Contains("930 native presentation callbacks", Assert.Throws<TimeoutException>(() => deadline.Check(multiplier: 6)).Message);

        deadline.Observe(encounter, 5930, progressed: true, attemptedPresentation: true);
        deadline.Check(multiplier: 6);
        clock.Advance(idleLimit + TimeSpan.FromSeconds(4));
        deadline.Check(multiplier: 6);
        deadline.Observe(encounter, 5930, progressed: false, attemptedPresentation: true);
        deadline.Check(multiplier: 6);
        deadline.Observe(encounter, 5931, progressed: false, attemptedPresentation: true);
        deadline.Check(multiplier: 6);

        clock.Advance(idleLimit);
        deadline.Observe(encounter, 5931, progressed: false, attemptedPresentation: true);
        deadline.Check(multiplier: 6);
        deadline.Observe(encounter, 5931, progressed: false, attemptedPresentation: true);
        Assert.Contains("no native callbacks", Assert.Throws<TimeoutException>(() => deadline.Check(multiplier: 6)).Message);

        deadline.Observe(new object(), 0, progressed: false, attemptedPresentation: true);
        deadline.Check(multiplier: 6);
        deadline.Clear();
        Assert.False(deadline.Active);
    }

    [Fact]
    public void BattleEntryWatchdogCountsNativeAdmissionButNotRepeatedGraphicsCallbacks()
    {
        NativeBattleGraphicsState graphics = new(new BattleActorModels([]), NativeBattleModelBoundary.FromRetainedMemory(null), 0, 0, NativeBattleEffectsState.Clear(BattleContactTaskStorageContract.ExpandableArena));
        AutoPlayBattleEntryProgress? start = AutoPlayController.ReadBattleEntryProgress(graphics);

        Assert.NotNull(start);
        Assert.Equal(start, AutoPlayController.ReadBattleEntryProgress(graphics with { Callback = 500 }));
        Assert.NotEqual(start, AutoPlayController.ReadBattleEntryProgress(graphics with { EntryLifecycle = 1 }));
        Assert.NotEqual(start, AutoPlayController.ReadBattleEntryProgress(graphics with { EntryGatePhase = 1 }));
        Assert.NotEqual(start, AutoPlayController.ReadBattleEntryProgress(graphics with { ModelLoadCount = 1 }));
        Assert.Null(AutoPlayController.ReadBattleEntryProgress(graphics with { EntryReady = true, EntryLifecycle = 4 }));
    }

    [Fact]
    public void RetiringOnePredicateCountsAsProgressWithoutCompletionOrRepeatCredit()
    {
        AutoPlayRunState state = new();
        AutoPlayPlanner planner = new(state.Coverage);
        AutoPlayVisit visit = new("room", "region");
        planner.Observe(visit, [new("talk", AutoPlayEventKind.Interaction, ConditionSignature: "first")]);
        int before = AutoPlayController.ProgressScore(state);
        planner.BeginEvent("room", "talk");
        planner.Block("room", "talk", "No native interaction was reached.");
        int retired = AutoPlayController.ProgressScore(state);
        Assert.Equal(before + 1, retired);
        Assert.False(Assert.Single(Assert.Single(state.Coverage.Visits).Events).Completed);
        planner.Observe(visit, [new("talk", AutoPlayEventKind.Interaction, ConditionSignature: "first")]);
        Assert.Null(planner.Plan("room"));
        planner.Block("room", "talk", "The same predicate remains blocked.");
        Assert.Equal(retired, AutoPlayController.ProgressScore(state));
        planner.Observe(visit, [new("talk", AutoPlayEventKind.Interaction, ConditionSignature: "second")]);
        planner.BeginEvent("room", "talk");
        planner.Block("room", "talk", "A different predicate was attempted.");
        Assert.Equal(retired + 1, AutoPlayController.ProgressScore(state));
        Assert.False(Assert.Single(Assert.Single(state.Coverage.Visits).Events).Completed);
    }

    [Fact]
    public void ScoringVisitedEventsDoesNotAllocateOnEveryControllerStep()
    {
        AutoPlayRunState state = new();
        AutoPlayPlanner planner = new(state.Coverage);
        for (int index = 0; index < 64; index++)
        {
            planner.Observe(new AutoPlayVisit($"room{index}", "region"), [new("talk", AutoPlayEventKind.Interaction)]);
        }

        Assert.Equal(0, AutoPlayController.CountParticipantDeferrals(state));
        int expected = AutoPlayController.ProgressScore(state);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int score = 0;
        for (int step = 0; step < 32; step++)
        {
            score += AutoPlayController.ProgressScore(state);
            score += AutoPlayController.CountParticipantDeferrals(state);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(64, expected);
        Assert.Equal(expected * 32, score);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void StandaloneStartPreservesSessionAndSettingsWithFreshCoverage()
    {
        using TestRun run = new();
        GameState initial = run.Session.State with { Scene = SceneKind.Field, FieldId = 130, X = 17, Y = 29, FullBattlePlaythrough = true };
        run.Session.Restore(initial);
        AutoPlayController controller = new(run.Session, () => throw new InvalidOperationException("Starting must not allocate a field."), _ => throw new InvalidOperationException("Starting must not replace the loaded state."), run.Directory, createColdProcess: () => throw new InvalidOperationException("Starting must not create a cold process."));
        controller.State.Steps = 42;
        controller.State.ObservedMessages.Add("Old exploration.");
        controller.StartFromCurrentState();
        Assert.Same(initial, run.Session.State);
        Assert.True(controller.Running);
        Assert.Equal(0, controller.State.Steps);
        Assert.Empty(controller.State.ObservedMessages);
        string manifest = Assert.Single(Directory.GetFiles(run.Directory, "start.run.json", SearchOption.AllDirectories));
        GameState saved = GameSession.Load(Path.Combine(Path.GetDirectoryName(manifest)!, ReadManifest(manifest).Snapshot!));
        Assert.Equal(130, saved.FieldId);
        Assert.Equal(17, saved.X);
        Assert.Equal(29, saved.Y);
        Assert.True(saved.FullBattlePlaythrough);
        Assert.Equal(initial.CrtRandom, saved.CrtRandom);
    }

    [Fact]
    public void AutomaticRecoveryBoundaryChangesOnlyOnLocationEntry()
    {
        GameState field = new() { Scene = SceneKind.Field, FieldId = 130, FieldLoadContext = NativeFieldLoadContext.FromFieldRequest(130) };
        Assert.False(AutoPlayController.EnteredLocation(field, field with { X = 10 }));
        Assert.False(AutoPlayController.EnteredLocation(field, field with { Scene = SceneKind.Movie }));
        Assert.False(AutoPlayController.EnteredLocation(field with { Scene = SceneKind.Movie }, field));
        Assert.True(AutoPlayController.EnteredLocation(field, field with { FieldId = 131 }));
        Assert.True(AutoPlayController.EnteredLocation(field, field with { Scene = SceneKind.WorldMap }));
        Assert.True(AutoPlayController.EnteredLocation(field, field with { FieldLoadContext = NativeFieldLoadContext.FromFieldRequest(130) }));
    }

    [Theory]
    [InlineData(33, "172:33", 33, false)]
    [InlineData(33, "172:33", 34, true)]
    [InlineData(null, "172:33", 33, false)]
    [InlineData(null, "world:33", 34, true)]
    [InlineData(null, "unknown", 33, null)]
    public void Transition_story_observation_uses_recorded_entry_and_actual_exit_without_inventing_missing_metadata(int? entry, string visit, int exit, bool? expected)
    {
        Assert.Equal(expected, AutoPlayController.ObserveStoryChange(entry, visit, exit));
    }

    [Fact]
    public void PresentationFailureStopsTheControllerAndPreservesTheEntryStandalone()
    {
        using TestRun run = new();
        AutoPlayController controller = run.Create(() => throw new InvalidOperationException("Capture unavailable."));
        controller.Start();
        controller.State.Steps = 17;
        controller.ReportHostFailure(new InvalidDataException("Synthetic rasterizer fault."));
        Assert.False(controller.Running);
        Assert.Contains("Synthetic rasterizer fault.", controller.Error);
        Assert.NotNull(controller.ReproductionPath);
        AutoPlayRunState saved = ReadManifest(controller.ReproductionPath);
        Assert.Equal(0, saved.Steps);
        Assert.Equal(74, GameSession.Load(Path.Combine(Path.GetDirectoryName(controller.ReproductionPath)!, saved.Snapshot!)).FieldId);
    }

    [Fact]
    public void IdleDeadlineFailsAtTenSecondsAndCanBeResetWithoutSleeping()
    {
        using TestRun run = new();
        ManualClock clock = new();
        AutoPlayController controller = new(run.Session, () => throw new InvalidOperationException(), run.Session.Restore, run.Directory, deadlineTime: clock);
        clock.Advance(TimeSpan.FromMilliseconds(9999));
        controller.CheckIdleDeadline();
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Throws<TimeoutException>(controller.CheckIdleDeadline);
        controller.ResetIdleDeadline();
        controller.CheckIdleDeadline();
    }

    [Fact]
    public void NativeCutsceneConfirmationExtendsTheDeadlineForOneReplay()
    {
        using TestRun run = new();
        ManualClock clock = new();
        AutoPlayController controller = new(run.Session, () => throw new InvalidOperationException(), run.Session.Restore, run.Directory, deadlineTime: clock);
        DialogueState opened = new(0, 14, "Dialogue", 160, 8, ObjectId: 0, ScriptId: 8, Operation: 171);
        DialogueOutcome closed = new(801, 0, 8, 171, 795, 14, null, null, 1);
        clock.Advance(TimeSpan.FromSeconds(9));
        controller.ObserveCutsceneConfirmation("801:395", opened, closed with { Operation = 172 });
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Throws<TimeoutException>(controller.CheckIdleDeadline);
        controller.ObserveCutsceneConfirmation("801:395", opened, closed);
        clock.Advance(TimeSpan.FromSeconds(9));
        controller.ObserveCutsceneConfirmation("801:395", opened, closed with { Frame = 950, ActionIndex = 2 });
        clock.Advance(TimeSpan.FromSeconds(9));
        controller.CheckIdleDeadline();
        controller.ObserveCutsceneConfirmation("801:395", opened, closed with { Frame = 1020, ActionIndex = 3 });
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Throws<TimeoutException>(controller.CheckIdleDeadline);
    }

    [Fact]
    public void ForwardDialoguePolicyKeepsOneSuccessfulOptionAndLeavesAnUnsolvedChoiceAvailable()
    {
        using TestRun run = new();
        AutoPlayController controller = new(run.Session, () => throw new InvalidOperationException(), run.Session.Restore, run.Directory);
        AutoPlayPlanner planner = new(controller.State.Coverage);
        planner.ObserveChoice("briefing", 2, 2);
        planner.RegisterChoiceCheckpoint("briefing", "original.json");
        planner.BeginChoiceOption("briefing", 2);
        planner.CompleteChoiceAtControlReturn("briefing", "returned.json");
        planner.ObserveChoice("blocked", 2, 2);
        planner.RegisterChoiceCheckpoint("blocked", "blocked-before.json");
        controller.State.PrimaryContinuation = "returned.json";

        Assert.False(controller.KeepCurrentChoiceContinuation());
        Assert.Equal(AutoPlayChoiceStepKind.Replay, planner.PlanChoice("briefing").Kind);
        Assert.Equal("returned.json", controller.State.PrimaryContinuation);

        controller.State.ForwardOnlyDialogue = true;
        Assert.True(controller.KeepCurrentChoiceContinuation());
        Assert.Equal(AutoPlayChoiceStepKind.Complete, planner.PlanChoice("briefing").Kind);
        Assert.Equal(AutoPlayChoiceStepKind.Select, planner.PlanChoice("blocked").Kind);
        Assert.Equal(2, Assert.Single(controller.State.Coverage.Choices.Single(choice => choice.Key == "briefing").CompletedOptions));
        Assert.Null(controller.State.PrimaryContinuation);
    }

    [Fact]
    public void EndingRequiresTheVerifiedSharedCompletionReceipt()
    {
        GameState ending = new() { Scene = SceneKind.Field, FieldId = 76, MovieSource = new NativeMovieSource(3, 5), MoviePlayback = new MoviePlaybackState(100, 100, false, true, false) };
        Assert.False(AutoPlayController.IsEnding(ending));
        Ff8CompletionState receipt = new(1, Guid.NewGuid().ToString("N"), 76, 20055, Ff8CompletionState.OriginalEndingProgramHash, 3064, false);
        Assert.True(AutoPlayController.IsEnding(ending with { Ff8Completion = receipt }));
    }

    [Theory]
    [InlineData(1, 1, "NativeHalt")]
    [InlineData(0, 2, "NativeHalt")]
    [InlineData(0, 1, "NativeWait")]
    [InlineData(0, 1, null)]
    public void UnrelatedOrNonterminalFibersCannotEstablishCompletion(int objectId, int scriptId, string? waitReason)
    {
        GameState ending = new() { Scene = SceneKind.Field, FieldId = 76, MovieSource = new NativeMovieSource(3, 5), MoviePlayback = new MoviePlaybackState(100, 100, false, true, false), EventState = JsonSerializer.SerializeToElement(new { Fibers = new[] { new { ObjectId = objectId, ScriptId = scriptId, WaitReason = waitReason } } }) };
        Assert.False(AutoPlayController.IsEnding(ending));
    }

    [Fact]
    public void StartSavesNativeColdNewGameBeforeAccessingResources()
    {
        using TestRun run = new();
        int worldRequests = 0;
        AutoPlayController controller = run.Create(() =>
        {
            worldRequests++;
            throw new InvalidOperationException("Resources are unavailable.");
        });
        controller.Start();
        Assert.True(controller.Running);
        Assert.Equal(0, worldRequests);
        string manifest = Assert.Single(Directory.GetFiles(run.Directory, "start.run.json", SearchOption.AllDirectories));
        AutoPlayRunState state = ReadManifest(manifest);
        Assert.Equal(1, state.Seed);
        Assert.Equal(0, state.Steps);
        GameState saved = GameSession.Load(Path.Combine(Path.GetDirectoryName(manifest)!, state.Snapshot!));
        Assert.Equal(SceneKind.Field, saved.Scene);
        Assert.Equal(74, saved.FieldId);
        Assert.Equal("start0", saved.FieldName);
        GameSession expected = GameSession.CreateColdProcess();
        expected.StartNewGame();
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(expected.State), JsonSerializer.SerializeToElement(saved)));
    }

    [Fact]
    public void StrategicStartEnablesNativeRandomEncountersBeforeRestoringAndSavingNewGame()
    {
        using TestRun run = new();
        AutoPlayController controller = new(run.Session, () => throw new InvalidOperationException("Startup must not allocate a field."), state =>
        {
            Assert.Equal(new RandomEncounterSessionState(true, NativeRandomEncounterState.FromColdProcess(), null), state.RandomEncounters);
            run.Session.Restore(state);
        }, run.Directory) { StrategicCombat = true };

        controller.Start();

        Assert.True(run.Session.State.FullBattlePlaythrough);
        string manifest = Assert.Single(Directory.GetFiles(run.Directory, "start.run.json", SearchOption.AllDirectories));
        GameState saved = GameSession.Load(Path.Combine(Path.GetDirectoryName(manifest)!, ReadManifest(manifest).Snapshot!));
        Assert.Equal(run.Session.State.RandomEncounters, saved.RandomEncounters);
    }

    [Fact]
    public void StrategicResumeEnablesNativeRandomEncountersWithoutResettingFieldOrWorldProgress()
    {
        using TestRun run = new();
        NativeRandomEncounterState native = NativeRandomEncounterState.FromColdProcess().InitializeWorld(133) with { FieldIndex = 27, FieldStep = 44, FieldDanger = 120, WorldStep = 17, WorldDanger = 51 };
        run.Session.StartNewGame();
        run.Session.SetRandomEncounters(new(false, native, null));
        AutoPlayController previous = run.Create(() => throw new InvalidOperationException("Saving must not allocate a field."));
        previous.StartFromCurrentState();
        string manifest = Assert.Single(Directory.GetFiles(run.Directory, "start.run.json", SearchOption.AllDirectories));
        AutoPlayController strategic = new(run.Session, () => throw new InvalidOperationException("Restoring must not allocate a field."), run.Session.Restore, run.Directory) { StrategicCombat = true };

        strategic.ResumeFrom(manifest);

        Assert.Equal(new RandomEncounterSessionState(true, native, null), run.Session.State.RandomEncounters);
        Assert.True(run.Session.State.FullBattlePlaythrough);
    }

    [Fact]
    public void StrategicPacingOverridePersistsAcrossResumesWithoutChangingTheSourceCampaign()
    {
        using TestRun run = new();
        run.Session.StartNewGame();
        run.Session.SetGameplayPreferences(run.Session.State.GameplayPreferences with { AtbMode = BattleAtbMode.Normal });
        NativeRandomEncounterState counters = NativeRandomEncounterState.FromColdProcess() with { FieldIndex = 27, FieldStep = 44, FieldDanger = 120 };
        RandomEncounterSessionState encounters = new(true, counters, new(SceneKind.Field, 74, 2, 58, new string('A', 64)));
        run.Session.SetRandomEncounters(encounters);
        GameWorld RejectAllocation() => throw new InvalidOperationException("Pacing configuration must not allocate a field or advance a battle.");
        AutoPlayController source = new(run.Session, RejectAllocation, run.Session.Restore, run.Directory) { StrategicCombat = true };
        source.StartFromCurrentState();
        string original = Assert.IsType<string>(source.LatestCheckpoint);
        byte[] originalManifest = File.ReadAllBytes(original);
        string originalSnapshot = Path.Combine(Path.GetDirectoryName(original)!, ReadManifest(original).Snapshot!);
        byte[] originalState = File.ReadAllBytes(originalSnapshot);

        Assert.Equal(BattleAtbMode.Normal, source.EffectiveBattleAtbMode);
        Assert.Null(source.StrategicBattleSpeedMultiplier);
        AutoPlayController configured = new(run.Session, RejectAllocation, run.Session.Restore, run.Directory)
        {
            StrategicCombat = true,
            RequestedStrategicBattleAtbMode = BattleAtbMode.TurnBased,
            RequestedStrategicBattleSpeedMultiplier = 6
        };
        configured.ResumeFrom(original);
        string resumed = Assert.IsType<string>(configured.LatestCheckpoint);

        AutoPlayController inherited = new(run.Session, RejectAllocation, run.Session.Restore, run.Directory);
        inherited.ResumeFrom(resumed);

        Assert.Equal(BattleAtbMode.TurnBased, inherited.EffectiveBattleAtbMode);
        Assert.Equal(6, inherited.StrategicBattleSpeedMultiplier);
        Assert.Equal(BattleAtbMode.Normal, run.Session.State.GameplayPreferences.AtbMode);
        Assert.Equal(encounters, run.Session.State.RandomEncounters);
        Assert.Equal(originalManifest, File.ReadAllBytes(original));
        Assert.Equal(originalState, File.ReadAllBytes(originalSnapshot));
    }

    [Fact]
    public void ColdResourceFailureKeepsReplayableSnapshotAndRepeatsTheSameFault()
    {
        using TestRun run = new();
        AutoPlayController controller = run.Create(() => throw new InvalidOperationException("Synthetic allocation failure."));
        controller.Start();
        controller.Advance(1);
        Assert.False(controller.Running);
        Assert.Contains("Synthetic allocation failure.", controller.Error);
        Assert.NotNull(controller.ReproductionPath);
        Assert.True(File.Exists(controller.ReproductionPath));
        AutoPlayRunState saved = ReadManifest(controller.ReproductionPath);
        Assert.Equal(0, saved.Steps);
        Assert.Equal(74, GameSession.Load(Path.Combine(Path.GetDirectoryName(controller.ReproductionPath)!, saved.Snapshot!)).FieldId);
        controller.ReplayFailure();
        Assert.True(controller.Running);
        Assert.Null(controller.Error);
        controller.Advance(1);
        Assert.False(controller.Running);
        Assert.Contains("Synthetic allocation failure.", controller.Error);
        Assert.Equal(0, controller.State.Steps);
    }

    [Theory]
    [InlineData(2, 1, "snapshot.json")]
    [InlineData(1, 2, "snapshot.json")]
    [InlineData(1, 1, null)]
    public void ResumeRejectsUnsupportedManifestBeforeReplacingSession(int version, int seed, string? snapshot)
    {
        using TestRun run = new();
        string path = Path.Combine(run.Directory, "invalid.run.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new AutoPlayRunState { Version = version, Seed = seed, Snapshot = snapshot }, AutoPlayController.JsonOptions));
        int restores = 0;
        AutoPlayController controller = new(run.Session, () => throw new InvalidOperationException(), _ => restores++, run.Directory);
        Assert.Throws<InvalidDataException>(() => controller.ResumeFrom(path));
        Assert.Equal(0, restores);
        Assert.False(controller.Running);
    }

    [Fact]
    public void ResumeRestoresSavedPlannerStateAndUsesManifestRelativeSnapshot()
    {
        using TestRun run = new();
        AutoPlayController controller = run.Create(() => throw new InvalidOperationException("Resources are unavailable."));
        controller.Start();
        string manifest = Assert.Single(Directory.GetFiles(run.Directory, "start.run.json", SearchOption.AllDirectories));
        AutoPlayRunState state = ReadManifest(manifest);
        state.Steps = 42;
        state.SettleFrames = 2;
        state.Coverage.Visits.Add(new AutoPlayVisitCoverage { Visit = new AutoPlayVisit("74:0", "region"), Events = [new AutoPlayEventCoverage { Event = new AutoPlayEvent("talk", AutoPlayEventKind.Interaction), Completed = true }] });
        state.Coverage.Choices.Add(new AutoPlayChoiceCoverage { Key = "choice", OptionCount = 2, BeforeCheckpoint = "choice.json", ContinuationCheckpoint = "continuation.json" });
        state.PrimaryContinuation = "continuation.json";
        string sourceDirectory = Path.GetDirectoryName(manifest)!;
        File.Copy(Path.Combine(sourceDirectory, state.Snapshot!), Path.Combine(sourceDirectory, "choice.json"));
        File.Copy(Path.Combine(sourceDirectory, state.Snapshot!), Path.Combine(sourceDirectory, "continuation.json"));
        File.WriteAllText(manifest, JsonSerializer.Serialize(state, AutoPlayController.JsonOptions));
        Dictionary<string, byte[]> originals = Directory.GetFiles(sourceDirectory).ToDictionary(path => path, File.ReadAllBytes);
        run.Session.Restore(new GameState());
        controller.ResumeFrom(manifest);
        Assert.Equal(74, run.Session.State.FieldId);
        Assert.Equal(42, controller.State.Steps);
        Assert.Equal(2, controller.State.SettleFrames);
        Assert.True(Assert.Single(Assert.Single(controller.State.Coverage.Visits).Events).Completed);
        Assert.Equal(manifest, controller.ReproductionPath);
        AutoPlayChoiceCoverage choice = Assert.Single(controller.State.Coverage.Choices);
        string resumed = Assert.Single(Directory.GetFiles(run.Directory, "resume-start.run.json", SearchOption.AllDirectories));
        string resumedDirectory = Path.GetDirectoryName(resumed)!;
        Assert.NotEqual(sourceDirectory, resumedDirectory);
        foreach ((string? imported, string original) in new[] { (choice.BeforeCheckpoint, "choice.json"), (choice.ContinuationCheckpoint, "continuation.json"), (controller.State.PrimaryContinuation, "continuation.json") })
        {
            Assert.NotNull(imported);
            Assert.False(Path.IsPathRooted(imported));
            Assert.Equal(JsonSerializer.Serialize(GameSession.Load(Path.Combine(sourceDirectory, original))), JsonSerializer.Serialize(AutoPlayCheckpointStore.Load(Path.Combine(resumedDirectory, imported))));
        }
        controller.Advance(1);
        Assert.False(controller.Running);
        Assert.Contains("Resources are unavailable.", controller.Error);
        foreach ((string path, byte[] bytes) in originals)
        {
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
    }

    [Fact]
    public void PausedControllerDoesNotTouchResourcesOrWriteAnotherCheckpoint()
    {
        using TestRun run = new();
        ManualClock clock = new();
        int requests = 0;
        AutoPlayController controller = new(run.Session, () =>
        {
            requests++;
            throw new InvalidOperationException("Resources are unavailable.");
        }, run.Session.Restore, run.Directory, clock);
        controller.Start();
        controller.Pause();
        clock.Advance(TimeSpan.FromMinutes(2));
        controller.Advance(10);
        Assert.Equal(0, requests);
        Assert.Equal(0, controller.State.Steps);
        Assert.Empty(Directory.GetFiles(run.Directory, "minute-*.run.json", SearchOption.AllDirectories));
        controller.Resume();
        controller.Advance(1);
        Assert.True(requests > 0);
        Assert.False(controller.Running);
    }

    private static AutoPlayRunState ReadManifest(string path)
    {
        return JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllText(path), AutoPlayController.JsonOptions)!;
    }

    private sealed class ManualClock : TimeProvider
    {
        private long timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddTicks(timestamp);

        public void Advance(TimeSpan elapsed)
        {
            timestamp += elapsed.Ticks;
        }
    }

    private sealed class TestRun : IDisposable
    {
        public TestRun()
        {
            System.IO.Directory.CreateDirectory(Directory);
        }

        public string Directory { get; } = Path.Combine(Path.GetTempPath(), "ff8-autoplay-controller-" + Guid.NewGuid().ToString("N"));
        public GameSession Session { get; } = GameSession.CreateColdProcess();

        public AutoPlayController Create(Func<GameWorld> getWorld)
        {
            return new AutoPlayController(Session, getWorld, Session.Restore, Directory);
        }

        public void Dispose()
        {
            System.IO.Directory.Delete(Directory, true);
        }
    }
}
