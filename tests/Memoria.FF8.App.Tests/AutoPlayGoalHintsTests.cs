using System.Text.Json;
using Memoria.FF8.Events;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayGoalHintsTests
{
    private static readonly string ProgramHash = new('A', 64);
    private static readonly string Condition = new('B', 64);

    [Theory]
    [InlineData("match", "story")]
    [InlineData("ordinary", "ordinary")]
    [InlineData("program", "ordinary")]
    [InlineData("condition", "ordinary")]
    [InlineData("unreachable", "ordinary")]
    [InlineData("explicit", "ordinary")]
    [InlineData("undiscovered", "ordinary")]
    public void PrefersOnlyMatchingLocalPhysicalCandidates(string scenario, string expected)
    {
        AutoPlayRunState state = new();
        AutoPlayPlanner planner = new(state.Coverage, progressionOrder: (_, item) => scenario == "explicit" && item.Id == "ordinary" ? -1 : 0);
        AutoPlayEvent ordinary = new("ordinary", AutoPlayEventKind.Interaction);
        AutoPlayEvent story = new("story", AutoPlayEventKind.Interaction, ChangesStory: true, ConditionSignature: scenario == "condition" ? new('C', 64) : Condition);
        AutoPlayEvent[] discovered = scenario == "undiscovered" ? [ordinary] : [ordinary, story];
        AddVisit(state, planner, 10, scenario == "program" ? new('D', 64) : ProgramHash, discovered);

        AutoPlayGoalHints? catalog = scenario == "ordinary" ? AutoPlayGoalHints.Load(null) : LoadCatalog("10:17");
        var preferred = catalog?.ForPlan(state, 17, "10-nav", null, _ => scenario == "unreachable" ? null : new(Condition, [], []), _ => "current-predicate");
        var plan = planner.PlanNavigation("10-nav", preferFrontier: preferred);

        Assert.Equal(expected, plan?.Event.Id);
    }

    [Theory]
    [InlineData("match", "door")]
    [InlineData("survey", "door")]
    [InlineData("guard", "ordinary")]
    [InlineData("no-route", "ordinary")]
    [InlineData("rejected-travel", "ordinary")]
    [InlineData("resource", "ordinary")]
    [InlineData("story", "ordinary")]
    [InlineData("local-operand", "ordinary")]
    [InlineData("deferred-operand", "ordinary")]
    [InlineData("party-binding", "ordinary")]
    [InlineData("no-active-run-observation", "ordinary")]
    public void RanksRemoteGoalsOnlyOnAdmittedCurrentRoutes(string scenario, string expected)
    {
        AutoPlayRunState state = new();
        AutoPlayPlanner planner = new(state.Coverage);
        AutoPlayEvent door = new("door", AutoPlayEventKind.Transition, ConditionSignature: Condition);
        AutoPlayEvent ordinary = new("ordinary", AutoPlayEventKind.Interaction);
        AutoPlayEvent story = new("story", AutoPlayEventKind.Interaction, ChangesStory: true, ConditionSignature: Condition);
        AddVisit(state, planner, 10, ProgramHash, ordinary, door);
        AddVisit(state, planner, 11, ProgramHash, story);
        planner.Completed("10:17", "door", "11:17", observedStoryChanged: false, selections: []);
        if (scenario != "no-route")
        {
            var route = state.Coverage.Visits.Single(visit => visit.Visit.Key == "10:17").Events.Single(item => item.Event.Id == door.Id).Routes.Single();
            planner.RecordNavigationRoute("10-nav", "11-nav", door.Id, route);
        }

        AutoPlayGoalHints catalog = LoadCatalog("11:17");
        if (scenario != "no-active-run-observation")
        {
            EventPredicateValue[] reads = scenario == "local-operand" ? [new(0, "PSHM_B", 1024, 1, 0)] : [];
            int[] deferred = scenario == "deferred-operand" ? [1] : [];
            var local = catalog.ForPlan(state, 17, "11-nav", null, _ => new(Condition, reads, deferred), _ => "current-predicate");
            Assert.True(local(state.Coverage.NavigationVisits.Single(visit => visit.Key == "11-nav"), story));
        }
        NativePartyBindingMemory? bindings = scenario == "party-binding" ? new(1, 0, 1, 2) : null;
        var preferred = catalog.ForPlan(state, scenario == "story" ? 18 : 17, "10-nav", bindings, _ => null, _ => scenario == "guard" ? "changed" : "current-predicate");
        var plan = planner.PlanNavigation("10-nav", needsRefresh: _ => true, isCurrent: vertex => scenario != "resource" || vertex.Key != "11-nav", canTravel: _ => scenario != "rejected-travel", preferredGoal: scenario == "survey" ? new("11-nav") : null, preferFrontier: preferred);

        Assert.Equal(expected, plan?.Event.Id);
        if (expected == "door")
        {
            Assert.Equal("story", plan!.Goal?.EventId);
            Assert.Null(plan.RefreshVisitKey);
        }
    }

    private static void AddVisit(AutoPlayRunState state, AutoPlayPlanner planner, int field, string program, params AutoPlayEvent[] events)
    {
        string key = $"{field}:17";
        string navigation = $"{field}-nav";
        planner.Observe(new(key, "region"), events);
        planner.ObserveNavigation(key, navigation, events);
        state.VisitGuards[navigation] = new(AutoPlayVisitGuard.CurrentVersion, field, program, [], "current-predicate");
        state.NavigationReceipts[navigation] = new(1, field, program, "walkmesh", [], [0]);
    }

    private static AutoPlayGoalHints LoadCatalog(string visit)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, JsonSerializer.Serialize(new[] { new { VisitKey = visit, EventId = "story", ProgramHash, ConditionSignature = Condition } }));
            return AutoPlayGoalHints.Load(path)!;
        }
        finally
        {
            File.Delete(path);
        }
    }
}
