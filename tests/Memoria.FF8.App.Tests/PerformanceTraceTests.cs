using System.Diagnostics;
using System.Globalization;

using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class PerformanceTraceTests
{
    [Fact]
    public void CaptureReportsManagedAllocationsAndCompletedCollectionsOnceWithInvariantNumbers()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        PerformanceTrace trace = new();
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            Assert.True(trace.Start(directory.FullName));
            long start = Stopwatch.GetTimestamp();
            trace.Presented("Field", 74, null, start, start, default, default);
            byte[] retained = new byte[256 * 1024];
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            trace.Presented("Field", 74, null, start, start + 1, default, default);
            trace.Presented("Field", 74, null, start + 1, start + Stopwatch.Frequency, default, default);
            trace.Stop();
            GC.KeepAlive(retained);

            string[] lines = File.ReadAllLines(trace.FilePath!);
            string[] header = lines[0].Split(',');
            string[] collected = lines[1].Split(',');
            string[] next = lines[2].Split(',');
            Assert.Equal(header.Length, collected.Length);
            Assert.Equal(header.Length, next.Length);
            Assert.Equal(Array.IndexOf(header, "battle_native_worker_allocated_bytes") + 1, Array.IndexOf(header, "process_allocated_bytes"));
            Assert.True(Number("process_allocated_bytes") > 0);
            if (OperatingSystem.IsWindows())
            {
                Assert.True(Number("process_working_set_bytes") > 0);
                Assert.True(Number("game_thread_cycles") > 0);
            }
            Assert.True(Number("gc_index") > 0);
            Assert.Equal("2", Value("gc_generation"));
            Assert.Equal("False", Value("gc_concurrent"));
            Assert.True(bool.TryParse(Value("gc_compacted"), out _));
            Assert.Equal(Number("gc_heap_bytes") - Number("gc_fragmented_bytes"), Number("gc_live_bytes"));
            Assert.True(Number("gc_live_bytes") >= retained.Length);
            Assert.True(Number("gc_committed_bytes") > 0);
            Assert.Matches(@"^\d+\.\d{3}$", Value("gc_first_pause_ms"));
            Assert.NotEqual(Value("gc_index"), next[Array.IndexOf(header, "gc_index")]);

            string Value(string name) => collected[Array.IndexOf(header, name)];
            long Number(string name) => long.Parse(Value(name), CultureInfo.InvariantCulture);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
            trace.Stop();
            directory.Delete(true);
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void CaptureStreamsCompleteIntervalsAndFinalizesBeforeStartingANewFile()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        PerformanceTrace trace = new();
        try
        {
            Assert.True(trace.Start(directory.FullName));
            string firstFile = Assert.IsType<string>(trace.FilePath);
            long headerBytes = trace.BytesWritten;
            Assert.Equal(new FileInfo(firstFile).Length, headerBytes);
            Assert.False(trace.Start(directory.FullName));

            long start = Stopwatch.GetTimestamp();
            long end = start + Stopwatch.Frequency;
            trace.Presented("WorldMap", null, null, start, start, default, default);
            trace.Presented("Field", 74, null, start, end, default, default);
            Assert.True(trace.BytesWritten > headerBytes);
            Assert.Equal(new FileInfo(firstFile).Length, trace.BytesWritten);
            trace.BattleRender.Frame.StageId = 5;
            trace.BattleRender.Frame.Path = BattleRenderTracePath.Replay;
            DiagnosticHostPhaseTiming timing = new(false) { CaptureEnabled = true };
            timing.RecordFieldPreparation(true);
            timing.RecordFieldPreparation(false);
            INativeBattlePhaseTimingSink sink = timing;
            using (timing.Measure(DiagnosticHostPhase.SceneUpdate))
            {
                sink.BeginCallback();
                byte[] storage = new byte[4096];
                sink.Record(NativeBattleTimedPhase.Models, 1);
                sink.CompleteCallback();
                GC.KeepAlive(storage);
            }
            trace.Presented("Battle", null, 12, end, end + 1, default, timing.CompleteInterval(), new BattleTraceContext(135, BattleAbility.Attack, 42, 3, 8, 117));
            trace.Presented("WorldMap", null, null, end + 1, end + 2, default, timing.CompleteInterval());
            trace.Stop();
            Assert.False(trace.IsRecording);
            Assert.Null(trace.Error);
            Assert.Equal(new FileInfo(firstFile).Length, trace.BytesWritten);

            string[] lines = File.ReadAllLines(firstFile);
            Assert.Equal(4, lines.Length);
            Assert.StartsWith("1,1000.000,Field,74,,1000.000,", lines[1]);
            Assert.Equal(new[] { "Battle", "", "12" }, lines[2].Split(',')[2..5]);
            string[] columns = lines[0].Split(',');
            Assert.All(lines.Skip(1), line => Assert.Equal(columns.Length, line.Split(',').Length));
            Assert.Equal("Replay", ReadColumn(2, "battle_render_path"));
            Assert.Equal("5", ReadColumn(2, "battle_stage_id"));
            Assert.Equal("135", ReadColumn(2, "battle_callback"));
            Assert.Equal("42", ReadColumn(2, "battle_action_id"));
            Assert.Equal("3", ReadColumn(2, "battle_command"));
            Assert.Equal("8", ReadColumn(2, "battle_graphic_magic_id"));
            Assert.Equal("117", ReadColumn(2, "battle_requested_effect"));
            Assert.Empty(ReadColumn(3, "battle_action_id"));
            Assert.Equal("1", ReadColumn(2, "field_prepared_count"));
            Assert.Equal("1", ReadColumn(2, "field_unprepared_count"));
            long modelBytes = long.Parse(ReadColumn(2, "battle_models_bytes"), CultureInfo.InvariantCulture);
            Assert.InRange(modelBytes, 4096, long.Parse(ReadColumn(2, "scene_update_bytes"), CultureInfo.InvariantCulture));
            Assert.Equal("0", ReadColumn(3, "battle_models_bytes"));
            Assert.Equal("0", ReadColumn(3, "field_prepared_count"));
            Assert.Equal("None", ReadColumn(3, "battle_render_path"));
            Assert.Empty(ReadColumn(3, "battle_stage_id"));
            Assert.Empty(ReadColumn(3, "battle_gpu_source_frame"));
            Assert.Empty(ReadColumn(3, "battle_gpu_ms"));
            Assert.Equal("unsupported", ReadColumn(3, "battle_gpu_timing_status"));
            Assert.Equal("0", ReadColumn(3, "battle_gpu_samples_skipped"));

            Assert.True(trace.Start(directory.FullName));
            Assert.NotEqual(firstFile, trace.FilePath);
            trace.Stop();
            Assert.Single(File.ReadAllLines(trace.FilePath!));
            Assert.Equal(lines, File.ReadAllLines(firstFile));

            string ReadColumn(int rowIndex, string column) => lines[rowIndex].Split(',')[Array.IndexOf(columns, column)];
        }
        finally
        {
            trace.Stop();
            directory.Delete(true);
        }
    }

    [Fact]
    public void ActiveByteCountIncludesAutomaticBufferWritesBetweenTimedFlushes()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        PerformanceTrace trace = new();
        try
        {
            Assert.True(trace.Start(directory.FullName));
            long headerBytes = trace.BytesWritten;
            for (int frame = 1; frame <= 256; frame++)
            {
                trace.Presented("Field", 74, null, frame, frame, default, default);
            }
            Assert.True(trace.BytesWritten > headerBytes);
            Assert.Equal(new FileInfo(trace.FilePath!).Length, trace.BytesWritten);
        }
        finally
        {
            trace.Stop();
            directory.Delete(true);
        }
    }

    [Fact]
    public void FailedStartLeavesRecorderAvailableForRetry()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        PerformanceTrace trace = new();
        try
        {
            string occupied = Path.Combine(directory.FullName, "occupied");
            File.WriteAllText(occupied, string.Empty);
            Assert.False(trace.Start(occupied));
            Assert.False(trace.IsRecording);
            Assert.NotNull(trace.Error);
            Assert.True(trace.Start(directory.FullName));
            Assert.Null(trace.Error);
        }
        finally
        {
            trace.Stop();
            directory.Delete(true);
        }
    }
}
