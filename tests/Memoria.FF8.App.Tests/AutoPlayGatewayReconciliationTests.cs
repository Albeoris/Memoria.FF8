using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayGatewayReconciliationTests
{
    [Fact]
    public void ExactNativeGatewayContextCanBeCheckedWithoutReplayingItsTravel()
    {
        AutoPlayRunState state = CreateContext();
        GameState actual = new() { Scene = SceneKind.Field, FieldId = 20, PreviousFieldId = 10 };

        Assert.True(AutoPlayController.HasNativeGatewayDestinationContext(state, actual, out int gateway));
        Assert.Equal(2, gateway);
    }

    [Theory]
    [InlineData("previous-field")]
    [InlineData("world")]
    [InlineData("choice")]
    [InlineData("missing-choice")]
    [InlineData("condition")]
    [InlineData("receipt")]
    [InlineData("target")]
    [InlineData("event")]
    public void IncompleteOrContradictoryNativeGatewayContextCannotReconcileAStaleRoute(string defect)
    {
        AutoPlayRunState state = CreateContext();
        GameState actual = new() { Scene = SceneKind.Field, FieldId = 20, PreviousFieldId = 10 };
        switch (defect)
        {
            case "previous-field":
                actual = actual with { PreviousFieldId = 11 };
                break;
            case "world":
                actual = actual with { Scene = SceneKind.WorldMap };
                break;
            case "choice":
                state.ActiveSelections = [new("unexpected", 0)];
                break;
            case "missing-choice":
                state.ActiveTravelRoute = state.ActiveTravelRoute! with { Selections = [new("expected", 0)] };
                break;
            case "condition":
                state.ActiveConditionSignature = "changed";
                break;
            case "receipt":
                state.NavigationReceipts.Clear();
                break;
            case "target":
                state.ActiveTargetId = "10:gateway:3:0:0";
                break;
            case "event":
                state.ActiveEvent = "10:line:2";
                break;
        }

        Assert.False(AutoPlayController.HasNativeGatewayDestinationContext(state, actual, out _));
    }

    [Fact]
    public void CorrectingAnObservedGatewayRetiresOnlyItsExactOldRouteAndKeepsOtherEvidence()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent door = new("10:gateway:2", AutoPlayEventKind.Transition, ConditionSignature: "entry", Variants: ["10:gateway:2:0:0", "10:gateway:2:0:1"]);
        planner.Observe(new("source", "region"), [door]);
        planner.Observe(new("old", "region"), []);
        planner.Observe(new("actual", "region"), []);
        planner.ObserveNavigation("source", "source-nav", [door]);
        planner.ObserveNavigation("old", "old-nav", []);
        planner.ObserveNavigation("actual", "actual-nav", []);
        planner.Completed("source", door.Id, "old", observedStoryChanged: false, selections: [], targetId: "10:gateway:2:0:0");
        planner.Completed("source", door.Id, "old", observedStoryChanged: false, selections: [], targetId: "10:gateway:2:0:1");
        AutoPlayEventCoverage coverage = planner.State.Visits.Single(item => item.Visit.Key == "source").Events.Single();
        AutoPlayEventRoute stale = coverage.Routes.Single(route => route.TargetId == "10:gateway:2:0:0");
        AutoPlayEventRoute other = coverage.Routes.Single(route => route.TargetId == "10:gateway:2:0:1");
        string consumed = JsonSerializer.Serialize(coverage.Conditions);
        planner.RecordNavigationRoute("source-nav", "old-nav", door.Id, stale);
        planner.RecordNavigationRoute("source-nav", "old-nav", door.Id, other);

        planner.RetireObservedGatewayDestination("source-nav", door.Id, stale, "actual-nav");

        Assert.Equal(other, Assert.Single(coverage.Routes));
        Assert.True(coverage.Completed);
        Assert.Equal(consumed, JsonSerializer.Serialize(coverage.Conditions));
        Assert.Equal(other, Assert.Single(planner.State.NavigationRoutes).Route);
        Assert.Equal("actual-nav", Assert.Single(planner.State.NavigationRetirements).ActualDestinationKey);
        planner.Completed("source", door.Id, "actual", observedStoryChanged: false, selections: [], targetId: stale.TargetId);
        AutoPlayEventRoute observed = coverage.Routes.Single(route => route.DestinationVisitKey == "actual");
        planner.RecordNavigationRoute("source-nav", "actual-nav", door.Id, observed);
        Assert.Equal(2, coverage.Routes.Count);
    }

    [Theory]
    [InlineData(20, 6, true, NativeFieldLoadOrigin.FieldRequest, true)]
    [InlineData(21, 6, true, NativeFieldLoadOrigin.FieldRequest, false)]
    [InlineData(20, 5, true, NativeFieldLoadOrigin.FieldRequest, false)]
    [InlineData(20, 6, false, NativeFieldLoadOrigin.FieldRequest, false)]
    [InlineData(20, 6, true, NativeFieldLoadOrigin.WorldReturn, false)]
    public void OnlyAProvedNativeArrivalToTheSameFieldCanAdvanceTheRecordedStoryRoute(int field, int story, bool controlLost, NativeFieldLoadOrigin origin, bool expected)
    {
        AutoPlayRunState state = CreateContext();
        state.ActiveStory = 5;
        state.ActiveEvent = "10:line:2";
        state.ActiveTargetId = "10:line:2:0:0";
        state.ActiveTravelRoute = new("20:5", "entry", false, [], state.ActiveTargetId);
        state.ObservedControlLoss = controlLost;
        GameState actual = new()
        {
            Scene = SceneKind.Field,
            FieldId = field,
            PreviousFieldId = 10,
            FieldLoadContext = new(1, field, origin),
            FieldArrival = new(field, 0, 0, 0, 0),
            WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame().WriteBytes(256, 2, story)
        };
        Assert.Equal(expected ? AutoPlayNativeStoryArrival.RecordedField : AutoPlayNativeStoryArrival.Unproved, AutoPlayController.ClassifyNativeStoryArrival(state, actual));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("arrival", false)]
    [InlineData("owner", false)]
    [InlineData("ordinary-travel", false)]
    [InlineData("packet", false)]
    [InlineData("same-story", false)]
    [InlineData("remote-return", false)]
    [InlineData("already-progressed", false)]
    public void OnlyAnOwnedNativeProgressionCanSupersedeARecordedLocalReturn(string? defect, bool accepted)
    {
        AutoPlayRunState state = CreateContext();
        state.ActiveStory = 5;
        state.ActiveEvent = "10:line:2";
        state.ActiveTargetId = "10:line:2:0:0";
        state.ActiveTravelRoute = new("10:5", "entry", false, [], state.ActiveTargetId);
        state.ObservedControlLoss = true;
        state.ActiveTravelArrivalVisit = "30:6";
        state.ActiveNavigationSource = new(state.ActiveNavigationKey!, state.ActiveEvent, "entry", state.ActiveTargetId);
        state.Coverage.NavigationVisits.Add(new(state.ActiveNavigationKey!, state.ActiveVisit!, [new(state.ActiveEvent, AutoPlayEventKind.Transition, ChangesStory: defect != "ordinary-travel")]));
        GameState actual = new()
        {
            Scene = SceneKind.Field,
            FieldId = 30,
            PreviousFieldId = 10,
            FieldLoadContext = NativeFieldLoadContext.FromFieldRequest(30),
            FieldArrival = new(30, 0, 0, 0, 0),
            FieldRequestPacket = new() { Kind = 0, FieldId = 30 },
            WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame().WriteBytes(256, 2, 6)
        };
        switch (defect)
        {
            case "arrival":
                state.ActiveTravelArrivalVisit = "31:6";
                break;
            case "owner":
                state.ActiveNavigationSource = state.ActiveNavigationSource with { TargetId = "10:line:2:1:0" };
                break;
            case "packet":
                actual = actual with { FieldRequestPacket = actual.FieldRequestPacket! with { FieldId = 31 } };
                break;
            case "same-story":
                actual = actual with { WorldEntryMemory = actual.WorldEntryMemory!.WriteBytes(256, 2, 5) };
                state.ActiveTravelArrivalVisit = "30:5";
                break;
            case "remote-return":
                state.ActiveTravelRoute = state.ActiveTravelRoute with { DestinationVisitKey = "20:5" };
                break;
            case "already-progressed":
                state.ActiveTravelRoute = state.ActiveTravelRoute with { ObservedStoryChanged = true };
                break;
        }
        Assert.Equal(accepted ? AutoPlayNativeStoryArrival.ProgressedFromLocalReturn : AutoPlayNativeStoryArrival.Unproved, AutoPlayController.ClassifyNativeStoryArrival(state, actual));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("confirmed", false)]
    [InlineData("mismatched-prefix", false)]
    [InlineData("other-owner", false)]
    [InlineData("missing-receipt", false)]
    public void APreviouslyUnconfirmedComponentDoesNotOwnTheOldLocalChoiceReplay(string? defect, bool accepted)
    {
        AutoPlayRunState state = CreateContext();
        state.ActiveStory = 5;
        state.ActiveEvent = "10:talk:2";
        state.ActiveTargetId = "10:talk:2:0";
        state.ObservedControlLoss = true;
        state.ActiveBeforeCheckpoint = "original-attempt.json";
        state.ActiveNavigationSource = new(state.ActiveNavigationKey!, state.ActiveEvent, "entry", state.ActiveTargetId);
        AutoPlayEvent contact = new(state.ActiveEvent, AutoPlayEventKind.Transition, ConditionSignature: "entry", Variants: [state.ActiveTargetId]);
        AutoPlayEventRoute old = new("10:5", "entry", false, [new("old-prompt", 1), new("later-prompt", 2)], state.ActiveTargetId);
        state.ActiveTravelRoute = old;
        state.ActiveSelections = [new("old-prompt", 1)];
        state.Coverage.Visits.Add(new() { Visit = new("10:5", "region"), Events = [new() { Event = contact, Routes = defect == "missing-receipt" ? [] : [old] }] });
        state.Coverage.NavigationVisits.Add(new(state.ActiveNavigationKey!, "10:5", [contact]));
        if (defect == "confirmed")
        {
            state.Coverage.NavigationRoutes.Add(new(state.ActiveNavigationKey!, "old-destination", contact.Id, old));
        }
        if (defect == "mismatched-prefix")
        {
            state.ActiveSelections = [new("old-prompt", 0)];
        }
        if (defect == "other-owner")
        {
            state.ActiveNavigationSource = state.ActiveNavigationSource with { TargetId = "10:talk:2:1" };
        }

        Assert.Equal(accepted, AutoPlayController.CanRecordNativeProgressFromLocalProbe(state));
        Assert.Throws<NotSupportedException>(() => Memoria.AutoPlay.AutoPlayTravelChoice.RequireComplete(old, state.ActiveSelections));
    }

    [Theory]
    [InlineData(5, 6, 20, NativeFieldLoadOrigin.FieldRequest, true)]
    [InlineData(6, 5, 20, NativeFieldLoadOrigin.FieldRequest, false)]
    [InlineData(5, 6, 21, NativeFieldLoadOrigin.FieldRequest, false)]
    [InlineData(5, 6, 20, NativeFieldLoadOrigin.WorldReturn, false)]
    public void ForwardedTravelUsesTheIntermediateArrivalStoryAndNativeDeparture(int entryStory, int exitStory, int previousField, NativeFieldLoadOrigin origin, bool forwarded)
    {
        AutoPlayRunState state = CreateContext();
        state.ActiveTravelRoute = state.ActiveTravelRoute! with { DestinationVisitKey = "20:5" };
        GameState arrival = new()
        {
            Scene = SceneKind.Field,
            FieldId = 20,
            PreviousFieldId = 10,
            FieldLoadContext = NativeFieldLoadContext.FromFieldRequest(20),
            FieldArrival = new(20, 0, 0, 0, 0),
            WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame().WriteBytes(256, 2, entryStory)
        };
        AutoPlayController.ObserveNativeTravelFieldTransition(state, arrival, 10, 5);
        Assert.Equal($"20:{entryStory}", state.ActiveTravelArrivalVisit);
        Assert.False(state.ActiveTravelForwarded);

        state = JsonSerializer.Deserialize<AutoPlayRunState>(JsonSerializer.Serialize(state, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        GameState next = arrival with
        {
            FieldId = 30,
            PreviousFieldId = previousField,
            FieldLoadContext = new(1, 30, origin),
            FieldArrival = new(30, 0, 0, 0, 0),
            WorldEntryMemory = arrival.WorldEntryMemory!.WriteBytes(256, 2, exitStory)
        };
        AutoPlayController.ObserveNativeTravelFieldTransition(state, next, 20, exitStory);
        Assert.Equal(forwarded, state.ActiveTravelForwarded);
    }

    private static AutoPlayRunState CreateContext()
    {
        AutoPlayNavigationReceipt receipt = new(1, 10, "program", "mesh", [], [1]);
        string navigation = receipt.Key("10:5");
        AutoPlayRunState state = new()
        {
            ActiveField = 10,
            ActiveVisit = "10:5",
            ActiveNavigationKey = navigation,
            ActiveEvent = "10:gateway:2",
            ActiveTargetId = "10:gateway:2:0:0",
            ActiveConditionSignature = "entry",
            ActiveSelections = [],
            ActiveTravelRoute = new("old", "entry", false, [], "10:gateway:2:0:0")
        };
        state.NavigationReceipts[navigation] = receipt;
        return state;
    }
}
