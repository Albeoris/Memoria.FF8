namespace Memoria.FF8;

internal sealed record AutoPlayNativeRouteBridge(string NavigationKey, string EventId, string Conditions, string DestinationVisitKey);

internal sealed class AutoPlayNativeRouteBridgeIndex
{
    private readonly AutoPlayPlannerState coverage;
    private readonly IReadOnlyDictionary<string, AutoPlayNavigationReceipt> receipts;
    private readonly Dictionary<string, int> vertices;
    private readonly Dictionary<string, AutoPlayNavigationRoute[]> incoming;
    private readonly Dictionary<string, string[]> physicalVertices;
    private readonly Dictionary<string, string> physicalKeys;
    private readonly HashSet<(string Source, string Event, string? Conditions)> observedOutcomes;
    private readonly int visitCount;
    private readonly int routeCount;
    private readonly int retirementCount;
    private readonly long navigationRevision;

    internal AutoPlayNativeRouteBridgeIndex(AutoPlayPlannerState coverage, IReadOnlyDictionary<string, AutoPlayNavigationReceipt> receipts, long navigationRevision = 0)
    {
        this.coverage = coverage;
        this.receipts = receipts;
        this.navigationRevision = navigationRevision;
        visitCount = coverage.NavigationVisits.Count;
        routeCount = coverage.NavigationRoutes.Count;
        retirementCount = coverage.NavigationRetirements.Count;
        vertices = coverage.NavigationVisits.Select((vertex, index) => (vertex.Key, index)).ToDictionary(item => item.Key, item => item.index, StringComparer.Ordinal);
        incoming = coverage.NavigationRoutes.GroupBy(route => route.DestinationKey, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        physicalKeys = coverage.NavigationVisits.Where(vertex => receipts.ContainsKey(vertex.Key)).ToDictionary(vertex => vertex.Key, vertex => (receipts[vertex.Key] with { StateFingerprint = null }).Key(vertex.VisitKey), StringComparer.Ordinal);
        physicalVertices = physicalKeys.GroupBy(item => item.Value, StringComparer.Ordinal).ToDictionary(group => group.Key, group => group.Select(item => item.Key).ToArray(), StringComparer.Ordinal);
        observedOutcomes = coverage.NavigationRoutes.Select(route => (route.SourceKey, route.EventId, route.Route.ConditionSignature)).ToHashSet();
    }

    internal bool IsCurrent(AutoPlayPlannerState state, long revision = 0) => navigationRevision == revision && ReferenceEquals(coverage, state) && visitCount == state.NavigationVisits.Count && routeCount == state.NavigationRoutes.Count && retirementCount == state.NavigationRetirements.Count;

    internal IReadOnlyList<AutoPlayNativeRouteBridge> Find(string goal, IReadOnlyDictionary<string, AutoPlayVisitGuard> guards, Func<AutoPlayVisitGuard, string?> readFingerprint, Func<AutoPlayNavigationVisit, bool> isCurrent)
    {
        List<AutoPlayNativeRouteBridge> result = [];
        HashSet<string> reached = new(StringComparer.Ordinal) { goal };
        HashSet<(string Navigation, string Event)> proposed = [];
        Dictionary<string, bool> current = new(StringComparer.Ordinal);
        Queue<string> pending = new([goal]);
        while (pending.Count != 0)
        {
            string destination = pending.Dequeue();
            foreach (AutoPlayNavigationRoute route in incoming.GetValueOrDefault(destination) ?? [])
            {
                if (route.Route.ObservedStoryChanged != false || !Current(route.SourceKey) || route.Route.ConditionSignature is not string conditions)
                {
                    continue;
                }
                if (reached.Add(route.SourceKey))
                {
                    pending.Enqueue(route.SourceKey);
                }
                AutoPlayNavigationVisit source = Vertex(route.SourceKey);
                if (!receipts.ContainsKey(source.Key))
                {
                    continue;
                }
                foreach (string key in physicalVertices.GetValueOrDefault(PhysicalKey(source.Key)) ?? [])
                {
                    if (key == source.Key || !Current(key) || !CompatibleGuards(guards[source.Key], guards[key]) || observedOutcomes.Contains((key, route.EventId, conditions)))
                    {
                        continue;
                    }
                    AutoPlayEvent? candidate = Vertex(key).Events.SingleOrDefault(item => item.Id == route.EventId);
                    if (candidate is not { Kind: AutoPlayEventKind.Transition } || candidate.ConditionSignature != conditions || candidate.DestinationVisitKey != route.Route.DestinationVisitKey || !proposed.Add((key, candidate.Id)))
                    {
                        continue;
                    }
                    result.Add(new(key, candidate.Id, conditions, route.Route.DestinationVisitKey));
                }
            }
        }
        return result;

        bool Current(string key)
        {
            if (!current.TryGetValue(key, out bool valid))
            {
                valid = vertices.ContainsKey(key) && guards.TryGetValue(key, out AutoPlayVisitGuard? guard) && guard.Version == AutoPlayVisitGuard.CurrentVersion &&
                    receipts.TryGetValue(key, out AutoPlayNavigationReceipt? receipt) && receipt.FieldId == guard.FieldId && receipt.ProgramHash == guard.ProgramHash && isCurrent(Vertex(key)) && readFingerprint(guard) is not null;
                current.Add(key, valid);
            }
            return valid;
        }
    }

    internal bool IsPhysicalSource(AutoPlayNativeRouteBridge bridge, string navigation) => physicalKeys.TryGetValue(navigation, out string? current) && current == PhysicalKey(bridge.NavigationKey);

    internal bool CanExecute(AutoPlayNativeRouteBridge bridge, string navigation, IReadOnlyDictionary<string, AutoPlayVisitGuard> guards, Func<AutoPlayVisitGuard, string?> readFingerprint)
    {
        if (!IsPhysicalSource(bridge, navigation) || !guards.TryGetValue(navigation, out AutoPlayVisitGuard? guard) || guard.Version != AutoPlayVisitGuard.CurrentVersion || readFingerprint(guard) != guard.Fingerprint)
        {
            return false;
        }
        AutoPlayEvent? current = Vertex(navigation).Events.SingleOrDefault(item => item.Id == bridge.EventId);
        return current is { Kind: AutoPlayEventKind.Transition } && current.ConditionSignature == bridge.Conditions && current.DestinationVisitKey == bridge.DestinationVisitKey;
    }

    internal static bool IsPassageAvailable(AutoPlayNativeRouteBridge bridge, AutoPlayEventCoverage? passage) => passage is { Available: true, Unavailable: false, BlockedReason: null, PolicyDeferred: false } && passage.Event.ConditionSignature == bridge.Conditions && passage.Event.DestinationVisitKey == bridge.DestinationVisitKey;

    private AutoPlayNavigationVisit Vertex(string key) => coverage.NavigationVisits[vertices[key]];

    private string PhysicalKey(string key) => physicalKeys[key];

    private static bool CompatibleGuards(AutoPlayVisitGuard first, AutoPlayVisitGuard second) => first.FieldId == second.FieldId && first.ProgramHash == second.ProgramHash && first.Reads.SequenceEqual(second.Reads);
}

internal sealed partial class AutoPlayController
{
    private AutoPlayNativeRouteBridgeIndex? nativeRouteBridgeIndex;

