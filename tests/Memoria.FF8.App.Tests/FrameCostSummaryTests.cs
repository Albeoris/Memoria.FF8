using System.Diagnostics;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class FrameCostSummaryTests
{
    [Fact]
    public async Task PublishesBoundedRankingsAndKeepsTimingPhasesSeparate()
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("memoria-frame-cost-");
        try
        {
            string path = Path.Combine(directory.FullName, "summary.json");
            var summary = new FrameCostSummary(path);
            summary.Presented(0, default, SceneKind.Field, 0, null);
            await summary.LastPublication;

            long second = Stopwatch.Frequency;
            var drawHeavy = new DiagnosticHostFramePhases(0, 0, second * 3, 0, 0)
            {
                SceneRender = second * 2
            };
            var updateHeavy = new DiagnosticHostFramePhases(second * 2, 0, 0, 0, 0)
            {
                SceneUpdate = second
            };
            var baseline = new DiagnosticHostFramePhases(second, second / 2, second, second / 4, 0)
            {
                SceneUpdate = second / 2,
                SceneRender = second / 4,
                Native = new(3, second / 4, 0, 0, 0, 0, 0, 0, 0, 0, 0)
            };
            updateHeavy = updateHeavy with
            {
                BattlePresentationUpdate = second / 2,
                AutoPlayCaptureState = second / 4,
                AutoPlayFreezeManifest = second / 2,
                AutoPlayApplyPreparedRun = second,
                AutoPlayAdvance = second,
                FieldAllocation = second / 2,
                WorldDeparturePreparation = second / 4,
                WorldArrivalPreparation = second / 8,
                HostContinuations = second / 4,
                Native = new(2, 0, second / 4, 0, 0, 0, 0, 0, 0, 0, 0)
            };

            for (int field = 0; field < FrameCostSummary.ContextCapacity; field++)
            {
                summary.Presented(1, baseline, SceneKind.Field, field, null);
            }
            summary.Presented(1, drawHeavy, SceneKind.Field, 500, null);
            summary.Presented(1, updateHeavy, SceneKind.Field, 0, null);
            summary.Presented(second * 6, default, SceneKind.Field, 0, null);
            await summary.LastPublication;

            Assert.False(File.Exists(path + ".tmp"));
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            JsonElement report = document.RootElement;
            Assert.Equal(FrameCostSummary.ContextCapacity + 4, report.GetProperty("PresentedFrames").GetInt32());
            Assert.Equal(FrameCostSummary.ContextCapacity, report.GetProperty("TrackedContexts").GetInt32());
            Assert.Equal(1, report.GetProperty("UntrackedSlowFrames").GetInt32());
            Assert.Equal(FrameCostSummary.ContextCapacity + 2, report.GetProperty("SlowFrames").GetInt32());
            Assert.Equal(750, report.GetProperty("MaximumForegroundAutoPlayCaptureMilliseconds").GetDouble());
            JsonElement updates = report.GetProperty("Updates");
            JsonElement draws = report.GetProperty("Draws");
            Assert.Equal(FrameCostSummary.RankingCapacity, updates.GetArrayLength());
            Assert.Equal(FrameCostSummary.RankingCapacity, draws.GetArrayLength());
            Assert.Equal(2000, updates[0].GetProperty("UpdateMilliseconds").GetDouble());
            Assert.Equal(1000, updates[0].GetProperty("SceneUpdateMilliseconds").GetDouble());
            Assert.Equal(250, updates[0].GetProperty("AutoPlayCaptureStateMilliseconds").GetDouble());
            Assert.Equal(500, updates[0].GetProperty("AutoPlayFreezeManifestMilliseconds").GetDouble());
            Assert.Equal(1000, updates[0].GetProperty("AutoPlayApplyPreparedRunMilliseconds").GetDouble());
            Assert.Equal(1000, updates[0].GetProperty("AutoPlayAdvanceMilliseconds").GetDouble());
            Assert.Equal(500, updates[0].GetProperty("FieldAllocationMilliseconds").GetDouble());
            Assert.Equal(250, updates[0].GetProperty("WorldDeparturePreparationMilliseconds").GetDouble());
            Assert.Equal(125, updates[0].GetProperty("WorldArrivalPreparationMilliseconds").GetDouble());
            Assert.Equal(250, updates[0].GetProperty("HostContinuationsMilliseconds").GetDouble());
            Assert.Equal(3000, draws[0].GetProperty("DrawMilliseconds").GetDouble());
            Assert.Equal(2000, draws[0].GetProperty("SceneRenderMilliseconds").GetDouble());
            Assert.Equal(500, draws[0].GetProperty("Field").GetInt32());
            JsonElement busiestContext = report.GetProperty("Contexts")[0];
            Assert.Equal(2, busiestContext.GetProperty("SlowFrames").GetInt32());
            Assert.Equal(4000, busiestContext.GetProperty("SlowUpdateDrawTotalMilliseconds").GetDouble());
            Assert.Equal(3000, busiestContext.GetProperty("SlowUpdateMilliseconds").GetDouble());
            Assert.Equal(1000, busiestContext.GetProperty("SlowDrawMilliseconds").GetDouble());
            Assert.Equal(1500, busiestContext.GetProperty("SlowSceneUpdateMilliseconds").GetDouble());
            Assert.Equal(250, busiestContext.GetProperty("SlowSceneRenderMilliseconds").GetDouble());
            Assert.Equal(1000, busiestContext.GetProperty("SlowBattlePresentationUpdateMilliseconds").GetDouble());
            Assert.Equal(250, busiestContext.GetProperty("SlowBattleSceneRenderMilliseconds").GetDouble());
            Assert.Equal(5, busiestContext.GetProperty("SlowNativeCallbacks").GetInt32());
            Assert.Equal(500, busiestContext.GetProperty("SlowNativeCoveredMilliseconds").GetDouble());
            Assert.Equal(250, busiestContext.GetProperty("SlowNativeMilliseconds").GetProperty("RequestsAndEffects").GetDouble());
            double gcPause = report.GetProperty("ProcessGcPauseSincePreviousSampleMilliseconds").GetDouble();
            Assert.InRange(gcPause, 0, report.GetProperty("ProcessGcPauseTotalMilliseconds").GetDouble());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
