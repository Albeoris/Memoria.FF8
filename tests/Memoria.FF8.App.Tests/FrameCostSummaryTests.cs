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

            for (int field = 0; field < FrameCostSummary.ContextCapacity; field++)
            {
                summary.Presented(1, new DiagnosticHostFramePhases(second, 0, second, 0, 0), SceneKind.Field, field, null);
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
            JsonElement updates = report.GetProperty("Updates");
            JsonElement draws = report.GetProperty("Draws");
            Assert.Equal(FrameCostSummary.RankingCapacity, updates.GetArrayLength());
            Assert.Equal(FrameCostSummary.RankingCapacity, draws.GetArrayLength());
            Assert.Equal(2000, updates[0].GetProperty("UpdateMilliseconds").GetDouble());
            Assert.Equal(1000, updates[0].GetProperty("SceneUpdateMilliseconds").GetDouble());
            Assert.Equal(3000, draws[0].GetProperty("DrawMilliseconds").GetDouble());
            Assert.Equal(2000, draws[0].GetProperty("SceneRenderMilliseconds").GetDouble());
            Assert.Equal(500, draws[0].GetProperty("Field").GetInt32());
            JsonElement busiestContext = report.GetProperty("Contexts")[0];
            Assert.Equal(2, busiestContext.GetProperty("SlowFrames").GetInt32());
            Assert.Equal(4000, busiestContext.GetProperty("SlowUpdateDrawTotalMilliseconds").GetDouble());
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
