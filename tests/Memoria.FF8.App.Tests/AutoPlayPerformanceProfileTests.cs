using System.Text.Json;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayPerformanceProfileTests
{
    [Fact]
    public void TerminalProfileAggregatesAndPublishesOnlyOnceWithinOwnerBudget()
    {
        string owner = TestResources.ArtifactFile(nameof(TerminalProfileAggregatesAndPublishesOnlyOnceWithinOwnerBudget));
        Directory.CreateDirectory(owner);
        string path = Path.Combine(owner, "profile.json");
        AutoPlayPerformanceProfile profile = new(path);
        using (profile.Measure("Work"))
        {
            profile.Count("Work");
        }
        CaptureWriteBudget? budget = null;
        profile.WriteTerminalReport(directory => budget = new(AutoPlayController.LimitFailureCaptureBytes(directory, 4096, owner, "4096", allowOwnerDirectory: true)));

        byte[] first = File.ReadAllBytes(path);
        Assert.Equal(4096 - first.LongLength, budget!.Remaining);
        using JsonDocument document = JsonDocument.Parse(first);
        JsonElement root = document.RootElement;
        Assert.True(root.GetProperty("MetricsAreInclusiveAndMayOverlap").GetBoolean());
        Assert.Equal(2, root.GetProperty("Metrics").GetProperty("Work").GetProperty("Calls").GetInt64());
        profile.Count("Work");
        profile.WriteTerminalReport(_ => throw new InvalidOperationException("A terminal publication already occurred."));
        Assert.Equal(first, File.ReadAllBytes(path));
        Assert.Single(Directory.EnumerateFiles(owner));
    }

    [Fact]
    public void DisabledProfileDoesNotRequestBudget()
    {
        AutoPlayPerformanceProfile profile = new(null);
        using AutoPlayPerformanceProfile.Scope scope = profile.Measure("Disabled");
        profile.WriteTerminalReport(_ => throw new InvalidOperationException("Profiling is disabled."));
    }

    [Fact]
    public void RejectedProfilePreservesExistingFilesAndLeavesNoStaging()
    {
        string owner = TestResources.ArtifactFile(nameof(RejectedProfilePreservesExistingFilesAndLeavesNoStaging));
        Directory.CreateDirectory(owner);
        string path = Path.Combine(owner, "profile.json");
        AutoPlayPerformanceProfile profile = new(path);
        Assert.Throws<IOException>(() => profile.WriteTerminalReport(_ => new(1)));
        Assert.Empty(Directory.EnumerateFiles(owner));
        profile.WriteTerminalReport(_ => throw new InvalidOperationException("Evading a failed terminal publication is not allowed."));

        File.WriteAllText(path, "already present");
        AutoPlayPerformanceProfile other = new(path);
        Assert.Throws<IOException>(() => other.WriteTerminalReport(_ => new(4096)));
        Assert.Equal("already present", File.ReadAllText(path));
        Assert.Single(Directory.EnumerateFiles(owner));
    }
}
