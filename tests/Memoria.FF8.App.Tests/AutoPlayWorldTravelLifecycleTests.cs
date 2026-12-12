using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayWorldTravelLifecycleTests
{
    [Fact]
    public void LegacyInterruptedTraversalIsRetriedWithoutManufacturingAControlReturn()
    {
        AutoPlayRunState state = Active();
        AutoPlayController.RecoverWorldTravelObservations(state);
        Assert.Equal(AutoPlayWorldTravelPhase.Traversing, state.WorldTravelPhase);
        Assert.True(AutoPlayController.IsInterruptedWorldTraversal(state));
        Assert.Null(state.Coverage.Visits.Single().Events.Single().BlockedReason);
        AutoPlayController.RecordWorldTraversalReturn(state, 300);
        Assert.False(AutoPlayController.IsInterruptedWorldTraversal(state));
        Assert.Equal(AutoPlayWorldTravelPhase.AwaitingNativeReturn, state.WorldTravelPhase);
        Assert.Equal(300, state.WorldTravelReturns.Single().Value.Frame);
        AutoPlayPlanner planner = new(state.Coverage);
        AutoPlayController.RecordWorldControlReturn(planner, state.ActiveVisit!, state.ActiveEvent!, state.ActiveVisit!, 2145, 2145);
        Assert.Equal(AutoPlayController.WorldReturnedWithoutEntry, state.Coverage.Visits.Single().Events.Single().BlockedReason);
        AutoPlayRunState restored = JsonSerializer.Deserialize<AutoPlayRunState>(JsonSerializer.Serialize(state, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        AutoPlayController.RecoverWorldTravelObservations(restored);
        Assert.Equal(AutoPlayWorldTravelPhase.AwaitingNativeReturn, restored.WorldTravelPhase);
        Assert.NotNull(restored.Coverage.Visits.Single().Events.Single().BlockedReason);
        Assert.Empty(restored.WorldTravelReprobes);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void LegacyObservedControlLossOrChoiceRetainsTheNativeReturnPath(bool controlLoss, bool choice)
    {
        AutoPlayRunState state = Active();
        state.ObservedControlLoss = controlLoss;
        if (choice)
        {
            state.SceneChoices.Add("native-prompt");
        }
        AutoPlayController.RecoverWorldTravelObservations(state);
        Assert.Equal(AutoPlayWorldTravelPhase.AwaitingNativeReturn, state.WorldTravelPhase);
        Assert.False(AutoPlayController.IsInterruptedWorldTraversal(state));
    }

    [Fact]
    public void LegacyRecoveryRetiresOnlyUnsupportedCurrentNegativeAndPreservesOtherHistory()
    {
        AutoPlayRunState state = new();
        AutoPlayPlanner planner = new(state.Coverage);
        string visit = "world:2145";
        string[] names = ["ambiguous", "walking", "different-entry", "unavailable", "route", "choice", "completed", "witness", "exit"];
        planner.Observe(new(visit, "world"), names.Select(name => new AutoPlayEvent("world-entry:" + name, AutoPlayEventKind.Transition, ConditionSignature: "now")).ToArray());
        foreach (AutoPlayEventCoverage item in state.Coverage.Visits.Single().Events)
        {
            planner.Block(visit, item.Event.Id, AutoPlayController.WorldReturnedWithoutEntry);
            item.Conditions!.ConsumedEntries.Add("older");
        }
        AutoPlayEventCoverage Event(string name) => state.Coverage.Visits.Single().Events.Single(item => item.Event.Id == "world-entry:" + name);
        Event("walking").BlockKind = AutoPlayBlockKind.Walking;
        Event("different-entry").BlockedReason = "Ordinary world movement reached a different native entrance.";
        Event("unavailable").Unavailable = true;
        Event("route").Routes.Add(new("422:2145", "now", false, []));
        state.Coverage.Choices.Add(new() { Key = "native", BeforeContext = new() { Visit = visit, Event = "world-entry:choice" } });
        Event("completed").Completed = true;
        state.WorldTravelReturns[visit + "|world-entry:witness"] = new(visit, "world-entry:witness", "now", 12);
        Event("exit").Conditions!.ConsumedExits.Add("now");
        string[] unchanged = names.Where(name => name != "ambiguous").Select(name => JsonSerializer.Serialize(Event(name))).ToArray();
        AutoPlayController.RecoverWorldTravelObservations(state);
        Assert.Null(Event("ambiguous").BlockedReason);
        Assert.Equal(new[] { "older" }, Event("ambiguous").Conditions!.ConsumedEntries);
        Assert.Equal(new AutoPlayWorldTravelReprobe(visit, "world-entry:ambiguous", "now", AutoPlayController.WorldReturnedWithoutEntry), Assert.Single(state.WorldTravelReprobes));
        Assert.Equal(unchanged, names.Where(name => name != "ambiguous").Select(name => JsonSerializer.Serialize(Event(name))));
        string once = JsonSerializer.Serialize(state, AutoPlayController.JsonOptions);
        AutoPlayRunState twice = JsonSerializer.Deserialize<AutoPlayRunState>(once, AutoPlayController.JsonOptions)!;
        AutoPlayController.RecoverWorldTravelObservations(twice);
        Assert.Equal(once, JsonSerializer.Serialize(twice, AutoPlayController.JsonOptions));
    }

    [Fact]
    public void CurrentConfirmedReturnIsNotReopenedEvenWhenLoadedAgain()
    {
        AutoPlayRunState state = Active();
        AutoPlayController.RecoverWorldTravelObservations(state);
        AutoPlayController.RecordWorldTraversalReturn(state, 45);
        AutoPlayPlanner planner = new(state.Coverage);
        AutoPlayController.RecordWorldControlReturn(planner, state.ActiveVisit!, state.ActiveEvent!, state.ActiveVisit!, 2145, 2145);
        state.WorldTravelObservationVersion = 0;
        AutoPlayController.RecoverWorldTravelObservations(state);
        Assert.NotNull(state.Coverage.Visits.Single().Events.Single().BlockedReason);
        Assert.Empty(state.WorldTravelReprobes);
    }

    [Fact]
    public void OnlyTheSameNativeRandomBattlePreservesTheInterruptedWorldIntention()
    {
        string hash = new('A', 64);
        RandomEncounterRequest request = new(SceneKind.WorldMap, 545, 284, 722, hash);
        BattleEncounterOccurrence occurrence = new("actual", 722, hash, SceneKind.WorldMap, 545, 284, hash, null);
        WorldAutoPlayTravelResult travel = new(new(true, new(PlayerTriggerKind.Battle, 545, 284, null, null), 1), false);
        Assert.True(AutoPlayController.IsWorldTraversalBattleInterruption(travel, request, occurrence));
        Assert.False(AutoPlayController.IsWorldTraversalBattleInterruption(travel with { MatchedTarget = true }, request, occurrence));
        Assert.False(AutoPlayController.IsWorldTraversalBattleInterruption(travel with { Action = travel.Action with { Accepted = false } }, request, occurrence));
        Assert.False(AutoPlayController.IsWorldTraversalBattleInterruption(travel with { Action = travel.Action with { Trigger = travel.Action.Trigger with { Kind = PlayerTriggerKind.FieldTransition } } }, request, occurrence));
        Assert.False(AutoPlayController.IsWorldTraversalBattleInterruption(travel, null, occurrence));
        Assert.False(AutoPlayController.IsWorldTraversalBattleInterruption(travel, request, occurrence with { SourceFrame = 285 }));
        Assert.False(AutoPlayController.IsWorldTraversalBattleInterruption(travel, request, occurrence with { Formation = 717 }));
        Assert.False(AutoPlayController.IsWorldTraversalBattleInterruption(travel, request, occurrence with { SourceHash = new('B', 64) }));
        AutoPlayRunState state = Active();
        AutoPlayController.RecoverWorldTravelObservations(state);
        string serialized = JsonSerializer.Serialize(state, AutoPlayController.JsonOptions);
        state = JsonSerializer.Deserialize<AutoPlayRunState>(serialized, AutoPlayController.JsonOptions)!;
        AutoPlayController.RecoverWorldTravelObservations(state);
        Assert.True(AutoPlayController.IsInterruptedWorldTraversal(state));
        Assert.Equal("world-entry:422:26", state.ActiveTargetId);
    }

    [Fact]
    public void ASelectedLegacyItineraryAndMissingSelectionsAreNotReturnWitnesses()
    {
        AutoPlayRunState state = Active();
        state.ActiveTravelRoute = new("422:2145", "native", false, []);
        state.ActiveSelections = null;
        AutoPlayController.RecoverWorldTravelObservations(state);
        Assert.True(AutoPlayController.IsInterruptedWorldTraversal(state));
        Assert.Empty(state.WorldTravelReturns);
    }

    [Fact]
    public void MatchedZeroFrameStandingAtAnEntranceDoesNotProveNativeExecution()
    {
        GameState state = new() { Scene = SceneKind.WorldMap, World = new() { EventUi = NativeWorldEventUi.Create() } };
        WorldAutoPlayTravelResult travel = new(new(true, new(PlayerTriggerKind.WorldMap, 545, 0, null, null), 0), true);
        Assert.False(AutoPlayController.HasExecutedWorldEntrance(travel, state));
        Assert.True(AutoPlayController.HasExecutedWorldEntrance(travel, state with { World = state.World! with { EventUi = NativeWorldEventUi.Create().WithScriptMode(14) } }));
        Assert.True(AutoPlayController.HasExecutedWorldEntrance(travel with { Action = travel.Action with { Trigger = travel.Action.Trigger with { Kind = PlayerTriggerKind.FieldTransition } } }, state));
        Assert.False(AutoPlayController.HasExecutedWorldEntrance(travel with { MatchedTarget = false }, state));
    }

    [Fact]
    public void PostBattlePlannerRetriesTheSameAdmittedGoalAndKeepsItsItinerary()
    {
        AutoPlayRunState state = Active();
        AutoPlayController.RecoverWorldTravelObservations(state);
        state.ActiveTravelRoute = new("422:2145", "native", false, [], "world-entry:422:26");
        state.ActiveTravelGoal = new("524:2145:nav:observed", "524:talk:9", "observed");
        string saved = JsonSerializer.Serialize(state, AutoPlayController.JsonOptions);
        state = JsonSerializer.Deserialize<AutoPlayRunState>(saved, AutoPlayController.JsonOptions)!;
        WorldAutoPlayTarget[] targets = [new("world-entry:422:26", 57929, 6808, 422, -1), new("world-entry:494:30", 0, 0, 494, 0)];
        AutoPlayPlanStep next = Assert.IsType<AutoPlayPlanStep>(AutoPlayController.PlanInterruptedWorldTraversal(state, "world:2145", "native", targets));
        Assert.Equal("world-entry:422:26", next.Event.Id);
        Assert.Equal(state.ActiveTravelRoute, next.Route);
        Assert.Equal(state.ActiveTravelGoal, next.Goal);
        Assert.True(next.IsTravel);
        Assert.Null(AutoPlayController.PlanInterruptedWorldTraversal(state, "world:2146", "native", targets));
        Assert.Null(AutoPlayController.PlanInterruptedWorldTraversal(state, "world:2145", "changed", targets));
        Assert.Null(AutoPlayController.PlanInterruptedWorldTraversal(state, "world:2145", "native", targets[1..]));
        state.Coverage.Visits.Single().Events.Single().BlockedReason = "A proved different native entrance.";
        Assert.Null(AutoPlayController.PlanInterruptedWorldTraversal(state, "world:2145", "native", targets));
        Assert.Equal(saved, JsonSerializer.Serialize(JsonSerializer.Deserialize<AutoPlayRunState>(saved, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions));
    }

    private static AutoPlayRunState Active()
    {
        AutoPlayRunState state = new() { ActiveVisit = "world:2145", ActiveNavigationKey = "world:2145:nav:world", ActiveEvent = "world-entry:422:26", ActiveTargetId = "world-entry:422:26", ActiveConditionSignature = "native", ActiveSelections = [] };
        AutoPlayPlanner planner = new(state.Coverage);
        planner.Observe(new(state.ActiveVisit, "world"), [new(state.ActiveEvent, AutoPlayEventKind.Transition, ConditionSignature: "native")]);
        planner.BeginEvent(state.ActiveVisit, state.ActiveEvent);
        return state;
    }
}
