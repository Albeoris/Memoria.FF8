using System.Security.Cryptography;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using System.Collections.Immutable;
using Memoria.FF8.Events;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayNativeRouteBridgeTests
{
    [Fact]
    public void ReattemptsAnObservedPhysicalExitWithoutInventingAnEdge()
    {
        var fixture = Create();
        AutoPlayNativeRouteBridgeIndex index = new(fixture.State, fixture.Receipts);
        AutoPlayNativeRouteBridge bridge = Assert.Single(index.Find("goal", fixture.Guards, guard => guard.Fingerprint, _ => true));
        Assert.Equal(fixture.Probe, bridge.NavigationKey);
        Assert.Equal("exit", bridge.EventId);
        Assert.Equal(2, fixture.State.NavigationRoutes.Count);
        Assert.DoesNotContain(fixture.State.NavigationRoutes, route => route.SourceKey == fixture.Probe);
        Assert.True(index.IsCurrent(fixture.State));
    }

    [Theory]
    [InlineData("guard")]
    [InlineData("reads")]
    [InlineData("program")]
    [InlineData("walkmesh")]
    [InlineData("locked")]
    [InlineData("reachable")]
    [InlineData("event-condition")]
    [InlineData("destination")]
    [InlineData("resource")]
    [InlineData("observed-return")]
    [InlineData("story-change")]
    public void RefusesChangedOrAlreadyObservedProbe(string change)
    {
        var fixture = Create();
        string? Read(AutoPlayVisitGuard guard) => guard.Fingerprint;
        AutoPlayVisitGuard guard = fixture.Guards[fixture.Probe];
        if (change == "guard")
        {
            fixture.Guards[fixture.Probe] = guard with { Version = 0 };
        }
        if (change == "reads")
        {
            fixture.Guards[fixture.Probe] = guard with { Reads = ImmutableArray<NativePersistentPredicateRead>.Empty };
        }
        AutoPlayNavigationReceipt receipt = fixture.Receipts[fixture.Probe];
        fixture.Receipts[fixture.Probe] = change switch
        {
            "program" => receipt with { ProgramHash = "other" },
            "walkmesh" => receipt with { WalkmeshHash = "other" },
            "locked" => new(receipt.Version, receipt.FieldId, receipt.ProgramHash, receipt.WalkmeshHash, [1], receipt.ReachableTriangles, receipt.StateFingerprint),
            "reachable" => new(receipt.Version, receipt.FieldId, receipt.ProgramHash, receipt.WalkmeshHash, receipt.LockedTriangles, [1], receipt.StateFingerprint),
            _ => receipt
        };
        if (change is "event-condition" or "destination")
        {
            AutoPlayNavigationVisit vertex = fixture.State.NavigationVisits[1];
            AutoPlayEvent candidate = vertex.Events[0];
            fixture.State.NavigationVisits[1] = vertex with { Events = [change == "destination" ? candidate with { DestinationVisitKey = "other" } : candidate with { ConditionSignature = "changed" }] };
        }
        if (change == "observed-return")
        {
            fixture.State.NavigationRoutes.Add(new(fixture.Probe, fixture.Probe, "exit", new("10:7", "open", false, [])));
        }
        if (change == "story-change")
        {
            AutoPlayNavigationRoute route = fixture.State.NavigationRoutes[0];
            fixture.State.NavigationRoutes[0] = route with { Route = route.Route with { ObservedStoryChanged = true } };
        }
        AutoPlayNativeRouteBridgeIndex index = new(fixture.State, fixture.Receipts);
        Assert.Empty(index.Find("goal", fixture.Guards, Read, _ => change != "resource"));
    }

    [Fact]
    public void ChangedActualArrivalRetiresProbeAndInvalidatesItsIndex()
    {
        var fixture = Create();
        AutoPlayNativeRouteBridgeIndex index = new(fixture.State, fixture.Receipts);
        fixture.State.NavigationRoutes.Add(new(fixture.Probe, "different", "exit", new("elsewhere", "open", false, [])));
        Assert.False(index.IsCurrent(fixture.State));
        Assert.Empty(new AutoPlayNativeRouteBridgeIndex(fixture.State, fixture.Receipts).Find("goal", fixture.Guards, guard => guard.Fingerprint, _ => true));
    }

    [Fact]
    public void RepeatedTargetSearchDoesNotInspectUnrelatedLargeGraph()
    {
        var fixture = Create();
        for (int i = 0; i < 10000; i++)
        {
            fixture.State.NavigationVisits.Add(new("unrelated" + i, "other", []));
            fixture.State.NavigationRoutes.Add(new("unrelated" + i, "unrelated" + (i + 1), "other", new("other", "other", false, [])));
        }
        AutoPlayNativeRouteBridgeIndex index = new(fixture.State, fixture.Receipts);
        int reads = 0;
        string? Read(AutoPlayVisitGuard guard)
        {
            reads++;
            return guard.Fingerprint;
        }
        for (int i = 0; i < 10; i++)
        {
            Assert.Single(index.Find("goal", fixture.Guards, Read, _ => true));
            Assert.True(index.IsCurrent(fixture.State));
        }
        Assert.Equal(30, reads);
    }

    [Fact]
    public void ReplacingAnEdgeAfterBothRetirementsStillInvalidatesItsIndex()
    {
        AutoPlayPlanner planner = new();
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, ConditionSignature: "open");
        planner.Observe(new("10:7", "source"), [exit]);
        planner.Observe(new("20:7", "destination"), []);
        planner.Completed("10:7", "exit", "20:7", observedStoryChanged: false);
        planner.ObserveNavigation("10:7", "source", [exit]);
        planner.ObserveNavigation("20:7", "first", []);
        planner.ObserveNavigation("20:7", "second", []);
        AutoPlayEventRoute route = Assert.Single(planner.State.Visits[0].Events[0].Routes);
        planner.RecordNavigationRoute("source", "first", "exit", route);
        planner.RecordNavigationRoute("source", "second", "exit", route);
        planner.RecordNavigationRoute("source", "first", "exit", route);
        int retirements = planner.State.NavigationRetirements.Count;
        AutoPlayNativeRouteBridgeIndex index = new(planner.State, new Dictionary<string, AutoPlayNavigationReceipt>(), planner.NavigationRevision);

        planner.RecordNavigationRoute("source", "second", "exit", route);

        Assert.Equal(retirements, planner.State.NavigationRetirements.Count);
        Assert.Single(planner.State.NavigationRoutes);
        Assert.False(index.IsCurrent(planner.State, planner.NavigationRevision));
    }

    [Fact]
    public void OriginalWorldContinuationPlansARealGardenProbeAndPreservesItsCurrentResults()
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_ROUTE_GOAL_SOURCE");
        Assert.SkipUnless(source is not null && File.Exists(source), "Select an original standalone before a required remote phase choice.");
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-native-route-bridge-");
        try
        {
            byte[] original = SHA256.HashData(File.ReadAllBytes(source!));
            string directory = TestResources.GameDirectory;
            string mods = Path.Combine(output.FullName, "mods");
            Directory.CreateDirectory(mods);
            using GameResourceHost resources = new(directory, watch: false, modLocations: new(mods, [mods], mods, mods));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            GameWorld? world = null;
            try
            {
                GameSession session = new(GameWorld.CreateColdProcess(directory).State);
                GameWorld World() => world ??= new(session, directory, sharedAssets: assets, validateWorldPresentation: false);
                void Restore(GameState state)
                {
                    world?.Dispose();
                    world = null;
                    session.Restore(state);
                }
                using AutoPlayController controller = new(session, World, Restore, Path.Combine(output.FullName, "run")) { StrategicCombat = true, ForwardOnlyDialogue = true, PlayMovies = true };
                controller.ResumeFrom(source!);
                World().EnsureField();
                Assert.Equal(SceneKind.WorldMap, session.State.Scene);
                Assert.Equal(33, session.State.WorldEntryMemory!.StoryWord);
                string[] results = session.State.AppliedBattleResultIds;
                AutoPlayRunState state = controller.State;
                string target = Assert.Single(state.Coverage.NavigationVisits, vertex => vertex.VisitKey == "240:33").Key;
                AutoPlayNativeRouteBridgeIndex index = new(state.Coverage, state.NavigationReceipts);
                string? Read(AutoPlayVisitGuard guard) => World().ReadAutoPlayFieldProgramHash(guard.FieldId) == guard.ProgramHash ? World().Events.ReadPersistentSurveyFingerprint(guard.Reads) : null;
                IReadOnlyList<AutoPlayNativeRouteBridge> candidates = index.Find(target, state.VisitGuards, Read, vertex => World().IsAutoPlayNavigationResourceCurrent(state.NavigationReceipts[vertex.Key]));
                string diagnostic = string.Join("; ", state.VisitGuards.Where(item => item.Value.FieldId is 174 or 228 or 237 or 240).Select(item => $"{item.Key}: saved={item.Value.Fingerprint}, current={Read(item.Value)}, resource={World().IsAutoPlayNavigationResourceCurrent(state.NavigationReceipts[item.Key])}"));
                diagnostic += $"; party={string.Join(',', World().Events.Scene.Party)}; dream={session.State.CharacterVitals?.DreamEnabled}; values=" + string.Join(";", state.VisitGuards.Values.Where(guard => guard.FieldId == 174).Take(1).SelectMany(guard => guard.Reads).Select(read => $"{read.Opcode}:{read.Address}/{read.Width}={World().Events.ReadPersistentPredicateValue(read)}"));
                Assert.True(candidates.Any(candidate => candidate.EventId == "174:line:24"), diagnostic);
                AutoPlayNativeRouteBridge bridge = Assert.Single(candidates, candidate => candidate.EventId == "174:line:24");
                Assert.Contains(":state:", bridge.NavigationKey);
                Assert.DoesNotContain(state.Coverage.NavigationRoutes, route => route.SourceKey == bridge.NavigationKey && route.EventId == bridge.EventId);
                Assert.False(index.CanExecute(bridge, bridge.NavigationKey, state.VisitGuards, guard => guard.FieldId == 174 ? "changed-blocking-state" : Read(guard)));
                for (int tick = 0; tick < 16 && state.ActiveTravelGoal?.NavigationKey != bridge.NavigationKey; tick++)
                {
                    controller.Advance(1);
                    Assert.Null(controller.Error);
                }
                Assert.Equal(bridge.NavigationKey, state.ActiveTravelGoal?.NavigationKey);
                Assert.Null(state.ActiveTravelGoal?.EventId);
                Assert.Equal(results, session.State.AppliedBattleResultIds);
                Assert.Equal(original, SHA256.HashData(File.ReadAllBytes(source!)));
            }
            finally
            {
                world?.Dispose();
            }
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }

    [Fact]
    public void RemoteSurveyChangePermitsInspectionButNeverBypassesCurrentContactProof()
    {
        var fixture = Create();
        AutoPlayNativeRouteBridgeIndex index = new(fixture.State, fixture.Receipts);
        AutoPlayNativeRouteBridge bridge = Assert.Single(index.Find("goal", fixture.Guards, _ => "changed-current-survey", _ => true));
        Assert.False(index.CanExecute(bridge, fixture.Probe, fixture.Guards, _ => "changed-current-survey"));
        Assert.True(index.CanExecute(bridge, fixture.Probe, fixture.Guards, guard => guard.Fingerprint));
    }

    [Theory]
    [InlineData("condition")]
    [InlineData("destination")]
    [InlineData("blocked")]
    [InlineData("unavailable")]
    public void CurrentObservationRejectsTheHistoricalProbeAfterLeavingTheField(string change)
    {
        var fixture = Create();
        AutoPlayNativeRouteBridgeIndex index = new(fixture.State, fixture.Receipts);
        AutoPlayNativeRouteBridge bridge = Assert.Single(index.Find("goal", fixture.Guards, guard => guard.Fingerprint, _ => true));
        AutoPlayEvent current = fixture.State.NavigationVisits[1].Events[0];
        AutoPlayEventCoverage observed = new() { Event = current, Available = true, Completed = true };
        Assert.True(AutoPlayNativeRouteBridgeIndex.IsPassageAvailable(bridge, observed));
        if (change == "condition")
        {
            observed.Event = current with { ConditionSignature = "changed-blocking-condition" };
        }
        if (change == "destination")
        {
            observed.Event = current with { DestinationVisitKey = "other" };
        }
        if (change == "blocked")
        {
            observed.BlockedReason = "Native current contact is blocked";
        }
        if (change == "unavailable")
        {
            observed.Unavailable = true;
        }
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Assert.False(AutoPlayNativeRouteBridgeIndex.IsPassageAvailable(bridge, observed));
        }
    }

    private static (AutoPlayPlannerState State, Dictionary<string, AutoPlayNavigationReceipt> Receipts, Dictionary<string, AutoPlayVisitGuard> Guards, string Probe) Create()
    {
        AutoPlayNavigationReceipt receipt = new(1, 10, "program", "walkmesh", [], [0]);
        string source = receipt.Key("10:7");
        AutoPlayNavigationReceipt probe = receipt with { StateFingerprint = new string('A', 64) };
        string key = probe.Key("10:7");
        AutoPlayEvent exit = new("exit", AutoPlayEventKind.Transition, DestinationVisitKey: "next", ConditionSignature: "open");
        AutoPlayPlannerState state = new();
        state.NavigationVisits.AddRange([new(source, "10:7", [exit]), new(key, "10:7", [exit]), new("next", "next", []), new("goal", "goal", [])]);
        state.NavigationRoutes.AddRange([new(source, "next", "exit", new("next", "open", false, [])), new("next", "goal", "finish", new("goal", "open", false, []))]);
        AutoPlayVisitGuard guard = new(AutoPlayVisitGuard.CurrentVersion, 10, "program", [new("PSHM_W", 256, 2)], "fingerprint");
        Dictionary<string, AutoPlayNavigationReceipt> receipts = new() { [source] = receipt, [key] = probe, ["next"] = receipt with { FieldId = 11 } };
        Dictionary<string, AutoPlayVisitGuard> guards = new() { [source] = guard, [key] = guard, ["next"] = guard with { FieldId = 11 } };
        return (state, receipts, guards, key);
    }
}
