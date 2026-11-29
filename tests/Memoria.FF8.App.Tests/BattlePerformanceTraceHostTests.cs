using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Reflection;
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
            new UiPreferences { ShowFps = true }.Save(new GlobalSettingsPaths(isolatedDirectory: settingsDirectory).UiPreferencesPath);
            LaunchOptions options = new()
            {
                GameDirectory = gameDirectory,
                ResourceLanguage = "en",
                DebugUiScreen = "config-graphics",
                MuteAudio = true,
                AchievementsLocalOnly = true,
                Width = 640,
                Height = 480,
                ResolutionSpecified = true,
                SettingsDirectory = settingsDirectory,
                ModLocations = new(modDirectory, [modDirectory], modDirectory, modDirectory),
                ControlDirectory = Path.Combine(directory, "controls"),
                ControlExclusive = true,
                SavePath = Path.Combine(directory, "saves", "unused.json")
            };

            string path;
            string context;
            int stage;
            GameSession session = GameWorld.CreateColdProcess(options);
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
                Frame(Keys.X);
                Assert.True(trace.IsRecording);
                path = Assert.IsType<string>(trace.FilePath);
                Frame();
                Frame();

                session.StartNewGame();
                GameWorld world = Assert.IsType<GameWorld>(HostMethod("CreateWorld").Invoke(game, null));
                HostField("world").SetValue(game, world);
                BattleSession battle = world.StartDiagnosticBattle(new(512, 0, 0, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1 });
                Assert.Equal(512, battle.EncounterId);
                stage = Assert.IsType<DiagnosticBattleReceipt>(world.DiagnosticReceipt).Stage;

                Stopwatch entry = Stopwatch.StartNew();
                while (!battle.NativeEntryReady && entry.Elapsed < TimeSpan.FromSeconds(15) && !Read<bool>(game, "fieldFaulted") && !Read<bool>(game, "fieldRenderFaulted"))
                {
                    Frame();
                }
                Assert.True(battle.NativeEntryReady, HostField("error").GetValue(game) as string ?? "Encounter 512 did not finish its native entry within 15 seconds.");
                for (int frame = 0; frame < 48; frame++)
                {
                    Frame();
                }
                Assert.False(Read<bool>(game, "fieldFaulted"), HostField("error").GetValue(game) as string);
                Assert.False(Read<bool>(game, "fieldRenderFaulted"), HostField("error").GetValue(game) as string);

                Frame(Keys.F2);
                Assert.False(trace.IsRecording);
                Assert.Null(trace.Error);
                ErrorReportPresenter presenter = Read<ErrorReportPresenter>(game, "traceReport");
                const string preamble = "Frame timing trace recorded. Scene: Battle\n\n";
                Assert.StartsWith(preamble, presenter.Details);
                context = presenter.Details[preamble.Length..];
                Assert.Contains($"Graphics backend: {GraphicsHostReadiness.Backend}", context);
                Assert.Contains("Game edition: Remastered", context);
                Assert.Contains("FFVIII scene renderer: GPU", context);
                Assert.Contains("Battle GPU timestamps:", context);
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
            }

            SynchronizationContext.SetSynchronizationContext(testContext);
            byte[] originalCsv = File.ReadAllBytes(path);
            Assert.True(originalCsv[^1] == (byte)'\n', "The finalized trace must end with a row terminator.");
            CheckTrace(File.ReadAllLines(path), stage, demasterEnabled);

            using PreparedErrorReport report = await ErrorReport.PreparePerformanceAsync(path, "Battle", Path.Combine(directory, "reports"), context);
            using ZipArchive archive = ZipFile.OpenRead(report.ArchivePath);
            Assert.Equal(new[] { "frame-timings.csv", "report.md" }, archive.Entries.Select(entry => entry.FullName));
            using Stream packedTrace = archive.Entries[0].Open();
            using MemoryStream packedBytes = new();
            packedTrace.CopyTo(packedBytes);
            Assert.Equal(originalCsv, packedBytes.ToArray());
            using StreamReader readme = new(archive.Entries[1].Open());
            Assert.Equal(report.Description, readme.ReadToEnd());
            Assert.Contains("Scene: Battle", report.Description);
            Assert.Contains($"Graphics backend: {GraphicsHostReadiness.Backend}", report.Description);
            Assert.Contains("Battle GPU timestamps:", report.Description);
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

    private static void CheckTrace(string[] lines, int stage, bool demasterEnabled)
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
        }).Where(row => row[columns["scene"]] == "Battle" && row[columns["encounter_id"]] == "512").ToArray();

        Assert.True(battleRows.Length >= 24, $"Expected at least 24 encounter 512 frames, found {battleRows.Length}.");
        Assert.Contains(battleRows, row => ReadNumber(row, "scene_render_ms") > 0);
        Assert.Contains(battleRows, row => ReadNumber(row, "battle_callbacks") > 0 && ReadNumber(row, "battle_models_ms") > 0);
        string[][] stageRows = battleRows.Where(row => row[columns["battle_stage_id"]] == stage.ToString(CultureInfo.InvariantCulture)).ToArray();
        Assert.NotEmpty(stageRows);
        Assert.Contains(stageRows, row => row[columns["battle_render_path"]] is "Replay" or "Interpolated" && ReadNumber(row, "battle_raster_submit_ms") > 0 && ReadNumber(row, "battle_gpu_draws") > 0);
        string[][] measuredRows = battleRows.Where(row => !string.IsNullOrEmpty(row[columns["battle_gpu_ms"]])).ToArray();
        HashSet<int> battleFrames = battleRows.Select(row => int.Parse(row[columns["frame"]], CultureInfo.InvariantCulture)).ToHashSet();
        foreach (string[] row in measuredRows)
        {
            int frame = int.Parse(row[columns["frame"]], CultureInfo.InvariantCulture);
            int sourceFrame = int.Parse(row[columns["battle_gpu_source_frame"]], CultureInfo.InvariantCulture);
            Assert.InRange(sourceFrame, 1, frame);
            Assert.Contains(sourceFrame, battleFrames);
            Assert.Equal("available", row[columns["battle_gpu_timing_status"]]);
            Assert.True(double.Parse(row[columns["battle_gpu_ms"]], CultureInfo.InvariantCulture) >= 0);
        }
        if (GraphicsHostReadiness.Backend == "Direct3D11")
        {
            Assert.Contains(measuredRows, row => ReadNumber(row, "battle_gpu_ms") > 0);
        }

        TestContext.Current.TestOutputHelper!.WriteLine(FormattableString.Invariant($"Encounter 512, stage {stage}, {GraphicsHostReadiness.Backend}, InstalledDemaster {(demasterEnabled ? "active" : "disabled")}, {battleRows.Length} battle frames and {measuredRows.Length} GPU samples. Frame interval p95 {P95(battleRows, "interval_ms"):F3} ms, scene render p95 {P95(battleRows, "scene_render_ms"):F3} ms, raster submission p95 {P95(stageRows, "battle_raster_submit_ms"):F3} ms, GPU p95 {P95(measuredRows, "battle_gpu_ms"):F3} ms."));
        TestContext.Current.TestOutputHelper!.WriteLine(FormattableString.Invariant($"Model replacement calls {stageRows.Sum(row => ReadNumber(row, "battle_model_replace_calls")):F0}, produced images {stageRows.Sum(row => ReadNumber(row, "battle_model_replace_images")):F0}, replacement p95 {P95(stageRows, "battle_model_replace_ms"):F3} ms, native decode p95 {P95(stageRows, "battle_texture_decode_ms"):F3} ms, GPU readbacks {stageRows.Sum(row => ReadNumber(row, "battle_readbacks")):F0}, raster begin p95 {P95(stageRows, "battle_raster_begin_ms"):F3} ms."));
        string[][] steady = stageRows.TakeLast(48).ToArray();
        TestContext.Current.TestOutputHelper!.WriteLine(FormattableString.Invariant($"Last {steady.Length} battle frames: {1000 / steady.Average(row => ReadNumber(row, "interval_ms")):F2} FPS, interval p95 {P95(steady, "interval_ms"):F3} ms, texture upload p95 {P95(steady, "battle_texture_upload_bytes") / 1048576:F2} MiB, texture cache peak {stageRows.Max(row => ReadNumber(row, "battle_texture_cache_bytes")) / 1048576:F2} MiB of {stageRows.Max(row => ReadNumber(row, "battle_texture_cache_budget_bytes")) / 1048576:F2} MiB."));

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
