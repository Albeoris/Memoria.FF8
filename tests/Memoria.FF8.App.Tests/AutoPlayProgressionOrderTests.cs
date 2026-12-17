using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayProgressionOrderTests
{
    [Theory]
    [InlineData("570:4050", "570:gateway:6", "570:gateway:6")]
    [InlineData("570:4050", "570:gateway:4", "570:gateway:4")]
    [InlineData("570:4050", "570:push:6", null)]
    [InlineData("569:4050", "569:gateway:0", "569:gateway:0")]
    [InlineData("582:4050", "582:gateway:0", "582:gateway:0")]
    [InlineData("557:4050", "557:gateway:2", "557:gateway:2")]
    [InlineData("585:4050", "585:gateway:0", "585:gateway:0")]
    [InlineData("568:4050", "568:gateway:2", "568:gateway:2")]
    [InlineData("572:4050", "572:talk:8", "572:talk:8")]
    [InlineData("596:4050", "596:line:8", "596:line:8")]
    [InlineData("596:4050", "596:gateway:0", null)]
    [InlineData("598:4050", "598:gateway:1", "598:gateway:1")]
    [InlineData("572:4060", "572:talk:8", null)]
    public void CastleResurrectionPassageNeedsTheAuthoredReachableTarget(string visit, string available, string? expected)
    {
        const string prisonProgram = "A46C209F553F536247233074C9332EC9982F49A2F868846F45474F441EDF388F";
        Assert.Equal(expected, AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, prisonProgram, candidate => candidate == available));
        Assert.Null(AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, "different-program", candidate => candidate == available));
    }

    [Theory]
    [InlineData("582:4050", "582:gateway:1")]
    [InlineData("569:4050", "569:line:11")]
    public void CastleResurrectionPassageCanUseTheOriginalUnsealedPreparationExit(string visit, string exit)
    {
        const string prisonProgram = "A46C209F553F536247233074C9332EC9982F49A2F868846F45474F441EDF388F";
        Assert.Null(AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, prisonProgram, candidate => candidate == exit));
        Assert.Equal(exit, AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, prisonProgram, candidate => candidate == exit, canReviveOutside: true));
    }

    [Fact]
    public void CastleRecoveryUsesTheLowerStaircaseWhileThePrisonRouteUsesTheRightOne()
    {
        const string prisonProgram = "A46C209F553F536247233074C9332EC9982F49A2F868846F45474F441EDF388F";
        static bool BothStairsAvailable(string candidate) => candidate is "570:gateway:0" or "570:gateway:6";
        Assert.Equal("570:gateway:0", AutoPlayTraversalPolicy.CastleResurrectionPassage("570:4050", prisonProgram, BothStairsAvailable, canReviveOutside: true));
        Assert.Equal("570:gateway:6", AutoPlayTraversalPolicy.CastleResurrectionPassage("570:4050", prisonProgram, BothStairsAvailable));
    }

    [Theory]
    [InlineData(569, false, "569:gateway:2")]
    [InlineData(570, false, "570:gateway:0")]
    [InlineData(569, true, "569:gateway:5")]
    [InlineData(571, false, "571:gateway:1")]
    [InlineData(576, false, "576:gateway:1")]
    [InlineData(595, false, "595:gateway:2")]
    public void CastleCourtyardUsesTheLowerLandingInsteadOfReturningToTheStairs(int field, bool lower, string expected)
    {
        Assert.Equal(expected, AutoPlayController.SelectCastleCourtyardPassage(field, lower, _ => true));
    }

    [Fact]
    public void CastleCourtyardStaysOnTheLowerExitGroupWhenTheFirstApproachIsBlocked()
    {
        Assert.Equal("570:gateway:4", AutoPlayController.SelectCastleCourtyardPassage(570, false, id => id is "570:gateway:4" or "570:gateway:5"));
        Assert.Null(AutoPlayController.SelectCastleCourtyardPassage(570, false, id => id == "570:gateway:5"));
    }

    [Theory]
    [InlineData(SceneKind.WorldMap, 598, false)]
    [InlineData(SceneKind.WorldMap, 596, false)]
    [InlineData(SceneKind.Field, 598, true)]
    [InlineData(SceneKind.Field, 596, true)]
    [InlineData(SceneKind.Field, 569, false)]
    public void ArmorCourseWaitsForReturnToTheCastlePortals(SceneKind scene, int field, bool expected)
    {
        Assert.Equal(expected, AutoPlayController.IsCastleTrainingDeparture(scene, field));
    }

    [Theory]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, false, false, false)]
    public void PrisonTrainingCanAcquireDiablosWithTheEarnedLamp(bool acquired, bool lampAvailable, bool needsVitality, bool expected)
    {
        Assert.Equal(expected, AutoPlayController.CanStartPrisonDefense(acquired, lampAvailable, needsVitality));
    }

    [Theory]
    [InlineData(null, false, false, true)]
    [InlineData(null, true, false, false)]
    [InlineData(null, false, true, false)]
    [InlineData(363, false, false, true)]
    [InlineData(436, false, false, false)]
    [InlineData(441, false, false, false)]
    public void CastleApproachPreservesCommittedAndTargetedRoutes(int? stop, bool committed, bool supplied, bool seekMagic)
    {
        bool needsMagic = AutoPlayController.ShouldSeekCastleMagicFirst((ushort?)stop, committed, supplied);
        Assert.Equal(seekMagic, needsMagic);
        if (needsMagic)
        {
            string? passage = AutoPlayTraversalPolicy.CastleResurrectionPassage("568:4050", AutoPlayTraversalPolicy.CastleResurrectionPrisonProgram,
                candidate => candidate is "568:gateway:0" or "568:gateway:2", needsMagic: needsMagic);
            Assert.Equal("568:gateway:0", passage);
        }
    }

    [Theory]
    [InlineData("572:4050", "572:gateway:1", "572:talk:8")]
    [InlineData("568:4050", "568:gateway:0", "568:gateway:2")]
    [InlineData("585:4050", "585:gateway:1", "585:gateway:0")]
    [InlineData("557:4050", "557:gateway:0", "557:gateway:2")]
    [InlineData("569:4050", "569:gateway:3", "569:gateway:0")]
    [InlineData("570:4050", "570:push:6", "570:gateway:6")]
    public void CastleUsesTheReachableMagicGuardianBeforeReturningToThePrison(string visit, string forMagic, string forResurrection)
    {
        const string prisonProgram = "A46C209F553F536247233074C9332EC9982F49A2F868846F45474F441EDF388F";
        bool Available(string candidate) => candidate == forMagic || candidate == forResurrection;
        Assert.Equal(forMagic, AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, prisonProgram, Available, needsMagic: true));
        Assert.Equal(forResurrection, AutoPlayTraversalPolicy.CastleResurrectionPassage(visit, prisonProgram, Available));
    }

    [Theory]
    [InlineData("582:4050:8:67:452:4:1:3", "5DFE85F8580EA9151EFAAF7F93E7BBD708C6661981E19CBD8911ACB4F159CAA9", 3)]
    [InlineData("582:4050:8:67:452:4:1:2", "5DFE85F8580EA9151EFAAF7F93E7BBD708C6661981E19CBD8911ACB4F159CAA9", null)]
    [InlineData("585:4050:7:47:265:3:1:3", "BBA4A4FAF63B028D62BF6FF143EB1A49D20FC5C729AD51606C676D4ED11F0477", 3)]
    [InlineData("585:4050:7:47:265:3:1:3", "different-program", null)]
    public void CastleResurrectionTransitChoiceKeepsThePartyOnlyAtTheMatchingPrompt(string key, string program, int? expected)
    {
        const string prisonProgram = "A46C209F553F536247233074C9332EC9982F49A2F868846F45474F441EDF388F";
        Assert.Equal(expected, AutoPlayTraversalPolicy.CastleResurrectionTransitChoice(key, prisonProgram, program));
        Assert.Null(AutoPlayTraversalPolicy.CastleResurrectionTransitChoice(key, "different-prison-program", program));
    }

    [Theory]
    [InlineData("137:142", "137:line:15", 1)]
    [InlineData("137:141", "137:line:15", 0)]
    [InlineData("137:143", "137:line:15", 0)]
    [InlineData("137:142", "137:line:14", 0)]
    [InlineData("240:33", "240:line:12", -1)]
    [InlineData("123:40", "123:line:19", 0)]
    [InlineData("123:40", "123:line:20", -1)]
    [InlineData("102:205", "102:gateway:0", -1)]
    [InlineData("102:205", "102:gateway:4", 0)]
    [InlineData("127:205", "127:line:16", -2)]
    [InlineData("104:205", "104:line:17", -1)]
    [InlineData("240:142", "240:line:12", 0)]
    [InlineData("163:155", "163:line:17", 1)]
    [InlineData("163:154", "163:line:17", 0)]
    [InlineData("163:156", "163:line:17", 0)]
    [InlineData("163:155", "163:line:18", 1)]
    [InlineData("163:154", "163:line:18", 0)]
    [InlineData("163:156", "163:line:18", 0)]
    [InlineData("163:155", "163:line:16", 0)]
    [InlineData("241:155", "241:line:12", -1)]
    [InlineData("241:154", "241:line:12", 0)]
    [InlineData("241:156", "241:line:12", 0)]
    [InlineData("241:155", "241:gateway:0", 0)]
    [InlineData("159:510", "159:gateway:0", -1)]
    [InlineData("159:510", "159:line:13", 0)]
    [InlineData("172:510", "172:line:12", -7)]
    [InlineData("137:510", "137:line:14", 0)]
    [InlineData("137:514", "137:line:14", -3)]
    [InlineData("163:616", "163:line:16", -1)]
    [InlineData("167:616", "167:gateway:4", -2)]
    [InlineData("171:616", "171:line:20", -3)]
    [InlineData("145:616", "145:line:24", -4)]
    [InlineData("147:616", "147:line:18", -4)]
    [InlineData("147:616", "147:line:15", 0)]
    [InlineData("147:618", "147:line:18", 0)]
    [InlineData("174:639", "174:gateway:0", -1)]
    [InlineData("249:639", "249:line:11", -4)]
    [InlineData("143:639", "143:line:15", -7)]
    [InlineData("143:640", "143:line:15", -7)]
    [InlineData("143:641", "143:line:15", 0)]
    [InlineData("601:640", "601:gateway:0", -8)]
    [InlineData("601:640", "601:gateway:1", 0)]
    [InlineData("637:640", "637:line:8", -16)]
    [InlineData("168:655", "168:line:23", -2)]
    [InlineData("185:655", "185:line:11", -3)]
    [InlineData("184:655", "184:talk:4", -4)]
    [InlineData("184:659", "184:talk:4", 0)]
    public void ExplicitEntryPriorityAppliesOnlyToItsObservedStoryAndEvent(string visit, string eventId, int expected)
    {
        Assert.Equal(expected, AutoPlayTraversalPolicy.ProgressionEntryOrder(new(visit, "bg"), new(eventId, AutoPlayEventKind.Transition)));
    }

    [Theory]
    [InlineData("771:462:7:44:264:0:2:3", 2)]
    [InlineData("779:463:8:85:1114:22:2:3", 3)]
    [InlineData("779:463:8:85:1165:24:1:2", 1)]
    [InlineData("779:463:8:85:1195:27:1:3", 1)]
    [InlineData("770:478:3:19:120:6:3:6", 4)]
    [InlineData("779:462:8:85:1114:22:2:3", null)]
    public void MissileBaseDialogueUsesTheAuthoredSelectionOnlyAtTheExactPrompt(string key, int? expected)
    {
        Assert.Equal(expected, AutoPlayTraversalPolicy.ProgressionDialogueSelection(key));
    }

    [Theory]
    [InlineData("625:640:18:207:2293:19:2:3", 2)]
    [InlineData("625:640:18:207:2227:19:2:3", 2)]
    [InlineData("625:641:18:207:2227:19:2:3", null)]
    public void FishermansHorizonElevatorSelectsTheVisibleDownOptionAtTheExactPrompt(string key, int? expected)
    {
        Assert.Equal(expected, AutoPlayTraversalPolicy.ProgressionDialogueSelection(key));
    }

    [Fact]
    public void RehearsalSelectsDistinctInstrumentsFromTheNativePrefix()
    {
        Assert.Equal(0, AutoPlayTraversalPolicy.ConcertInstrumentSlot("635:692:5:42:398:27:1:8"));
        Assert.Equal(2, AutoPlayTraversalPolicy.ConcertInstrumentSlot("633:692:3:20:212:29:1:8"));
        Assert.Null(AutoPlayTraversalPolicy.ConcertInstrumentSlot("633:693:3:20:212:29:1:8"));
        Assert.Equal(5, AutoPlayTraversalPolicy.ConcertInstrumentSelection([1, 8]));
        Assert.Equal(6, AutoPlayTraversalPolicy.ConcertInstrumentSelection([1, 5, 8]));
        Assert.Equal(2, AutoPlayTraversalPolicy.ProgressionDialogueSelection("633:692:9:46:2101:34:2:3"));
    }

    [Fact]
    public void MissileBaseReusesTheObservedMaintenanceRouteBeforeTheLauncherEntrance()
    {
        AutoPlayPlanner planner = new(progressionOrder: (visit, item) => AutoPlayTraversalPolicy.ProgressionEntryOrder(visit, item));
        planner.Observe(new("781:458", "gm"), [new("781:gateway:1", AutoPlayEventKind.Transition), new("781:gateway:2", AutoPlayEventKind.Transition, "772:458")]);
        planner.Observe(new("772:458", "gm"), [new("772:talk:15", AutoPlayEventKind.Transition, ChangesStory: true)]);
        planner.Completed("781:458", "781:gateway:2", "772:458", observedStoryChanged: false, selections: []);

        AutoPlayPlanStep next = planner.Plan("781:458", preferredGoal: new("781:458", "781:gateway:1"))!;

        Assert.True(next.IsTravel);
        Assert.Equal("781:gateway:2", next.Event.Id);
        Assert.Equal("772:talk:15", planner.Plan("772:458")!.Event.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EntryWaitsForReachableConservativeStoryFrontiersBeforeLocalOrRemoteSelection(bool remoteEntry)
    {
        AutoPlayPlanner planner = CreateObservedGarden();
        string current = remoteEntry ? "172:142" : "137:142";
        AutoPlayPlanStep first = planner.Plan(current)!;
        Assert.True(first.IsTravel);
        Assert.Equal(remoteEntry ? "172:line:13" : "137:line:14", first.Event.Id);
        Assert.NotEqual("137:line:15", first.Event.Id);
        planner.Completed("179:142", "179:talk:10");
        AutoPlayPlanStep second = planner.Plan(current)!;
        Assert.True(second.IsTravel);
        Assert.Equal(remoteEntry ? "172:line:13" : "137:line:14", second.Event.Id);
        planner.Completed("240:142", "240:line:12");
        AutoPlayPlanStep entry = planner.Plan(current)!;
        Assert.Equal(remoteEntry ? "172:return" : "137:line:15", entry.Event.Id);
        Assert.Equal(remoteEntry, entry.IsTravel);
        Assert.Equal("137:142", remoteEntry ? entry.Route!.DestinationVisitKey : entry.VisitKey);
        AutoPlayEventCoverage coverage = planner.State.Visits.Single(visit => visit.Visit.Key == "137:142").Events.Single(item => item.Event.Id == "137:line:15");
        Assert.False(coverage.Event.ChangesStory);
        Assert.False(coverage.Completed);
        Assert.True(coverage.Available);
        Assert.Null(coverage.BlockedReason);
        Assert.Empty(coverage.Routes);
    }

    [Fact]
    public void AbsentPriorityCallbackPreservesTheOriginalStoryOrdering()
    {
        AutoPlayPlanner configured = CreateObservedGarden();
        AutoPlayPlanner neutral = new(configured.State);
        AutoPlayPlanStep next = neutral.Plan("137:142")!;
        Assert.False(next.IsTravel);
        Assert.Equal("137:line:15", next.Event.Id);
    }

    [Fact]
    public void AnUnreachableFrontierDoesNotPreventTheAvailableEntry()
    {
        AutoPlayPlanner planner = CreateObservedGarden();
        planner.Completed("179:142", "179:talk:10");
        planner.Completed("240:142", "240:line:12");
        Assert.Equal("137:line:15", planner.Plan("137:142")!.Event.Id);
        Assert.False(planner.State.Visits.Single(visit => visit.Visit.Key == "135:142").Events.Single().Completed);
    }

    [Fact]
    public void PriorityDoesNotAdmitAnUnavailableEntry()
    {
        AutoPlayPlanner planner = CreateObservedGarden();
        planner.Completed("179:142", "179:talk:10");
        planner.Completed("240:142", "240:line:12");
        planner.Observe(new("137:142", "bg"), [new("137:line:14", AutoPlayEventKind.Transition, "172:142")]);
        Assert.Null(planner.Plan("137:142"));
        AutoPlayEventCoverage entry = planner.State.Visits.Single(visit => visit.Visit.Key == "137:142").Events.Single(item => item.Event.Id == "137:line:15");
        Assert.False(entry.Available);
        Assert.False(entry.Completed);
    }

    [Fact]
    public void ARecordedReturnRouteMakesThePendingWardrobePrecedeTheTrainingEntry()
    {
        AutoPlayPlanner planner = new(progressionOrder: (visit, item) => AutoPlayTraversalPolicy.ProgressionEntryOrder(visit, item));
        planner.Observe(new("163:155", "bg"), [new("163:line:17", AutoPlayEventKind.Transition), new("163:line:18", AutoPlayEventKind.Transition), new("return-route", AutoPlayEventKind.Transition)]);
        planner.Observe(new("241:155", "bg"), [new("241:line:12", AutoPlayEventKind.Transition, ChangesStory: true)]);
        planner.Completed("163:155", "return-route", "241:155", observedStoryChanged: false, selections: []);
        string before = JsonSerializer.Serialize(planner.State);
        AutoPlayPlanStep next = planner.Plan("163:155")!;
        Assert.True(next.IsTravel);
        Assert.Equal("return-route", next.Event.Id);
        Assert.Equal("241:155", next.Route!.DestinationVisitKey);
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
        planner.Completed("241:155", "241:line:12");
        AutoPlayPlanStep entry = planner.Plan("163:155")!;
        Assert.Equal("163:line:17", entry.Event.Id);
        Assert.False(entry.IsTravel);
        Assert.False(planner.State.Visits.Single(visit => visit.Visit.Key == "163:155").Events.Single(item => item.Event.Id == entry.Event.Id).Completed);
    }

    [Fact]
    public void TheObservedTrainingAreaReturnAllowsItsUntriedOrdinaryGateBeforeEitherLateEntry()
    {
        AutoPlayPlanner planner = new(progressionOrder: (visit, item) => AutoPlayTraversalPolicy.ProgressionEntryOrder(visit, item));
        planner.Observe(new("163:155", "bg"), [new("163:line:17", AutoPlayEventKind.Transition), new("163:line:18", AutoPlayEventKind.Transition), new("163:gateway:0", AutoPlayEventKind.Transition)]);
        planner.Observe(new("165:155", "bg"), [new("165:gateway:0", AutoPlayEventKind.Transition), new("165:gateway:3", AutoPlayEventKind.Transition)]);
        planner.Completed("163:155", "163:gateway:0", "165:155", observedStoryChanged: false, selections: [], targetId: "163:gateway:0");
        planner.Completed("165:155", "165:gateway:0", "163:155", observedStoryChanged: false, selections: [], targetId: "165:gateway:0");
        AutoPlayPlanStep next = planner.Plan("163:155")!;
        Assert.True(next.IsTravel);
        Assert.Equal("163:gateway:0", next.Event.Id);
        Assert.Equal("165:155", next.Route!.DestinationVisitKey);
        Assert.False(planner.State.Visits.Single(visit => visit.Visit.Key == "165:155").Events.Single(item => item.Event.Id == "165:gateway:3").Completed);
        Assert.All(planner.State.Visits.Single(visit => visit.Visit.Key == "163:155").Events.Where(item => item.Event.Id is "163:line:17" or "163:line:18"), item =>
        {
            Assert.True(item.Available);
            Assert.False(item.Completed);
            Assert.Null(item.BlockedReason);
            Assert.Empty(item.Routes);
        });
    }

    [Fact]
    public void AuthenticTrainingAreaCoverageReturnsTowardTheStillUntriedGateWithoutCreditingEitherEntry()
    {
        string manifest = TestResources.FixturePath("App.Tests.AutoPlayProgressionOrderTests.1");
        byte[] originalManifest = File.ReadAllBytes(manifest);
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(originalManifest, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        byte[] originalSnapshot = File.ReadAllBytes(snapshot);
        AutoPlayPlanner planner = new(saved.Coverage, (visit, item) => AutoPlayTraversalPolicy.PhaseOrder(visit.Region, item.Order), (visit, item) => AutoPlayTraversalPolicy.ProgressionEntryOrder(visit, item));
        string before = JsonSerializer.Serialize(planner.State);
        AutoPlayPlanStep next = planner.Plan("163:155")!;
        Assert.True(next.IsTravel);
        Assert.Equal("163:155", next.VisitKey);
        Assert.Equal("163:gateway:0", next.Event.Id);
        Assert.Equal("165:155", next.Route!.DestinationVisitKey);
        Assert.False(next.Route.ObservedStoryChanged);
        Assert.Empty(next.Route.Selections!);
        AutoPlayEventCoverage[] entries = planner.State.Visits.Single(visit => visit.Visit.Key == "163:155").Events.Where(item => item.Event.Id is "163:line:17" or "163:line:18").ToArray();
        Assert.Equal(2, entries.Length);
        Assert.All(entries, item =>
        {
            Assert.True(item.Available);
            Assert.False(item.Completed);
            Assert.Null(item.BlockedReason);
            Assert.Empty(item.Routes);
        });
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
        Assert.Equal(originalManifest, File.ReadAllBytes(manifest));
        Assert.Equal(originalSnapshot, File.ReadAllBytes(snapshot));
    }

    [Fact]
    public void ExplicitEarlyConservativeStoryEventPrecedesOrdinaryWorkAndRemoteRefresh()
    {
        AutoPlayPlanner planner = CreateEarlyPriorityGraph();
        string before = JsonSerializer.Serialize(planner.State);
        int refreshQueries = 0;
        AutoPlayPlanStep next = planner.Plan("room", _ =>
        {
            refreshQueries++;
            return true;
        })!;
        Assert.Equal("early", next.Event.Id);
        Assert.True(next.Event.ChangesStory);
        Assert.False(next.IsTravel);
        Assert.Equal(0, refreshQueries);
        Assert.Equal(before, JsonSerializer.Serialize(planner.State));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExplicitEarlyPriorityCannotAdmitAnUnavailableOrConsumedEvent(bool consumed)
    {
        AutoPlayPlanner planner = CreateEarlyPriorityGraph();
        if (consumed)
        {
            planner.Completed("room", "early");
        }
        else
        {
            AutoPlayVisitCoverage room = planner.State.Visits.Single(visit => visit.Visit.Key == "room");
            planner.Observe(room.Visit, room.Events.Where(item => item.Event.Id != "early").Select(item => item.Event).ToArray());
        }
        Assert.Equal("ordinary", planner.Plan("room", _ => true)!.Event.Id);
        planner.Completed("room", "ordinary");
        AutoPlayPlanStep refresh = planner.Plan("room", _ => true)!;
        Assert.Equal("return-route", refresh.Event.Id);
        Assert.True(refresh.IsTravel);
    }

    private static AutoPlayPlanner CreateEarlyPriorityGraph()
    {
        AutoPlayPlanner planner = new(progressionOrder: (_, item) => item.Id == "early" ? -1 : 0);
        planner.Observe(new("room", "region"), [new("early", AutoPlayEventKind.Interaction, ChangesStory: true), new("ordinary", AutoPlayEventKind.Interaction), new("return-route", AutoPlayEventKind.Transition)]);
        planner.Observe(new("remote", "region"), []);
        planner.Completed("room", "return-route", "remote", observedStoryChanged: false, selections: []);
        return planner;
    }

    private static AutoPlayPlanner CreateObservedGarden()
    {
        AutoPlayPlanner planner = new();
        planner.Observe(new("137:142", "bg"), [new("137:line:15", AutoPlayEventKind.Transition, ConditionSignature: "entry137"), new("137:line:14", AutoPlayEventKind.Transition)]);
        planner.Observe(new("172:142", "bg"), [new("172:line:13", AutoPlayEventKind.Transition), new("172:return", AutoPlayEventKind.Transition)]);
        planner.Observe(new("165:142", "bg"), [new("165:gateway:3", AutoPlayEventKind.Transition)]);
        planner.Observe(new("168:142", "bg"), [new("168:gateway:0", AutoPlayEventKind.Transition), new("168:line:24", AutoPlayEventKind.Transition)]);
        planner.Observe(new("174:142", "bg"), [new("174:line:24", AutoPlayEventKind.Transition)]);
        planner.Observe(new("228:142", "bg"), [new("228:line:21", AutoPlayEventKind.Transition)]);
        planner.Observe(new("237:142", "bg"), [new("237:gateway:1", AutoPlayEventKind.Transition)]);
        planner.Observe(new("227:142", "bg"), [new("227:gateway:0", AutoPlayEventKind.Transition)]);
        planner.Observe(new("240:142", "bg"), [new("240:line:12", AutoPlayEventKind.Interaction, ChangesStory: true)]);
        planner.Observe(new("179:142", "bg"), [new("179:talk:10", AutoPlayEventKind.Interaction, ChangesStory: true)]);
        planner.Observe(new("135:142", "bg"), [new("135:line:9", AutoPlayEventKind.Interaction)]);
        Record("137:142", "137:line:14", "172:142");
        Record("172:142", "172:line:13", "165:142");
        Record("172:142", "172:return", "137:142");
        Record("165:142", "165:gateway:3", "168:142");
        Record("168:142", "168:gateway:0", "174:142");
        Record("174:142", "174:line:24", "228:142");
        Record("228:142", "228:line:21", "237:142");
        Record("237:142", "237:gateway:1", "240:142");
        Record("168:142", "168:line:24", "227:142");
        Record("227:142", "227:gateway:0", "179:142");
        return new(JsonSerializer.Deserialize<AutoPlayPlannerState>(JsonSerializer.Serialize(planner.State))!, progressionOrder: (visit, item) => AutoPlayTraversalPolicy.ProgressionEntryOrder(visit, item));

        void Record(string source, string eventId, string destination)
        {
            planner.Completed(source, eventId, destination, observedStoryChanged: false, selections: []);
        }
    }
}
