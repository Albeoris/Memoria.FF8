using System.Collections.Concurrent;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldEditorPlayHostTests
{
    [Theory]
    [InlineData("--field-editor-play-host", false)]
    [InlineData("--field-editor-preview-host", true)]
    public void HostReceivesPresentationRoleBeforeFirstFrame(string launchSwitch, bool isAuthoringPreview)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-editor-role-");
        try
        {
            File.WriteAllBytes(Path.Combine(directory.FullName, "frames.bin"), []);
            string[] arguments = [launchSwitch, directory.FullName, "--field-editor-pipe", $"memoria-field-editor-{Guid.NewGuid():N}", "--field-editor-fresh-entry", "--settings-dir", Path.Combine(directory.FullName, "settings"), "--save-state", Path.Combine(directory.FullName, "checkpoint.ff8save"), "--field-editor-content-language", "RU"];
            FieldEditorStartup startup = Assert.IsType<FieldEditorStartup>(FieldEditorStartup.Parse(ref arguments));
            using FieldEditorBridge bridge = new(startup);
            Assert.Equal(isAuthoringPreview, bridge.IsAuthoringPreview);
            Assert.True(startup.FreshEntry);
            Assert.Equal("--settings-dir", arguments[0]);
            Assert.Equal("ru", bridge.ContentLanguage);
            Assert.DoesNotContain("--field-editor-content-language", arguments);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(null, false, 0)]
    [InlineData(73, false, 73)]
    [InlineData(null, true, 73)]
    public void FreshEntryCarriesTheParticleProcessPhaseWithoutThePreviousFieldPresentation(int? savedPhase, bool hasPreviousPool, int phase)
    {
        JsonObject scene = JsonSerializer.SerializeToNode(new SceneEventState())!.AsObject();
        if (savedPhase is int value)
        {
            scene[nameof(SceneEventState.NativeFieldParticleRandomPhase)] = value;
        }
        if (hasPreviousPool)
        {
            NativeFieldParticlesState pool = NativeFieldParticlesState.Create(new byte[NativeFieldParticlesState.DefinitionSize]).WithEmitter(3, 10) with { RandomPhase = 73 };
            scene[nameof(SceneEventState.NativeFieldParticles)] = JsonSerializer.SerializeToNode(pool);
            scene[nameof(SceneEventState.NativeFieldParticleSprites)] = new JsonArray();
        }
        SceneEventState previous = EventEngine.ReadEditorEntryScene(JsonSerializer.SerializeToElement(new { Scene = scene }));
        EventEngine destination = new(new GameSession(new()));
        destination.InitializeEditorEntryScene(previous);
        Assert.Equal((byte)phase, destination.Scene.NativeFieldParticleRandomPhase);
        Assert.Null(destination.Scene.NativeFieldParticles);
        Assert.Null(destination.Scene.NativeFieldParticleSprites);
    }

    [Fact]
    public async Task PackagedViewportPresentsAGardenFieldWithNativeParticlesOnFreshEntry()
    {
        string? executable = Environment.GetEnvironmentVariable("MEMORIA_FF8_APP_PATH");
        string? installation = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_GRAPHICS_TEST") == "1" && File.Exists(executable) && Directory.Exists(installation), "An installed FF8 folder and game host are required.");
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
        CancellationToken token = deadline.Token;
        FieldEditorTestState test = new(Story: 620, Party: [0], Bytes: new Dictionary<int, int> { [435] = 0, [1024] = 2, [1028] = 0 });
        string mods = Directory.CreateDirectory(TestResources.ArtifactFile("field-editor-particle-mods")).FullName;
        LoadProgress progress = new();
        await using FieldEditorPlayHost host = await FieldEditorPlayHost.StartAsync(new(executable!, installation!, FieldId: 142, ResourceLanguage: "en", GraphicsBackend: Memoria.FF8.Platform.GraphicsBackend.Auto, ModsDirectory: mods, TestState: test) { IsAuthoringPreview = true }, progress, token);
        host.SetViewport(960, 540);
        FieldEditorPlayStatus status = await WaitForField(host, 142, token, visible: true);
        Assert.Null(status.Error);
        Assert.Equal("bg2f_22", status.FieldName);
        AssertVisibleCorridor(await WaitForFrame(host, 960, 540, token));
        await progress.Rendering.Task.WaitAsync(token);
        Assert.Equal(Enum.GetValues<FieldEditorLoadStage>().Where(stage => stage != FieldEditorLoadStage.OpeningLayout), progress.Stages.ToArray());
    }

    private sealed class LoadProgress : IProgress<FieldEditorLoadStage>
    {
        internal ConcurrentQueue<FieldEditorLoadStage> Stages { get; } = new();
        internal TaskCompletionSource Rendering { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Report(FieldEditorLoadStage stage)
        {
            Stages.Enqueue(stage);
            if (stage == FieldEditorLoadStage.RenderingFrame)
            {
                Rendering.TrySetResult();
            }
        }
    }

    [Fact]
    public async Task PackagedViewportPresentsActualFieldAndCanPauseResizePickAndRestart()
    {
        string? executable = Environment.GetEnvironmentVariable("MEMORIA_FF8_APP_PATH");
        string? installation = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_GRAPHICS_TEST") == "1" && File.Exists(executable) && Directory.Exists(installation), "An installed FF8 folder and game host are required.");
        using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
        CancellationToken token = deadline.Token;
        FieldEditorTestState test = new(Story: 17, Party: [0], Spawn: new(186, new(1234, 76, -242), 192));
        await using FieldEditorPlayHost host = await FieldEditorPlayHost.StartAsync(new(executable!, installation!, FieldId: 226, ResourceLanguage: "en", TestState: test), token);
        host.SetViewport(800, 600);
        FieldEditorPlayStatus status = await WaitForField(host, 226, token, visible: true);
        Assert.True(status.Frame >= 0);
        FieldEditorFrame frame = await WaitForFrame(host, 800, 600, token);
        AssertVisibleCorridor(frame);
        FieldEditorScene scene = await host.PauseAndInspectAsync(token);
        status = await host.GetStatusAsync(token);
        Assert.True(status.IsPaused);
        long pausedFrame = scene.Frame;
        Assert.Equal(pausedFrame, status.Frame);
        Assert.Equal("bgroad_3", scene.FieldName);
        Assert.NotEmpty(scene.Models);
        Assert.NotEmpty(scene.Triangles);
        FieldEditorActor student = Assert.Single(scene.Actors, actor => actor.ObjectId == 11);
        Assert.True(student.Active);
        FieldEditorScreenPoint fromWorld = Assert.IsType<FieldEditorScreenPoint>(await host.ProjectAsync(student.Position, token));
        Assert.InRange(fromWorld.X, 0, frame.Width);
        Assert.InRange(fromWorld.Y, 0, frame.Height);
        FieldEditorPick pick = Assert.IsType<FieldEditorPick>(await host.PickAsync((int)fromWorld.X, (int)fromWorld.Y, token));
        Assert.NotNull(pick.TriangleId);
        await host.ApplyPreviewAsync(new(student.ObjectId, Direction: 64), token);
        Assert.Equal(64, (await host.InspectAsync(token))!.Actors.Single(actor => actor.ObjectId == student.ObjectId).Direction);
        Assert.Equal(pausedFrame, (await host.GetStatusAsync(token)).Frame);
        await host.ClearPreviewAsync(token);
        int leader = Assert.IsType<int>(scene.LeaderObjectId);
        FieldEditorPoint before = scene.Actors.Single(actor => actor.ObjectId == leader).Position;
        await host.ResumeAsync(token);
        host.SetInput(new(false, ["Up"]));
        await Task.Delay(150, token);
        Assert.Equal(before, (await host.InspectAsync(token))!.Actors.Single(actor => actor.ObjectId == leader).Position);
        FieldEditorPoint after = before;
        foreach (string key in new[] { "Up", "Left", "Down", "Right" })
        {
            host.SetInput(new(true, [key]));
            await Task.Delay(200, token);
            after = (await host.InspectAsync(token))!.Actors.Single(actor => actor.ObjectId == leader).Position;
            if (after != before)
            {
                break;
            }
        }
        Assert.NotEqual(before, after);
        Task<FieldEditorPlayStatus>[] pending = Enumerable.Range(0, 20).Select(_ => host.GetStatusAsync(token)).ToArray();
        Task<FieldEditorScene> freezing = host.PauseAndInspectAsync(token);
        for (int i = 0; i < 512; i++)
        {
            host.SetViewport(640 + i % 100, 480);
        }
        host.SetViewport(640, 480);
        FieldEditorScene frozen = await freezing;
        await Task.WhenAll(pending);
        await WaitForFrame(host, 640, 480, token);
        FieldEditorPlayStatus stopped = await host.GetStatusAsync(token);
        Assert.True(stopped.IsPaused);
        Assert.Equal(frozen.Frame, stopped.Frame);
        FieldEditorScene resized = Assert.IsType<FieldEditorScene>(await host.InspectAsync(token));
        Assert.Equal(frozen.Actors.Single(actor => actor.ObjectId == leader), resized.Actors.Single(actor => actor.ObjectId == leader));
        host.SetInput(FieldEditorInput.Unfocused);
        await host.ResumeAsync(token);
        await host.RestartAsync(test with { Story = 155 }, token);
        await WaitForField(host, 226, token);
        Assert.False((await host.InspectAsync(token))!.Actors.Single(actor => actor.ObjectId == student.ObjectId).Active);
    }

    [Fact]
    public void FreshEntryPreservesStandaloneSeedAndAppliesCanonicalStoryPartyAndFlags()
    {
        string? installation = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(installation), "An installed FF8 folder is required.");
        LaunchOptions initial = new() { GameDirectory = installation!, InitialState = new() { FieldId = 226 } };
        FieldEditorTestState test = new(Story: 17, Party: [0], Spawn: new(186, new(1234, 76, -242), 192));
        GameSession seed = FieldEditorStartup.CreateSession(initial, test, out SceneEventState? startup);
        using (var world = new GameWorld(seed, installation!) { EditorInitialScene = startup, EditorInitialParty = FieldEditorStartup.FieldParty(initial, test) })
        {
            world.EnsureField();
            Assert.Equal(new[] { 0, 255, 255 }, world.Events.Scene.Party);
            Assert.Equal(NativeBattleFlagWriter.FieldLoad, world.Events.Scene.NativeBattleFlagWrites![^1].Writer);
            world.Events.Update(TimeSpan.FromSeconds(0.5));
            Assert.NotNull(NativeFieldPartyBinding.ResolveActor(world.Events.Scene, world.Events.Actors, 0));
            world.PublishEventProcess();
        }
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-field-editor-saved-");
        try
        {
            string path = Path.Combine(temp.FullName, "seed.ff8save");
            seed.Save(path);
            byte[] original = File.ReadAllBytes(path);
            LaunchOptions fresh = initial with { StatePath = path, FieldEditorFreshEntry = true, FieldEditorTargetField = 226 };
            FieldEditorTestState revised = test with { Story = 23, Party = [0, 3], Bytes = new Dictionary<int, int> { [434] = 8 } };
            GameSession replacement = FieldEditorStartup.CreateSession(fresh, revised, out SceneEventState? entry);
            Assert.Equal(17, seed.State.WorldEntryMemory!.StoryWord);
            Assert.Equal(23, replacement.State.WorldEntryMemory!.StoryWord);
            Assert.Equal(new byte[] { 3, 0, 255 }, replacement.State.CharacterVitals!.CombatParty);
            Assert.Equal(8, replacement.State.EventMemory.Read(434, 1).Values[0]);
            Assert.Equal(226, replacement.State.FieldId);
            Assert.Null(replacement.State.EventState);
            using var field = new GameWorld(replacement, installation!) { EditorInitialScene = entry, EditorInitialParty = FieldEditorStartup.FieldParty(fresh, revised) };
            field.EnsureField();
            Assert.Equal(new[] { 0, 3, 255 }, field.Events.Scene.Party);
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task OriginalPcSlotUsesNativeEditorImportAndKeepsSourceBytesAndName()
    {
        string installation = TestResources.GameDirectory;
        using GameAssets assets = new(installation);
        GameState fixture = GameplaySaveSessionLoader.Restore(GameplaySaveFieldPartyResumeTests.ThreePartyDocument(assets), installation, sharedAssets: assets);
        byte[] source = NativePcSaveConverter.Export(fixture, assets.ReadNewGameCharacterVitals(), originalPlaceId: 0);
        string path = TestResources.ArtifactFile("slot1_save07.ff8");
        File.WriteAllBytes(path, source);
        LaunchOptions options = PlayerStateLoader.Parse(["--game-dir", installation, "--resource-language", "en", "--state", path], deferStateLoad: true) with { FieldEditorTargetField = fixture.FieldId };
        GameSession exact = FieldEditorStartup.CreateSession(options, null, out _);
        Assert.Equal(fixture.FieldId, exact.State.FieldId);
        Assert.NotNull(exact.State.OriginalSave);
        Assert.NotNull(exact.State.EventState);
        GameSession seeded = FieldEditorStartup.CreateSession(options with { FieldEditorFreshEntry = true }, new(Party: [0]), out SceneEventState? entry);
        Assert.Equal(fixture.FieldId, seeded.State.FieldId);
        Assert.Null(seeded.State.EventState);
        Assert.NotNull(entry);
        string? executable = Environment.GetEnvironmentVariable("MEMORIA_FF8_APP_PATH");
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_GRAPHICS_TEST") == "1" && File.Exists(executable))
        {
            using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
            FieldEditorPlayStart profile = new(executable!, installation, FieldId: fixture.FieldId, SourceStatePath: path, ResourceLanguage: "en");
            FieldEditorPlayStart changedSlot = profile with { FieldId = fixture.FieldId + 1 };
            await Assert.ThrowsAsync<FieldEditorContinuationException>(() => FieldEditorPlayHost.StartAsync(changedSlot, deadline.Token));
            await using FieldEditorPlayHost host = await FieldEditorPlayHost.StartAsync(profile, deadline.Token);
            await WaitForField(host, fixture.FieldId, deadline.Token);
        }
        Assert.Equal(source, File.ReadAllBytes(path));
    }

    [Fact]
    public void BattleEnemyModelContributesItsOwnAnimatedGeometryToFieldRendering()
    {
        string? installation = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(installation), "An installed FF8 folder is required.");
        using GameAssets assets = new(installation!);
        using BattleAssets battle = new(installation!, assets.Resources);
        BattleModel enemy = battle.LoadEnemy(51);
        FieldAssets field = assets.LoadField(226);
        FieldModel model = ModelExchange.ToFieldBattlePresentation(enemy, field.Models[0]);
        Assert.Equal(enemy.Animations.Select(animation => animation.Frames.Count), model.Animations.Select(animation => animation.Frames.Count));
        Assert.Equal(enemy.Name, model.Name);
        Assert.Equal(model.Vertices.Count, model.Pose(0, 0).Length);
        EditableModel editable = ModelExchange.FromBattle(enemy);
        float frame = model.Animations[0].Frames.Count / 2f;
        float seconds = frame / editable.NativeFramesPerSecond;
        Vector3[] sourcePose = ModelExchange.Pose(editable, 0, seconds).SelectMany(mesh => mesh).ToArray();
        Vector3[] fieldPose = model.Pose(0, frame);
        Matrix4x4[] bones = model.ReadPresentationBoneTransforms(0, frame, null, 0, null);
        Vector3[] skeletalPose = model.PosePresentationBones(bones, null);
        Vector3[] sourceNormals = ModelExchange.PoseNativeNormals(editable, 0, seconds);
        Vector3[] fieldNormals = Assert.IsType<Vector3[]>(model.PosePresentationNormals(bones));
        Assert.All(Enumerable.Range(0, model.Vertices.Count), index =>
        {
            Vector3 source = sourcePose[index];
            Vector3 normal = sourceNormals[index];
            Assert.InRange(Vector3.Distance(fieldPose[index], new Vector3(source.X, -source.Y, -source.Z)), 0, 0.001f);
            Assert.InRange(Vector3.Distance(skeletalPose[index], fieldPose[index]), 0, 0.001f);
            Assert.InRange(Vector3.Distance(fieldNormals[index], new Vector3(normal.X, -normal.Z, normal.Y)), 0, 0.001f);
        });
        var renderer = new FieldRenderer(field with { Models = [.. field.Models, model] }, 640, 480);
        var actor = new ActorVisual(0, field.Models.Count, 833, -63, -242, 4, 0, 0, true, PolygonColor: new Vector3(128)) { PresentationScale = 1 };
        Dictionary<int, int> background = [];
        byte[] empty = renderer.Render(background, [], TimeSpan.Zero).ToArray();
        byte[] withEnemy = renderer.Render(background, [actor], TimeSpan.Zero);
        Assert.False(empty.AsSpan().SequenceEqual(withEnemy));
    }

    [Fact]
    public async Task NamedStageSwitchesTheRealClearingActorsAndRetainsTheOriginalOutsideThatStage()
    {
        string? executable = Environment.GetEnvironmentVariable("MEMORIA_FF8_APP_PATH");
        string? installation = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        string sample = Path.Combine(AppContext.BaseDirectory, "BundledMods", "Memoria", "Training Center Rescue");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_EDITOR_GRAPHICS_TEST") == "1" && File.Exists(executable) && Directory.Exists(installation), "An installed game and built viewport are required.");
        Assert.True(Directory.Exists(sample), "The authored rescue sample must be copied into the test output.");
        DirectoryInfo temp = Directory.CreateTempSubdirectory("memoria-field-editor-stage-");
        try
        {
            string staged = Path.Combine(temp.FullName, "Memoria", "Sample");
            foreach (string file in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
            {
                string destination = Path.Combine(staged, Path.GetRelativePath(sample, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
            File.WriteAllText(Path.Combine(staged, "mod.ini"), "enabled = 1\n");
            FieldEditorTestState Stage(int value) => new(Story: 17, Party: [0], NamedVariables: [new("memoria-training-center-rescue", "rescueStage", value)]);
            using CancellationTokenSource deadline = new(TimeSpan.FromSeconds(60));
            CancellationToken token = deadline.Token;
            await using FieldEditorPlayHost host = await FieldEditorPlayHost.StartAsync(new(executable!, installation!, FieldId: 219, ResourceLanguage: "en", ModsDirectory: temp.FullName, TestState: Stage(2)), token);
            await WaitForField(host, 219, token);
            FieldEditorScene changed = Assert.IsType<FieldEditorScene>(await host.InspectAsync(token));
            Assert.Contains(changed.NamedVariables!, item => item.Name == "rescueStage" && item.Value == 2);
            Assert.IsType<FieldEditorModel>(changed.Models.Single(model => model.Id == changed.Actors.Single(actor => actor.ObjectId == 5 && actor.Visible).ModelId));
            Assert.Equal("c0m051", Path.GetFileNameWithoutExtension(changed.Models.Single(model => model.Id == changed.Actors.Single(actor => actor.ObjectId == 5).ModelId).Name), ignoreCase: true);
            Assert.Equal("p050hxx", changed.Models.Single(model => model.Id == changed.Actors.Single(actor => actor.ObjectId == 9 && actor.Visible).ModelId).Name);
            Assert.Equal("p175hxx", changed.Models.Single(model => model.Id == changed.Actors.Single(actor => actor.ObjectId == 10 && actor.Visible).ModelId).Name);
            await host.DisposeAsync();
            // Keep the valid rescue entry while making its three actor conditions inapplicable.
            string presentationPath = Path.Combine(staged, "fields", "bgmon_6.json");
            System.Text.Json.Nodes.JsonNode presentation = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(presentationPath))!;
            foreach (System.Text.Json.Nodes.JsonNode? actor in presentation["actors"]!.AsArray())
            {
                actor!["whenVariable"]!["equals"] = 3;
            }
            File.WriteAllText(presentationPath, presentation.ToJsonString());
            await using FieldEditorPlayHost filtered = await FieldEditorPlayHost.StartAsync(new(executable!, installation!, FieldId: 219, ResourceLanguage: "en", ModsDirectory: temp.FullName, TestState: Stage(2)), token);
            await WaitForField(filtered, 219, token);
            FieldEditorScene original = Assert.IsType<FieldEditorScene>(await filtered.InspectAsync(token));
            Assert.Contains(original.NamedVariables!, item => item.Name == "rescueStage" && item.Value == 2);
            Assert.NotEqual(changed.Actors.Single(actor => actor.ObjectId == 5).ModelId, original.Actors.Single(actor => actor.ObjectId == 5).ModelId);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static void AssertVisibleCorridor(FieldEditorFrame frame)
    {
        int visibleSamples = 0;
        for (int index = 0; index < frame.Rgba.Length; index += 16)
        {
            if (frame.Rgba[index] > 45 || frame.Rgba[index + 1] > 45 || frame.Rgba[index + 2] > 45)
            {
                visibleSamples++;
            }
        }
        Assert.True(visibleSamples > frame.Width * frame.Height / 40, $"Only {visibleSamples} sampled pixels show the corridor after entry fade.");
    }

    private static async Task<FieldEditorPlayStatus> WaitForField(FieldEditorPlayHost host, int field, CancellationToken token, bool visible = false)
    {
        while (true)
        {
            FieldEditorPlayStatus status = await host.GetStatusAsync(token);
            Assert.True(status.Error is null, status.Error);
            if (status.FieldId == field && (visible ? status.ReadyForInitialPreview : status.CanInspect))
            {
                return status;
            }
            await Task.Delay(25, token);
        }
    }

    private static async Task<FieldEditorFrame> WaitForFrame(FieldEditorPlayHost host, int width, int height, CancellationToken token)
    {
        long sequence = 0;
        while (true)
        {
            if (host.ReadFrame(sequence) is { } frame)
            {
                sequence = frame.Sequence;
                if (frame.Width == width && frame.Height == height)
                {
                    return frame;
                }
            }
            await Task.Delay(25, token);
        }
    }
}
