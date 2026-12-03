using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Memoria.FF8.GameUi;
using Memoria.FF8.Events;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldFramePerformanceTests
{
    [Fact]
    public void Cold_new_game_saves_the_first_confirmable_infirmary_dialogue()
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_OUTPUT");
        Assert.SkipUnless(output is not null, "An optional diagnostic output directory is required.");
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original field corpus is required.");
        Directory.CreateDirectory(output!);
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        using GameWorld world = new(session, directory);
        for (int input = 0; input < 3000; input++)
        {
            world.EnsureField();
            Assert.Null(world.Events.LastFault);
            DialogueState? dialogue = world.Events.CurrentDialogue;
            if (session.State.Scene == SceneKind.Field && world.Field!.Id == 180 && dialogue is { CanConfirm: true } && world.CanPresentCurrentField && !FieldPresentationReadiness.HasPendingInitialization(world.Events.Scene.NativeFieldInitialization))
            {
                string snapshot = Path.Combine(output!, "opening-infirmary.json");
                session.SetEventState(world.Events.Capture());
                session.Save(snapshot, compact: true);
                using GameWorld restored = new(new GameSession(GameSession.Load(snapshot)), directory);
                restored.EnsureField();
                Assert.Equal(180, restored.Field!.Id);
                Assert.Equal(world.Events.Frame, restored.Events.Frame);
                Assert.True(restored.Events.CurrentDialogue?.CanConfirm);
                Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
                return;
            }
            PlayerAction action = session.IsMoviePlaying ? new PlayerAction(PlayerActionKind.SkipMovie) : dialogue is { CanConfirm: true, IsNamePrompt: true } ? new PlayerAction(PlayerActionKind.EnterName, Text: "Cecilia") : dialogue is { CanConfirm: true, FirstChoice: int choice } ? new PlayerAction(PlayerActionKind.Choose, choice) : dialogue is { CanConfirm: true } ? new PlayerAction(PlayerActionKind.Confirm) : new PlayerAction(PlayerActionKind.Wait);
            PlayerActionResult result = world.Apply(action);
            Assert.True(result.Accepted, $"Opening input {action} at field{world.Events.FieldId}/frame{world.Events.Frame}: {result.Detail}");
            world.CommitFieldPresentation();
        }
        Assert.Fail($"Fresh opening infirmary exceeded its bounded action budget: field{world.Events.FieldId}/frame{world.Events.Frame}, trigger {world.Events.NextTrigger}, dialogue {world.Events.CurrentDialogue}, fault {world.Events.LastFault}.");
    }

    [Fact]
    public void Dense_field_reuses_camera_placement_and_reads_same_tick_actor_and_layer_changes()
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_SNAPSHOT");
        Assert.SkipUnless(source is not null && File.Exists(source), "Select the optional dense field standalone.");
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameState saved = PlayerStateLoader.Load(source!, directory, sharedAssets: assets);
        using GameWorld world = new(new GameSession(saved), directory, sharedAssets: assets);
        world.EnsureField();
        Assert.Equal(135, world.Events.FieldId);
        MethodInfo capture = typeof(GameWorld).GetMethod("CaptureFieldPresentation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        FieldPresentationFrame Read() => Assert.IsType<FieldPresentationFrame>(capture.Invoke(world, [false]));
        FieldPresentationFrame initial = Read();
        Assert.Same(initial.Scroll, Read().Scroll);

        ActorState actor = Assert.IsType<ActorState>(world.Events.PlayerActor);
        int id = actor.ObjectId;
        float oldX = actor.X;
        try
        {
            typeof(ActorState).GetProperty(nameof(ActorState.X))!.SetValue(actor, oldX + 16);
            FieldPresentationFrame moved = Read();
            Assert.Equal(initial.Frame, moved.Frame);
            Assert.NotSame(initial.Scroll, moved.Scroll);
            Assert.Equal(initial.Actors.Single(value => value.Visual.ObjectId == id).Visual.X + 16, moved.Actors.Single(value => value.Visual.ObjectId == id).Visual.X);
        }
        finally
        {
            typeof(ActorState).GetProperty(nameof(ActorState.X))!.SetValue(actor, oldX);
        }

        SceneEventState scene = world.Events.Scene;
        int layer = initial.Scroll.NativeWrap!.Layers.First(layer => layer.Layer > scene.CameraIndex).Layer;
        BackgroundScrollSettings oldSettings = scene.BackgroundScrollLayers[layer];
        try
        {
            scene.BackgroundScrollLayers[layer] = oldSettings with { OffsetX = (short)(oldSettings.OffsetX + 1) };
            FieldPresentationFrame shifted = Read();
            Assert.Equal(initial.Frame, shifted.Frame);
            Assert.NotSame(initial.Scroll, shifted.Scroll);
            Assert.NotEqual(initial.Scroll.NativeWrap.Layers.Single(item => item.Layer == layer).OffsetX, shifted.Scroll.NativeWrap!.Layers.Single(item => item.Layer == layer).OffsetX);
        }
        finally
        {
            scene.BackgroundScrollLayers[layer] = oldSettings;
        }

        (int module, BackgroundShadeLoop oldShade) = scene.BackgroundShadeLoops.First();
        try
        {
            Vector3 changedColor = oldShade.CurrentColor + Vector3.One;
            scene.BackgroundShadeLoops[module] = oldShade with { CurrentColor = changedColor };
            FieldPresentationFrame shaded = Read();
            Assert.Equal(initial.Frame, shaded.Frame);
            Assert.Equal(changedColor, shaded.BackgroundShades![module]);
        }
        finally
        {
            scene.BackgroundShadeLoops[module] = oldShade;
        }

        world.ApplyDebug(new(DebugSceneTarget.Actor, ActorId: id, X: oldX - 40));
        FieldPresentationFrame inspected = Read();
        Assert.Equal(initial.Frame, inspected.Frame);
        Assert.Equal(oldX - 40, inspected.Actors.Single(value => value.Visual.ObjectId == id).Visual.X);
        Assert.NotSame(initial.Scroll, inspected.Scroll);
        world.ApplyDebug(new(DebugSceneTarget.Clear));

        using GameWorld cold = new(new GameSession(saved), directory, sharedAssets: assets);
        cold.EnsureField();
        FieldPresentationFrame restored = Assert.IsType<FieldPresentationFrame>(capture.Invoke(cold, [false]));
        Assert.NotSame(initial.Owner, restored.Owner);
        Assert.Equal(initial.Scroll.ActorOffset, restored.Scroll.ActorOffset);
        Assert.Equal(initial.Scroll.NativeWrap.Layers.ToArray(), restored.Scroll.NativeWrap!.Layers.ToArray());
        Assert.Equal(initial.Scroll.NativeWrap.LayerCurrents.ToArray(), restored.Scroll.NativeWrap.LayerCurrents.ToArray());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Named_standalone_runs_inside_the_complete_field_graphics_host(int speed)
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_SNAPSHOT");
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_OUTPUT");
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_HOST_PERFORMANCE") == "1" && source is not null && File.Exists(source) && output is not null, "An optional standalone, output directory and interactive graphics diagnostic opt-in are required.");
        output = Path.Combine(output!, $"host-x{speed}");
        Directory.CreateDirectory(output);
        string installation = TestResources.GameDirectory;
        using GameAssets assets = new(installation);
        GameSession session = new(PlayerStateLoader.Load(source!, installation, sharedAssets: assets));
        Assert.Equal(SceneKind.Field, session.State.Scene);
        int initialField;
        long initialFrame;
        using (GameWorld initial = new(new GameSession(session.State), installation, sharedAssets: assets))
        {
            initial.EnsureField();
            initialField = initial.Field!.Id;
            initialFrame = initial.Events.Frame;
        }
        string directory = TestResources.ArtifactFile($"field-host-x{speed}");
        (int width, int height) = PerformanceResolution();
        string fpsSetting = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_FPS") ?? "60";
        Assert.True(int.TryParse(fpsSetting, out int fieldFps) && fieldFps is 30 or 60 or 120, "MEMORIA_FF8_FIELD_PERFORMANCE_FPS must be 30, 60 or 120.");
        bool audio = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_AUDIO") == "1";
        bool movingShadows = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_MOVING_SHADOWS") == "1";
        bool vsync = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_VSYNC") == "1";
        GlobalSettingsPaths settings = new(isolatedDirectory: directory);
        new UiPreferences { WindowWidth = width, WindowHeight = height, FieldFps = fieldFps, ShowFps = !movingShadows, VSync = vsync, TextScale = 125, UiFontSize = 24, DialogueFontFamily = "Arial", DialogueFontSize = 8 }.Save(settings.UiPreferencesPath);
        string modsDirectory = Path.Combine(directory, "Mods");
        if (movingShadows)
        {
            CreateSunlightPackage(modsDirectory, assets.LoadField(initialField).Name);
        }
        LaunchOptions options = new()
        {
            GameDirectory = installation,
            MediaToolsDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS"),
            InitialState = session.State,
            StatePath = source,
            SavePath = Path.Combine(directory, "unused.json"),
            SettingsDirectory = directory,
            ControlDirectory = movingShadows && !audio ? Path.Combine(directory, "control") : null,
            ControlExclusive = movingShadows,
            ModsDirectory = movingShadows ? modsDirectory : null,
            ModLocations = movingShadows ? new(modsDirectory, [modsDirectory], modsDirectory, modsDirectory) : null,
            MuteAudio = !audio,
            ExitAfterSeconds = movingShadows ? 25 : 12,
            ResolutionSpecified = true,
            Width = width,
            Height = height,
            CaptureFramePath = movingShadows ? null : Path.Combine(output, "host.png"),
            CaptureAfterSeconds = 8
        };
        GameWorld? liveWorld = null;
        HostPhysicalInput? input = movingShadows ? new(true, () => true, () => new KeyboardState(((liveWorld?.Events.Frame ?? initialFrame) - initialFrame) / 5 % 2 == 0 ? Keys.Right : Keys.Left), () => default, () => default) : null;
        using RecreateGame game = new(options, session, inputSource: input);
        if (speed == 3)
        {
            Get<GameplayClock>(game, "gameplayClock").ToggleSpeed();
        }
        List<double> intervals = [];
        List<double> draws = [];
        HashSet<(float X, float Y)> positions = [];
        int shadowSamples = 0;
        int silhouetteSamples = 0;
        long firstSample = 0;
        long lastPresent = 0;
        if (movingShadows)
        {
            Assert.True(Environment.GetEnvironmentVariable("MEMORIA_DIAGNOSTIC_PACING") == "1", "Set MEMORIA_DIAGNOSTIC_PACING=1 to measure CPU draw time in the graphics host.");
            game.PresentedFrameObserver = (_, end, _, phases) =>
            {
                liveWorld ??= Get<GameWorld?>(game, "world");
                if (liveWorld is null || liveWorld.Events.FieldId != initialField || session.State.Scene != SceneKind.Field || liveWorld.Events.Frame < initialFrame + 120)
                {
                    return;
                }
                Assert.True(phases.HasValue);
                if (lastPresent == 0)
                {
                    firstSample = liveWorld.Events.Frame;
                }
                else
                {
                    intervals.Add(Stopwatch.GetElapsedTime(lastPresent, end).TotalMilliseconds);
                    draws.Add(1000d * phases.Value.Draw / Stopwatch.Frequency);
                    if (intervals.Count % 12 == 0)
                    {
                        shadowSamples++;
                        if (liveWorld.LightingShadowStates.Values.Contains(FieldActorShadowState.Silhouette))
                        {
                            silhouetteSamples++;
                        }
                        var player = liveWorld.Events.PlayerActor!;
                        positions.Add((player.X, player.Y));
                    }
                }
                lastPresent = end;
                if (liveWorld.Events.Frame >= firstSample + 180)
                {
                    game.ExitGame();
                }
            };
        }
        game.Run();
        GameWorld world = Get<GameWorld>(game, "world");
        GameLoopSample? sample = Get<GameLoopMetrics>(game, "metrics").Latest;
        VisualFrameRate? rate = Get<VisualFrameRate?>(game, "visualFrameRate");
        rate?.ResolveCompletedPresentations();
        var presentation = game.GraphicsDevice.PresentationParameters;
        if (!movingShadows)
        {
            session.SetEventState(world.Events.Capture());
            session.Save(Path.Combine(output, "host-after.json"));
        }
        File.WriteAllText(Path.Combine(output, "host-measurement.json"), JsonSerializer.Serialize(new
        {
            Field = initialField, Width = width, Height = height, FieldFps = fieldFps, Speed = speed, Audio = audio, VSync = vsync, InitialFrame = initialFrame, FinalFrame = world.Events.Frame, Sample = sample,
            ActualWidth = presentation.BackBufferWidth, ActualHeight = presentation.BackBufferHeight, presentation.MultiSampleCount, game.GraphicsDevice.Adapter.Description,
            PresentationFps = rate?.PresentationsPerSecond, VisualChangesPerSecond = rate?.FramesPerSecond,
            MovingShadows = movingShadows && intervals.Count > 0 ? new
            {
                FirstSampleFrame = firstSample, Presentations = intervals.Count, MovingPositions = positions.Count, ShadowSamples = shadowSamples, SilhouetteSamples = silhouetteSamples,
                MedianFps = 1000 / Percentile(intervals, 0.5), AverageFps = intervals.Count * 1000 / intervals.Sum(), PresentP95Milliseconds = Percentile(intervals, 0.95), DrawP95Milliseconds = Percentile(draws, 0.95)
            } : null
        }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.NotNull(sample);
        Assert.Equal(width, presentation.BackBufferWidth);
        Assert.Equal(height, presentation.BackBufferHeight);
        if (movingShadows)
        {
            Assert.True(firstSample >= initialFrame + 120 && world.Events.Frame >= firstSample + 180);
            Assert.True(positions.Count >= 4, $"Only {positions.Count} distinct player positions were sampled.");
            Assert.Equal(shadowSamples, silhouetteSamples);
            Assert.True(shadowSamples > 0);
        }
        else
        {
            Assert.True(rate!.PresentationsPerSecond is > 0);
            Assert.InRange(Math.Abs(rate.PresentationsPerSecond.Value - sample.DrawsPerSecond), 0, 5);
            Assert.True(world.Events.Frame > initialFrame + 100 * speed);
        }
        Assert.False(Get<bool>(game, "fieldFaulted"), Get<string?>(game, "error"));
        if (audio)
        {
            FieldAudioPresentation? fieldAudio = Get<FieldAudioPresentation?>(game, "fieldAudio");
            Assert.NotNull(fieldAudio);
            Assert.Null(fieldAudio.Error);
        }
        Assert.Equal(initialField, world.Field!.Id);
        Assert.Null(world.Events.LastFault);
    }

    private static (int Width, int Height) PerformanceResolution()
    {
        string? resolution = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_RESOLUTION");
        if (string.IsNullOrWhiteSpace(resolution))
        {
            return (960, 720);
        }
        string[] dimensions = resolution.Split('x', 'X');
        Assert.True(dimensions.Length == 2 && int.TryParse(dimensions[0], out int parsedWidth) && parsedWidth > 0 && int.TryParse(dimensions[1], out int parsedHeight) && parsedHeight > 0, "MEMORIA_FF8_FIELD_PERFORMANCE_RESOLUTION must be positive dimensions in WxH form.");
        return (int.Parse(dimensions[0]), int.Parse(dimensions[1]));
    }

    private static T Get<T>(RecreateGame game, string name)
    {
        return (T)typeof(RecreateGame).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(game)!;
    }

    private static void CreateSunlightPackage(string modsDirectory, string fieldName)
    {
        FieldLightingPackageStore store = FieldLightingPackageStore.Create(modsDirectory, "Field performance lighting");
        FieldLight light = new() { Id = "sun", Name = "Sun", Type = FieldLight.SunlightType, Direction = Vector3.Normalize(new(0.3f, 0.2f, -1)) };
        store.SaveScene(new FieldLightingScene { FieldName = fieldName, Lights = [light], PrimaryLightId = light.Id, GroundShadow = new() { Opacity = 1, Softness = 1 } }, FieldLightingPackageStore.AbsentRevision);
        File.WriteAllText(Path.Combine(store.Package.RootDirectory, "mod.ini"), "[Mod]\nenabled=1\n");
    }

    private static double Percentile(List<double> samples, double percentile)
    {
        double[] ordered = samples.Order().ToArray();
        return ordered[(int)Math.Ceiling(percentile * ordered.Length) - 1];
    }

    [Theory]
    [InlineData(132)]
    [InlineData(133)]
    [InlineData(134)]
    [InlineData(135)]
    [InlineData(264)]
    [InlineData(821)]
    public void Installed_background_submission_reports_draws_uploads_and_cpu_time(int fieldId)
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_OUTPUT");
        Assert.SkipUnless(output is not null, "An optional diagnostic output directory is required.");
        Directory.CreateDirectory(output!);
        using GameAssets assets = new(TestResources.GameDirectory);
        FieldAssets field = assets.LoadField(fieldId);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        FieldRenderer renderer = new(field, 960, 720) { TriangleRenderer = gpu };
        Dictionary<int, int> states = field.Background.Where(tile => tile.AnimationId != 255).GroupBy(tile => tile.AnimationId).ToDictionary(group => group.Key, group => (int)group.First().AnimationState);
        List<object> samples = [];
        for (int block = 0; block < 3; block++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            int uploads = 0;
            int draws = 0;
            for (int frame = 0; frame < 30; frame++)
            {
                renderer.Render(states, [], TimeSpan.Zero, backgroundScrollOffsets: new Dictionary<int, System.Numerics.Vector2> { [1] = new(frame, 0) });
                uploads += gpu.FrameTextureUploads;
                draws += gpu.FrameDrawCalls;
                if (block > 0 || frame > 0)
                {
                    Assert.Equal(0, gpu.FrameTextureUploads);
                }
            }
            samples.Add(new { Block = block, RenderMilliseconds = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 30, AllocatedBytesPerFrame = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 30, UploadsPerFrame = uploads / 30d, DrawsPerFrame = draws / 30d });
        }
        GpuTestDevice.Read(gpu.Target);
        File.WriteAllText(Path.Combine(output!, $"background-{fieldId}.json"), JsonSerializer.Serialize(new { Field = fieldId, Tiles = field.Background.Count, Samples = samples }, new JsonSerializerOptions { WriteIndented = true }));
    }

    [Fact]
    public void Named_standalone_profiles_scrolling_field_updates_and_gpu_submission()
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_SNAPSHOT");
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_FIELD_PERFORMANCE_OUTPUT");
        Assert.SkipUnless(source is not null && File.Exists(source) && output is not null, "An optional field standalone and diagnostic output directory are required.");
        Directory.CreateDirectory(output!);
        GameSession session = new(GameSession.Load(source!));
        using GameWorld world = new(session, TestResources.GameDirectory);
        world.EnsureField();
        world.SetRenderSize(960, 720);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        long initialFrame = world.Events.Frame;
        List<object> samples = [];
        for (int block = 0; block < 4; block++)
        {
            double update = 0;
            double render = 0;
            int draws = 0;
            int uploads = 0;
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int tick = 0; tick < 30; tick++)
            {
                long start = Stopwatch.GetTimestamp();
                world.Events.Step();
                update += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Assert.Null(world.Events.LastFault);
                start = Stopwatch.GetTimestamp();
                world.Render(TimeSpan.FromSeconds(1d / 30), triangleRenderer: gpu);
                render += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                draws += gpu.FrameDrawCalls;
                uploads += gpu.FrameTextureUploads;
            }
            samples.Add(new { Block = block, UpdateMilliseconds = update / 30, RenderMilliseconds = render / 30, DrawsPerFrame = draws / 30d, UploadsPerFrame = uploads / 30d, AllocatedBytesPerFrame = (GC.GetAllocatedBytesForCurrentThread() - allocated) / 30 });
        }
        Microsoft.Xna.Framework.Color[] hardware = GpuTestDevice.Read(gpu.Target);
        string pixelHash = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(hardware.AsSpan())));
        using (FileStream image = File.Create(Path.Combine(output!, "field.png")))
        {
            gpu.Target.SaveAsPng(image, 960, 720);
        }
        session.SetEventState(world.Events.Capture());
        session.Save(Path.Combine(output!, "after.json"));
        File.WriteAllText(Path.Combine(output!, "measurement.json"), JsonSerializer.Serialize(new { Field = world.Field!.Id, Tiles = world.Field.Background.Count, InitialFrame = initialFrame, FinalFrame = world.Events.Frame, PixelSha256 = pixelHash, Samples = samples }, new JsonSerializerOptions { WriteIndented = true }));
        using GameWorld restored = new(new GameSession(GameSession.Load(Path.Combine(output!, "after.json"))), TestResources.GameDirectory);
        restored.EnsureField();
        restored.SetRenderSize(960, 720);
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        world.Events.Step();
        restored.Events.Step();
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        Assert.Equal(world.Render(TimeSpan.Zero), restored.Render(TimeSpan.Zero));
        Assert.Equal(initialFrame + 121, world.Events.Frame);
    }
}
