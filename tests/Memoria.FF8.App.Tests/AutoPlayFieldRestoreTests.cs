using System.Diagnostics;
using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayFieldRestoreTests
{
    [Fact]
    public void NeutralSameFieldReloadMatchesColdNativeOwnersAndNextCallbackWithFreshDiagnostics()
    {
        string manifest = TestResources.FixturePath("App.Tests.AutoPlayObservedInputTests.1");
        byte[] originalManifest = File.ReadAllBytes(manifest);
        AutoPlayRunState run = JsonSerializer.Deserialize<AutoPlayRunState>(originalManifest, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, run.Snapshot!);
        byte[] originalSnapshot = File.ReadAllBytes(snapshot);
        GameState source = GameSession.Load(snapshot);
        GameSession warmSession = GameSession.CreateColdProcess();
        warmSession.Restore(source);
        using GameWorld warm = new(warmSession, TestResources.GameDirectory, validateWorldPresentation: false);
        warm.EnsureField();
        warmSession.SetEventState(warm.Events.Capture());
        GameState checkpoint = warmSession.State;
        Assert.Equal(902, checkpoint.FieldId);
        Assert.Equal(395, warm.Events.Frame);
        var field = warm.Field;
        warm.Apply(new(PlayerActionKind.FieldButtons, Value: 0));
        warm.AdvanceAutoPlayInputFrame();
        Assert.NotEmpty(warm.Events.ActionLog);

        long reloadStarted = Stopwatch.GetTimestamp();
        Assert.True(warm.TryRestoreAutoPlayFieldSnapshot(checkpoint));
        double reloadMilliseconds = Stopwatch.GetElapsedTime(reloadStarted).TotalMilliseconds;
        Assert.Same(field, warm.Field);
        Assert.Empty(warm.Events.ActionLog);
        Assert.Empty(warm.Events.Coverage);
        Assert.Empty(warm.Events.Decisions);
        Assert.Empty(warm.Events.DialogueOutcomes);
        Assert.Empty(warm.Events.LineCrossings);

        long coldStarted = Stopwatch.GetTimestamp();
        GameSession coldSession = GameSession.CreateColdProcess();
        coldSession.Restore(checkpoint);
        using GameWorld cold = new(coldSession, TestResources.GameDirectory, validateWorldPresentation: false);
        cold.EnsureField();
        double coldMilliseconds = Stopwatch.GetElapsedTime(coldStarted).TotalMilliseconds;
        AssertEquivalent(warmSession, warm, coldSession, cold);

        PlayerAction action = new(PlayerActionKind.Wait, Frames: 1);
        Assert.Equal(warm.Apply(action), cold.Apply(action));
        AssertEquivalent(warmSession, warm, coldSession, cold);
        Assert.Equal(1, Assert.Single(warm.Events.ActionLog).Index);
        Assert.Equal(JsonSerializer.Serialize(warm.Events.ActionLog), JsonSerializer.Serialize(cold.Events.ActionLog));
        Assert.Equal(JsonSerializer.Serialize(warm.Events.Decisions), JsonSerializer.Serialize(cold.Events.Decisions));
        Assert.Equal(JsonSerializer.Serialize(warm.Events.DialogueOutcomes), JsonSerializer.Serialize(cold.Events.DialogueOutcomes));
        Assert.Equal(JsonSerializer.Serialize(warm.Events.Coverage), JsonSerializer.Serialize(cold.Events.Coverage));

        GameState beforeRejected = warmSession.State;
        JsonElement vmBeforeRejected = warm.Events.Capture();
        Assert.False(warm.TryRestoreAutoPlayFieldSnapshot(checkpoint with { FieldId = checkpoint.FieldId + 1 }));
        Assert.False(warm.TryRestoreAutoPlayFieldSnapshot(checkpoint with { Scene = SceneKind.Movie }));
        Assert.False(warm.TryRestoreAutoPlayFieldSnapshot(checkpoint with { FieldRequestPacket = new NativeFieldRequestPacket { Kind = 4 } }));
        Assert.Same(beforeRejected, warmSession.State);
        Assert.True(JsonElement.DeepEquals(vmBeforeRejected, warm.Events.Capture()));
        Assert.Equal(originalManifest, File.ReadAllBytes(manifest));
        Assert.Equal(originalSnapshot, File.ReadAllBytes(snapshot));
        Console.WriteLine($"Same-field cached-resource reload {reloadMilliseconds:F2}ms; independent cold host {coldMilliseconds:F2}ms; exact owners and next callback passed.");
    }

    [Fact]
    public async Task DetachedFieldRestoreMatchesTheOriginalSessionAndNextNativeCallback()
    {
        GameState original = ReadIndexedFieldFixture("App.Tests.AutoPlayFieldRestoreTests.2");
        JsonElement fieldState = original.EventState!.Value;
        string directory = TestResources.GameDirectory;
        using GameResourceHost resources = OpenRestoreResources(directory);

        GameSession baselineSession = new(original);
        using GameWorld baseline = OpenWorld(baselineSession);
        long started = Stopwatch.GetTimestamp();
        Assert.True(baseline.EnsureField());
        double synchronous = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        GameState liveBeforePreparation = baselineSession.State;
        started = Stopwatch.GetTimestamp();
        EventEngine.PreparedFieldRestore restore = await Task.Run(() => EventEngine.PrepareFieldRestore(fieldState));
        double preparation = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Assert.Same(liveBeforePreparation, baselineSession.State);
        Assert.True(restore.Matches(fieldState));
        Assert.False(restore.Matches(JsonSerializer.SerializeToElement(new { FieldId = original.FieldId })));
        Assert.Throws<InvalidOperationException>(() => baseline.Events.Restore(JsonSerializer.SerializeToElement(new { FieldId = original.FieldId }), restore));
        Assert.Same(liveBeforePreparation, baselineSession.State);

        GameSession actualSession = new(original);
        using GameWorld actual = OpenWorld(actualSession);
        actual.PendingFieldRestore = restore;
        started = Stopwatch.GetTimestamp();
        Assert.True(actual.EnsureField());
        double activation = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Assert.False(restore.Matches(fieldState));
        Assert.Equal(original.FieldName, actualSession.State.FieldName);
        Assert.Equal(original.EventRandom, actualSession.State.EventRandom);
        Assert.Equal(original.AppliedBattleResultIds, actualSession.State.AppliedBattleResultIds);
        AssertNativeFieldParity();
        Console.WriteLine($"Field restore synchronous {synchronous:F3} ms, preparation {preparation:F3} ms, activation {activation:F3} ms.");

        GameState beforeReuse = actualSession.State;
        Assert.Throws<InvalidOperationException>(() => actual.Events.Restore(fieldState, restore));
        Assert.Same(beforeReuse, actualSession.State);
        PlayerAction release = new(PlayerActionKind.FieldButtons, Value: 0);
        Assert.Equal(baseline.Apply(release), actual.Apply(release));
        baseline.AdvanceAutoPlayInputFrame();
        actual.AdvanceAutoPlayInputFrame();
        AssertNativeFieldParity();
        GameState rollback = actualSession.PrepareSnapshot();
        EventEngine.PreparedFieldRestore trial = await Task.Run(() => EventEngine.PrepareFieldRestore(rollback.EventState!.Value));
        started = Stopwatch.GetTimestamp();
        Assert.True(actual.TryRestoreAutoPlayFieldSnapshot(rollback, out string? boundary, trial), boundary);
        double rollbackActivation = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Assert.False(trial.Matches(rollback.EventState!.Value));
        AssertNativeFieldParity();

        PlayerAction action = new(PlayerActionKind.Wait, Frames: 1);
        Assert.Equal(baseline.Apply(action), actual.Apply(action));
        AssertNativeFieldParity();
        Console.WriteLine($"Same-field activation {rollbackActivation:F3} ms.");

        void AssertNativeFieldParity()
        {
            Assert.Equal(baselineSession.State.Scene, actualSession.State.Scene);
            Assert.Equal(baselineSession.State.FieldName, actualSession.State.FieldName);
            Assert.Equal(baseline.Events.Frame, actual.Events.Frame);
            Assert.Equal(baselineSession.State.EventRandom, actualSession.State.EventRandom);
            Assert.Equal(baselineSession.State.CrtRandom, actualSession.State.CrtRandom);
            Assert.Equal(baselineSession.State.FieldButtonInput, actualSession.State.FieldButtonInput);
            Assert.Equal(baselineSession.State.FieldRequestPacket, actualSession.State.FieldRequestPacket);
            Assert.True(JsonElement.DeepEquals(baseline.Events.Capture(), actual.Events.Capture()));
        }

        GameWorld OpenWorld(GameSession session) => new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
    }

    [Fact]
    public async Task PreparedDormantFieldDoesNotReplaceTheActiveWorldOwners()
    {
        GameState original = ReadIndexedFieldFixture("App.Tests.AutoPlayFieldRestoreTests.3");
        Assert.Equal(SceneKind.WorldMap, original.Scene);
        JsonElement dormant = (original.DepartingFieldState ?? original.EventState)!.Value;
        string directory = TestResources.GameDirectory;
        using GameResourceHost resources = OpenRestoreResources(directory);
        GameSession baselineSession = new(original);
        using GameWorld baseline = OpenWorld(baselineSession);
        long started = Stopwatch.GetTimestamp();
        Assert.True(baseline.EnsureField());
        double synchronous = Stopwatch.GetElapsedTime(started).TotalMilliseconds;

        started = Stopwatch.GetTimestamp();
        EventEngine.PreparedFieldRestore restore = await Task.Run(() => EventEngine.PrepareFieldRestore(dormant));
        double preparation = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        GameSession actualSession = new(original);
        using GameWorld actual = OpenWorld(actualSession);
        actual.PendingFieldRestore = restore;
        started = Stopwatch.GetTimestamp();
        Assert.True(actual.EnsureField());
        double activation = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        Assert.False(restore.Matches(dormant));
        Assert.Equal(original.World!.Frame, actual.WorldScene!.State.Frame);
        Assert.Equal(original.EventRandom, actualSession.State.EventRandom);
        Assert.Equal(original.CrtRandom, actualSession.State.CrtRandom);
        Assert.Equal(original.AppliedBattleResultIds, actualSession.State.AppliedBattleResultIds);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(baseline.WorldScene!.State), JsonSerializer.SerializeToElement(actual.WorldScene.State)));
        Assert.True(JsonElement.DeepEquals(baseline.Events.Capture(), actual.Events.Capture()));
        Console.WriteLine($"World resume synchronous {synchronous:F3} ms, preparation {preparation:F3} ms, activation {activation:F3} ms.");

        GameWorld OpenWorld(GameSession session) => new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
    }

    private static GameState ReadIndexedFieldFixture(string key)
    {
        string manifest = TestResources.FixturePath(key);
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        return AutoPlayCheckpointStore.Load(snapshot);
    }

    private static GameResourceHost OpenRestoreResources(string directory)
    {
        string output = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        return new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
    }

    private static void AssertEquivalent(GameSession warmSession, GameWorld warm, GameSession coldSession, GameWorld cold)
    {
        JsonElement warmVm = warm.Events.Capture();
        JsonElement coldVm = cold.Events.Capture();
        Assert.True(JsonElement.DeepEquals(warmVm, coldVm));
        warmSession.SetEventState(warmVm);
        coldSession.SetEventState(coldVm);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(warmSession.State), JsonSerializer.SerializeToElement(coldSession.State)));
    }
}