    private AutoPlayPlanStep? PlanNativeRouteBridge(GameWorld world, string visit, string navigation, string goal, Func<string, bool> canApproach, Func<AutoPlayPlanStep, bool>? canTravel, Func<AutoPlayVisitGuard, string?> readFingerprint)
    {
        if (nativeRouteBridgeIndex?.IsCurrent(run.Coverage, planner.NavigationRevision) != true)
        {
            nativeRouteBridgeIndex = new(run.Coverage, run.NavigationReceipts, planner.NavigationRevision);
        }
        foreach (AutoPlayNativeRouteBridge bridge in nativeRouteBridgeIndex.Find(goal, run.VisitGuards, readFingerprint, vertex => IsNavigationResourceCurrent(world, vertex)))
        {
            AutoPlayVisitCoverage source = run.Coverage.Visits.Single(item => item.Visit.Key == bridge.NavigationKey.Split(":nav:")[0]);
            AutoPlayEventCoverage? passage = source.Events.SingleOrDefault(item => item.Event.Id == bridge.EventId);
            if (!AutoPlayNativeRouteBridgeIndex.IsPassageAvailable(bridge, passage))
            {
                continue;
            }
            if (nativeRouteBridgeIndex.IsPhysicalSource(bridge, navigation))
            {
                if (canApproach(bridge.EventId) && nativeRouteBridgeIndex.CanExecute(bridge, navigation, run.VisitGuards, readFingerprint))
                {
                    return AvailableProgressionPassage(visit, bridge.EventId);
                }
                continue;
            }
            AutoPlayPlanStep? travel = planner.PlanNavigation(navigation, needsRefresh: item => item.Key == bridge.NavigationKey, isCurrent: vertex => IsNavigationResourceCurrent(world, vertex), canTravel: canTravel, preferredGoal: new(bridge.NavigationKey), strongPreferredGoal: true);
            if (travel?.RefreshVisitKey == bridge.NavigationKey)
            {
                return travel;
            }
        }
        return null;
    }
}
