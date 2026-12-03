using System.Text.Json;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayAuthoredWalkRetryTests
{
    private const string Visit = "12:3";
    private const string Event = "12:line:4";
    private static readonly AutoPlayTarget Reachable = new("12:line:4:0", AutoPlayTargetKind.Contact, 0, 0, 0, 8, ApproachTriangle: 2);
    private static readonly AutoPlayTarget Unreachable = Reachable with { Id = "12:line:4:1", ApproachTriangle = 8 };

    [Fact]
    public void AReachableLegacyBlockCanBeReinspectedOnceWithoutClearingItsEvidence()
    {
        var (state, navigation, guard) = Create();
        AutoPlayEventCoverage item = state.Coverage.Visits.Single().Events.Single();

        AutoPlayAuthoredWalkRetry retry = Assert.IsType<AutoPlayAuthoredWalkRetry>(AutoPlayController.ReadAuthoredWalkRetry(state, Visit, navigation, guard, item, [Unreachable, Reachable], null, _ => "condition"));
        Assert.Equal(Reachable, Assert.Single(retry.Approaches));
        AutoPlayController.RememberAuthoredWalkRetry(state, retry);
        AutoPlayRunState restored = JsonSerializer.Deserialize<AutoPlayRunState>(JsonSerializer.Serialize(state, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        AutoPlayEventCoverage restoredItem = restored.Coverage.Visits.Single().Events.Single();
        Assert.Equal(Reachable.Id, Assert.Single(restored.AuthoredWalkReinspections![retry.Context]));
        Assert.Equal("legacy block", restoredItem.BlockedReason);
        Assert.Null(AutoPlayController.ReadAuthoredWalkRetry(restored, Visit, navigation, guard, restoredItem, [Reachable], null, _ => "condition"));

        AutoPlayPlanner planner = new(restored.Coverage);
        planner.Block(Visit, Event, "ordinary walk remained blocked", AutoPlayBlockKind.Walking, 8, retry.Context);
        Assert.Null(AutoPlayController.PlanWithExhaustedSurvey(restored, planner, navigation, _ => false, _ => true, _ => "guard"));
        Assert.Equal("ordinary walk remained blocked", restoredItem.BlockedReason);
    }

    [Theory]
    [InlineData("hard")]
    [InlineData("scoped")]
    [InlineData("unreachable")]
    [InlineData("predicate")]
    [InlineData("guard")]
    public void ABlockWithoutAReachableMatchingLegacyApproachStaysBlocked(string reason)
    {
        var (state, navigation, guard) = Create();
        AutoPlayEventCoverage item = state.Coverage.Visits.Single().Events.Single();
        if (reason == "hard")
        {
            item.BlockKind = null;
        }
        if (reason == "scoped")
        {
            item.WalkingBlockContext = "exact context";
        }
        if (reason == "guard")
        {
            guard = guard with { ProgramHash = "different" };
        }
        AutoPlayTarget target = reason == "unreachable" ? Unreachable : Reachable;

        Assert.Null(AutoPlayController.ReadAuthoredWalkRetry(state, Visit, navigation, guard, item, [target], null, _ => reason == "predicate" ? "different" : "condition"));
        Assert.Equal("legacy block", item.BlockedReason);
        Assert.Null(state.AuthoredWalkReinspections);
    }

    [Fact]
    public void ARecordedGatewayCanBeReinspectedOncePerLandingWithMatchingNativeDestination()
    {
        var (state, navigation, guard) = Create();
        AutoPlayEventCoverage item = state.Coverage.Visits.Single().Events.Single();
        AutoPlayTarget gateway = Reachable with { Id = "12:gateway:0:0", Kind = AutoPlayTargetKind.Gateway, DestinationField = 42 };
        item.Event = item.Event with { Id = gateway.CoverageId, Variants = [gateway.Id] };
        item.WalkingBlockContext = "old context";

        Assert.Null(AutoPlayController.ReadObservedGatewayRetry(state, Visit, navigation, guard, 2, item, [gateway], _ => "condition"));
        item.Routes.Add(new("42:3", "condition", false, null, gateway.Id));
        AutoPlayAuthoredWalkRetry retry = Assert.IsType<AutoPlayAuthoredWalkRetry>(AutoPlayController.ReadObservedGatewayRetry(state, Visit, navigation, guard, 2, item, [gateway], _ => "condition"));
        Assert.Equal(gateway, Assert.Single(retry.Approaches));
        AutoPlayController.RememberAuthoredWalkRetry(state, retry);
        Assert.Null(AutoPlayController.ReadObservedGatewayRetry(state, Visit, navigation, guard, 2, item, [gateway], _ => "condition"));
        Assert.Null(AutoPlayController.ReadObservedGatewayRetry(state, Visit, navigation, guard, 3, item, [gateway with { DestinationField = 43 }], _ => "condition"));
        Assert.Equal("legacy block", item.BlockedReason);
    }

    [Fact]
    public void OriginalGatewayCanBeReinspectedFromAnotherLandingOnTheSameWalkmesh()
    {
        var (state, navigation, guard) = Create();
        AutoPlayEventCoverage item = state.Coverage.Visits.Single().Events.Single();
        AutoPlayTarget gateway = Reachable with { Id = "12:gateway:0:0", Kind = AutoPlayTargetKind.Gateway, DestinationField = 842 };
        item.Event = item.Event with { Id = gateway.CoverageId, Variants = [gateway.Id] };
        item.WalkingBlockContext = "legacy block without an arrival";

        Assert.Null(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, null, item, [gateway], _ => "condition"));
        Assert.Null(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 52, item, [gateway], _ => "changed condition"));
        Assert.Null(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 52, item, [gateway with { ApproachTriangle = 99 }], _ => "condition"));
        AutoPlayAuthoredWalkRetry retry = Assert.IsType<AutoPlayAuthoredWalkRetry>(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 52, item, [gateway], _ => "condition"));
        Assert.Equal(gateway, Assert.Single(retry.Approaches));
        item.WalkingBlockContext = retry.Context;
        AutoPlayController.RememberAuthoredWalkRetry(state, retry);
        Assert.Null(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 52, item, [gateway], _ => "condition"));
        Assert.NotNull(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 142, item, [gateway], _ => "condition"));
        Assert.Empty(item.Routes);
    }

    [Fact]
    public void AuthenticatedContactCanBeReinspectedOnlyAtADifferentReachableLanding()
    {
        var (state, navigation, guard) = Create();
        AutoPlayEventCoverage item = state.Coverage.Visits.Single().Events.Single();
        item.WalkingBlockContext = "approach from another landing";

        Assert.Null(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 142, item, [Reachable], _ => "condition"));
        Assert.Null(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 142, item, [Unreachable], _ => "condition", authoredContact: true));
        Assert.Null(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 142, item, [Reachable], _ => "other", authoredContact: true));
        AutoPlayAuthoredWalkRetry retry = Assert.IsType<AutoPlayAuthoredWalkRetry>(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 142, item, [Reachable], _ => "condition", authoredContact: true));
        Assert.Equal(Reachable, Assert.Single(retry.Approaches));
        AutoPlayController.RememberAuthoredWalkRetry(state, retry);
        Assert.Null(AutoPlayController.ReadGatewayLandingRetry(state, Visit, navigation, guard, 142, item, [Reachable], _ => "condition", authoredContact: true));
    }

    private static (AutoPlayRunState State, string Navigation, AutoPlayVisitGuard Guard) Create()
    {
        AutoPlayRunState state = new();
        AutoPlayPlanner planner = new(state.Coverage);
        AutoPlayEvent contact = new(Event, AutoPlayEventKind.Transition, ConditionSignature: "condition", Variants: [Reachable.Id, Unreachable.Id]);
        planner.Observe(new(Visit, "region"), [contact]);
        AutoPlayNavigationReceipt receipt = new(1, 12, "program", "mesh", [], [2]);
        string navigation = receipt.Key(Visit);
        state.NavigationReceipts.Add(navigation, receipt);
        planner.ObserveNavigation(Visit, navigation, [contact]);
        AutoPlayVisitGuard guard = new(AutoPlayVisitGuard.CurrentVersion, 12, "program", [], "guard");
        state.VisitGuards.Add(navigation, guard);
        AutoPlayController.SeedExhaustedSurveyInspection(state, navigation, guard);
        planner.Block(Visit, Event, "legacy block", AutoPlayBlockKind.Walking);
        return (state, navigation, guard);
    }
}
