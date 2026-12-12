using System.Text.Json;
using Memoria.FF8.Events;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayChoiceCheckpointLifetimeTests
{
    private static readonly ScriptedInputQuery Query = new(2, 3, 4, "KEYON", 3);

    [Theory]
    [InlineData("closed", true)]
    [InlineData("restored-retired-frame", true)]
    [InlineData("exploratory", false)]
    [InlineData("open", false)]
    [InlineData("open-history", false)]
    [InlineData("active-option", false)]
    [InlineData("scene", false)]
    [InlineData("selected", false)]
    [InlineData("participant-resume", false)]
    [InlineData("policy-scope", false)]
    [InlineData("policy-checkpoint", false)]
    [InlineData("policy-deferred", false)]
    [InlineData("unknown-query", false)]
    [InlineData("wrong-query", false)]
    [InlineData("wrong-context", false)]
    [InlineData("wrong-checkpoint", false)]
    [InlineData("unsampled", false)]
    [InlineData("native-loss", false)]
    [InlineData("dialogue", false)]
    public void ReleasesOnlyClosedUnreachableForwardCheckpointOwnersWithoutFinishingCoverage(string scenario, bool released)
    {
        var (state, choice, frame) = Closed();
        switch (scenario)
        {
            case "restored-retired-frame":
                frame.Checkpoint = string.Empty;
                frame.Context.BeforeCheckpoint = null;
                state.InputSearch!.SnapshotsRetired = true;
                break;
            case "exploratory":
                state.ForwardOnlyDialogue = false;
                break;
            case "open":
                state.InputSearch!.Closed = false;
                break;
            case "open-history":
                state.InputSearchHistory.Add(new());
                break;
            case "active-option":
                choice.ActiveOption = 0;
                break;
            case "scene":
                state.SceneChoices.Add(choice.Key);
                break;
            case "selected":
                state.ActiveSelections = [new(choice.Key, 0)];
                break;
            case "participant-resume":
                state.ParticipantPolicyResumeChoice = choice.Key;
                break;
            case "policy-scope":
                choice.PolicyScope = "actual-policy";
                break;
            case "policy-checkpoint":
                choice.PolicyCheckpoints.Add("scope", new(null, false, null, null));
                break;
            case "policy-deferred":
                choice.PolicyDeferredOptions.Add(1);
                break;
            case "unknown-query":
                frame.Input = frame.Input! with { ObservedQueriesProven = false };
                break;
            case "wrong-query":
                frame.Trials[0].SampledQuery = Query with { ObjectId = 9 };
                break;
            case "wrong-context":
                choice.BeforeContext!.Story = 99;
                break;
            case "wrong-checkpoint":
                choice.BeforeCheckpoint = "unrelated.json";
                break;
            case "unsampled":
                frame.Trials[0].Sampled = false;
                break;
            case "native-loss":
                frame.Trials[0].Outcome = AutoPlayInputTrialOutcome.NativeLoss;
                break;
            case "dialogue":
                choice.Key = "100:10:2:3:4";
                break;
        }
        string trials = JsonSerializer.Serialize(frame.Trials);
        int[] completed = choice.CompletedOptions.ToArray();
        string input = JsonSerializer.Serialize(state.ScriptedChoiceInputs);

        int count = AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state);

        Assert.Equal(released ? 1 : 0, count);
        Assert.Equal(released ? null : scenario == "wrong-checkpoint" ? "unrelated.json" : "old.json", choice.BeforeCheckpoint);
        Assert.Equal(released ? null : "returned.json", choice.ContinuationCheckpoint);
        Assert.False(choice.Finished);
        Assert.Equal(completed, choice.CompletedOptions);
        Assert.Equal(trials, JsonSerializer.Serialize(frame.Trials));
        Assert.Equal(input, JsonSerializer.Serialize(state.ScriptedChoiceInputs));
        Assert.Equal(0, AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state));
    }

    [Fact]
    public void ANewSameKeyOccurrenceOwnsItsNewPreparedCheckpointAndOpenLossAlternatives()
    {
        var (state, choice, old) = Closed();
        Assert.Equal(1, AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state));
        AutoPlayInputSearchFrame current = Frame("new");
        current.Context.Story = 20;
        state.ActiveField = 100;
        state.ActiveStory = 20;
        state.ActiveBeforeCheckpoint = "new-event.json";
        var search = new AutoPlayInputSearch { Frames = [current], ActiveFrameId = current.Id };
        state.InputSearchHistory.Add(state.InputSearch!);
        state.InputSearch = search;
        AutoPlayPlanner planner = new(state.Coverage);

        AutoPlayController.RegisterInputSearchChoiceCheckpoint(state, planner, current);

        Assert.Equal("new.json", choice.BeforeCheckpoint);
        Assert.Equal("new-event.json", choice.BeforeContext!.BeforeCheckpoint);
        Assert.Equal(20, choice.BeforeContext.Story);
        Assert.Equal(new[] { 0, 0 }, choice.CompletedOptions);
        Assert.False(choice.Finished);
        current.Trials.Add(new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query, Outcome = AutoPlayInputTrialOutcome.NativeLoss });
        current.ActiveTrial = 0;
        Assert.Equal(0, AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state));
        Assert.Same(current, AutoPlayController.SelectInputSearchRecoveryFrame(search, current));
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(current, includeNeutral: false));
        Assert.Equal("new.json", current.Checkpoint);
        Assert.Equal("old.json", old.Checkpoint);
    }

    [Fact]
    public void CaptureMaintenanceRetiresOldSaveReferencesWithoutChangingItsInputLedger()
    {
        var (state, choice, frame) = Closed();
        string original = JsonSerializer.Serialize(state, AutoPlayController.JsonOptions);
        AutoPlayRunState restored = JsonSerializer.Deserialize<AutoPlayRunState>(original, AutoPlayController.JsonOptions)!;
        AutoPlayController.RetireClosedSearchSnapshots(restored);
        AutoPlayChoiceCoverage current = Assert.Single(restored.Coverage.Choices);
        Assert.Null(current.BeforeCheckpoint);
        Assert.Null(current.ContinuationCheckpoint);
        Assert.Null(current.BeforeContext!.BeforeCheckpoint);
        Assert.False(current.Finished);
        Assert.Equal(choice.CompletedOptions, current.CompletedOptions);
        Assert.Equal(frame.Trials.Select(trial => trial.Outcome), restored.InputSearch!.Frames.Single().Trials.Select(trial => trial.Outcome));
        Assert.DoesNotContain("old.json", AutoPlayController.CaptureDependencies(restored));
        Assert.Contains("old.json", AutoPlayController.CaptureDependencies(state));
    }

    [Fact]
    public void ReleasingOneChoiceDoesNotMutateASharedHistoricalOrPolicyContext()
    {
        var (state, choice, _) = Closed();
        AutoPlayInputSearchContext original = choice.BeforeContext!;
        original.SceneChoices.Add("historical-owner");
        state.InputSearch!.Frames.Single().Context.SceneChoices.Add("historical-owner");
        AutoPlayChoiceCoverage policy = new() { Key = "another-policy-choice" };
        policy.PolicyCheckpoints.Add("scope", new(null, false, null, null, original));
        state.Coverage.Choices.Add(policy);

        Assert.Equal(1, AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state));

        Assert.NotSame(original, choice.BeforeContext);
        Assert.Equal("event.json", original.BeforeCheckpoint);
        Assert.Same(original, policy.PolicyCheckpoints["scope"].BeforeContext);
        Assert.Equal(new[] { "historical-owner" }, choice.BeforeContext!.SceneChoices);
        Assert.NotSame(original.SceneChoices, choice.BeforeContext.SceneChoices);
    }

    [Fact]
    public void OrdinaryExploratoryReplayStillSelectsItsSavedUntriedAlternative()
    {
        var (state, choice, _) = Closed();
        state.ForwardOnlyDialogue = false;
        AutoPlayPlanner planner = new(state.Coverage);
        AutoPlayChoiceStep before = planner.PlanChoice(choice.Key);

        Assert.Equal(0, AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state));

        Assert.Equal(before, planner.PlanChoice(choice.Key));
        Assert.Equal("old.json", choice.BeforeCheckpoint);
        Assert.Equal("returned.json", choice.ContinuationCheckpoint);
    }

    [Fact]
    public void SelectedClosedForwardRunReleasesSnapshotsWhilePreservingEveryRecordedChoiceAndTrial()
    {
        string manifest = TestResources.FixturePath("App.Tests.AutoPlayChoiceCheckpointLifetimeTests.ClosedForwardRun");
        var (_, json) = AutoPlayCampaignStore.ReadManifest(manifest);
        AutoPlayRunState state = JsonSerializer.Deserialize<AutoPlayRunState>(json, AutoPlayController.JsonOptions)!;
        Assert.True(state.ForwardOnlyDialogue);
        string trials = JsonSerializer.Serialize(new { state.InputSearch, state.InputSearchHistory }, AutoPlayController.JsonOptions);
        string knowledge = JsonSerializer.Serialize(state.ScriptedChoiceInputs, AutoPlayController.JsonOptions);
        var choices = state.Coverage.Choices.Select(choice => new { choice.Key, choice.Finished, Completed = choice.CompletedOptions.ToArray(), choice.ActiveOption }).ToArray();
        string? snapshot = state.Snapshot;
        string? checksum = state.SnapshotIndexSha256;
        int dependencies = AutoPlayController.CaptureDependencies(state).Count();

        int retired = AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state);

        Assert.True(retired > 0);
        Assert.True(AutoPlayController.CaptureDependencies(state).Count() < dependencies);
        Assert.Equal(snapshot, state.Snapshot);
        Assert.Equal(checksum, state.SnapshotIndexSha256);
        Assert.Equal(trials, JsonSerializer.Serialize(new { state.InputSearch, state.InputSearchHistory }, AutoPlayController.JsonOptions));
        Assert.Equal(knowledge, JsonSerializer.Serialize(state.ScriptedChoiceInputs, AutoPlayController.JsonOptions));
        for (int index = 0; index < choices.Length; index++)
        {
            Assert.Equal(choices[index].Key, state.Coverage.Choices[index].Key);
            Assert.Equal(choices[index].Finished, state.Coverage.Choices[index].Finished);
            Assert.Equal(choices[index].Completed, state.Coverage.Choices[index].CompletedOptions);
            Assert.Equal(choices[index].ActiveOption, state.Coverage.Choices[index].ActiveOption);
        }
        Assert.Equal(0, AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state));
        TestContext.Current.SendDiagnosticMessage($"Closed forward run: released {retired} checkpoint owners; {dependencies} -> {AutoPlayController.CaptureDependencies(state).Count()} dependencies; main native index unchanged.");
    }

    internal static (AutoPlayRunState State, AutoPlayChoiceCoverage Choice, AutoPlayInputSearchFrame Frame) Closed()
    {
        AutoPlayInputSearchFrame frame = Frame("old");
        frame.Context.Story = 10;
        frame.Trials.Add(new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query, Outcome = AutoPlayInputTrialOutcome.ControlReturn });
        AutoPlayChoiceCoverage choice = new()
        {
            Key = frame.Key,
            OptionCount = 2,
            BeforeCheckpoint = "old.json",
            ContinuationCheckpoint = "returned.json",
            InputCheckpointPrepared = true,
            CompletedOptions = [0, 0],
            BeforeContext = new() { Field = 100, Story = 10, BeforeCheckpoint = "event.json" }
        };
        AutoPlayRunState state = new() { ForwardOnlyDialogue = true, InputSearch = new() { Closed = true, Frames = [frame], ActiveFrameId = frame.Id } };
        state.Coverage.Choices.Add(choice);
        state.InputSearchChoiceKeys.Add(choice.Key);
        state.ScriptedChoiceInputs.Add(choice.Key, frame.Input!);
        return (state, choice, frame);
    }

    private static AutoPlayInputSearchFrame Frame(string name)
    {
        return new()
        {
            Id = name,
            Key = "input:100:observed",
            FieldId = 100,
            Checkpoint = name + ".json",
            Prepared = true,
            Input = new("observed", [1, 2], [Query]) { ObservedQueriesProven = true },
            Options = [0, 1, 2],
            Context = new() { Field = 100, BeforeCheckpoint = "event.json" }
        };
    }
}
