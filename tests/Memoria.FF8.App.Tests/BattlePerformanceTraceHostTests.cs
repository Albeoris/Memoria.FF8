using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class BattlePerformanceTraceHostTests
{
    [Fact]
    public async Task F2RecordsAndPackagesInstalledRemasteredEncounter512()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_TRACE_HOST_TEST") == "1", "An installed Remastered graphics host with DEMASTER_EXP is required.");
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_TRACE_OUTPUT");
        int encounter = ReadSetting("ENCOUNTER", 512);
        bool activeParty = ReadSetting("ACTIVE_PARTY", 0) != 0;
        DiagnosticBattleRequest request = new(encounter, 0, 0, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            AtbMode = activeParty ? BattleAtbMode.Normal : BattleAtbMode.TurnBased,
            Fixture = activeParty ? new([], [], false) { CombatParty = [0, 1, 2] } : null
        };
        int width = ReadSetting("WIDTH", 640);
        int height = ReadSetting("HEIGHT", 480);
        int battleFps = ReadSetting("FPS", 60);
        int settledFrames = ReadSetting("FRAMES", 48);
        int warmupFrames = ReadSetting("WARMUP", 0);
        int warmupCallbacks = ReadSetting("WARMUP_CALLBACKS", 0);
        int measuredCallbacks = ReadSetting("CALLBACKS", 0);
        bool vSync = ReadSetting("VSYNC", 1) != 0;
        Assert.InRange(width, 1, 8192);
        Assert.InRange(height, 1, 8192);
        Assert.True(settledFrames > 0 && warmupFrames >= 0 && measuredCallbacks >= 0 && warmupCallbacks >= 0);
        string gameDirectory = TestResources.GameDirectory;
        Assert.True(Directory.Exists(Path.Combine(gameDirectory, "DEMASTER_EXP")), "Set MEMORIA_FF8_GAME_DIR to an installed Remastered game with DEMASTER_EXP.");
        bool demasterEnabled = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_TRACE_DEMASTER_DISABLED") != "1";
        string directory = Directory.CreateTempSubdirectory("memoria-battle-trace-host-").FullName;
        PerformanceTrace? trace = null;
        SynchronizationContext? testContext = SynchronizationContext.Current;
        try
        {
            string settingsDirectory = Path.Combine(directory, "settings");
            string modDirectory = Directory.CreateDirectory(Path.Combine(directory, "mods")).FullName;
            File.WriteAllText(Path.Combine(modDirectory, "DEMASTER_EXP.ini"), demasterEnabled ? "enabled = 1\n" : "enabled = 0\n");
            new UiPreferences { ShowFps = true, BattleFps = battleFps, VSync = vSync }.Save(new GlobalSettingsPaths(isolatedDirectory: settingsDirectory).UiPreferencesPath);
            LaunchOptions options = new()
            {
                GameDirectory = gameDirectory,
                ResourceLanguage = "en",
                DebugUiScreen = "config-graphics",
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = width,
                Height = height,
                ResolutionSpecified = true,
                WorldRenderLimit = ReadSetting("RENDER_LIMIT", 2048),
                SettingsDirectory = settingsDirectory,
                ModLocations = new(modDirectory, [modDirectory], modDirectory, modDirectory),
                ControlDirectory = Path.Combine(directory, "controls"),
                ControlExclusive = true,
                SavePath = Path.Combine(directory, "saves", "unused.json")
            };

            string path;
            string context;
            int stage;
            long firstSettledFrame;
            long collectedFrames;
            GameSession session = GameWorld.CreateColdProcess(options);
            GCLatencyMode previousMode = GCSettings.LatencyMode;
            using (RecreateGame game = new(options, session))
            {
                KeyboardState keys = default;
                HostField("physicalInput").SetValue(game, new HostPhysicalInput(true, () => true, () => keys, () => default, () => default));

                void Frame(params Keys[] pressed)
                {
                    keys = new KeyboardState(pressed);
                    game.RunOneFrame();
                }

                Frame();
                MenuController menu = Read<MenuController>(game, "gameMenus");
                trace = Read<PerformanceTrace>(game, "performanceTrace");
                GameResourceHost resources = Read<GameResourceHost>(game, "resourceHost");
                Assert.Equal(GameDataEdition.Remastered, resources.Resources.Source.Edition);
                var demaster = Assert.Single(resources.Mods.InstalledPackages, package => package.Id == ModRuntime.InstalledDemasterPackageId);
                Assert.Equal(demasterEnabled ? ModEffectiveStatus.Active : ModEffectiveStatus.Disabled, demaster.Status);

                menu.Close();
                Frame(Keys.F2);
                Frame(Keys.F2);
                Assert.Equal("debug-room", menu.ScreenId);
                Assert.False(trace.IsRecording);
                menu.SelectEntry("debug-room", "start-fps-trace");
                Frame();
                Stopwatch confirmation = Stopwatch.StartNew();
                do
                {
                    Frame(Keys.X);
                } while (!trace.IsRecording && confirmation.Elapsed < TimeSpan.FromSeconds(3));
                Assert.True(trace.IsRecording);
                path = Assert.IsType<string>(trace.FilePath);
                Frame();
                Frame();

                session.StartNewGame();
                GameWorld world = Assert.IsType<GameWorld>(HostMethod("CreateWorld").Invoke(game, null));
                HostField("world").SetValue(game, world);
                BattleSession battle = world.StartDiagnosticBattle(request);
                Assert.Equal(encounter, battle.EncounterId);
                stage = Assert.IsType<DiagnosticBattleReceipt>(world.DiagnosticReceipt).Stage;

                Stopwatch entry = Stopwatch.StartNew();
                while (!battle.NativeEntryReady && entry.Elapsed < TimeSpan.FromSeconds(15) && !Read<bool>(game, "fieldFaulted") && !Read<bool>(game, "fieldRenderFaulted"))
                {
                    Frame();
                }
                Assert.True(battle.NativeEntryReady, HostField("error").GetValue(game) as string ?? $"Encounter {encounter} did not finish its native entry within 15 seconds.");

                void SampleWindow(int minimumFrames, int minimumCallbacks)
                {
                    long initialCallback = battle.Presentation!.Graphics.Callback;
                    Stopwatch duration = Stopwatch.StartNew();
                    for (int frame = 0; frame < minimumFrames || battle.Presentation.Graphics.Callback - initialCallback < minimumCallbacks; frame++)
                    {
                        if (battle.Outcome != BattleOutcome.Active)
                        {
                            Assert.Fail($"Encounter {encounter} ended with {battle.Outcome} after {battle.Presentation.Graphics.Callback - initialCallback} callbacks inside the measurement window.");
                        }
                        Assert.True(duration.Elapsed < TimeSpan.FromSeconds(Math.Max(90, minimumCallbacks / 8)), "The benchmark could not reach the requested native callback or display frame boundary.");
                        Frame();
                    }
                }

                GCLatencyMode expectedMode = previousMode == GCLatencyMode.Interactive ? GCLatencyMode.SustainedLowLatency : previousMode;
                Assert.Equal(expectedMode, GCSettings.LatencyMode);
                long readyFrame = trace.NextFrameNumber;
                long readyCallback = battle.Presentation!.Graphics.Callback;
                SampleWindow(warmupFrames, warmupCallbacks);
                firstSettledFrame = trace.NextFrameNumber;
                long settledCallback = battle.Presentation.Graphics.Callback;
                SampleWindow(measuredCallbacks > 0 ? 0 : settledFrames, measuredCallbacks);
                collectedFrames = trace.NextFrameNumber - firstSettledFrame;
                long lastCallback = battle.Presentation.Graphics.Callback;
                Assert.False(Read<bool>(game, "fieldFaulted"), HostField("error").GetValue(game) as string);
                Assert.False(Read<bool>(game, "fieldRenderFaulted"), HostField("error").GetValue(game) as string);

                Frame(Keys.F2);
                Assert.False(trace.IsRecording);
                Assert.Null(trace.Error);
                if (!string.IsNullOrEmpty(output))
                {
                    Directory.CreateDirectory(output);
                    File.WriteAllText(Path.Combine(output, "callbacks.txt"), FormattableString.Invariant($"{readyFrame} {readyCallback} {settledCallback} {lastCallback}"));
                    File.WriteAllText(Path.Combine(output, "settled.txt"), FormattableString.Invariant($"{firstSettledFrame} {collectedFrames}"));
                }
                ErrorReportPresenter presenter = Read<ErrorReportPresenter>(game, "traceReport");
                const string preamble = "Frame timing trace recorded. Scene: Battle\n\n";
                Assert.StartsWith(preamble, presenter.Details);
                context = presenter.Details[preamble.Length..];
                Assert.Contains($"Graphics backend: {GraphicsHostReadiness.Backend}", context);
                Assert.Contains("Game edition: Remastered", context);
                Assert.Contains("FFVIII scene renderer: GPU", context);
                if (demasterEnabled)
                {
                    Assert.Contains(ModRuntime.InstalledDemasterPackageId, context);
                }
                else
                {
                    Assert.DoesNotContain(ModRuntime.InstalledDemasterPackageId, context);
                }
                long finalizedBytes = new FileInfo(path).Length;
                Assert.Equal(finalizedBytes, trace.BytesWritten);
                Frame();
                Frame(Keys.C);
                Assert.Null(HostField("traceReport").GetValue(game));
                Frame();
                Assert.Equal(finalizedBytes, new FileInfo(path).Length);

                string? comparison = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_TRACE_COMPARE");
                if (!string.IsNullOrEmpty(comparison))
                {
                    GameSession comparisonSession = GameWorld.CreateColdProcess(options);
                    comparisonSession.StartNewGame();
                    using GameWorld comparisonWorld = new(comparisonSession, options.GameDirectory, resources: resources.Resources, modelOverrides: resources, readSceneMods: () => resources.SceneMods, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
                    comparisonWorld.PrepareSavedBattleLoadouts();
                    BattleSession comparisonBattle = comparisonWorld.StartDiagnosticBattle(request);
                    CaptureNativeFrames(game, comparisonWorld, resources, comparisonBattle, comparison);
                }

                world.EndDiagnosticBattle();
                HostMethod("ClearBattlePresentation").Invoke(game, [false]);
                Assert.Equal(previousMode, GCSettings.LatencyMode);
            }

            Assert.Equal(previousMode, GCSettings.LatencyMode);
            SynchronizationContext.SetSynchronizationContext(testContext);
            byte[] originalCsv = File.ReadAllBytes(path);
            Assert.True(originalCsv[^1] == (byte)'\n', "The finalized trace must end with a row terminator.");
            CheckTrace(File.ReadAllLines(path), encounter, stage, demasterEnabled, firstSettledFrame, collectedFrames);

            using PreparedErrorReport report = await ErrorReport.PreparePerformanceAsync(path, "Battle", Path.Combine(directory, "reports"), context);
            using ZipArchive archive = ZipFile.OpenRead(report.ArchivePath);
            Assert.Equal(new[] { "frame-timings.csv", "report.md" }, archive.Entries.Select(entry => entry.FullName));
            using Stream packedTrace = archive.Entries[0].Open();
            using MemoryStream packedBytes = new();
            packedTrace.CopyTo(packedBytes);
            Assert.Equal(originalCsv, packedBytes.ToArray());
            using StreamReader readme = new(archive.Entries[1].Open());
            Assert.Equal(report.Description, readme.ReadToEnd());
            if (!string.IsNullOrEmpty(output))
            {
                Directory.CreateDirectory(output);
                File.WriteAllBytes(Path.Combine(output, "timings.csv"), originalCsv);
                File.WriteAllText(Path.Combine(output, "environment.txt"), context);
            }
            Assert.Contains("Scene: Battle", report.Description);
            Assert.Contains($"Graphics backend: {GraphicsHostReadiness.Backend}", report.Description);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(testContext);
            if (trace?.FilePath is { } path)
            {
                File.Delete(path);
            }
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void CaptureNativeFrames(RecreateGame game, GameWorld world, GameResourceHost resources, BattleSession battle, string directory)
    {
        Directory.CreateDirectory(directory);
        for (int callback = 0; callback < 1200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        // This diagnostic fixes the lighting clock as well as the native callback and interpolation phase.
        const int storyMoment = 0;
        const double clockSeconds = 123;
        SceneLightingProfile profile = resources.SceneLightingProfile;
        var lighting = ReferenceEquals(profile, SceneLightingProfile.Empty) ? null : profile.ResolveScene(true, battle.EntryStageId ?? -1, storyMoment, profile.ResolveField("start0", storyMoment), false, clockSeconds);
        string place = FormattableString.Invariant($"battle/a0stg{battle.EntryStageId:000}");
        BattleScenePresentation scene = new(world.BattleResources, battle.ReadDefinition())
        {
            ColorGrade = resources.SceneColorGrades.Resolve(place, lighting) with { LinearTint = lighting?.Look is null ? null : lighting.Tint },
            SceneSun = SceneDirectionalLighting.Resolve(lighting),
            FighterSunShare = lighting?.Look?.FighterSun ?? 0,
            SmoothCompatibleMotion = true
        };
        using GpuTriangleRenderer gpu = GpuTriangleRenderer.CreateBattleRenderer(game.GraphicsDevice);
        for (int step = 0; step <= 15; step++)
        {
            battle.Tick();
            scene.Render(battle, 960, 540, gpu, 0);
            if (step is 2 or 8 or 15)
            {
                foreach (float phase in new[] { 0f, 0.5f })
                {
                    scene.Render(battle, 960, 540, gpu, phase);
                    Assert.NotNull(scene.PresentedNextNativeCallback);
                    Assert.Equal(phase, scene.PresentedInterpolationAlpha);
                    using FileStream output = File.Create(Path.Combine(directory, FormattableString.Invariant($"callback-{scene.PresentedNativeFrame!.Callback}-{scene.PresentedNextNativeCallback}-phase-{scene.PresentedInterpolationAlpha:F1}.png")));
                    gpu.Target.SaveAsPng(output, gpu.Target.Width, gpu.Target.Height);
                }
            }
        }
    }

    private static int ReadSetting(string name, int fallback)
    {
        string? value = Environment.GetEnvironmentVariable($"MEMORIA_FF8_BATTLE_TRACE_{name}");
        return value is null ? fallback : int.Parse(value, CultureInfo.InvariantCulture);
    }

    private static void CheckTrace(string[] lines, int encounter, int stage, bool demasterEnabled, long firstSettledFrame, long collectedFrames)
    {
        string[] header = lines[0].Split(',');
        Dictionary<string, int> columns = header.Select((name, index) => (name, index)).ToDictionary(column => column.name, column => column.index);
        foreach (string name in new[] { "battle_render_path", "battle_stage_id", "battle_raster_submit_ms", "battle_gpu_draws", "battle_gpu_source_frame", "battle_gpu_ms", "battle_gpu_timing_status" })
        {
            Assert.Contains(name, columns.Keys);
        }
        string[][] battleRows = lines.Skip(1).Select((line, index) =>
        {
            string[] row = line.Split(',');
            Assert.Equal(header.Length, row.Length);
            Assert.Equal(index + 1, int.Parse(row[columns["frame"]], CultureInfo.InvariantCulture));
            return row;
        }).Where(row => row[columns["scene"]] == "Battle" && row[columns["encounter_id"]] == encounter.ToString(CultureInfo.InvariantCulture)).ToArray();

        Assert.True(battleRows.Length >= 24, $"Expected at least 24 encounter {encounter} frames, found {battleRows.Length}.");
        Assert.Contains(battleRows, row => ReadNumber(row, "scene_render_ms") > 0);
        Assert.Contains(battleRows, row => ReadNumber(row, "battle_callbacks") > 0 && ReadNumber(row, "battle_models_ms") > 0);
        string[][] measured = battleRows.Where(row => ReadNumber(row, "frame") >= firstSettledFrame && ReadNumber(row, "frame") < firstSettledFrame + collectedFrames).ToArray();
        Assert.Equal(collectedFrames, measured.LongLength);
        long callbacks = SumMeasured("battle_callbacks");
        long gameThread = SumMeasured("game_thread_allocated_bytes");
        long models = SumMeasured("battle_models_bytes");
        long ordering = SumMeasured("battle_ordering_bytes");
        TestContext.Current.TestOutputHelper!.WriteLine(FormattableString.Invariant($"After warmup, {measured.Length} frames and {callbacks} callbacks allocated {gameThread} B on the game thread, including {models} B in models and {ordering} B in ordering."));
        string[][] stageRows = battleRows.Where(row => row[columns["battle_stage_id"]] == stage.ToString(CultureInfo.InvariantCulture)).ToArray();
        Assert.NotEmpty(stageRows);
        Assert.Contains(stageRows, row => row[columns["battle_render_path"]] is "Replay" or "Interpolated" && ReadNumber(row, "battle_raster_submit_ms") > 0 && ReadNumber(row, "battle_gpu_draws") > 0);
        Assert.All(battleRows, row =>
        {
            Assert.Empty(row[columns["battle_gpu_source_frame"]]);
            Assert.Empty(row[columns["battle_gpu_ms"]]);
            Assert.Equal("unsupported", row[columns["battle_gpu_timing_status"]]);
        });

        TestContext.Current.TestOutputHelper!.WriteLine(FormattableString.Invariant($"Encounter {encounter}, stage {stage}, {GraphicsHostReadiness.Backend}, InstalledDemaster {(demasterEnabled ? "active" : "disabled")}, {battleRows.Length} battle frames. Frame interval p95 {P95(battleRows, "interval_ms"):F3} ms, scene render p95 {P95(battleRows, "scene_render_ms"):F3} ms, raster submission p95 {P95(stageRows, "battle_raster_submit_ms"):F3} ms."));
        TestContext.Current.TestOutputHelper!.WriteLine(FormattableString.Invariant($"Model replacement calls {stageRows.Sum(row => ReadNumber(row, "battle_model_replace_calls")):F0}, produced images {stageRows.Sum(row => ReadNumber(row, "battle_model_replace_images")):F0}, replacement p95 {P95(stageRows, "battle_model_replace_ms"):F3} ms, native decode p95 {P95(stageRows, "battle_texture_decode_ms"):F3} ms, GPU readbacks {stageRows.Sum(row => ReadNumber(row, "battle_readbacks")):F0}, raster begin p95 {P95(stageRows, "battle_raster_begin_ms"):F3} ms."));
        string[][] steady = stageRows.TakeLast(48).ToArray();
        TestContext.Current.TestOutputHelper!.WriteLine(FormattableString.Invariant($"Last {steady.Length} battle frames: {1000 / steady.Average(row => ReadNumber(row, "interval_ms")):F2} FPS, interval p95 {P95(steady, "interval_ms"):F3} ms, texture upload p95 {P95(steady, "battle_texture_upload_bytes") / 1048576:F2} MiB, texture cache peak {stageRows.Max(row => ReadNumber(row, "battle_texture_cache_bytes")) / 1048576:F2} MiB of {stageRows.Max(row => ReadNumber(row, "battle_texture_cache_budget_bytes")) / 1048576:F2} MiB."));

        long SumMeasured(string name)
        {
            return measured.Sum(row => long.Parse(row[columns[name]], NumberStyles.None, CultureInfo.InvariantCulture));
        }

        double ReadNumber(string[] row, string name)
        {
            return double.TryParse(row[columns[name]], NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : 0;
        }

        double P95(string[][] rows, string name)
        {
            return rows.Length == 0 ? 0 : rows.Select(row => ReadNumber(row, name)).Order().ElementAt((int)Math.Ceiling(rows.Length * 0.95) - 1);
        }
    }

    private static FieldInfo HostField(string name) => typeof(RecreateGame).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static MethodInfo HostMethod(string name) => typeof(RecreateGame).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static T Read<T>(RecreateGame game, string name) => Assert.IsType<T>(HostField(name).GetValue(game));
}
