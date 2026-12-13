using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayInputSearchTests
{
    private static readonly ScriptedInputQuery Query = new(2, 3, 4, "KEYSCAN2", 3);

    [Fact]
    public void ASpontaneousReturnPreservesOlderOptionReceiptsAndDiscardsOnlyTheUnsampledTail()
    {
        AutoPlayInputSearchFrame previous = Frame("previous");
        AutoPlayInputSearchFrame pending = Frame("pending");
        previous.Key = "sampled";
        pending.Key = "unconsumed";
        previous.Trials.Add(new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query, ChildId = pending.Id, Outcome = AutoPlayInputTrialOutcome.ReachedNewBoundary });
        previous.ActiveTrial = 0;
        pending.ParentId = previous.Id;
        pending.ParentTrial = 0;
        pending.Trials.Add(new() { Selection = 1, Mask = 2 });
        pending.ActiveTrial = 0;
        pending.BeforeSelections = [new(previous.Key, 0)];
        var search = new AutoPlayInputSearch { Frames = [previous, pending], ActiveFrameId = pending.Id, TrialCount = 2 };
        var state = new AutoPlayRunState { InputSearch = search, ActiveSelections = [new(previous.Key, 0), new(pending.Key, 1)] };
        state.Coverage.Choices.Add(new() { Key = previous.Key, OptionCount = 2 });
        state.Coverage.Choices.Add(new() { Key = pending.Key, OptionCount = 2, CompletedOptions = [0] });

        Assert.Same(pending.Trials[0], AutoPlayController.DiscardUnsampledInputSelectionAtControlReturn(state));
        AutoPlayController.CompleteInputSearchAtControlReturn(state);

        Assert.True(search.Closed);
        Assert.Equal(AutoPlayInputTrialOutcome.ControlReturn, previous.Trials[0].Outcome);
        Assert.Equal(AutoPlayInputTrialOutcome.ControlReturnWithoutInput, pending.Trials[0].Outcome);
        Assert.False(pending.Trials[0].Sampled);
        Assert.Equal(pending.BeforeSelections, state.ActiveSelections);
        Assert.Equal(previous.Key, Assert.Single(state.SceneChoices));
        Assert.Null(state.Coverage.Choices[1].ActiveOption);
        Assert.Equal(0, Assert.Single(state.Coverage.Choices[1].CompletedOptions));
    }

    [Theory]
    [InlineData("prefix")]
    [InlineData("trailing")]
    [InlineData("mask")]
    [InlineData("query")]
    public void AnInconsistentPendingInputCannotBeReclassifiedAsASpontaneousReturn(string mismatch)
    {
        AutoPlayInputSearchFrame pending = Frame("pending");
        var trial = new AutoPlayInputSearchTrial { Selection = 0, Mask = mismatch == "mask" ? 2 : 1, SampledQuery = mismatch == "query" ? Query : null };
        pending.Trials.Add(trial);
        pending.ActiveTrial = 0;
        pending.BeforeSelections = [new("executed", 0)];
        var search = new AutoPlayInputSearch { Frames = [pending], ActiveFrameId = pending.Id, TrialCount = 1 };
        var state = new AutoPlayRunState { InputSearch = search, ActiveSelections = [new("executed", mismatch == "prefix" ? 1 : 0), new(pending.Key, mismatch == "trailing" ? 1 : 0)] };

        Assert.Throws<InvalidDataException>(() => AutoPlayController.CompleteInputSearchAtControlReturn(state));
        Assert.False(search.Closed);
        Assert.Equal(AutoPlayInputTrialOutcome.Pending, trial.Outcome);
        Assert.Equal(2, state.ActiveSelections.Count);
    }

    [Fact]
    public void SelectedNativeControlReturnClosesItsUnsampledTrialInPlace()
    {
        string manifest = TestResources.FixturePath("App.Tests.AutoPlayInputSearchTests.UnconsumedControlReturn");
        AutoPlayRunState state = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        AutoPlayInputSearch search = Assert.IsType<AutoPlayInputSearch>(state.InputSearch);
        AutoPlayController.ValidateInputSearchLedger(search);
        AutoPlayInputSearchFrame frame = Assert.Single(search.Frames, candidate => candidate.Id == search.ActiveFrameId);
        AutoPlayInputSearchTrial trial = frame.Trials[frame.ActiveTrial!.Value];
        string directory = Path.GetDirectoryName(manifest)!;
        AutoPlayController.ValidateImportedInputSearchCheckpoint(frame, directory);
        ControlReturnProjection snapshot = GameSession.ReadSnapshotProjection<ControlReturnProjection>(Path.Combine(directory, state.Snapshot!));
        Assert.True(snapshot.EventState.UserControlEnabled);
        Assert.False(snapshot.EventState.TransitionRequested);
        Assert.Equal(0, snapshot.FieldButtonInput.PhysicalHeld);
        Assert.Equal(0, snapshot.FieldButtonInput.PendingPulse);
        AutoPlayChoiceCoverage choice = state.Coverage.Choices.Single(candidate => candidate.Key == frame.Key);
        int[] previousOptions = choice.CompletedOptions.ToArray();

        AutoPlayController.CompleteInputSearchAtControlReturn(state);

        Assert.True(search.Closed);
        Assert.Equal(AutoPlayInputTrialOutcome.ControlReturnWithoutInput, trial.Outcome);
        Assert.False(trial.Sampled);
        Assert.Null(trial.SampledQuery);
        Assert.Equal(previousOptions, choice.CompletedOptions);
        Assert.DoesNotContain(frame.Key, state.SceneChoices);
        Assert.Equal(frame.BeforeSelections, state.ActiveSelections);
        AutoPlayController.RetireClosedSearchSnapshots(state);
        AutoPlayController.ValidateInputSearchLedger(search);
        Assert.Empty(frame.Checkpoint);
    }

    private sealed record ControlReturnProjection(NativeFieldButtonInput FieldButtonInput, NativeControlReturnProjection EventState);
    private sealed record NativeControlReturnProjection(bool UserControlEnabled, bool TransitionRequested);

    [Theory]
    [InlineData("complete", true)]
    [InlineData("exploratory", false)]
    [InlineData("open", false)]
    [InlineData("active", false)]
    [InlineData("incomplete", false)]
    [InlineData("different-guard", false)]
    [InlineData("different-actor", false)]
    [InlineData("different-mask", false)]
    [InlineData("different-outcome", false)]
    public void ForwardChoiceRetiresOnlyAfterItsObservedInputDomainReturnedControl(string scenario, bool retired)
    {
        AutoPlayInputSearchFrame frame = Frame("root");
        frame.FieldId = 100;
        frame.Context.Conditions = "same-guard";
        frame.Trials.Add(new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query, Outcome = AutoPlayInputTrialOutcome.ControlReturn });
        frame.Trials.Add(new() { Selection = 1, Mask = 2, Sampled = true, SampledQuery = scenario == "different-actor" ? new(5, 3, 4, "KEYSCAN2", 3) : Query,
            Outcome = scenario == "different-outcome" ? AutoPlayInputTrialOutcome.Pending : AutoPlayInputTrialOutcome.ControlReturn });
        var search = new AutoPlayInputSearch { Closed = scenario != "open", Frames = [frame] };
        var state = new AutoPlayRunState { ForwardOnlyDialogue = scenario != "exploratory", InputSearch = search };
        state.InputSearchChoiceKeys.Add(frame.Key);
        state.ScriptedChoiceInputs.Add(frame.Key, scenario == "different-mask" ? new("observed", [1, 3], [Query]) { ObservedQueriesProven = true } : frame.Input!);
        state.Coverage.Choices.Add(new()
        {
            Key = frame.Key,
            OptionCount = 2,
            CompletedOptions = scenario == "incomplete" ? [0] : [0, 1],
            ActiveOption = scenario == "active" ? 1 : null,
            InputCheckpointPrepared = true,
            BeforeCheckpoint = "before.json",
            ContinuationCheckpoint = "continuation.json",
            BeforeContext = new() { Conditions = scenario == "different-guard" ? "other-guard" : "same-guard", BeforeCheckpoint = "context.json" }
        });

        AutoPlayController.RetireExhaustedForwardInputChoices(state, [search]);

        var choice = Assert.Single(state.Coverage.Choices);
        Assert.Equal(retired, choice.Finished);
        Assert.Equal(retired ? null : "before.json", choice.BeforeCheckpoint);
        Assert.Equal(retired ? null : "continuation.json", choice.ContinuationCheckpoint);
        Assert.Equal(retired ? null : "context.json", choice.BeforeContext?.BeforeCheckpoint);
        Assert.Equal(scenario == "incomplete" ? new[] { 0 } : new[] { 0, 1 }, choice.CompletedOptions);
        Assert.Equal(2, frame.Trials.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfirmedLossDefersNeutralPromptUntilAncestorPhysicalAlternativesAreExhausted(bool terminalPrompt)
    {
        AutoPlayInputSearchFrame parent = Frame("parent");
        AutoPlayInputSearchFrame lossPrompt = Frame("loss-prompt");
        ScriptedInputQuery confirm = new(0, 1, 125, "KEYON", 64);
        lossPrompt.FieldId = 75;
        lossPrompt.ProgramHash = terminalPrompt ? "6769F7A3978B627EF772CD7825C161AAD0846F21EF16727234633D282F1EA6F5" : new string('a', 64);
        lossPrompt.Key = "input:75:confirm";
        lossPrompt.Input = new("confirm", [64], [confirm]) { ObservedQueriesProven = true };
        lossPrompt.IncludeNeutralInput = true;
        lossPrompt.ParentId = parent.Id;
        lossPrompt.ParentTrial = 0;
        parent.Trials.Add(new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query, Outcome = AutoPlayInputTrialOutcome.ReachedNewBoundary, ChildId = lossPrompt.Id });
        lossPrompt.Trials.Add(new()
        {
            Selection = 0,
            Mask = 64,
            Sampled = true,
            SampledQuery = confirm,
            Outcome = AutoPlayInputTrialOutcome.NativeLoss,
            Loss = new(1, 75, lossPrompt.ProgramHash, NativeFieldRuntimeProfile.FF8EnExecutableHash, 0, 1, 137, 386, 4)
        });
        AutoPlayInputSearch search = new() { Frames = [parent, lossPrompt], TrialCount = 2, ActiveFrameId = lossPrompt.Id };
        AutoPlayController.RecordInputSearchKnowledge(search, parent, parent.Trials[0]);
        AutoPlayController.RecordInputSearchKnowledge(search, lossPrompt, lossPrompt.Trials[0]);
        AutoPlayController.ValidateInputSearchLedger(search);

        Assert.Same(parent, AutoPlayController.SelectInputSearchRecoveryFrame(search, lossPrompt));
        Assert.Equal(terminalPrompt, lossPrompt.Exhausted);
        Assert.Equal(terminalPrompt ? null : (int?)1, AutoPlayController.NextInputSearchSelection(lossPrompt));
        Assert.Null(AutoPlayController.NextInputSearchSelection(lossPrompt, includeNeutral: false));
        Assert.Single(lossPrompt.Trials);

        AutoPlayInputSearch cold = JsonSerializer.Deserialize<AutoPlayInputSearch>(JsonSerializer.Serialize(search, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        AutoPlayInputSearchFrame coldParent = cold.Frames[0];
        AutoPlayInputSearchFrame coldPrompt = cold.Frames[1];
        coldParent.Trials.Add(new() { Selection = 1, Mask = 2 });
        cold.TrialCount++;
        AutoPlayController.ValidateInputSearchLedger(cold);

        Assert.Same(terminalPrompt ? null : coldPrompt, AutoPlayController.SelectInputSearchRecoveryFrame(cold, coldPrompt));
        Assert.True(coldParent.Exhausted);
        Assert.Equal(terminalPrompt, coldPrompt.Exhausted);
        Assert.Equal(terminalPrompt ? null : (int?)1, AutoPlayController.NextInputSearchSelection(coldPrompt));
        Assert.Equal(AutoPlayInputTrialOutcome.NativeLoss, Assert.Single(coldPrompt.Trials).Outcome);
        Assert.Equal(2, cold.DistinctSampledPhysicalEdges);
        AutoPlayController.ValidateInputSearchLedger(cold);
    }

    [Fact]
    public void ExplicitNeutralAlternativeFollowsPhysicalAlternativesWithoutChangingTheirDomainOrProgress()
    {
        AutoPlayInputSearchFrame frame = Frame("neutral");
        frame.IncludeNeutralInput = true;
        frame.Options.Add(frame.Input!.Masks.Count);
        frame.FieldId = 100;
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(frame));
        AutoPlayInputSearchTrial trial = new()
        {
            Selection = 2,
            Mask = 0,
            NeutralReceipt = new(Query, new(3, 0, 0, 43, 100, 0, 0, 0, 0)),
            Outcome = AutoPlayInputTrialOutcome.ControlReturn
        };
        frame.Trials.Add(trial);
        AutoPlayInputSearch search = new() { Frames = [frame], TrialCount = 1 };
        AutoPlayController.ValidateInputSearchLedger(search);
        Assert.True(AutoPlayController.HasNeutralInputSearchReceipt(frame, trial));
        Assert.False(AutoPlayController.RecordInputSearchKnowledge(search, frame, trial));
        Assert.Equal(0, search.DistinctSampledPhysicalEdges);
        Assert.Equal(new[] { 1, 2 }, frame.Input.Masks);
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(frame));

        AutoPlayInputSearch cold = JsonSerializer.Deserialize<AutoPlayInputSearch>(JsonSerializer.Serialize(search, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        AutoPlayController.ValidateInputSearchLedger(cold);
        Assert.True(AutoPlayController.HasNeutralInputSearchReceipt(cold.Frames[0], cold.Frames[0].Trials[0]));
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(cold.Frames[0]));
        cold.Frames[0].Trials.RemoveAt(0);
        cold.Frames[0].Trials.Add(new() { Selection = 0, Mask = 1 });
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(cold.Frames[0]));
        cold.Frames[0].Trials.Add(new() { Selection = 1, Mask = 2 });
        Assert.Equal(2, AutoPlayController.NextInputSearchSelection(cold.Frames[0]));
    }

    [Fact]
    public void ExplicitGlobalPhysicalSelectionTakesPrecedenceOverNeutral()
    {
        AutoPlayInputSearchFrame frame = Frame("neutral");
        frame.IncludeNeutralInput = true;
        frame.Options.Add(frame.Input!.Masks.Count);
        frame.PreferredSelection = 1;
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(frame));
        frame.PreferredSelection = 2;
        Assert.Throws<InvalidDataException>(() => AutoPlayController.NextInputSearchSelection(frame));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("physical")]
    [InlineData("field")]
    [InlineData("query")]
    [InlineData("positive-credit")]
    [InlineData("legacy")]
    public void NeutralReturnCannotBeForgedFromMissingNonzeroOrUnownedSamples(string invalid)
    {
        AutoPlayInputSearchFrame frame = Frame("neutral");
        frame.IncludeNeutralInput = invalid != "legacy";
        frame.Options.Add(frame.Input!.Masks.Count);
        frame.FieldId = 100;
        AutoPlayInputSearchTrial trial = new()
        {
            Selection = 2,
            Mask = 0,
            NeutralReceipt = new(Query, new(3, 0, 0, 43, 100, 0, 0, 0, 0)),
            Outcome = AutoPlayInputTrialOutcome.ControlReturn
        };
        trial.NeutralReceipt = invalid switch
        {
            "missing" => null,
            "physical" => trial.NeutralReceipt with { Buttons = trial.NeutralReceipt.Buttons with { PhysicalHeld = 1 } },
            "field" => trial.NeutralReceipt with { Buttons = trial.NeutralReceipt.Buttons with { SampledFieldId = 101 } },
            "query" => trial.NeutralReceipt with { Query = Query with { Operation = 99 } },
            _ => trial.NeutralReceipt
        };
        trial.Sampled = invalid == "positive-credit";
        frame.Trials.Add(trial);
        AutoPlayInputSearch search = new() { Frames = [frame], TrialCount = 1 };

        Assert.False(AutoPlayController.HasNeutralInputSearchReceipt(frame, trial));
        Assert.Throws<InvalidDataException>(() => AutoPlayController.ValidateInputSearchLedger(search));
    }

    [Fact]
    public void PlannedGlobalReplayStartsWithItsActualAlternativeAndColdPreservesTheDomain()
    {
        AutoPlayInputSearchFrame frame = Frame("root");
        frame.PreferredSelection = 1;
        AutoPlayInputSearch search = new() { Frames = [frame], ActiveFrameId = frame.Id };

        AutoPlayController.ValidateInputSearchLedger(search);
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(frame));
        AutoPlayInputSearch cold = JsonSerializer.Deserialize<AutoPlayInputSearch>(JsonSerializer.Serialize(search, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        AutoPlayController.ValidateInputSearchLedger(cold);
        AutoPlayInputSearchFrame restored = Assert.Single(cold.Frames);
        Assert.Equal(new[] { 0, 1 }, restored.Options);
        Assert.Equal(new[] { 1, 2 }, restored.Input!.Masks);
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(restored));
        restored.Trials.Add(new() { Selection = 1, Mask = 2 });
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(restored));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void PlannedReplayCannotInventAnAlternativeOutsideTheOriginalDomain(int preferred)
    {
        AutoPlayInputSearchFrame frame = Frame("root");
        frame.PreferredSelection = preferred;
        AutoPlayInputSearch search = new() { Frames = [frame], ActiveFrameId = frame.Id };

        Assert.Throws<InvalidDataException>(() => AutoPlayController.ValidateInputSearchLedger(search));
        Assert.Throws<InvalidDataException>(() => AutoPlayController.NextInputSearchSelection(frame));
    }

    [Fact]
    public void RepeatedInputOccurrenceGivesNeutralATurnAndThenReturnsToPhysicalInput()
    {
        AutoPlayInputSearchFrame parent = Frame("previous");
        parent.FieldId = 100;
        parent.IncludeNeutralInput = true;
        parent.Options.Add(2);
        parent.ActiveTrial = 0;
        parent.Trials.Add(new() { Selection = 1, Mask = 2, Sampled = true, SampledQuery = Query });
        AutoPlayInputSearch search = new() { Frames = [parent] };
        AutoPlayInputSearchFrame next = Frame("next");
        next.IncludeNeutralInput = true;
        next.Options.Add(2);
        next.PreviousInputSelection = AutoPlayController.PreviousInputSelection(search, parent, parent.Key);
        Assert.Equal(2, AutoPlayController.NextInputSearchSelection(next));
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(next, includeNeutral: false));
        next.PreferredSelection = 1;
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(next));
        next.PreferredSelection = null;
        AutoPlayInputSearchFrame cold = JsonSerializer.Deserialize<AutoPlayInputSearchFrame>(JsonSerializer.Serialize(next, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        Assert.Equal(2, AutoPlayController.NextInputSearchSelection(cold));
        next.Trials.Add(new() { Selection = 2, Mask = 0 });
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(next));
        next.Trials.Add(new() { Selection = 0, Mask = 1 });
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(next));
        next.Trials.Add(new() { Selection = 1, Mask = 2 });
        Assert.Null(AutoPlayController.NextInputSearchSelection(next));

        parent.Trials[0] = new() { Selection = 2, Mask = 0, NeutralReceipt = new(Query, new(3, 0, 0, 43, 100, 0, 0, 0, 0)) };
        next.Trials.Clear();
        next.PreviousInputSelection = AutoPlayController.PreviousInputSelection(search, parent, parent.Key);
        Assert.Equal(2, next.PreviousInputSelection);
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(next));
        Assert.False(AutoPlayController.RecordInputSearchKnowledge(search, parent, parent.Trials[0]));
    }

    [Fact]
    public void RecordedDialogueRetainsItsExactWindowWhenLiveAnimationChanges()
    {
        DialogueState live = new(0, 3, "Actual choice", 55, 65, 3, 6, NativeWindow: new(1, 2048, 512));
        DialogueState saved = AutoPlayController.SnapshotInputSearchDialogue(live)!;
        live.NativeWindow!.Progress = 0;
        live.NativeWindow.Delta = -512;

        Assert.NotSame(live.NativeWindow, saved.NativeWindow);
        Assert.Equal(2048, saved.NativeWindow!.Progress);
        Assert.Equal(512, saved.NativeWindow.Delta);
        DialogueState cold = JsonSerializer.Deserialize<DialogueState>(JsonSerializer.Serialize(saved, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        Assert.Equal(saved, cold);
        Assert.NotEqual(live, cold);
    }

    [Fact]
    public void RepeatedPhysicalDomainRotatesActualAlternativesBeforeNeutralAndPreservesColdOrder()
    {
        AutoPlayInputSearchFrame frame = Frame("repeat");
        frame.Input = frame.Input! with { Masks = [1, 2, 4, 8] };
        frame.IncludeNeutralInput = true;
        frame.Options = [0, 1, 2, 3, 4];
        frame.BeforeSelections = [new(frame.Key, 0), new("other", 2), new(frame.Key, 2)];

        AutoPlayInputSearchFrame cold = JsonSerializer.Deserialize<AutoPlayInputSearchFrame>(JsonSerializer.Serialize(frame, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        foreach (AutoPlayInputSearchFrame candidate in new[] { frame, cold })
        {
            foreach (int expected in new[] { 3, 0, 1, 2 })
            {
                Assert.Equal(expected, AutoPlayController.NextInputSearchSelection(candidate));
                candidate.Trials.Add(new() { Selection = expected });
            }
            Assert.Equal(4, AutoPlayController.NextInputSearchSelection(candidate));
            Assert.Null(AutoPlayController.NextInputSearchSelection(candidate, includeNeutral: false));
            candidate.Trials.Add(new() { Selection = 4 });
            Assert.Null(AutoPlayController.NextInputSearchSelection(candidate));
            Assert.False(candidate.Exhausted);
        }
    }

    [Fact]
    public void RepeatedSingleMaskStillPrecedesNeutralAndExplicitReplayKeepsPriority()
    {
        AutoPlayInputSearchFrame frame = Frame("single");
        frame.Input = frame.Input! with { Masks = [1] };
        frame.IncludeNeutralInput = true;
        frame.Options = [0, 1];
        frame.BeforeSelections = [new(frame.Key, 0)];
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(frame));
        frame.Trials.Add(new() { Selection = 0 });
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(frame));

        AutoPlayInputSearchFrame replay = Frame("replay");
        replay.IncludeNeutralInput = true;
        replay.Options.Add(2);
        replay.BeforeSelections = [new(replay.Key, 0)];
        replay.PreferredSelection = 0;
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(replay));
        replay.Trials.Add(new() { Selection = 0 });
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(replay));
        replay.Trials.Add(new() { Selection = 1 });
        Assert.Equal(2, AutoPlayController.NextInputSearchSelection(replay));
    }

    [Fact]
    public void RepeatedDialogueStartsAfterItsLastActualPrefixSelectionAndRetainsEverySibling()
    {
        AutoPlayInputSearchFrame frame = new()
        {
            Key = "dialogue",
            Dialogue = new(0, 10, "Actual visible choice", 0, 0, 2, 5),
            Options = [2, 3, 4, 5],
            BeforeSelections = [new("dialogue", 2), new("other", 4), new("dialogue", 5)]
        };

        Assert.Equal(2, AutoPlayController.NextInputSearchSelection(frame));
        frame.Trials.Add(new() { Selection = 2 });
        Assert.Equal(3, AutoPlayController.NextInputSearchSelection(frame));
        frame.Trials.Add(new() { Selection = 3 });
        Assert.Equal(4, AutoPlayController.NextInputSearchSelection(frame));
        frame.Trials.Add(new() { Selection = 4 });
        Assert.Equal(5, AutoPlayController.NextInputSearchSelection(frame));
        Assert.False(frame.Exhausted);
        Assert.All(frame.Trials, trial => Assert.Equal(AutoPlayInputTrialOutcome.Pending, trial.Outcome));

        frame.BeforeSelections.Add(new("dialogue", 2));
        frame.Trials.Clear();
        Assert.Equal(3, AutoPlayController.NextInputSearchSelection(frame));
        AutoPlayInputSearchFrame cold = JsonSerializer.Deserialize<AutoPlayInputSearchFrame>(JsonSerializer.Serialize(frame, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        Assert.Equal(3, AutoPlayController.NextInputSearchSelection(cold));
    }

    [Fact]
    public void OnlyTheFirstActuallySampledDomainAndMaskPairIsNewKnowledgeAcrossOccurrences()
    {
        AutoPlayInputSearch search = new();
        AutoPlayInputSearchFrame first = Frame("first");
        AutoPlayInputSearchFrame later = Frame("later");
        AutoPlayInputSearchTrial trial = new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query };

        Assert.True(AutoPlayController.RecordInputSearchKnowledge(search, first, trial));
        Assert.False(AutoPlayController.RecordInputSearchKnowledge(search, later, trial));
        Assert.Equal(1, search.DistinctSampledPhysicalEdges);
        Assert.True(AutoPlayController.RecordInputSearchKnowledge(search, later, new() { Selection = 1, Mask = 2, Sampled = true, SampledQuery = Query }));
        Assert.Equal(2, search.DistinctSampledPhysicalEdges);
    }

    [Fact]
    public void UnsampledInputAndUnprovedQueriesDoNotCountAsNewKnowledge()
    {
        AutoPlayInputSearch search = new();
        AutoPlayInputSearchFrame frame = Frame("first");

        Assert.False(AutoPlayController.RecordInputSearchKnowledge(search, frame, new() { Selection = 0, Mask = 1 }));
        Assert.False(AutoPlayController.RecordInputSearchKnowledge(search, frame, new() { Selection = 0, Mask = 1, Sampled = true }));
        Assert.False(AutoPlayController.RecordInputSearchKnowledge(search, frame, new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query with { Operation = 99 } }));
        Assert.Empty(search.SampledPhysicalEdges);
        Assert.Equal(0, search.DistinctSampledPhysicalEdges);
    }

    [Fact]
    public void ColdKnowledgeAndReceiptBackedLegacyImportNeverRecountOldMasksAsProgress()
    {
        AutoPlayInputSearchFrame frame = Frame("first");
        AutoPlayInputSearchTrial sampled = new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query };
        frame.Trials.Add(sampled);
        frame.Trials.Add(new() { Selection = 1, Mask = 2 });
        AutoPlayInputSearch search = new() { Frames = [frame], TrialCount = 2 };
        Assert.True(AutoPlayController.RecordInputSearchKnowledge(search, frame, sampled));
        AutoPlayInputSearch cold = JsonSerializer.Deserialize<AutoPlayInputSearch>(JsonSerializer.Serialize(search, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        AutoPlayController.ValidateInputSearchLedger(cold);
        Assert.False(AutoPlayController.RecordInputSearchKnowledge(cold, cold.Frames[0], cold.Frames[0].Trials[0]));
        Assert.Equal(1, cold.DistinctSampledPhysicalEdges);

        cold.SampledPhysicalEdges.Clear();
        cold.DistinctSampledPhysicalEdges = 0;
        AutoPlayController.RestoreInputSearchKnowledge(cold, ledgerPresent: false);

        Assert.Equal(1, cold.DistinctSampledPhysicalEdges);
        Assert.False(AutoPlayController.RecordInputSearchKnowledge(cold, cold.Frames[0], cold.Frames[0].Trials[0]));
        Assert.True(AutoPlayController.RecordInputSearchKnowledge(cold, cold.Frames[0], new() { Selection = 1, Mask = 2, Sampled = true, SampledQuery = Query }));
    }

    [Fact]
    public void ColdLedgerKeepsTheFailedTrialAndSelectsADifferentPhysicalSiblingWithoutCoverageCredit()
    {
        AutoPlayInputSearchFrame frame = Frame("parent");
        frame.Trials.Add(new()
        {
            Selection = 0,
            Mask = 1,
            Sampled = true,
            SampledQuery = Query,
            Outcome = AutoPlayInputTrialOutcome.NativeLoss,
            Loss = new(1, 100, new string('a', 64), NativeFieldRuntimeProfile.FF8EnExecutableHash, 2, 3, 4, 10, 4)
        });
        frame.ActiveTrial = 0;
        AutoPlayRunState run = new() { InputSearch = new() { ActiveFrameId = frame.Id, TrialCount = 1, Frames = [frame] } };
        AutoPlayController.RecordInputSearchKnowledge(run.InputSearch, frame, frame.Trials[0]);
        AutoPlayRunState cold = JsonSerializer.Deserialize<AutoPlayRunState>(JsonSerializer.Serialize(run, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;

        AutoPlayController.ValidateInputSearchLedger(cold.InputSearch!);

        AutoPlayInputSearchFrame restored = Assert.Single(cold.InputSearch!.Frames);
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(restored));
        Assert.Equal(2, restored.Input!.Masks[AutoPlayController.NextInputSearchSelection(restored)!.Value]);
        Assert.Equal(AutoPlayInputTrialOutcome.NativeLoss, Assert.Single(restored.Trials).Outcome);
        Assert.Empty(cold.Coverage.Choices);
    }

    [Fact]
    public void ARepeatedObservedContextRetainsItsDistinctGenuineChildOccurrence()
    {
        AutoPlayInputSearchFrame parent = Frame("parent");
        AutoPlayInputSearchFrame child = Frame("child");
        child.ParentId = parent.Id;
        child.ParentTrial = 0;
        parent.Trials.Add(new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query, Outcome = AutoPlayInputTrialOutcome.ReturnedToObservedContext, ChildId = child.Id });
        parent.ActiveTrial = 0;
        AutoPlayInputSearch search = new() { ActiveFrameId = parent.Id, TrialCount = 1, Frames = [parent, child] };
        AutoPlayController.RecordInputSearchKnowledge(search, parent, parent.Trials[0]);

        AutoPlayController.ValidateInputSearchLedger(search);

        Assert.Equal(parent.Key, child.Key);
        Assert.NotEqual(parent.Checkpoint, child.Checkpoint);
        Assert.Equal(1, AutoPlayController.NextInputSearchSelection(parent));
        Assert.Equal(0, AutoPlayController.NextInputSearchSelection(child));
        Assert.False(child.Exhausted);
    }

    [Theory]
    [InlineData("parentTrial")]
    [InlineData("childLink")]
    [InlineData("duplicateTrial")]
    [InlineData("mask")]
    [InlineData("domain")]
    [InlineData("sample")]
    [InlineData("loss")]
    public void CorruptColdEdgesAreRejectedBeforeAnyNativeRestore(string corruption)
    {
        AutoPlayInputSearchFrame parent = Frame("parent");
        AutoPlayInputSearchFrame child = Frame("child");
        child.ParentId = parent.Id;
        child.ParentTrial = 0;
        parent.Trials.Add(new() { Selection = 0, Mask = 1, Sampled = true, SampledQuery = Query, Outcome = AutoPlayInputTrialOutcome.ReachedNewBoundary, ChildId = child.Id });
        parent.ActiveTrial = 0;
        AutoPlayInputSearch search = new() { ActiveFrameId = child.Id, TrialCount = 1, Frames = [parent, child] };
        AutoPlayController.RecordInputSearchKnowledge(search, parent, parent.Trials[0]);
        switch (corruption)
        {
            case "parentTrial":
                child.ParentTrial = 5;
                break;
            case "childLink":
                parent.Trials[0].ChildId = "missing";
                break;
            case "duplicateTrial":
                parent.Trials.Add(new() { Selection = 0, Mask = 1 });
                search.TrialCount++;
                break;
            case "mask":
                parent.Trials[0].Mask = 2;
                break;
            case "domain":
                parent.Options.Reverse();
                break;
            case "sample":
                parent.Trials[0].SampledQuery = Query with { Operation = 99 };
                break;
            case "loss":
                parent.Trials[0].Outcome = AutoPlayInputTrialOutcome.NativeLoss;
                break;
        }

        Assert.Throws<InvalidDataException>(() => AutoPlayController.ValidateInputSearchLedger(search));
    }

    [Fact]
    public void ReciprocalButCyclicParentEdgesAreRejected()
    {
        AutoPlayInputSearchFrame first = Frame("first");
        AutoPlayInputSearchFrame second = Frame("second");
        first.ParentId = second.Id;
        first.ParentTrial = 0;
        second.ParentId = first.Id;
        second.ParentTrial = 0;
        first.Trials.Add(new() { Selection = 0, Mask = 1, ChildId = second.Id });
        second.Trials.Add(new() { Selection = 0, Mask = 1, ChildId = first.Id });
        AutoPlayInputSearch search = new() { TrialCount = 2, Frames = [first, second], ActiveFrameId = first.Id };

        Assert.Throws<InvalidDataException>(() => AutoPlayController.ValidateInputSearchLedger(search));
    }

    [Fact]
    public void AChangedNativeCheckpointIsRejectedByItsOriginalByteIdentity()
    {
        string directory = Path.Combine(Path.GetTempPath(), "ff8-input-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "parent.json");
        try
        {
            File.WriteAllText(path, "original standalone bytes");
            AutoPlayInputSearchFrame frame = Frame("parent");
            frame.Sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            File.WriteAllText(path, "changed standalone bytes");

            InvalidDataException exception = Assert.Throws<InvalidDataException>(() => AutoPlayController.ValidateInputSearchCheckpoint(frame, directory));

            Assert.Contains("byte identity", exception.Message);
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(directory);
        }
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, true, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    public void ImportedCheckpointValidatesOwnersAfterReadingAcrossStreamBuffers(bool changedOwner, bool changedNeutralFrame, bool compact, bool indexed)
    {
        string directory = Path.Combine(Path.GetTempPath(), "ff8-input-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "parent.json");
        try
        {
            AutoPlayInputSearchFrame frame = Frame("parent");
            frame.FieldId = 100;
            frame.ProgramHash = "observed-program";
            frame.IncludeNeutralInput = true;
            frame.Options.Add(frame.Input!.Masks.Count);
            frame.Trials.Add(new()
            {
                Selection = frame.Input.Masks.Count,
                Mask = 0,
                NeutralReceipt = new(Query, new(3, 0, 0, changedNeutralFrame ? 44 : 43, frame.FieldId, 0, 0, 0, 0))
            });
            using (FileStream stream = File.Create(path))
            {
                var header = new
                {
                    UnusedOwnerData = Enumerable.Repeat("unused owner data", 8192).ToArray(),
                    FieldId = frame.FieldId,
                    FieldButtonInput = new NativeFieldButtonInput(3, 0, 0, 42, changedOwner ? 101 : frame.FieldId, 0, 0, 0, 0),
                    EventState = new { ProgramHash = frame.ProgramHash, Frame = 42 }
                };
                if (compact)
                {
                    GameState state = new()
                    {
                        FieldId = header.FieldId,
                        FieldButtonInput = header.FieldButtonInput,
                        EventState = JsonSerializer.SerializeToElement(new { header.UnusedOwnerData, header.EventState.ProgramHash, header.EventState.Frame })
                    };
                    SnapshotStorage.Write(stream, state, AutoPlayController.JsonOptions);
                }
                else
                {
                    JsonSerializer.Serialize(stream, header);
                }
            }
            if (indexed)
            {
                AutoPlayCheckpointStore.Write(path, path);
            }
            using (FileStream stream = File.OpenRead(path))
            {
                frame.Sha256 = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            }

            if (changedOwner || changedNeutralFrame)
            {
                InvalidDataException exception = Assert.Throws<InvalidDataException>(() => AutoPlayController.ValidateImportedInputSearchCheckpoint(frame, directory));
                Assert.Contains("prepared input owner", exception.Message);
            }
            else
            {
                AutoPlayController.ValidateImportedInputSearchCheckpoint(frame, directory);
                File.AppendAllText(path, " ");
                InvalidDataException exception = Assert.Throws<InvalidDataException>(() => AutoPlayController.ValidateImportedInputSearchCheckpoint(frame, directory));
                Assert.Contains("byte identity", exception.Message);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void SelectedOpenPreparedIndexCanBeValidatedInPlace()
    {
        string manifest = TestResources.FixturePath("App.Tests.AutoPlayInputSearchTests.OpenPreparedIndex");
        string directory = Path.GetDirectoryName(manifest)!;
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(manifest));
        AutoPlayInputSearch search = document.RootElement.GetProperty("InputSearch").Deserialize<AutoPlayInputSearch>(AutoPlayController.JsonOptions)!;
        Assert.False(search.Closed);
        AutoPlayInputSearchFrame frame = Assert.Single(search.Frames, item => item.Id == search.ActiveFrameId && item.Prepared);
        Assert.True(AutoPlayCheckpointStore.IsStored(Path.Combine(directory, frame.Checkpoint)));

        AutoPlayController.ValidateImportedInputSearchCheckpoint(frame, directory);
    }

    private static AutoPlayInputSearchFrame Frame(string id)
    {
        return new()
        {
            Id = id,
            Checkpoint = id + ".json",
            Key = "input:100:observed",
            Input = new("observed", [1, 2], [Query]) { ObservedQueriesProven = true },
            Prepared = true,
            Options = [0, 1]
        };
    }
}
