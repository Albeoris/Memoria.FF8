using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayCaptureTests(ITestOutputHelper output)
{
    [Fact]
    public void FreshNativeCombatDefeatDoesNotRequireAnInputLossReceipt()
    {
        string hash = new('A', 64);
        ScriptedBattleOwner owner = new(20, 7, 9, 14, 0, hash);
        BattleEncounterOccurrence occurrence = new("encounter", 101, hash, SceneKind.Field, 20, 30, hash, owner);
        NativeBattleDefeatReturnBranch branch = new(0);
        NativeBattleAbandonment loss = new(occurrence, branch, 100, 108, 2)
        {
            ScriptWait = new(1, owner.Operation + 1, occurrence.SourceFrame + 1)
        };
        GameState field = new()
        {
            Scene = SceneKind.Field,
            FieldId = 75,
            FieldLoadContext = NativeFieldLoadContext.FromBattleDefeat(branch),
            AbandonedNativeBattles = [loss],
            LastNativeBattle = new(occurrence.OccurrenceId, 101, 1),
            AppliedBattleResultIds = [occurrence.OccurrenceId]
        };

        Assert.Same(loss, AutoPlayController.ReadFreshCombatDefeat(field));
        Assert.Null(AutoPlayController.ReadFreshCombatDefeat(field with { FieldLoadContext = NativeFieldLoadContext.FromFieldRequest(75) }));
        Assert.Null(AutoPlayController.ReadFreshCombatDefeat(field with { FieldId = 20, FieldLoadContext = NativeFieldLoadContext.FromFieldRequest(20), AbandonedNativeBattles = null }));
        Assert.Throws<InvalidDataException>(() => AutoPlayController.ReadFreshCombatDefeat(field with { LastNativeBattle = new("another", 101, 1) }));
    }

    [Fact]
    public void NativeCombatLossPublishesTerminalEvidenceWithoutRestoringInputTrial()
    {
        string fixture = TestResources.FixturePath("App.Tests.AutoPlayCaptureTests.2");
        GameState original = GameSession.Load(fixture);
        NativeBattleAbandonment loss = Assert.IsType<NativeBattleAbandonment>(AutoPlayController.ReadFreshCombatDefeat(original));
        Assert.Null(original.NativeGameOver);
        string gameDirectory = TestResources.GameDirectory;
        GameSession session = new(original);
        string directory = Directory.CreateTempSubdirectory("autoplay-terminal-combat-loss-").FullName;
        try
        {
            using GameWorld world = new(session, gameDirectory, validateWorldPresentation: false);
            using AutoPlayController controller = new(session, () => world, _ => throw new InvalidOperationException("A native combat defeat must not restore input trials."), directory) { StrategicCombat = true, CaptureBudgetMiB = 64 };
            controller.StartFromCurrentState();
            string entry = Assert.IsType<string>(controller.LatestCheckpoint);
            controller.State.InputSearch = new();
            controller.Advance(1);

            Assert.False(controller.Running);
            Assert.Null(controller.Error);
            Assert.False(controller.State.InputSearch.Closed);
            Assert.Equal(entry, controller.ReproductionPath);
            Assert.Equal(entry, controller.LatestCheckpoint);
            string terminal = Assert.IsType<string>(controller.CombatLossCheckpoint);
            AutoPlayRunState evidence = ReadManifest(terminal);
            GameState saved = GameSession.Load(Path.Combine(Path.GetDirectoryName(terminal)!, evidence.Snapshot!));
            Assert.Equal(loss, AutoPlayController.ReadFreshCombatDefeat(saved));
            Assert.Equal(original.AppliedBattleResultIds, saved.AppliedBattleResultIds);
            Assert.Equal(original.EventState?.GetProperty("Frame").GetInt64(), saved.EventState?.GetProperty("Frame").GetInt64());
            Assert.Null(saved.NativeGameOver);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void IdleFailurePreservesCurrentNativeFrameAndEntryCheckpoint()
    {
        string gameDirectory = TestResources.GameDirectory;
        GameSession session = GameWorld.CreateColdProcess(gameDirectory);
        GameWorld? world = null;
        ManualClock clock = new();
        string directory = Path.Combine(Path.GetTempPath(), "autoplay-failure-" + Guid.NewGuid().ToString("N"));
        try
        {
            GameWorld GetWorld() => world ??= new(session, gameDirectory, validateWorldPresentation: false);
            AutoPlayController controller = new(session, GetWorld, session.Restore, directory, deadlineTime: clock);
            session.StartNewGame();
            controller.StartFromCurrentState();
            string entry = Assert.Single(Directory.GetFiles(directory, "latest.run.json", SearchOption.AllDirectories));
            GameWorld live = GetWorld();
            live.EnsureField();
            live.Events.Step();
            JsonElement liveVm = live.Events.Capture();
            Assert.True(live.Events.Frame > 0);
            Assert.Empty(Directory.GetFiles(directory, "failure-*", SearchOption.AllDirectories));

            string staged = controller.StageAttempt("active-source.json", session.State);
            controller.State.ActiveBeforeCheckpoint = staged;
            controller.State.Steps = 7;
            for (int i = 0; i < 40; i++)
            {
                Memoria.AutoPlay.AutoPlayRecording.AppendRecent(controller.State.RecentActions, new(i, session.State.FieldId, "Field", $"Input {i}"));
            }
            controller.CheckIdleDeadline();
            clock.Advance(TimeSpan.FromSeconds(10));
            controller.Advance(1);

            Assert.False(controller.Running);
            Assert.Contains("10 seconds", controller.Error);
            string manifest = Assert.IsType<string>(controller.ReproductionPath);
            Assert.Equal("failure-0000000007.run.json", Path.GetFileName(manifest));
            AutoPlayRunState failure = ReadManifest(manifest);
            Assert.Equal(7, failure.Steps);
            Assert.Equal(32, failure.RecentActions.Count);
            Assert.Equal("Input 8", failure.RecentActions[0].Action);
            Assert.Equal("Input 39", failure.RecentActions[^1].Action);
            Assert.Equal(staged, failure.ActiveBeforeCheckpoint);
            string stagedPath = Path.Combine(Path.GetDirectoryName(manifest)!, staged);
            Assert.True(AutoPlayCheckpointStore.IsStored(stagedPath));
            Assert.Equal(session.State.FieldId, AutoPlayCheckpointStore.Load(stagedPath).FieldId);
            GameState saved = GameSession.Load(Path.Combine(Path.GetDirectoryName(manifest)!, failure.Snapshot!));
            JsonElement savedVm = Assert.IsType<JsonElement>(saved.EventState);
            Assert.Equal(live.Events.FieldId, saved.FieldId);
            Assert.Equal(live.Events.Frame, savedVm.GetProperty("Frame").GetInt64());
            Assert.True(JsonElement.DeepEquals(liveVm.GetProperty("Fibers"), savedVm.GetProperty("Fibers")));
            Assert.Equal("start.json", ReadManifest(entry).Snapshot);
            Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(entry)!, "start.json")));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            world?.Dispose();
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectedFailurePublicationKeepsThePreviousCheckpointAndItsDependencies(bool lateCollision)
    {
        string gameDirectory = TestResources.GameDirectory;
        string directory = Directory.CreateTempSubdirectory("autoplay-failure-rollback-").FullName;
        try
        {
            GameSession session = GameWorld.CreateColdProcess(gameDirectory);
            session.StartNewGame();
            using GameWorld world = new(session, gameDirectory, validateWorldPresentation: false);
            AutoPlayController controller = new(session, () => world, session.Restore, directory) { CaptureBudgetMiB = 16 };
            controller.StartFromCurrentState();
            world.EnsureField();
            world.Events.Step();
            string retained = controller.StageAttempt("retained-source.json", session.State);
            controller.State.ActiveBeforeCheckpoint = retained;
            string previous = controller.SaveBundle("entry", session.State);
            controller.MaintainCapture();
            string runDirectory = Path.GetDirectoryName(previous)!;
            string source = controller.StageAttempt("active-source.json", session.State with { X = session.State.X + 1 });
            controller.State.ActiveBeforeCheckpoint = source;
            controller.State.Steps = 7;
            if (lateCollision)
            {
                File.WriteAllText(Path.Combine(runDirectory, "failure-0000000007.run.json"), "occupied");
            }
            else
            {
                long used = Directory.EnumerateFiles(runDirectory, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
                using FileStream padding = File.Create(Path.Combine(runDirectory, "budget-padding"));
                padding.SetLength(16 * 1024L * 1024L - used - 1024);
            }
            var before = ReadFiles();

            controller.ReportHostFailure(new InvalidOperationException("Synthetic recoverable failure."));

            Assert.False(controller.Running);
            Assert.Contains("Exact failure snapshot unavailable", controller.Status);
            if (!lateCollision)
            {
                Assert.Contains("capture byte budget", controller.Status);
            }
            Assert.Equal(previous, controller.ReproductionPath);
            Assert.Equal(before, ReadFiles());
            Assert.False(File.Exists(Path.Combine(runDirectory, source)));
            Assert.False(File.Exists(Path.Combine(runDirectory, "failure-0000000007.json")));
            Assert.Empty(Directory.GetDirectories(runDirectory, ".failure-*"));
            Assert.Equal("entry.json", ReadManifest(previous).Snapshot);
            Assert.Equal(retained, ReadManifest(previous).ActiveBeforeCheckpoint);
            Assert.Equal(session.State.FieldId, GameSession.Load(Path.Combine(runDirectory, "entry.json")).FieldId);
            Assert.Equal(session.State.X, AutoPlayCheckpointStore.Load(Path.Combine(runDirectory, retained)).X);

            (string Name, long Bytes)[] ReadFiles() => Directory.EnumerateFiles(runDirectory, "*", SearchOption.AllDirectories)
                .Where(path => Path.GetFileName(path) != "failure.txt").Order().Select(path => (path, new FileInfo(path).Length)).ToArray();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void CaptureBudgetScansObserveExternalWritesWithoutAllocatingPerBlock()
    {
        string owner = Directory.CreateTempSubdirectory("autoplay-budget-").FullName;
        try
        {
            string directory = Directory.CreateDirectory(Path.Combine(owner, "campaign")).FullName;
            string blocks = Directory.CreateDirectory(Path.Combine(directory, ".blocks")).FullName;
            for (int i = 0; i < 512; i++)
            {
                File.WriteAllBytes(Path.Combine(blocks, $"{i:x64}.br"), [1, 2]);
            }
            long Available() => AutoPlayController.LimitFailureCaptureBytes(owner, 2048, owner, "3072", allowOwnerDirectory: true, campaignDirectory: directory);
            Assert.Equal(1024, Available());
            string sibling = Directory.CreateDirectory(Path.Combine(owner, "campaign-other")).FullName;
            using FileStream observer = new(Path.Combine(sibling, "trace"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
            observer.SetLength(1536);
            observer.Flush(true);
            long before = GC.GetAllocatedBytesForCurrentThread();
            long remaining = Available();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(512, remaining);
            Assert.True(allocated < 64 * 1024, $"Capture budget scan allocated {allocated} bytes for 512 blocks.");
            observer.SetLength(128);
            observer.Flush(true);
            Assert.Equal(1024, Available());
            File.WriteAllBytes(Path.Combine(directory, "manifest"), new byte[256]);
            Assert.Equal(768, Available());
            Assert.Throws<IOException>(() => AutoPlayController.LimitFailureCaptureBytes(directory, 2048, owner, "3072", campaignDirectory: Path.Combine(owner, "absent")));
        }
        finally
        {
            Directory.Delete(owner, recursive: true);
        }
    }

    [Fact]
    public void FailureAllowanceUsesTheStricterBudgetAndRejectsAnUnownedDirectory()
    {
        string owner = Directory.CreateTempSubdirectory("autoplay-failure-owner-").FullName;
        try
        {
            string directory = Directory.CreateDirectory(Path.Combine(owner, "checkpoints")).FullName;
            File.WriteAllBytes(Path.Combine(owner, "other-owner-file"), new byte[11]);
            File.WriteAllBytes(Path.Combine(directory, "snapshot"), new byte[7]);
            Assert.Equal(25, AutoPlayController.ReadOwnedCaptureCeiling("25", owner, "30"));
            Assert.Null(AutoPlayController.ReadOwnedCaptureCeiling(null, owner, "30"));
            Assert.Throws<IOException>(() => AutoPlayController.ReadOwnedCaptureCeiling("31", owner, "30"));
            Assert.Throws<IOException>(() => AutoPlayController.ReadOwnedCaptureCeiling("0", owner, "30"));
            Assert.Throws<IOException>(() => AutoPlayController.ReadOwnedCaptureCeiling("25", owner, null));
            Assert.Throws<IOException>(() => AutoPlayController.ReadOwnedCaptureCeiling("25", ".", "30"));
            Assert.Equal(12, AutoPlayController.LimitFailureCaptureBytes(directory, 100, owner, "30"));
            Assert.Equal(5, AutoPlayController.LimitFailureCaptureBytes(directory, 5, owner, "30"));
            Assert.Equal(0, AutoPlayController.LimitFailureCaptureBytes(directory, 100, owner, "0"));
            Assert.Equal(9, AutoPlayController.LimitFailureCaptureBytes(directory, 9, null, null));
            Assert.Throws<IOException>(() => AutoPlayController.LimitFailureCaptureBytes(directory, 100, owner, "-1"));
            Assert.Throws<IOException>(() => AutoPlayController.LimitFailureCaptureBytes(directory, 100, owner, null));
            Assert.Throws<IOException>(() => AutoPlayController.LimitFailureCaptureBytes(owner + "-sibling", 100, owner, "30"));
        }
        finally
        {
            Directory.Delete(owner, recursive: true);
        }
    }

    [Fact]
    public void OwnedRollingBundleKeepsThePreviousSnapshotWhenItsPendingOverlapCannotFit()
    {
        string owner = Directory.CreateTempSubdirectory("autoplay-rolling-owner-").FullName;
        try
        {
            string directory = Directory.CreateDirectory(Path.Combine(owner, "checkpoints")).FullName;
            GameSession session = GameSession.CreateColdProcess();
            AutoPlayController controller = new(session, () => throw new InvalidOperationException(), session.Restore, directory);
            string previous = Path.Combine(directory, "previous.run.json");
            string latest = Path.Combine(directory, "latest.run.json");
            string next = Path.Combine(directory, "next.run.json");
            string nextSnapshot = Path.Combine(directory, "next.json");
            controller.SaveOwnedBundle(directory, "previous.json", previous, session.State, new CaptureWriteBudget(8 * 1024 * 1024));
            byte[] committed = File.ReadAllBytes(latest);
            File.WriteAllBytes(Path.Combine(owner, "observer"), new byte[32]);
            long ownedBytes = Directory.EnumerateFiles(owner, "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length);
            long nextSnapshotBytes = new FileInfo(Path.Combine(directory, "previous.json")).Length;
            string ceiling = (ownedBytes + nextSnapshotBytes).ToString(System.Globalization.CultureInfo.InvariantCulture);
            long remaining = AutoPlayController.LimitFailureCaptureBytes(directory, long.MaxValue, owner, ceiling);

            Assert.Throws<IOException>(() => controller.SaveOwnedBundle(directory, "next.json", next, session.State, new CaptureWriteBudget(remaining)));
            Assert.Equal(committed, File.ReadAllBytes(latest));
            Assert.True(File.Exists(previous));
            Assert.False(File.Exists(next));
            Assert.False(File.Exists(nextSnapshot));
            Assert.Empty(Directory.GetDirectories(directory));
            Assert.Equal("previous.json", controller.State.Snapshot);
            Assert.Equal(session.State.FieldId, GameSession.Load(Path.Combine(directory, "previous.json")).FieldId);

            controller.SaveOwnedBundle(directory, "next.json", next, session.State, new CaptureWriteBudget(remaining + committed.Length * 2L));
            Assert.Equal("next.json", controller.State.Snapshot);
            Assert.Equal(File.ReadAllBytes(next), File.ReadAllBytes(latest));
            Assert.Equal(session.State.FieldId, GameSession.Load(nextSnapshot).FieldId);
            Assert.True(File.Exists(previous));
        }
        finally
        {
            Directory.Delete(owner, recursive: true);
        }
    }

    [Fact]
    public void InterruptedNativeCallbackKeepsExactDiagnosticAndResumesFromEntry()
    {
        string gameDirectory = TestResources.GameDirectory;
        GameSession session = GameWorld.CreateColdProcess(gameDirectory);
        string directory = Path.Combine(Path.GetTempPath(), "autoplay-interrupted-" + Guid.NewGuid().ToString("N"));
        try
        {
            session.StartNewGame();
            using GameWorld world = new(session, gameDirectory, validateWorldPresentation: false);
            AutoPlayController controller = new(session, () => world, session.Restore, directory);
            controller.StartFromCurrentState();
            string entry = Assert.Single(Directory.GetFiles(directory, "start.run.json", SearchOption.AllDirectories));
            world.EnsureField();
            world.Events.Step();
            long completedFrame = world.Events.Frame;
            Assert.False(world.Events.FieldCallbackInterrupted);
            world.Events.CommandExecuted += _ => throw new InvalidDataException("Synthetic host failure inside the VM callback.");
            EventScriptException failure = Assert.Throws<EventScriptException>(world.Events.Step);
            Assert.True(world.Events.Frame > completedFrame);
            Assert.True(world.Events.FieldCallbackInterrupted);

            controller.ReportHostFailure(failure);

            Assert.Equal(entry, controller.ReproductionPath);
            string diagnostic = Assert.IsType<string>(controller.DiagnosticFailurePath);
            AutoPlayRunState manifest = ReadManifest(diagnostic);
            Assert.Equal(Path.GetFileName(entry), manifest.InterruptedFieldCallbackEntry);
            GameState exact = GameSession.Load(Path.Combine(Path.GetDirectoryName(diagnostic)!, manifest.Snapshot!));
            JsonElement vm = Assert.IsType<JsonElement>(exact.EventState);
            Assert.True(vm.GetProperty("FieldCallbackInterrupted").GetBoolean());
            Assert.Equal(world.Events.Frame, vm.GetProperty("Frame").GetInt64());
            Assert.Contains("interrupted native callback", Assert.Throws<NotSupportedException>(() => world.Events.Restore(vm)).Message);
            Assert.Contains(entry, Assert.Throws<NotSupportedException>(() => controller.ResumeFrom(diagnostic)).Message);
            Assert.Equal("start.json", ReadManifest(entry).Snapshot);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void ExhaustedCaptureBudgetKeepsEntryCheckpointAndPrimaryError()
    {
        string directory = Path.Combine(Path.GetTempPath(), "autoplay-failure-budget-" + Guid.NewGuid().ToString("N"));
        try
        {
            GameSession session = GameSession.CreateColdProcess();
            AutoPlayController controller = new(session, () => throw new InvalidOperationException("Budget should be checked before allocating a world."), session.Restore, directory);
            controller.Start();
            string entry = Assert.Single(Directory.GetFiles(directory, "start.run.json", SearchOption.AllDirectories));
            using (FileStream occupied = File.Create(Path.Combine(Path.GetDirectoryName(entry)!, "occupied")))
            {
                occupied.SetLength(128L * 1024 * 1024);
            }

            controller.ReportHostFailure(new InvalidOperationException("Primary failure."));

            Assert.False(controller.Running);
            Assert.Equal(entry, controller.ReproductionPath);
            Assert.Contains("Primary failure.", controller.Error);
            Assert.Contains("128 MiB", controller.Status);
            Assert.Empty(Directory.GetFiles(directory, "failure*", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(directory, "*.tmp", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    private static AutoPlayRunState ReadManifest(string path) =>
        JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllText(path), AutoPlayController.JsonOptions)!;

    private sealed class ManualClock : TimeProvider
    {
        private long timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;

        public void Advance(TimeSpan elapsed)
        {
            timestamp += elapsed.Ticks;
        }
    }

    [Fact]
    public void ConfiguredHistoricalRunImportsWithinBudgetAndPreservesCurrentState()
    {
        string? fixture = Environment.GetEnvironmentVariable("MEMORIA_FF8_AUTOPLAY_STORAGE_MANIFEST");
        if (string.IsNullOrWhiteSpace(fixture))
        {
            Assert.Skip("Configure an external automatic exploration manifest for the storage integration check.");
        }
        string directory = Path.Combine(Path.GetTempPath(), "autoplay-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            AutoPlayRunState original = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllText(fixture), AutoPlayController.JsonOptions)!;
            string originalSnapshot = Path.GetFullPath(original.Snapshot!, Path.GetDirectoryName(fixture)!);
            int expectedField = GameSession.ReadSnapshotProjection<FieldProjection>(originalSnapshot).FieldId;
            GameSession session = GameSession.CreateColdProcess();
            AutoPlayController controller = new(session, () => throw new InvalidOperationException(), session.Restore, directory);
            controller.ResumeFrom(fixture);
            string importedManifest = Assert.Single(Directory.GetFiles(directory, "latest.run.json", SearchOption.AllDirectories));
            AutoPlayRunState imported = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllText(importedManifest), AutoPlayController.JsonOptions)!;
            Assert.Equal(original.Steps, imported.Steps);
            GameState restored = GameSession.Load(Path.Combine(Path.GetDirectoryName(importedManifest)!, imported.Snapshot!));
            Assert.Equal(expectedField, restored.FieldId);
            if (original.ForwardOnlyDialogue)
            {
                GameState source = GameSession.Load(originalSnapshot);
                Assert.Equal(source.EventState?.GetProperty("Frame").GetInt64(), restored.EventState?.GetProperty("Frame").GetInt64());
                Assert.Equal(source.GlobalRandom, restored.GlobalRandom);
                Assert.Equal(source.CrtRandom, restored.CrtRandom);
                Assert.Equal(source.AppliedBattleResultIds, restored.AppliedBattleResultIds);
                Assert.Equal(original.InputSearchHistory.Count, imported.InputSearchHistory.Count);
            }
            long bytes = Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length);
            output.WriteLine($"Imported capture: {bytes} bytes; {Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Length} files; {imported.InputSearchHistory.Count} closed search ledgers.");
            Assert.True(bytes < 128L * 1024 * 1024);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    private sealed record FieldProjection(int FieldId);

    [Fact]
    public void TimedTrialKeepsPreTrialAndBestViableForwardCheckpointOnLoss()
    {
        string directory = Path.Combine(Path.GetTempPath(), "autoplay-trial-retention-" + Guid.NewGuid().ToString("N"));
        try
        {
            GameSession session = GameSession.CreateColdProcess();
            session.Restore(session.State with { Scene = SceneKind.Field, FieldId = 129 });
            AutoPlayController controller = new(session, () => throw new InvalidOperationException(), session.Restore, directory)
            {
                StrategicCombat = true,
                RetainPreparationCheckpoints = true
            };
            controller.StartFromCurrentState();

            string preTrial = Save("entry-guard", 129, 0);
            string shallow = Save("entry-shallow", 131, 1190);
            string firstBattle = Save("battle-return-first", 132, 870);
            string deeper = Save("entry-deeper", 133, 500);
            Save("battle-return-backtracking", 132, 470);
            Save("entry-low-time", 134, 12);
            string loss = Save("battle-return-expired", 75, 0);

            Assert.True(File.Exists(preTrial));
            Assert.False(File.Exists(shallow));
            Assert.False(File.Exists(firstBattle));
            Assert.True(File.Exists(deeper));
            Assert.True(File.Exists(loss));
            Assert.Equal(4, Directory.GetFiles(Path.GetDirectoryName(loss)!, "*.run.json").Length);
            string deeperSnapshot = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllText(deeper), AutoPlayController.JsonOptions)!.Snapshot!;
            GameState recovered = GameSession.Load(Path.Combine(Path.GetDirectoryName(deeper)!, deeperSnapshot));
            Assert.Equal(133, recovered.FieldId);
            Assert.Equal(500, Assert.Single(recovered.ExamTimer!.Alternatives).Remaining);

            string Save(string name, int field, int remaining)
            {
                controller.State.Steps++;
                session.Restore(session.State with
                {
                    FieldId = field,
                    WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame().WriteBytes(256, 2, 23),
                    ExamTimer = NativeExamTimerState.FromReachedSet(remaining) with { DisplayEnabled = remaining > 0, Event182Mask4 = remaining > 0 }
                });
                string manifest = controller.SaveBundle(name, session.PrepareSnapshot());
                controller.MaintainCapture();
                return manifest;
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void RepeatedCheckpointsKeepCurrentStandaloneAndBoundedFiles()
    {
        string directory = Path.Combine(Path.GetTempPath(), "autoplay-retention-" + Guid.NewGuid().ToString("N"));
        try
        {
            GameSession session = GameSession.CreateColdProcess();
            session.Restore(session.State with { Scene = SceneKind.Field, FieldId = 130 });
            AutoPlayController controller = new(session, () => throw new InvalidOperationException(), session.Restore, directory);
            controller.StartFromCurrentState();
            string manifest = string.Empty;
            for (int step = 0; step < 100; step++)
            {
                controller.State.Steps++;
                session.Restore(session.State with { X = step });
                manifest = controller.SaveBundle($"event-{step:D10}", session.PrepareSnapshot());
                controller.MaintainCapture();
            }
            AutoPlayRunState state = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllText(manifest), AutoPlayController.JsonOptions)!;
            Assert.Equal(100, state.Steps);
            Assert.Equal(99, GameSession.Load(Path.Combine(Path.GetDirectoryName(manifest)!, state.Snapshot!)).X);
            Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(manifest)!, "*.run.json").Length);
            Assert.True(Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Length < 30);
            Assert.True(Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Sum(path => new FileInfo(path).Length) < 1024 * 1024);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    public void ClosedSearchRetiresFilesWhileOpenSearchKeepsEveryRecoveryFrame()
    {
        AutoPlayInputSearch closed = new() { Closed = true, Frames = [new() { Checkpoint = "closed.json", Context = new() { BeforeCheckpoint = "closed-before.json" }, Trials = [new() { Diagnostic = "native loss" }] }] };
        AutoPlayInputSearch open = new() { Frames = [new() { Checkpoint = "root.json" }, new() { Checkpoint = "sibling.json", Context = new() { BeforeCheckpoint = "event.json" } }] };
        AutoPlayRunState state = new() { Snapshot = "current.json", InputSearchHistory = [closed], InputSearch = open };
        AutoPlayController.RetireClosedSearchSnapshots(state);
        Assert.True(closed.SnapshotsRetired);
        Assert.Equal("native loss", Assert.Single(Assert.Single(closed.Frames).Trials).Diagnostic);
        Assert.Empty(Assert.Single(closed.Frames).Checkpoint);
        Assert.Equal(new[] { "current.json", "event.json", "root.json", "sibling.json" }, AutoPlayController.CaptureDependencies(state).Order().ToArray());
        Assert.False(open.SnapshotsRetired);
    }

    [Fact]
    public void OpenChoiceRetainsTheOriginalEventCheckpoint()
    {
        AutoPlayChoiceCoverage choice = new() { BeforeCheckpoint = "choice.json", BeforeContext = new() { BeforeCheckpoint = "source.json" } };
        AutoPlayRunState state = new();
        state.Coverage.Choices.Add(choice);

        Assert.Equal(new[] { "choice.json", "source.json" }, AutoPlayController.CaptureDependencies(state).Order().ToArray());
        choice.Finished = true;
        Assert.Empty(AutoPlayController.CaptureDependencies(state));
    }
}
