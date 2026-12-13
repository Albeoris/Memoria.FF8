using System.Text.Json;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayNavigationPlannerTests
{
    [Fact]
    public void ExhaustedJourneyCanFinishAnUntriedSecondLegAfterAnEarlierDiversion()
    {
        AutoPlayPlanner planner = new(progressionOrder: (_, item) => item.Id == "entry" ? 1 : 0);
        AutoPlayEvent hall = new("hall", AutoPlayEventKind.Transition, ConditionSignature: "open");
        AutoPlayEvent back = new("back", AutoPlayEventKind.Transition, ConditionSignature: "open");
        AutoPlayEvent onward = new("onward", AutoPlayEventKind.Transition, ConditionSignature: "open");
        AutoPlayEvent entry = new("entry", AutoPlayEventKind.Interaction, ConditionSignature: "ready");
        AutoPlayEvent detour = new("detour", AutoPlayEventKind.Interaction, ConditionSignature: "ordinary");
        planner.Observe(new("start", "garden"), [hall]);
        planner.ObserveNavigation("start", "start-nav", [hall]);
        planner.Observe(new("mid", "garden"), [back, onward, detour]);
        planner.ObserveNavigation("mid", "mid-nav", [back, onward, detour]);
        planner.Observe(new("end", "garden"), [entry]);
        planner.ObserveNavigation("end", "end-nav", [entry]);
        Connect(planner, "start", "hall", "mid", "start-nav", "mid-nav");
        Connect(planner, "mid", "back", "start", "mid-nav", "start-nav");
        Connect(planner, "mid", "onward", "end", "mid-nav", "end-nav");
        AutoPlayTravelGoal goal = new("end-nav", "entry", "ready");
        AutoPlayRunState state = new() { Coverage = planner.State };
        state.JourneyHops.Add(new("start-nav", "mid", "hall", "open", goal, 0, AutoPlayPlanner.CurrentWalkingSearchRevision));
        state.JourneyHops.Add(new("start-nav", "mid", "hall", "open", new("mid-nav", "detour", "ordinary"), 0, AutoPlayPlanner.CurrentWalkingSearchRevision));
        AutoPlayPlanStep? FromStart() => AutoPlayController.PlanWithExhaustedSurvey(state, planner, "start-nav", _ => false, _ => true, _ => null, _ => false);
        Assert.Null(FromStart());
        state.JourneyHops.Add(new("mid-nav", "start", "back", "open", new("start-nav", "other"), 0, AutoPlayPlanner.CurrentWalkingSearchRevision));
        AutoPlayJourneyHop continued = new("mid-nav", "end", "onward", "open", goal, 0, AutoPlayPlanner.CurrentWalkingSearchRevision);
        state.JourneyHops.Add(continued);
        Assert.Null(FromStart());
        state.JourneyHops.Remove(continued);
        Assert.Equal("detour", planner.PlanNavigation("mid-nav", preferredGoal: goal)!.Event.Id);
        Assert.Equal(goal, Assert.IsType<AutoPlayPlanStep>(FromStart()).Goal);
        state = JsonSerializer.Deserialize<AutoPlayRunState>(JsonSerializer.Serialize(state, AutoPlayController.JsonOptions), AutoPlayController.JsonOptions)!;
        AutoPlayPlanStep? continuation = AutoPlayController.PlanWithExhaustedSurvey(state, new(state.Coverage), "mid-nav", _ => false, _ => true, _ => null, preferredGoal: goal);
        Assert.Equal("onward", Assert.IsType<AutoPlayPlanStep>(continuation).Event.Id);
        Assert.Null(FromStart());
    }

    [Theory]
    [InlineData(false, "122:gateway:0")]
    [InlineData(true, "122:line:18")]
    public void OccupiedBalambAdmissionOnlyPreemptsAnOrdinaryTravelGoalBeforeTheGuardAdmitsTheParty(bool admitted, string expected)
    {
        AutoPlayPlanner planner = new(progressionOrder: (visit, item) => AutoPlayTraversalPolicy.ProgressionEntryOrder(visit, item, 0, false, 0, admittedToOccupiedBalamb: admitted));
        AutoPlayEvent back = new("122:gateway:0", AutoPlayEventKind.Transition, ConditionSignature: "return");
        AutoPlayEvent harbor = new("122:line:18", AutoPlayEventKind.Transition, ConditionSignature: "approach");
        AutoPlayEvent entrance = new("107:gateway:0", AutoPlayEventKind.Transition, ConditionSignature: "admission");
        planner.Observe(new("122:750", "balamb"), [back, harbor]);
        planner.ObserveNavigation("122:750", "harbor-nav", [back, harbor]);
        planner.Observe(new("107:750", "balamb"), [entrance]);
        planner.ObserveNavigation("107:750", "entrance-nav", [entrance]);
        Connect(planner, "122:750", back.Id, "107:750", "harbor-nav", "entrance-nav");

        AutoPlayPlanStep plan = Assert.IsType<AutoPlayPlanStep>(planner.PlanNavigation("harbor-nav", preferredGoal: new("harbor-nav", harbor.Id, harbor.ConditionSignature)));

        Assert.Equal(expected, plan.Event.Id);
    }

    [Fact]
    public void RecognizingSavedOccupiedBalambAdmissionRearmsPriorJourneyHopsExactlyOnce()
    {
        AutoPlayRunState state = new() { TravelStory = 750 };
        AutoPlayJourneyHop hop = new("town-nav", "122:750", "route", "route-condition", new("harbor-nav", "frontier", "condition"));
        state.JourneyHops.Add(hop);

        AutoPlayController.RefreshJourneyProgress(state, 750, admittedToOccupiedBalamb: false);
        Assert.Contains(hop, state.JourneyHops);
        AutoPlayController.RefreshJourneyProgress(state, 750, admittedToOccupiedBalamb: true);
        Assert.Empty(state.JourneyHops);
        Assert.True(state.TravelAfterBalambAdmission);

        state = JsonSerializer.Deserialize<AutoPlayRunState>(JsonSerializer.Serialize(state))!;
        state.JourneyHops.Add(hop);
        AutoPlayController.RefreshJourneyProgress(state, 750, admittedToOccupiedBalamb: true);
        Assert.Contains(hop, state.JourneyHops);
        AutoPlayController.RefreshJourneyProgress(state, 760, admittedToOccupiedBalamb: false);
        Assert.Empty(state.JourneyHops);
        Assert.False(state.TravelAfterBalambAdmission);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void EquallyRankedLocalGatewaysPreferAnUnvisitedDestinationThenTheNearerApproach(bool visitedNearerDestination, int preferred)
    {
        const string visit = "100:500";
        const string navigation = "current-nav";
        AutoPlayTarget[] targets =
        [
            new("100:gateway:0:0:0", AutoPlayTargetKind.Gateway, 80, 0, 0, 1, DestinationField: 101, ApproachX: 12),
            new("100:gateway:1:0:0", AutoPlayTargetKind.Gateway, 10, 0, 0, 1, DestinationField: 102, ApproachX: 50)
        ];
        AutoPlayEvent[] events = targets.Select(target => new AutoPlayEvent(target.CoverageId, AutoPlayEventKind.Transition, ConditionSignature: "known")).ToArray();
        AutoPlayRunState state = new();
        AutoPlayPlanner planner = new(state.Coverage);
        planner.Observe(new(visit, "town"), events);
        planner.ObserveNavigation(visit, navigation, events);
        planner.Observe(new(visitedNearerDestination ? "101:500" : "101:499", "town"), []);
        IReadOnlyDictionary<string, string>? order = AutoPlayController.OrderOrdinaryGatewayFrontiers(targets, state.Coverage.Visits.Select(item => item.Visit.Key), 500, default);

        Assert.Equal(events[0].Id, planner.PlanNavigation(navigation)!.Event.Id);
        Assert.Equal(events[preferred].Id, AutoPlayController.PlanWithExhaustedSurvey(state, planner, navigation, _ => false, _ => true, _ => null, localTieOrder: order)!.Event.Id);
        AutoPlayTravelGoal explicitGoal = new(navigation, events[1 - preferred].Id, events[1 - preferred].ConditionSignature);
        Assert.Equal(explicitGoal.EventId, planner.PlanNavigation(navigation, preferredGoal: explicitGoal, localTieOrder: order)!.Event.Id);
        Assert.Equal(explicitGoal.EventId, planner.PlanNavigation(navigation, preferFrontier: (_, item) => item.Id == explicitGoal.EventId, localTieOrder: order)!.Event.Id);
        Assert.Equal(explicitGoal.EventId, planner.PlanNavigation(navigation, avoidFirstEvents: new HashSet<string> { events[preferred].Id }, localTieOrder: order)!.Event.Id);
    }

    [Fact]
    public void CandidateProgressionReceivesDerivedConnectionProbeWithoutChangingAggregateCoverage()
    {
        bool observedProbe = false;
        AutoPlayPlanner planner = new(candidateProgressionOrder: (visit, target, candidate) =>
        {
            if (target.Id == "exit" && candidate.RouteNeedsRediscovery)
            {
                Assert.Equal("source", visit.Key);
                observedProbe = true;
            }
            return candidate.RouteNeedsRediscovery ? 0 : 1;
        });
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "entry");
        AutoPlayEvent repeat = new("repeat", AutoPlayEventKind.Interaction, ConditionSignature: "before");
        planner.Observe(new("source", "region"), [exit, repeat]);
        planner.ObserveNavigation("source", "old-source-nav", [exit, repeat]);
        planner.Observe(new("destination", "region"), []);
        planner.ObserveNavigation("destination", "destination-nav", []);
        Connect(planner, "source", exit.Id, "destination", "old-source-nav", "destination-nav");
        planner.Completed("source", repeat.Id, entrySignature: "before", entrySignatureAuthoritative: true);
        repeat = repeat with { ConditionSignature = "after" };
        planner.Observe(new("source", "region"), [exit, repeat]);
        planner.ObserveNavigation("source", "new-source-nav", [exit, repeat]);
        string beforePlanning = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanStep plan = planner.PlanNavigation("new-source-nav", preferredGoal: new("new-source-nav", repeat.Id, repeat.ConditionSignature))!;

        Assert.Equal(exit.Id, plan.Event.Id);
        Assert.True(plan.IsTravel);
        Assert.True(observedProbe);
        Assert.False(planner.State.Visits.Single(visit => visit.Visit.Key == "source").Events.Single(item => item.Event.Id == exit.Id).RouteNeedsRediscovery);
        Assert.Equal(beforePlanning, JsonSerializer.Serialize(planner.State));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(-1, true)]
    public void APreferredCompletedRemoteEventYieldsOnlyToStrictlyHigherPriorityFrontiers(int remotePriority, bool retainsGoal)
    {
        AutoPlayPlanner planner = new(progressionOrder: (_, target) => target.Id == "remote" ? remotePriority : 0);
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "exit");
        AutoPlayEvent retry = new("retry", AutoPlayEventKind.Interaction, ConditionSignature: "retry");
        AutoPlayEvent remote = new("remote", AutoPlayEventKind.Interaction, ConditionSignature: "before");
        planner.Observe(new("source", "region"), [exit, retry]);
        planner.ObserveNavigation("source", "source-nav", [exit, retry]);
        planner.MarkUnavailable("source", retry.Id, new("retry", "source", "retry-physical", "blocked", retry.Id));
        planner.RefreshUnavailable("source", new Dictionary<string, string> { ["retry-physical"] = "changed" });
        planner.Observe(new("destination", "region"), [remote]);
        planner.BeginEvent("destination", remote.Id);
        planner.Completed("destination", remote.Id, observedStoryChanged: false);
        remote = remote with { ConditionSignature = "after" };
        planner.Observe(new("destination", "region"), [remote]);
        planner.ObserveNavigation("destination", "destination-nav", [remote]);
        Connect(planner, "source", exit.Id, "destination", "source-nav", "destination-nav");
        AutoPlayTravelGoal preferred = new("destination-nav", remote.Id, remote.ConditionSignature);
        string beforePlanning = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanStep plan = planner.PlanNavigation("source-nav", preferredGoal: preferred)!;

        Assert.Equal(retainsGoal ? exit.Id : retry.Id, plan.Event.Id);
        Assert.Equal(retainsGoal, plan.IsTravel);
        Assert.Equal(retainsGoal ? preferred : null, plan.Goal);
        Assert.Equal(beforePlanning, JsonSerializer.Serialize(planner.State));
        Assert.True(planner.State.Visits.Single(visit => visit.Visit.Key == "destination").Events.Single().Completed);
        if (remotePriority >= 0)
        {
            Assert.Equal(retry.Id, planner.PlanNavigation("source-nav")!.Event.Id);
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, false)]
    public void APreferredRefreshRetainsItsExistingProgressionThreshold(int localPriority, bool retainsRefresh)
    {
        AutoPlayPlanner planner = new(progressionOrder: (_, _) => localPriority);
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "exit");
        AutoPlayEvent frontier = new("frontier", AutoPlayEventKind.Interaction);
        planner.Observe(new("source", "region"), [exit, frontier]);
        planner.ObserveNavigation("source", "source-nav", [exit, frontier]);
        planner.Observe(new("destination", "region"), []);
        planner.ObserveNavigation("destination", "destination-nav", []);
        Connect(planner, "source", exit.Id, "destination", "source-nav", "destination-nav");
        AutoPlayTravelGoal preferred = new("destination-nav");

        AutoPlayPlanStep plan = planner.PlanNavigation("source-nav", needsRefresh: _ => true, preferredGoal: preferred)!;

        Assert.Equal(retainsRefresh ? exit.Id : frontier.Id, plan.Event.Id);
        Assert.Equal(retainsRefresh ? preferred : null, plan.Goal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ACompletedNewPredicateWithoutConnectivityProofGetsOneFreshNativeProbe(bool reachesDestination, bool changesSourceComponent)
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "before");
        AutoPlayEvent frontier = new("frontier", AutoPlayEventKind.Interaction);
        planner.Observe(new("source", "region"), [exit]);
        planner.ObserveNavigation("source", "source-nav", [exit]);
        planner.Observe(new("destination", "region"), [frontier]);
        planner.ObserveNavigation("destination", "destination-nav", [frontier]);
        Connect(planner, "source", "exit", "destination", "source-nav", "destination-nav");
        exit = exit with { ConditionSignature = "after" };
        string sourceNavigation = changesSourceComponent ? "new-source-nav" : "source-nav";
        planner.Observe(new("source", "region"), [exit]);
        planner.ObserveNavigation("source", sourceNavigation, [exit]);
        planner.Completed("source", "exit", observedStoryChanged: false);
        string beforePlanning = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanStep probe = Assert.IsType<AutoPlayPlanStep>(planner.PlanNavigation(sourceNavigation));

        Assert.Equal("exit", probe.Event.Id);
        Assert.Null(probe.Route);
        Assert.False(probe.IsTravel);
        Assert.Equal(beforePlanning, JsonSerializer.Serialize(planner.State));
        string actualVisit = reachesDestination ? "destination" : "source";
        string actualNavigation = reachesDestination ? "destination-nav" : sourceNavigation;
        planner.Completed("source", "exit", actualVisit, observedStoryChanged: false, selections: []);
        AutoPlayEventRoute actual = planner.State.Visits.Single(visit => visit.Visit.Key == "source").Events.Single().Routes.Last();
        planner.RecordNavigationRoute(sourceNavigation, actualNavigation, "exit", actual);
        AutoPlayPlanStep? next = planner.PlanNavigation(sourceNavigation);
        if (reachesDestination)
        {
            Assert.Equal("after", next!.Route!.ConditionSignature);
            Assert.Equal(new AutoPlayTravelGoal("destination-nav", "frontier"), next.Goal);
        }
        else
        {
            Assert.Null(next);
        }
    }

    [Fact]
    public void AvoidingARepeatedFirstStepLeavesItsObservedRouteAvailableForLaterPlans()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "exit");
        AutoPlayEvent alternate = new("alternate", AutoPlayEventKind.Interaction, ChangesStory: true);
        AutoPlayEvent frontier = new("frontier", AutoPlayEventKind.Interaction);
        planner.Observe(new("source", "region"), [exit, alternate]);
        planner.ObserveNavigation("source", "source-nav", [exit, alternate]);
        planner.Observe(new("destination", "region"), [frontier]);
        planner.ObserveNavigation("destination", "destination-nav", [frontier]);
        Connect(planner, "source", "exit", "destination", "source-nav", "destination-nav");

        Assert.Equal("exit", planner.PlanNavigation("source-nav")!.Event.Id);
        Assert.Equal("alternate", planner.PlanNavigation("source-nav", avoidFirstEvents: new HashSet<string> { "exit" })!.Event.Id);
        Assert.Equal("exit", planner.PlanNavigation("source-nav")!.Event.Id);
    }

    [Fact]
    public void RepeatedTravelForOneGoalCanStillServeAStoryEvent()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "exit");
        AutoPlayEvent story = new("story", AutoPlayEventKind.Interaction, ChangesStory: true, ConditionSignature: "story");
        planner.Observe(new("source", "region"), [exit]);
        planner.ObserveNavigation("source", "source-nav", [exit]);
        planner.Observe(new("destination", "region"), [story]);
        planner.ObserveNavigation("destination", "destination-nav", [story]);
        Connect(planner, "source", "exit", "destination", "source-nav", "destination-nav");

        AutoPlayPlanStep refresh = planner.PlanNavigation("source-nav", _ => true, "destination-nav")!;
        Assert.Equal(new AutoPlayTravelGoal("destination-nav"), refresh.Goal);
        AutoPlayPlanStep progress = planner.PlanNavigation("source-nav", _ => true, "destination-nav", canTravel: step => step.Goal != refresh.Goal)!;
        Assert.Equal("exit", progress.Event.Id);
        Assert.Equal(new AutoPlayTravelGoal("destination-nav", "story", "story"), progress.Goal);
        Assert.Null(planner.PlanNavigation("source-nav", _ => true, "destination-nav", canTravel: _ => false));

        AutoPlayEvent ordinary = new("ordinary", AutoPlayEventKind.Interaction);
        planner.Observe(new("source", "region"), [exit, ordinary]);
        planner.ObserveNavigation("source", "source-nav", [exit, ordinary]);
        Assert.Equal("ordinary", planner.PlanNavigation("source-nav", _ => true, "destination-nav")!.Event.Id);
        Assert.Equal(refresh.Goal, planner.PlanNavigation("source-nav", _ => true, "destination-nav", preferredGoal: refresh.Goal)!.Goal);
        Assert.Equal("ordinary", planner.PlanNavigation("source-nav", _ => true, "destination-nav", canTravel: _ => false, preferredGoal: refresh.Goal)!.Event.Id);
    }

    [Fact]
    public void ARepeatedFirstHopCanBeReplacedByAnAlternatePathToTheSameGoal()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent direct = new("direct", AutoPlayEventKind.Transition, ConditionSignature: "direct");
        AutoPlayEvent alternate = new("alternate", AutoPlayEventKind.Transition, ConditionSignature: "alternate");
        AutoPlayEvent onward = new("onward", AutoPlayEventKind.Transition, ConditionSignature: "onward");
        AutoPlayEvent story = new("story", AutoPlayEventKind.Interaction, ChangesStory: true);
        planner.Observe(new("source", "region"), [direct, alternate]);
        planner.ObserveNavigation("source", "source-nav", [direct, alternate]);
        planner.Observe(new("middle", "region"), [onward]);
        planner.ObserveNavigation("middle", "middle-nav", [onward]);
        planner.Observe(new("destination", "region"), [story]);
        planner.ObserveNavigation("destination", "destination-nav", [story]);
        Connect(planner, "source", "direct", "destination", "source-nav", "destination-nav");
        Connect(planner, "source", "alternate", "middle", "source-nav", "middle-nav");
        Connect(planner, "middle", "onward", "destination", "middle-nav", "destination-nav");

        AutoPlayPlanStep usual = planner.PlanNavigation("source-nav")!;
        AutoPlayPlanStep reroute = planner.PlanNavigation("source-nav", canTravel: step => step.Event.Id != "direct")!;
        Assert.Equal("direct", usual.Event.Id);
        Assert.Equal("alternate", reroute.Event.Id);
        Assert.Equal(usual.Goal, reroute.Goal);
    }

    [Fact]
    public void ARemoteLocalTransitionCanGuideTravelButRequiresFreshObservationAtItsSource()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent entry = new("entry", AutoPlayEventKind.Transition, ConditionSignature: "entry");
        AutoPlayEvent unlock = new("unlock", AutoPlayEventKind.Interaction, ConditionSignature: "locked");
        AutoPlayEvent story = new("story", AutoPlayEventKind.Interaction, ChangesStory: true, ConditionSignature: "story");
        planner.Observe(new("outside", "region"), [entry]);
        planner.ObserveNavigation("outside", "outside-nav", [entry]);
        planner.Observe(new("inside", "region"), [unlock, story]);
        planner.ObserveNavigation("inside", "locked-nav", [unlock]);
        planner.ObserveNavigation("inside", "open-nav", [story]);
        Connect(planner, "outside", "entry", "inside", "outside-nav", "locked-nav");
        Connect(planner, "inside", "unlock", "inside", "locked-nav", "open-nav");
        planner.Observe(new("inside", "region"), [unlock with { ConditionSignature = "other-local-state" }, story]);

        Assert.Null(planner.PlanNavigation("outside-nav"));
        Assert.Equal("entry", planner.PlanNavigation("outside-nav", allowRemoteConditionRoutes: true)!.Event.Id);
        Assert.Null(planner.PlanNavigation("locked-nav", allowRemoteConditionRoutes: true));
        planner.Observe(new("inside", "region"), [unlock]);
        Assert.Equal("unlock", planner.PlanNavigation("locked-nav")!.Event.Id);
    }

    [Fact]
    public void ARemoteFieldTransitionCanGuideAnApproachWithoutAuthorizingItsOldChoicesLocally()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent entry = new("entry", AutoPlayEventKind.Transition, ConditionSignature: "entry");
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "previous");
        AutoPlayEvent frontier = new("frontier", AutoPlayEventKind.Interaction);
        planner.Observe(new("outside", "region"), [entry]);
        planner.ObserveNavigation("outside", "outside-nav", [entry]);
        planner.Observe(new("corridor", "region"), [exit]);
        planner.ObserveNavigation("corridor", "corridor-nav", [exit]);
        planner.Observe(new("room", "region"), [frontier]);
        planner.ObserveNavigation("room", "room-nav", [frontier]);
        Connect(planner, "outside", "entry", "corridor", "outside-nav", "corridor-nav");
        Connect(planner, "corridor", "exit", "room", "corridor-nav", "room-nav");
        planner.Observe(new("corridor", "region"), [exit with { ConditionSignature = "different-entry" }]);

        Assert.Null(planner.PlanNavigation("outside-nav"));
        AutoPlayPlanStep approach = Assert.IsType<AutoPlayPlanStep>(planner.PlanNavigation("outside-nav", allowRemoteConditionRoutes: true));
        Assert.Equal("entry", approach.Event.Id);
        Assert.Equal("entry", approach.Route!.ConditionSignature);
        Assert.Equal(new AutoPlayTravelGoal("room-nav", "frontier"), approach.Goal);
        Assert.Null(planner.PlanNavigation("corridor-nav", allowRemoteConditionRoutes: true));
    }

    [Fact]
    public void ReobservingARemoteComponentDoesNotEraseItsHistoricalPredicateAlternatives()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent entry = new("entry", AutoPlayEventKind.Transition, ConditionSignature: "entry");
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "open");
        AutoPlayEvent frontier = new("frontier", AutoPlayEventKind.Interaction);
        planner.Observe(new("outside", "region"), [entry]);
        planner.ObserveNavigation("outside", "outside-nav", [entry]);
        planner.Observe(new("corridor", "region"), [exit]);
        planner.ObserveNavigation("corridor", "corridor-nav", [exit]);
        planner.Observe(new("room", "region"), [frontier]);
        planner.ObserveNavigation("room", "room-nav", [frontier]);
        planner.Observe(new("dead-end", "region"), []);
        planner.ObserveNavigation("dead-end", "dead-end-nav", []);
        Connect(planner, "outside", "entry", "corridor", "outside-nav", "corridor-nav");
        Connect(planner, "corridor", "exit", "room", "corridor-nav", "room-nav");
        exit = exit with { ConditionSignature = "closed" };
        planner.Observe(new("corridor", "region"), [exit]);
        planner.ObserveNavigation("corridor", "corridor-nav", [exit]);
        Connect(planner, "corridor", "exit", "dead-end", "corridor-nav", "dead-end-nav");
        string before = JsonSerializer.Serialize(planner.State);

        Assert.Null(planner.PlanNavigation("outside-nav"));
        AutoPlayPlanStep approach = Assert.IsType<AutoPlayPlanStep>(planner.PlanNavigation("outside-nav", allowRemoteConditionRoutes: true));
        Assert.Equal("entry", approach.Event.Id);
        Assert.Equal("entry", approach.Route!.ConditionSignature);
        Assert.Equal(new AutoPlayTravelGoal("room-nav", "frontier"), approach.Goal);
        Assert.Null(planner.PlanNavigation("corridor-nav", allowRemoteConditionRoutes: true));
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Fact]
    public void AnUnprovedRemoteComponentCanBeRevisitedForAFreshTransitionProbe()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent entry = new("entry", AutoPlayEventKind.Transition, ConditionSignature: "entry");
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "old");
        planner.Observe(new("outside", "region"), [entry]);
        planner.ObserveNavigation("outside", "outside-nav", [entry]);
        planner.Observe(new("inside", "region"), [exit]);
        planner.ObserveNavigation("inside", "old-nav", [exit]);
        planner.ObserveNavigation("inside", "new-nav", [exit with { ConditionSignature = "unproved" }]);
        planner.Observe(new("destination", "region"), []);
        planner.ObserveNavigation("destination", "destination-nav", []);
        Connect(planner, "inside", "exit", "destination", "old-nav", "destination-nav");
        Connect(planner, "outside", "entry", "inside", "outside-nav", "new-nav");
        planner.Completed("inside", "exit", entrySignature: "unproved", entrySignatureAuthoritative: true);

        Assert.Null(planner.PlanNavigation("outside-nav"));
        AutoPlayPlanStep approach = Assert.IsType<AutoPlayPlanStep>(planner.PlanNavigation("outside-nav", allowRemoteConditionRoutes: true));
        Assert.Equal("entry", approach.Event.Id);
        Assert.Equal("entry", approach.Route!.ConditionSignature);
        Assert.Equal(new AutoPlayTravelGoal("new-nav", "exit", "unproved"), approach.Goal);
        Assert.Null(planner.PlanNavigation("new-nav", allowRemoteConditionRoutes: true));
        planner.Observe(new("inside", "region"), [exit with { ConditionSignature = "unproved" }]);
        AutoPlayPlanStep localProbe = Assert.IsType<AutoPlayPlanStep>(planner.PlanNavigation("new-nav"));
        Assert.Equal("exit", localProbe.Event.Id);
        Assert.Null(localProbe.Route);
        Assert.False(localProbe.IsTravel);
    }

    [Fact]
    public void ARealRoundTripCanReturnToAnotherPredicateStateOfTheSameComponent()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "open");
        AutoPlayEvent back = new("back", AutoPlayEventKind.Transition, ConditionSignature: "back");
        AutoPlayEvent frontier = new("frontier", AutoPlayEventKind.Interaction);
        planner.Observe(new("corridor", "region"), [exit]);
        planner.ObserveNavigation("corridor", "corridor-open-nav", [exit]);
        planner.Observe(new("room", "region"), [frontier]);
        planner.ObserveNavigation("room", "room-nav", [frontier]);
        planner.Observe(new("detour", "region"), [back]);
        planner.ObserveNavigation("detour", "detour-nav", [back]);
        Connect(planner, "corridor", "exit", "room", "corridor-open-nav", "room-nav");
        exit = exit with { ConditionSignature = "closed" };
        planner.Observe(new("corridor", "region"), [exit]);
        planner.ObserveNavigation("corridor", "corridor-closed-nav", [exit]);
        Connect(planner, "corridor", "exit", "detour", "corridor-closed-nav", "detour-nav");
        Connect(planner, "detour", "back", "corridor", "detour-nav", "corridor-open-nav");
        string before = JsonSerializer.Serialize(planner.State);

        Assert.Null(planner.PlanNavigation("corridor-closed-nav"));
        AutoPlayPlanStep approach = Assert.IsType<AutoPlayPlanStep>(planner.PlanNavigation("corridor-closed-nav", allowRemoteConditionRoutes: true));
        Assert.Equal("exit", approach.Event.Id);
        Assert.Equal("closed", approach.Route!.ConditionSignature);
        Assert.Equal("detour", approach.Route.DestinationVisitKey);
        Assert.Equal(new AutoPlayTravelGoal("room-nav", "frontier"), approach.Goal);
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Fact]
    public void AStoryEventPrecedesTopologyOnlyRediscovery()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        planner.State.NavigationRoutes.RemoveAll(edge => edge.SourceKey == "main");
        AutoPlayEvent exit = Event(planner, "165:142", "165:gateway:5");
        AutoPlayEvent story = new("story", AutoPlayEventKind.Interaction, ChangesStory: true, ConditionSignature: "story");
        planner.Observe(new("165:142", "garden"), [exit, story]);
        planner.ObserveNavigation("165:142", "main", [exit, story]);

        Assert.Equal("story", planner.PlanNavigation("main", _ => false)!.Event.Id);
    }

    [Fact]
    public void ObservingTheWestComponentDoesNotEraseTheMainComponentsAuthenticatedExit()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayEvent mainExit = Event(planner, "165:142", "165:gateway:5");
        AutoPlayEvent westExit = Event(planner, "165:142", "165:gateway:3");
        planner.Observe(new("165:142", "garden"), [westExit]);
        planner.ObserveNavigation("165:142", "west", [westExit]);
        string before = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanStep main = planner.PlanNavigation("main")!;

        Assert.False(planner.State.Visits.Single(visit => visit.Visit.Key == "165:142").Events.Single(item => item.Event.Id == mainExit.Id).Available);
        Assert.Equal("165:142", main.VisitKey);
        Assert.Equal(mainExit.Id, main.Event.Id);
        Assert.True(main.IsTravel);
        Assert.Equal("172:142", main.Route!.DestinationVisitKey);
        Assert.Null(planner.PlanNavigation("west"));
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("west"));
        Assert.Equal(1, planner.ReachableNavigationFrontierCount("main"));
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWholeVisitObservationRetiresAnAbsentHistoricalFrontierWithoutErasingForwardCoverage(bool allowRemoteConditionRoutes)
    {
        AutoPlayPlanner planner = new(observationsCoverWholeVisit: true);
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "exit");
        AutoPlayEvent absent = new("absent", AutoPlayEventKind.Interaction, ConditionSignature: "absent");
        AutoPlayEvent forward = new("forward", AutoPlayEventKind.Transition, ConditionSignature: "forward", Order: 10001);
        planner.Observe(new("source", "region"), [exit]);
        planner.ObserveNavigation("source", "source-nav", [exit]);
        planner.Observe(new("destination", "region"), [absent, forward]);
        planner.ObserveNavigation("destination", "old-nav", [absent, forward]);
        Connect(planner, "source", "exit", "destination", "source-nav", "old-nav");
        planner.Observe(new("destination", "region"), [forward]);
        planner.ObserveNavigation("destination", "new-nav", [forward]);
        string before = JsonSerializer.Serialize(planner.State);
        AutoPlayPlanner restored = new(JsonSerializer.Deserialize<AutoPlayPlannerState>(before)!, observationsCoverWholeVisit: true);
        AutoPlayTravelGoal staleGoal = new("old-nav", "absent", "absent");

        AutoPlayPlanStep plan = restored.PlanNavigation("source-nav", allowRemoteConditionRoutes: allowRemoteConditionRoutes, preferredGoal: staleGoal)!;

        Assert.Equal("exit", plan.Event.Id);
        Assert.Equal(new AutoPlayTravelGoal("old-nav", "forward", "forward"), plan.Goal);
        Assert.Equal(1, restored.ReachableNavigationFrontierCount("source-nav"));
        Assert.False(restored.State.Visits.Single(visit => visit.Visit.Key == "destination").Events.Single(item => item.Event.Id == "absent").Completed);
        Assert.Equal(before, JsonSerializer.Serialize(restored.State));
    }

    [Fact]
    public void AnotherActualIngressCanReachTheMainComponentWithoutCrossingDisconnectedGeometry()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        // This is a generic graph test; the connector is not a claim about an original field route.
        planner.Observe(new("168:142", "garden"), [new("connector", AutoPlayEventKind.Transition, ConditionSignature: "connector")]);
        planner.ObserveNavigation("168:142", "outside", [Event(planner, "168:142", "connector")]);
        planner.Observe(new("connector:142", "garden"), [new("other-ingress", AutoPlayEventKind.Transition, ConditionSignature: "ingress")]);
        planner.ObserveNavigation("connector:142", "connector", [Event(planner, "connector:142", "other-ingress")]);
        Connect(planner, "168:142", "connector", "connector:142", "outside", "connector");
        Connect(planner, "connector:142", "other-ingress", "165:142", "connector", "main");

        AutoPlayPlanStep first = planner.PlanNavigation("west")!;

        Assert.Equal("165:gateway:3", first.Event.Id);
        Assert.Equal("168:142", first.Route!.DestinationVisitKey);
        Assert.Equal("connector", planner.PlanNavigation("outside")!.Event.Id);
        Assert.Equal("other-ingress", planner.PlanNavigation("connector")!.Event.Id);
        Assert.Equal("165:gateway:5", planner.PlanNavigation("main")!.Event.Id);
        Assert.Equal(1, planner.ReachableNavigationFrontierCount("west"));
    }

    [Fact]
    public void EventCompletionAndChoiceCoverageRemainSharedAcrossNavigationObservations()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayEvent mainExit = Event(planner, "165:142", "165:gateway:5");
        AutoPlayEvent westExit = Event(planner, "165:142", "165:gateway:3");
        AutoPlayEvent talk = new("shared-talk", AutoPlayEventKind.Interaction, ConditionSignature: "same-input");
        planner.Observe(new("165:142", "garden"), [mainExit, westExit, talk]);
        planner.ObserveNavigation("165:142", "main", [mainExit, talk]);
        planner.ObserveNavigation("165:142", "west", [westExit, talk]);
        planner.ObserveChoice("one-native-prompt", 2);
        Assert.Equal("shared-talk", planner.PlanNavigation("west")!.Event.Id);

        planner.Completed("165:142", "shared-talk");
        planner.ObserveNavigation("165:142", "main", [mainExit, talk]);
        planner.ObserveNavigation("165:142", "west", [westExit, talk]);

        Assert.Null(planner.PlanNavigation("west"));
        Assert.Equal("165:gateway:5", planner.PlanNavigation("main")!.Event.Id);
        Assert.Single(planner.State.Choices);
        Assert.Single(planner.State.Visits.Single(visit => visit.Visit.Key == "165:142").Events, item => item.Event.Id == "shared-talk");
    }

    [Fact]
    public void RetiringTheAggregateRouteAlsoRemovesItsNavigationEdgeFromTraversal()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayEventCoverage entry = planner.State.Visits.Single(visit => visit.Visit.Key == "165:142").Events.Single(item => item.Event.Id == "165:gateway:5");
        planner.RetireTravelRoute("165:142", entry.Event.Id, Assert.Single(entry.Routes), "unexpected-prompt", 0, 1, []);
        string before = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanStep rediscover = planner.PlanNavigation("main")!;

        Assert.False(rediscover.IsTravel);
        Assert.Null(rediscover.Route);
        Assert.Equal(entry.Event.Id, rediscover.Event.Id);
        Assert.Equal(1, planner.ReachableNavigationFrontierCount("main"));
        Assert.Null(planner.PlanNavigation("west"));
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Fact]
    public void AnUnconfirmedLegacyRouteIsProbedWithoutInventingADestinationComponent()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        planner.State.NavigationRoutes.RemoveAll(edge => edge.SourceKey == "main");
        string before = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanStep probe = planner.PlanNavigation("main")!;

        Assert.True(probe.IsTravel);
        Assert.True(probe.IsNavigationProbe);
        Assert.Equal("165:142", probe.VisitKey);
        Assert.Equal("172:142", probe.Route!.DestinationVisitKey);
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main"));
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main", "165:142", "165:gateway:5"));
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
        planner.Completed("172:142", "pending");
        planner.RecordNavigationRoute("main", "destination", "165:gateway:5", probe.Route);
        Assert.Null(planner.PlanNavigation("main"));
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main"));
    }

    [Fact]
    public void ANewOrdinaryInteractionPrecedesAnEarlierSortedCompletedRouteProbe()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayEvent earlier = Event(planner, "165:142", "165:gateway:5") with { Kind = AutoPlayEventKind.Interaction };
        AutoPlayEvent ordinary = new("z-new-interaction", AutoPlayEventKind.Interaction, ConditionSignature: "new-native-input");
        planner.Observe(new("165:142", "garden"), [earlier, Event(planner, "165:142", "165:gateway:3"), ordinary]);
        planner.ObserveNavigation("165:142", "main", [earlier, ordinary]);
        planner.State.NavigationRoutes.RemoveAll(edge => edge.SourceKey == "main");
        string before = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanStep selected = planner.PlanNavigation("main")!;

        Assert.Equal(ordinary.Id, selected.Event.Id);
        Assert.False(selected.IsTravel);
        Assert.Null(selected.Route);
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Fact]
    public void ALegacyRouteWithoutAnObservedDestinationAggregateDoesNotProduceAProbe()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        planner.State.NavigationRoutes.Clear();
        planner.State.NavigationVisits.RemoveAll(visit => visit.Key != "main");
        planner.State.Visits.RemoveAll(visit => visit.Visit.Key != "165:142");
        string before = JsonSerializer.Serialize(planner.State);

        Assert.Null(planner.PlanNavigation("main"));
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main"));
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Theory]
    [InlineData("blocked")]
    [InlineData("native-unavailable")]
    [InlineData("participant-deferred")]
    [InlineData("changed-condition")]
    [InlineData("changed-story")]
    public void NavigationNeverClearsSharedGuardsOrProbesAnIneligibleRoute(string reason)
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayEventCoverage entry = planner.State.Visits.Single(visit => visit.Visit.Key == "165:142").Events.Single(item => item.Event.Id == "165:gateway:5");
        switch (reason)
        {
            case "blocked":
                planner.Block("165:142", entry.Event.Id, "The actual native entrance is unavailable.");
                break;
            case "native-unavailable":
                entry.Unavailable = true;
                break;
            case "participant-deferred":
                entry.PolicyDeferred = true;
                break;
            case "changed-condition":
                entry.Event = entry.Event with { ConditionSignature = "new-input" };
                break;
            case "changed-story":
                entry.Routes[0] = entry.Routes[0] with { ObservedStoryChanged = true };
                break;
        }
        string before = JsonSerializer.Serialize(planner.State);

        Assert.Null(planner.PlanNavigation("main"));
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main"));
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Fact]
    public void AChangedResourceExcludesItsVertexButKeepsHistoricalMetadataForRediscovery()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        string before = JsonSerializer.Serialize(planner.State);
        bool Current(AutoPlayNavigationVisit visit) => visit.Key != "destination";

        AutoPlayPlanStep probe = planner.PlanNavigation("main", isCurrent: Current)!;

        Assert.True(probe.IsTravel);
        Assert.Equal("172:142", probe.Route!.DestinationVisitKey);
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main", isCurrent: Current));
        Assert.Null(planner.PlanNavigation("main", isCurrent: visit => visit.Key != "main"));
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main", isCurrent: visit => visit.Key != "main"));
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Fact]
    public void RefreshCallbacksUseNavigationIdentityWhilePolicyAndReturnedActionsUseAggregateIdentity()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        planner.Completed("172:142", "pending");
        HashSet<string> policyVisits = [];
        planner = new(planner.State, phaseOrder: (visit, _) =>
        {
            policyVisits.Add(visit.Key);
            return 0;
        });

        AutoPlayPlanStep refresh = planner.PlanNavigation("main", visit => visit.Key == "destination")!;

        Assert.Equal("destination", refresh.RefreshVisitKey);
        Assert.Equal("165:142", refresh.VisitKey);
        Assert.Equal("172:142", refresh.Route!.DestinationVisitKey);
        Assert.Contains("172:142", policyVisits);
        Assert.All(policyVisits, key => Assert.Contains(key, new[] { "165:142", "168:142", "172:142" }));
        Assert.Equal(1, planner.ReachableNavigationFrontierCount("main", needsRefresh: visit => visit.Key == "destination"));
    }

    [Fact]
    public void AnActualWithinFieldRouteCanConnectTwoDifferentComponents()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayEvent westExit = Event(planner, "165:142", "165:gateway:3");
        AutoPlayEvent ladder = new("native-ladder", AutoPlayEventKind.Interaction, ConditionSignature: "ladder-input");
        planner.Observe(new("165:142", "garden"), [Event(planner, "165:142", "165:gateway:5"), westExit, ladder]);
        planner.ObserveNavigation("165:142", "west", [westExit, ladder]);
        planner.Completed("165:142", ladder.Id, "165:142", observedStoryChanged: false, selections: []);
        planner.RecordNavigationRoute("west", "main", ladder.Id, planner.State.Visits.Single(visit => visit.Visit.Key == "165:142").Events.Single(item => item.Event.Id == ladder.Id).Routes.Single());

        AutoPlayPlanStep step = planner.PlanNavigation("west")!;

        Assert.Equal(ladder.Id, step.Event.Id);
        Assert.True(step.IsTravel);
        Assert.Equal("165:142", step.Route!.DestinationVisitKey);
    }

    [Fact]
    public void ProbePriorityDoesNotMakeAnUnknownStoryChangingRouteTraversable()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayEventCoverage entry = planner.State.Visits.Single(visit => visit.Visit.Key == "165:142").Events.Single(item => item.Event.Id == "165:gateway:5");
        entry.Event = entry.Event with { ChangesStory = true };
        planner.ObserveNavigation("165:142", "main", [entry.Event]);
        planner.State.NavigationRoutes.RemoveAll(edge => edge.SourceKey == "main");
        planner.Observe(new("other:142", "garden"), [new("other-pending", AutoPlayEventKind.Interaction)]);
        planner.ObserveNavigation("other:142", "other", [Event(planner, "other:142", "other-pending")]);
        AutoPlayEventRoute unknown = new("other:142", entry.Event.ConditionSignature, null, []);
        entry.Routes.Add(unknown);
        planner.RecordNavigationRoute("main", "other", entry.Event.Id, unknown);

        AutoPlayPlanStep probe = planner.PlanNavigation("main")!;

        Assert.Equal("172:142", probe.Route!.DestinationVisitKey);
        Assert.True(probe.Event.ChangesStory);
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main"));
    }

    [Fact]
    public void NavigationReceiptsSurviveColdMetadataRestoreWithoutDuplicatingCoverage()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        planner.Observe(new("165:142", "garden"), [Event(planner, "165:142", "165:gateway:3")]);
        string before = JsonSerializer.Serialize(planner.State);
        AutoPlayPlanner restored = new(JsonSerializer.Deserialize<AutoPlayPlannerState>(before)!);

        Assert.Equal("165:gateway:5", restored.PlanNavigation("main")!.Event.Id);
        Assert.Null(restored.PlanNavigation("west"));
        Assert.Equal(before, JsonSerializer.Serialize(restored.State));
    }

    [Fact]
    public void AnActualNewEndpointMakesTheOldStickyGoalUnreachableWithoutChangingAggregateCoverage()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        planner.Completed("172:142", "pending");
        planner.ObserveNavigation("172:142", "destination-new", [Event(planner, "172:142", "pending")]);
        AutoPlayNavigationRoute previous = planner.State.NavigationRoutes.Single(edge => edge.SourceKey == "main");
        string aggregateBefore = JsonSerializer.Serialize(planner.State.Visits);
        Assert.Equal("destination", planner.PlanNavigation("main", visit => visit.Key == "destination", "destination")!.RefreshVisitKey);

        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);

        Assert.DoesNotContain(planner.State.NavigationRoutes, edge => edge.SourceKey == "main" && edge.DestinationKey == "destination");
        AutoPlayRetiredNavigationRoute retired = Assert.Single(planner.State.NavigationRetirements);
        Assert.Equal(previous, retired.Route);
        Assert.Equal("destination-new", retired.ActualDestinationKey);
        AutoPlayPlanStep refresh = planner.PlanNavigation("main", visit => visit.Key is "destination" or "destination-new", "destination")!;
        Assert.Equal("destination-new", refresh.RefreshVisitKey);
        Assert.Equal("172:142", refresh.Route!.DestinationVisitKey);
        Assert.Equal(1, planner.ReachableNavigationFrontierCount("main", needsRefresh: visit => visit.Key is "destination" or "destination-new"));
        Assert.Equal(aggregateBefore, JsonSerializer.Serialize(planner.State.Visits));
    }

    [Fact]
    public void EndpointReplacementPreservesOtherSourceComponentsAndRecordedSelections()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationRoute previous = planner.State.NavigationRoutes.Single(edge => edge.SourceKey == "main");
        planner.ObserveNavigation("165:142", "other-source", [Event(planner, "165:142", previous.EventId)]);
        planner.ObserveNavigation("172:142", "destination-new", [Event(planner, "172:142", "pending")]);
        planner.RecordNavigationRoute("other-source", "destination", previous.EventId, previous.Route);
        planner.Completed("165:142", previous.EventId, "172:142", observedStoryChanged: false, selections: [new("actual-choice", 2)]);
        AutoPlayEventRoute otherSelection = planner.State.Visits.Single(visit => visit.Visit.Key == "165:142").Events.Single(item => item.Event.Id == previous.EventId).Routes.Single(route => route.Selections!.Count == 1);
        planner.RecordNavigationRoute("main", "destination", previous.EventId, otherSelection);

        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);

        Assert.Contains(planner.State.NavigationRoutes, edge => edge.SourceKey == "other-source" && edge.DestinationKey == "destination");
        Assert.Contains(planner.State.NavigationRoutes, edge => edge.SourceKey == "main" && edge.DestinationKey == "destination" && edge.Route.Selections!.SequenceEqual(otherSelection.Selections!));
        Assert.Contains(planner.State.NavigationRoutes, edge => edge.SourceKey == "west" && edge.DestinationKey == "outside");
        Assert.Single(planner.State.NavigationRetirements);
    }

    [Fact]
    public void AnAlreadyKnownActualEndpointStillRetiresContradictionsWithoutDuplicatingHistory()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationRoute previous = planner.State.NavigationRoutes.Single(edge => edge.SourceKey == "main");
        planner.ObserveNavigation("172:142", "destination-new", [Event(planner, "172:142", "pending")]);
        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);
        planner.State.NavigationRoutes.Add(previous);

        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);
        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);

        Assert.Single(planner.State.NavigationRetirements);
        Assert.Single(planner.State.NavigationRoutes, edge => edge.SourceKey == "main");
        Assert.DoesNotContain(planner.State.NavigationRoutes, edge => edge.SourceKey == "main" && edge.DestinationKey == "destination");
    }

    [Fact]
    public void RepeatingAnAuthenticatedEdgeAfterSourceObservationChangesIsIdempotentAndDoesNotMakeItTraversable()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationRoute previous = planner.State.NavigationRoutes.Single(edge => edge.SourceKey == "main");
        AutoPlayEvent changed = Event(planner, "165:142", previous.EventId) with { ConditionSignature = "changed-input" };
        planner.Observe(new("165:142", "garden"), [changed, Event(planner, "165:142", "165:gateway:3")]);
        planner.ObserveNavigation("165:142", "main", [changed]);
        planner.Completed("165:142", previous.EventId);
        string before = JsonSerializer.Serialize(planner.State);

        planner.RecordNavigationRoute(previous.SourceKey, previous.DestinationKey, previous.EventId, previous.Route);
        planner.RecordNavigationRoute(previous.SourceKey, previous.DestinationKey, previous.EventId, previous.Route);

        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
        AutoPlayPlanStep probe = Assert.IsType<AutoPlayPlanStep>(planner.PlanNavigation("main"));
        Assert.Null(probe.Route);
        Assert.False(probe.IsTravel);
        Assert.Equal(0, planner.ReachableNavigationFrontierCount("main"));
        Assert.Equal("changed-input", Event(planner, "165:142", previous.EventId).ConditionSignature);
        Assert.Equal("changed-input", planner.State.NavigationVisits.Single(visit => visit.Key == "main").Events.Single().ConditionSignature);
    }

    [Fact]
    public void AChangedSourceObservationCannotAuthenticateANewEndpointForAnOldCondition()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationRoute previous = planner.State.NavigationRoutes.Single(edge => edge.SourceKey == "main");
        AutoPlayEvent changed = Event(planner, "165:142", previous.EventId) with { ConditionSignature = "changed-input" };
        planner.ObserveNavigation("165:142", "main", [changed]);
        planner.ObserveNavigation("172:142", "destination-new", [Event(planner, "172:142", "pending")]);
        string before = JsonSerializer.Serialize(planner.State);

        Assert.Throws<InvalidOperationException>(() => planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route));

        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Fact]
    public void ExecutedSourceSurvivesAReplacedObservationForTheSameField()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent talk = new("talk", AutoPlayEventKind.Interaction, ConditionSignature: "entry", Variants: ["talk:0"]);
        planner.Observe(new("room", "region"), [talk]);
        planner.ObserveNavigation("room", "before", [talk]);
        planner.Completed("room", talk.Id, "room", observedStoryChanged: false, targetId: "talk:0");
        AutoPlayEventRoute route = planner.State.Visits.Single().Events.Single().Routes.Single();
        planner.ObserveNavigation("room", "before", []);
        planner.ObserveNavigation("room", "after", []);

        Assert.Throws<InvalidOperationException>(() => planner.RecordNavigationRoute("before", "after", talk.Id, route, new("before", talk.Id, "entry", "talk:1")));
        planner.RecordNavigationRoute("before", "after", talk.Id, route, new("before", talk.Id, "entry", "talk:0"));

        Assert.Single(planner.State.NavigationRoutes);
        Assert.Empty(planner.State.NavigationVisits.Single(visit => visit.Key == "before").Events);
    }

    [Fact]
    public void AnAuthenticatedDuplicateWithChangedSourceStillRetiresContradictoryEndpoints()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationRoute previous = planner.State.NavigationRoutes.Single(edge => edge.SourceKey == "main");
        planner.ObserveNavigation("172:142", "destination-new", [Event(planner, "172:142", "pending")]);
        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);
        planner.State.NavigationRoutes.Add(previous);
        planner.ObserveNavigation("165:142", "main", [Event(planner, "165:142", previous.EventId) with { ConditionSignature = "changed-input" }]);
        string aggregateBefore = JsonSerializer.Serialize(planner.State.Visits);

        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);
        string after = JsonSerializer.Serialize(planner.State);
        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);

        Assert.Equal(after, JsonSerializer.Serialize(planner.State));
        Assert.Equal(aggregateBefore, JsonSerializer.Serialize(planner.State.Visits));
        Assert.Single(planner.State.NavigationRetirements);
        Assert.Single(planner.State.NavigationRoutes, edge => edge.SourceKey == "main");
        Assert.DoesNotContain(planner.State.NavigationRoutes, edge => edge.SourceKey == "main" && edge.DestinationKey == "destination");
    }

    [Fact]
    public void AReplacedNavigationEndpointAndItsHistorySurviveColdRestore()
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationRoute previous = planner.State.NavigationRoutes.Single(edge => edge.SourceKey == "main");
        planner.ObserveNavigation("172:142", "destination-new", [Event(planner, "172:142", "pending")]);
        planner.RecordNavigationRoute("main", "destination-new", previous.EventId, previous.Route);
        planner.Completed("172:142", "pending");
        string before = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanner restored = new(JsonSerializer.Deserialize<AutoPlayPlannerState>(before)!);

        Assert.Single(restored.State.NavigationRetirements);
        Assert.Null(restored.PlanNavigation("main", visit => visit.Key == "destination", "destination"));
        Assert.Equal("destination-new", restored.PlanNavigation("main", visit => visit.Key == "destination-new", "destination")!.RefreshVisitKey);
        Assert.Equal(before, JsonSerializer.Serialize(restored.State));
    }

    [Theory]
    [InlineData("wrong-source")]
    [InlineData("wrong-destination")]
    [InlineData("unrecorded-route")]
    public void InvalidActualEndpointProofDoesNotRetireOrChangeAnyNavigationHistory(string reason)
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationRoute previous = planner.State.NavigationRoutes.Single(edge => edge.SourceKey == "main");
        planner.ObserveNavigation("172:142", "destination-new", [Event(planner, "172:142", "pending")]);
        string source = reason == "wrong-source" ? "west" : "main";
        string destination = reason == "wrong-destination" ? "outside" : "destination-new";
        AutoPlayEventRoute route = reason == "unrecorded-route" ? previous.Route with { Selections = [new("unknown-choice", 1)] } : previous.Route;
        string before = JsonSerializer.Serialize(planner.State);

        Assert.Throws<InvalidOperationException>(() => planner.RecordNavigationRoute(source, destination, previous.EventId, route));

        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndexedEndpointLookupsStillRejectDuplicateVerticesEvenWhenTheirResourceIsExcluded(bool excludeResource)
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationVisit destination = planner.State.NavigationVisits.Single(visit => visit.Key == "destination");
        planner.State.NavigationVisits.Add(destination);
        string before = JsonSerializer.Serialize(planner.State);

        Assert.Throws<InvalidOperationException>(() => planner.PlanNavigation("main", isCurrent: visit => !excludeResource || visit.Key != destination.Key));

        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Theory]
    [InlineData("source")]
    [InlineData("destination")]
    public void IndexedEndpointLookupsKeepIgnoringEdgesWithUnknownVertices(string missing)
    {
        AutoPlayPlanner planner = CreateTwoComponents();
        AutoPlayNavigationRoute edge = planner.State.NavigationRoutes.Single(item => item.SourceKey == "main");
        planner.State.NavigationRoutes.Add(edge with { SourceKey = missing == "source" ? "unknown-source" : edge.SourceKey, DestinationKey = missing == "destination" ? "unknown-destination" : edge.DestinationKey });
        string before = JsonSerializer.Serialize(planner.State);

        AutoPlayPlanStep plan = planner.PlanNavigation("main")!;

        Assert.Equal(edge.EventId, plan.Event.Id);
        Assert.Equal(edge.Route.DestinationVisitKey, plan.Route!.DestinationVisitKey);
        Assert.Equal(1, planner.ReachableNavigationFrontierCount("main"));
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    private static AutoPlayEvent Event(AutoPlayPlanner planner, string visit, string eventId)
    {
        return planner.State.Visits.Single(item => item.Visit.Key == visit).Events.Single(item => item.Event.Id == eventId).Event;
    }

    private static void Connect(AutoPlayPlanner planner, string source, string eventId, string destination, string sourceNavigation, string destinationNavigation)
    {
        planner.Completed(source, eventId, destination, observedStoryChanged: false, selections: []);
        AutoPlayEventRoute route = planner.State.Visits.Single(visit => visit.Visit.Key == source).Events.Single(item => item.Event.Id == eventId).Routes.Last();
        planner.RecordNavigationRoute(sourceNavigation, destinationNavigation, eventId, route);
    }

    private static AutoPlayPlanner CreateTwoComponents()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent main = new("165:gateway:5", AutoPlayEventKind.Transition, ConditionSignature: "main-input");
        AutoPlayEvent west = new("165:gateway:3", AutoPlayEventKind.Transition, ConditionSignature: "west-input");
        planner.Observe(new("165:142", "garden"), [main, west]);
        planner.Observe(new("172:142", "garden"), [new("pending", AutoPlayEventKind.Interaction)]);
        planner.Observe(new("168:142", "garden"), []);
        planner.ObserveNavigation("165:142", "main", [main]);
        planner.ObserveNavigation("165:142", "west", [west]);
        planner.ObserveNavigation("172:142", "destination", [Event(planner, "172:142", "pending")]);
        planner.ObserveNavigation("168:142", "outside", []);
        Connect(planner, "165:142", main.Id, "172:142", "main", "destination");
        Connect(planner, "165:142", west.Id, "168:142", "west", "outside");
        return planner;
    }
}
