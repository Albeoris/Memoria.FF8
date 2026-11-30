using System.Diagnostics;
using System.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class RagnarokFlightPerformanceTests
{
    [Theory]
    [InlineData(60, 1)]
    [InlineData(120, 1)]
    [InlineData(120, 6)]
    public void Flight_crosses_world_circumferences_in_the_graphics_host(int fps, int speed)
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_FLIGHT_PERFORMANCE_SAVE");
        Assert.SkipUnless(File.Exists(source), "An airborne Ragnarok save is required for this optional graphics measurement.");
        string installation = TestResources.GameDirectory;
        using GameAssets assets = new(installation);
        GameSession session = new(PlayerStateLoader.Load(source!, installation, sharedAssets: assets));
        WorldState initial = Assert.IsType<WorldState>(session.State.World);
        Assert.NotNull(initial.NativeRagnarokRuntime);
        Assert.Null(initial.NativeFootRuntime);
        string directory = TestResources.ArtifactFile($"flight-{fps}-{speed}");
        Directory.CreateDirectory(directory);
        GlobalSettingsPaths settings = new(isolatedDirectory: directory);
        new UiPreferences { WindowWidth = 960, WindowHeight = 720, WorldFps = fps, VSync = false, FastForwardMultiplier = 6 }.Save(settings.UiPreferencesPath);
        LaunchOptions options = new() { GameDirectory = installation, InitialState = session.State, StatePath = source, SavePath = Path.Combine(directory, "session.json"), SettingsDirectory = directory, ControlDirectory = Path.Combine(directory, "control"), ExitAfterSeconds = 100, ControlExclusive = true, MuteAudio = true, ResolutionSpecified = true, Width = 960, Height = 720 };
        HostPhysicalInput input = new(true, () => true, () => speed == 6 && session.State.World!.Frame - initial.Frame is >= 3 and < 12 ? new KeyboardState(Keys.S, Keys.F1) : new KeyboardState(Keys.S), () => default, () => default);
        using RecreateGame game = new(options, session, inputSource: input);
        List<double> intervals = [];
        List<double> updates = [];
        List<double> draws = [];
        List<double> presents = [];
        int requiredLaps = speed == 6 ? 2 : 1;
        int firstLapFrames = 0;
        TimeSpan previousPause = default;
        TimeSpan previousJit = default;
        long lastPresent = 0;
        long initialAllocations = 0;
        int[] initialCollections = new int[GC.MaxGeneration + 1];
        int[] finalCollections = new int[GC.MaxGeneration + 1];
        long finalAllocations = 0;
        long firstSampleFrame = 0;
        HashSet<(int X, int Z)> segments = [];
        List<(double Interval, double Update, double Draw, long Frame, double Gc, double Jit)> slowFrames = [];
        WorldState previous = initial;
        long distanceX = 0;
        long distanceZ = 0;
        bool complete = false;
        game.PresentedFrameObserver = (begin, end, _, phases) =>
        {
            if (complete)
            {
                return;
            }
            WorldState current = session.State.World!;
            segments.Add(((current.X + 131072) / 8192, (current.Z + 98304) / 8192));
            distanceX += WorldMapScene.NearWrapped(current.X, previous.X, 262144) - previous.X;
            distanceZ += WorldMapScene.NearWrapped(current.Z, previous.Z, 196608) - previous.Z;
            previous = current;
            TimeSpan pause = GC.GetTotalPauseDuration();
            TimeSpan jit = JitInfo.GetCompilationTime(currentThread: true);
            if (current.Frame - initial.Frame >= 15)
            {
                if (lastPresent != 0)
                {
                    intervals.Add(Stopwatch.GetElapsedTime(lastPresent, end).TotalMilliseconds);
                    presents.Add(Stopwatch.GetElapsedTime(begin, end).TotalMilliseconds);
                    if (phases is { } p)
                    {
                        updates.Add(1000d * p.Update / Stopwatch.Frequency);
                        draws.Add(1000d * p.Draw / Stopwatch.Frequency);
                        if (intervals[^1] > 1000d / 30)
                        {
                            slowFrames.Add((intervals[^1], updates[^1], draws[^1], current.Frame, (pause - previousPause).TotalMilliseconds, (jit - previousJit).TotalMilliseconds));
                        }
                    }
                }
                if (lastPresent == 0)
                {
                    firstSampleFrame = current.Frame;
                    initialAllocations = GC.GetTotalAllocatedBytes();
                    for (int i = 0; i < initialCollections.Length; i++)
                    {
                        initialCollections[i] = GC.CollectionCount(i);
                    }
                }
                lastPresent = end;
            }
            previousPause = pause;
            previousJit = jit;
            long laps = Math.Max(Math.Abs(distanceX) / 262144, Math.Abs(distanceZ) / 196608);
            if (laps >= 1 && firstLapFrames == 0)
            {
                firstLapFrames = intervals.Count;
            }
            complete = laps >= requiredLaps;
            if (complete)
            {
                finalAllocations = GC.GetTotalAllocatedBytes();
                for (int i = 0; i < finalCollections.Length; i++)
                {
                    finalCollections[i] = GC.CollectionCount(i) - initialCollections[i];
                }
                game.ExitGame();
            }
        };
        game.Run();
        string Summary(List<double> values)
        {
            if (values.Count == 0)
            {
                return "no samples";
            }
            values.Sort();
            double Percentile(double fraction) => values[(int)Math.Ceiling(fraction * values.Count) - 1];
            return $"{Percentile(0.5):F3}/{Percentile(0.95):F3}/{Percentile(0.99):F3}/{values[^1]:F3}";
        }
        if (requiredLaps > 1)
        {
            List<double> first = intervals.GetRange(0, firstLapFrames);
            List<double> next = intervals.GetRange(firstLapFrames, intervals.Count - firstLapFrames);
            TestContext.Current.TestOutputHelper!.WriteLine($"first lap {first.Count} frames {Summary(first)} ms, second lap {next.Count} frames {Summary(next)} ms, >33 ms {first.Count(v => v > 1000d / 30)}/{next.Count(v => v > 1000d / 30)}");
        }
        string report = $"target={fps} speed={speed} frames={intervals.Count} segments={segments.Count} native={previous.Frame - initial.Frame} dx={distanceX} dz={distanceZ} totalMs={intervals.Sum():F1} allocatedMiB={(finalAllocations - initialAllocations) / 1048576d:F1} GC={string.Join("/", finalCollections)} over16.7={intervals.Count(v => v > 1000d / 60)} over33.3={intervals.Count(v => v > 1000d / 30)} ms p50/p95/p99/max: interval={Summary(intervals)} update={Summary(updates)} draw={Summary(draws)} present={Summary(presents)}";
        TestContext.Current.TestOutputHelper!.WriteLine(report);
        foreach (var frame in slowFrames.OrderByDescending(f => f.Interval).Take(6))
        {
            TestContext.Current.TestOutputHelper.WriteLine($"native frame {frame.Frame}: interval {frame.Interval:F1} update {frame.Update:F1} draw {frame.Draw:F1} GC {frame.Gc:F1} JIT {frame.Jit:F1} ms");
        }
        Assert.True(complete && intervals.Count > 0, report);
        double callbacksPerSecond = (previous.Frame - firstSampleFrame) * 1000d / intervals.Sum();
        Assert.InRange(callbacksPerSecond, WorldMapScene.SimulationFps * speed * 0.85, WorldMapScene.SimulationFps * speed * 1.05);
    }
}
