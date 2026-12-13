namespace Memoria.AutoPlay;

public sealed record AutoPlayNavigationVisit(string Key, string VisitKey, IReadOnlyList<AutoPlayEvent> Events)
{
    /// <summary>Optional observational receipts scoped to this exact navigation component.</summary>
    public Dictionary<string, bool> RouteRediscovery { get; init; } = new(StringComparer.Ordinal);
}
public sealed record AutoPlayNavigationEventSource(string NavigationKey, string EventId, string? ConditionSignature, string TargetId);
public sealed record AutoPlayNavigationRoute(string SourceKey, string DestinationKey, string EventId, AutoPlayEventRoute Route);
public sealed record AutoPlayRetiredNavigationRoute(AutoPlayNavigationRoute Route, string ActualDestinationKey);

public sealed partial class AutoPlayPlanner<TDeferral> where TDeferral : class, IAutoPlayParticipantPolicyDeferral
{
    /// <summary>Changes whenever this planner changes an observed navigation edge.</summary>
    public long NavigationRevision { get; private set; }

    public void ObserveNavigation(string visitKey, string navigationKey, IReadOnlyList<AutoPlayEvent> events)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(navigationKey);
        ArgumentNullException.ThrowIfNull(events);
        AutoPlayVisitCoverage<TDeferral> aggregate = FindVisit(visitKey);
        if (events.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != events.Count || events.Any(item => !aggregate.Events.Any(known => known.Event.Id == item.Id)))
        {
            throw new InvalidOperationException("A navigation observation requires distinct events already observed in its aggregate visit.");
        }
        AutoPlayNavigationVisit? previous = State.NavigationVisits.SingleOrDefault(visit => visit.Key == navigationKey);
        if (previous is not null && previous.VisitKey != visitKey)
        {
            throw new InvalidOperationException("A navigation identity cannot change its aggregate visit.");
        }
        AutoPlayNavigationVisit observation = new(navigationKey, visitKey, events.OrderBy(item => item.Id, StringComparer.Ordinal).Select(item => item with { Variants = item.Variants?.ToArray() }).ToArray())
        {
            RouteRediscovery = previous?.RouteRediscovery.Where(entry => events.Any(item => item.Id == entry.Key && previous.Events.Any(known => known.Id == item.Id && known.ConditionSignature == item.ConditionSignature && (known.Variants ?? []).SequenceEqual(item.Variants ?? [], StringComparer.Ordinal)))).ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal) ?? new(StringComparer.Ordinal)
        };
        if (previous is null)
        {
            State.NavigationVisits.Add(observation);
        }
        else
        {
            State.NavigationVisits[State.NavigationVisits.IndexOf(previous)] = observation;
        }
    }

    public void RecordNavigationRoute(string sourceKey, string destinationKey, string eventId, AutoPlayEventRoute route, AutoPlayNavigationEventSource? executedSource = null)
    {
        ArgumentNullException.ThrowIfNull(route);
        AutoPlayNavigationVisit source = FindNavigationVisit(sourceKey);
        AutoPlayNavigationVisit destination = FindNavigationVisit(destinationKey);
        AutoPlayEvent? observed = source.Events.SingleOrDefault(item => item.Id == eventId);
        AutoPlayEventCoverage<TDeferral> aggregate = FindEvent(source.VisitKey, eventId);
        bool observedSource = observed is not null && observed.ConditionSignature == route.ConditionSignature && (route.TargetId is not string target || (observed.Variants is { Count: > 0 } variants ? variants : [observed.Id]).Contains(target, StringComparer.Ordinal));
        bool recordedSource = State.NavigationRoutes.Any(known => known.SourceKey == sourceKey && known.DestinationKey == destinationKey && known.EventId == eventId && SameTravelRoute(known.Route, route));
        bool exactExecution = executedSource is not null && executedSource.NavigationKey == sourceKey && executedSource.EventId == eventId && executedSource.ConditionSignature == route.ConditionSignature && executedSource.TargetId == route.TargetId;
        bool recordedAggregate = aggregate.Routes.Any(known => SameTravelRoute(known, route));
        if (!observedSource && !recordedSource && !exactExecution || destination.VisitKey != route.DestinationVisitKey || !recordedAggregate)
        {
            throw new InvalidOperationException($"A navigation edge requires its exact observed source and actual recorded aggregate route and destination. Source {sourceKey}, event {eventId}, variant {route.TargetId}, entry {route.ConditionSignature}, observed entry {observed?.ConditionSignature}, known variants [{string.Join(",", observed?.Variants ?? [])}], destination {destinationKey}, expected visit {route.DestinationVisitKey}, aggregate recorded {recordedAggregate}.");
        }
        foreach (AutoPlayNavigationRoute previous in State.NavigationRoutes.Where(known => known.SourceKey == sourceKey && known.DestinationKey != destinationKey && known.EventId == eventId && SameTravelRoute(known.Route, route)).ToArray())
        {
            if (!State.NavigationRetirements.Any(retired => retired.ActualDestinationKey == destinationKey && retired.Route.SourceKey == previous.SourceKey && retired.Route.DestinationKey == previous.DestinationKey && retired.Route.EventId == previous.EventId && SameTravelRoute(retired.Route.Route, previous.Route)))
            {
                State.NavigationRetirements.Add(new(previous, destinationKey));
            }
            State.NavigationRoutes.Remove(previous);
            NavigationRevision++;
        }
        if (!State.NavigationRoutes.Any(known => known.SourceKey == sourceKey && known.DestinationKey == destinationKey && known.EventId == eventId && SameTravelRoute(known.Route, route)))
        {
            State.NavigationRoutes.Add(new(sourceKey, destinationKey, eventId, route with { Selections = route.Selections?.ToArray() }));
            NavigationRevision++;
        }
        if (observedSource)
        {
            source.RouteRediscovery[eventId] = false;
        }
    }

    public void RetireObservedGatewayDestination(string sourceNavigationKey, string eventId, AutoPlayEventRoute route, string actualDestinationNavigationKey)
    {
        AutoPlayNavigationVisit source = FindNavigationVisit(sourceNavigationKey);
        AutoPlayNavigationVisit destination = FindNavigationVisit(actualDestinationNavigationKey);
        AutoPlayEventCoverage<TDeferral> item = FindEvent(source.VisitKey, eventId);
        AutoPlayEventRoute? recorded = item.Routes.SingleOrDefault(candidate => SameTravelRoute(candidate, route));
        if (recorded is null || recorded.DestinationVisitKey == destination.VisitKey)
        {
            throw new InvalidOperationException("A gateway destination correction requires an exact recorded route to a different destination.");
        }
        foreach (AutoPlayNavigationRoute previous in State.NavigationRoutes.Where(edge => edge.EventId == eventId && FindNavigationVisit(edge.SourceKey).VisitKey == source.VisitKey && SameTravelRoute(edge.Route, recorded)).ToArray())
        {
            AutoPlayRetiredNavigationRoute retirement = new(previous, actualDestinationNavigationKey);
            if (!State.NavigationRetirements.Contains(retirement))
            {
                State.NavigationRetirements.Add(retirement);
            }
            State.NavigationRoutes.Remove(previous);
            NavigationRevision++;
        }
        item.Routes.Remove(recorded);
    }

    public AutoPlayPlanStep? PlanNavigation(string currentNavigationKey, Func<AutoPlayVisit, bool>? needsRefresh = null, string? refreshNavigationKey = null, Func<AutoPlayNavigationVisit, bool>? isCurrent = null, bool allowRemoteConditionRoutes = false, IReadOnlySet<string>? avoidFirstEvents = null, Func<AutoPlayPlanStep, bool>? canTravel = null, AutoPlayTravelGoal? preferredGoal = null, Func<AutoPlayNavigationVisit, AutoPlayEvent, AutoPlayEventAvailability?>? readAvailability = null, bool strongPreferredGoal = false, Func<AutoPlayNavigationVisit, AutoPlayEvent, bool>? preferFrontier = null, IReadOnlyDictionary<string, string>? localTieOrder = null)
    {
        FindNavigationVisit(currentNavigationKey);
        AutoPlayPlanner<TDeferral> shadow = CreateNavigationView(isCurrent, allowRemoteConditionRoutes ? currentNavigationKey : null, readAvailability);
        AutoPlayVisitCoverage<TDeferral>? current = shadow.State.Visits.SingleOrDefault(visit => visit.Visit.Key == currentNavigationKey);
        if (current is null)
        {
            return null;
        }
        if (avoidFirstEvents is { Count: > 0 })
        {
            current.Events.RemoveAll(item => avoidFirstEvents.Contains(item.Event.Id));
        }
        HashSet<string> rejectedFirstEvents = new(StringComparer.Ordinal);
        Dictionary<string, string>? visitByNavigation = canTravel is null ? null : State.NavigationVisits.ToDictionary(visit => visit.Key, visit => visit.VisitKey, StringComparer.Ordinal);
        bool CheckTravel(AutoPlayPlanStep step)
        {
            AutoPlayEventRoute route = step.Route!;
            if (canTravel!(step with { Route = route with { DestinationVisitKey = visitByNavigation![route.DestinationVisitKey] }, DestinationNavigationKey = route.DestinationVisitKey }))
            {
                return true;
            }
            rejectedFirstEvents.Add(step.Event.Id);
            return false;
        }
        // Genuine unconsumed events precede reobserving the topology of already completed travel.
        bool PreferNavigationFrontier(AutoPlayVisit visit, AutoPlayEvent item)
        {
            AutoPlayNavigationVisit observation = FindNavigationVisit(visit.Key);
            return NeedsNavigationExecution(observation, shadow.FindEvent(visit.Key, item.Id), readAvailability) && preferFrontier!(observation, item);
        }
        AutoPlayPlanStep? planned;
        do
        {
            rejectedFirstEvents.Clear();
            planned = shadow.Plan(currentNavigationKey, needsRefresh, refreshNavigationKey, (visit, item) => NeedsNavigationExecution(FindNavigationVisit(visit.Key), shadow.FindEvent(visit.Key, item.Id), readAvailability) ? 0 : 1, canTravel is null ? null : CheckTravel, preferredGoal, strongPreferredGoal, preferFrontier is null ? null : PreferNavigationFrontier, localTieOrder);
            if (planned is { Route: null })
            {
                AutoPlayNavigationVisit localSource = FindNavigationVisit(planned.VisitKey);
                AutoPlayEvent localEvent = localSource.Events.Single(item => item.Id == planned.Event.Id);
                AutoPlayEventCoverage<TDeferral> localCoverage = shadow.FindEvent(localSource.Key, localEvent.Id);
                AutoPlayEventRoute? probe = NeedsNavigationExecution(localSource, localCoverage, readAvailability) ? null : UnconfirmedNavigationRoutes(localSource, localCoverage, shadow.State.Visits.Select(visit => visit.Visit.Key).ToHashSet(StringComparer.Ordinal), readAvailability).FirstOrDefault();
                if (probe is null)
                {
                    return planned with { VisitKey = localSource.VisitKey, Event = localEvent };
                }
                AutoPlayPlanStep probePlan = planned with { VisitKey = localSource.VisitKey, Event = localEvent with { DestinationVisitKey = probe.DestinationVisitKey }, IsTravel = true, IsNavigationProbe = true, Route = probe, Goal = new(localSource.Key, localEvent.Id, localEvent.ConditionSignature) };
                if (canTravel?.Invoke(probePlan) != false)
                {
                    return probePlan;
                }
                current.Events.RemoveAll(item => item.Event.Id == localEvent.Id);
                continue;
            }
            if (planned is not null || current.Events.RemoveAll(item => rejectedFirstEvents.Contains(item.Event.Id)) == 0)
            {
                break;
            }
        }
        while (true);
        if (planned is null)
        {
            return null;
        }
        AutoPlayNavigationVisit source = FindNavigationVisit(planned.VisitKey);
        AutoPlayEvent observed = source.Events.Single(item => item.Id == planned.Event.Id);
        AutoPlayNavigationVisit destination = FindNavigationVisit(planned.Route!.DestinationVisitKey);
        AutoPlayEventRoute actual = planned.Route with { DestinationVisitKey = destination.VisitKey };
        return planned with { VisitKey = source.VisitKey, Event = observed with { DestinationVisitKey = destination.VisitKey }, Route = actual, DestinationNavigationKey = destination.Key };
    }

    /// <summary>Counts genuine gameplay frontiers, excluding navigation probes that only confirm map connectivity.</summary>
    public int ReachableNavigationFrontierCount(string currentNavigationKey, string? excludedVisit = null, string? excludedEvent = null, Func<AutoPlayVisit, bool>? needsRefresh = null, Func<AutoPlayNavigationVisit, bool>? isCurrent = null, Func<AutoPlayNavigationVisit, AutoPlayEvent, AutoPlayEventAvailability?>? readAvailability = null)
    {
        FindNavigationVisit(currentNavigationKey);
        AutoPlayPlanner<TDeferral> shadow = CreateNavigationView(isCurrent, readAvailability: readAvailability);
        if (!shadow.State.Visits.Any(visit => visit.Visit.Key == currentNavigationKey))
        {
            return 0;
        }
        HashSet<string> reached = [];
        HashSet<(string Visit, string Event)> countedEvents = [];
        Queue<string> pending = new();
        pending.Enqueue(currentNavigationKey);
        int count = 0;
        while (pending.TryDequeue(out string? key))
        {
            if (!reached.Add(key))
            {
                continue;
            }
            AutoPlayVisitCoverage<TDeferral> visit = shadow.FindVisit(key);
            string aggregateKey = FindNavigationVisit(key).VisitKey;
            if (key != currentNavigationKey && aggregateKey != excludedVisit && needsRefresh?.Invoke(visit.Visit) == true)
            {
                count++;
            }
            foreach (AutoPlayEventCoverage<TDeferral> item in OrderedEvents(visit))
            {
                if ((aggregateKey != excludedVisit || item.Event.Id != excludedEvent) && NeedsNavigationExecution(FindNavigationVisit(key), item, readAvailability) && countedEvents.Add((aggregateKey, item.Event.Id)))
                {
                    count++;
                }
                foreach (AutoPlayEventRoute route in TravelRoutes(item))
                {
                    pending.Enqueue(route.DestinationVisitKey);
                }
            }
        }
        return count;
    }

    private bool NeedsNavigationExecution(AutoPlayNavigationVisit observation, AutoPlayEventCoverage<TDeferral> scoped, Func<AutoPlayNavigationVisit, AutoPlayEvent, AutoPlayEventAvailability?>? readAvailability)
    {
        AutoPlayEventCoverage<TDeferral> shared = FindEvent(observation.VisitKey, scoped.Event.Id);
        AutoPlayEventAvailability? availability = readAvailability?.Invoke(observation, observation.Events.Single(item => item.Id == scoped.Event.Id));
        if (availability is null)
        {
            return NeedsExecution(shared);
        }
        return NeedsExecution(new AutoPlayEventCoverage<TDeferral>
        {
            Event = scoped.Event,
            Completed = scoped.Completed,
            Conditions = scoped.Conditions,
            AvailabilityFingerprint = availability.Fingerprint,
            CompletedAvailabilityFingerprints = scoped.CompletedAvailabilityFingerprints
        });
    }

    private AutoPlayPlanner<TDeferral> CreateNavigationView(Func<AutoPlayNavigationVisit, bool>? isCurrent, string? hintOrigin = null, Func<AutoPlayNavigationVisit, AutoPlayEvent, AutoPlayEventAvailability?>? readAvailability = null)
    {
        AutoPlayPlannerState<TDeferral> view = new();
        Dictionary<string, AutoPlayNavigationVisit> navigationByKey = IndexVisits(State.NavigationVisits, visit => visit.Key);
        Dictionary<string, AutoPlayVisitCoverage<TDeferral>> aggregateByKey = IndexVisits(State.Visits, visit => visit.Visit.Key);
        ILookup<(string Source, string Event), AutoPlayNavigationRoute> routesByEvent = State.NavigationRoutes.ToLookup(edge => (edge.SourceKey, edge.EventId));
        Dictionary<(string Source, string Event), (AutoPlayEventCoverage<TDeferral> Scoped, AutoPlayEventRoute[] Travel)> travelByEvent = [];
        HashSet<string> valid = State.NavigationVisits.Where(visit => isCurrent?.Invoke(visit) != false).Select(visit => visit.Key).ToHashSet(StringComparer.Ordinal);
        ILookup<(string Visit, string Event), AutoPlayNavigationRoute> connectionsByEvent = State.NavigationRoutes.Where(edge => valid.Contains(edge.SourceKey) && valid.Contains(edge.DestinationKey)).ToLookup(edge => (navigationByKey[edge.SourceKey].VisitKey, edge.EventId));
        foreach (AutoPlayNavigationVisit observation in State.NavigationVisits.Where(visit => valid.Contains(visit.Key)))
        {
            AutoPlayVisitCoverage<TDeferral> aggregate = aggregateByKey[observation.VisitKey];
            AutoPlayVisitCoverage<TDeferral> scoped = new() { Visit = new(observation.Key, aggregate.Visit.Region) };
            foreach (AutoPlayEvent observed in observation.Events)
            {
                AutoPlayEventCoverage<TDeferral> shared = aggregate.Events.Single(item => item.Event.Id == observed.Id);
                AutoPlayEventAvailability? availability = readAvailability?.Invoke(observation, observed);
                var key = (observation.Key, observed.Id);
                IEnumerable<AutoPlayNavigationRoute> recorded = routesByEvent[key];
                bool sameCondition = observed.ConditionSignature == shared.Event.ConditionSignature;
                // A previously executed transition can guide travel to its
                // remote source. It cannot authorize an action at the current vertex.
                // Retain all recorded remote predicates, including alternatives
                // replaced by a later observation of this same component.
                bool historicalTravel = hintOrigin is not null && observation.Key != hintOrigin;
                bool hint = !sameCondition && historicalTravel && recorded.Any(edge => valid.Contains(edge.DestinationKey));
                bool missingConnection = !recorded.Any(edge => edge.Route.ConditionSignature == observed.ConditionSignature && valid.Contains(edge.DestinationKey)) && connectionsByEvent[(observation.VisitKey, observed.Id)].Any(edge => edge.DestinationKey != edge.SourceKey && !(edge.Route.ObservedStoryChanged ?? observed.ChangesStory));
                bool connectionProbe = missingConnection && (sameCondition || historicalTravel);
                AutoPlayEventCoverage<TDeferral> local = new()
                {
                    Event = observed,
                    Available = (!observationsCoverWholeVisit || shared.Available) && (sameCondition || hint || connectionProbe),
                    Completed = shared.Completed,
                    BlockedReason = shared.BlockedReason,
                    Conditions = hint ? null : shared.Conditions,
                    ObservedStoryChanged = shared.ObservedStoryChanged,
                    ObservedConditionSignature = shared.ObservedConditionSignature,
                    Unavailable = availability?.Unavailable ?? shared.Unavailable,
                    UnavailableAttempts = shared.UnavailableAttempts.Where(attempt => availability?.AttemptedConditions?.Contains(attempt.SourceConditionSignature) != false).ToList(),
                    UnavailableVariants = availability?.UnavailableVariants ?? shared.UnavailableVariants,
                    AvailabilityFingerprint = hint ? null : availability is null ? shared.AvailabilityFingerprint : availability.Fingerprint,
                    CompletedAvailabilityFingerprints = shared.CompletedAvailabilityFingerprints,
                    PolicyDeferred = shared.PolicyDeferred,
                    PolicyDeferredVariants = shared.PolicyDeferredVariants,
                    RouteNeedsRediscovery = !hint && (shared.GlobalRouteRediscovery || shared.RouteNeedsRediscovery && shared.RetiredRoutes.Count > 0 || (observation.RouteRediscovery.TryGetValue(observed.Id, out bool rediscover) ? rediscover : shared.RouteNeedsRediscovery)),
                    GlobalRouteRediscovery = shared.GlobalRouteRediscovery,
                    AllowHistoricalTravelConditions = historicalTravel
                };
                if (shared.Completed && shared.Routes.Count != 0)
                {
                    AutoPlayEventRoute[] travel = NavigationTravelRoutes(observed, shared, aggregateByKey.ContainsKey, historicalTravel, availability, route => reusableRoute?.Invoke(aggregateByKey[observation.VisitKey].Visit, observed, route) == true).ToArray();
                    // Completion alone does not prove connectivity under a new
                    // source predicate. Reobserve a previously real connection
                    // without replaying choices authenticated for the old predicate.
                    // A native return to this same component also bounds the probe.
                    if (connectionProbe && CanProbeNavigation(local))
                    {
                        local.RouteNeedsRediscovery = true;
                        local.Event = observed with { ChangesStory = false };
                    }
                    if (travel.Length != 0)
                    {
                        travelByEvent.Add(key, (local, travel));
                        if (!hint && CanProbeNavigation(local) && travel.Any(route => !IsNavigationRouteConfirmed(route, recorded, valid)))
                        {
                            local.RouteNeedsRediscovery = true;
                            if (!NeedsNavigationExecution(observation, local, readAvailability))
                            {
                                local.Event = observed with { ChangesStory = false };
                            }
                        }
                    }
                }
                scoped.Events.Add(local);
            }
            view.Visits.Add(scoped);
        }
        foreach (AutoPlayNavigationRoute edge in State.NavigationRoutes)
        {
            if (!travelByEvent.TryGetValue((edge.SourceKey, edge.EventId), out var candidate) || !valid.Contains(edge.DestinationKey) || edge.Route.DestinationVisitKey != navigationByKey[edge.DestinationKey].VisitKey)
            {
                continue;
            }
            if (candidate.Travel.Any(route => SameTravelRoute(route, edge.Route)))
            {
                candidate.Scoped.Routes.Add(edge.Route with { DestinationVisitKey = edge.DestinationKey });
            }
        }
        AutoPlayVisit AggregateVisit(AutoPlayVisit visit)
        {
            return aggregateByKey[navigationByKey[visit.Key].VisitKey].Visit;
        }
        return new(view, (visit, item) => phaseOrder(AggregateVisit(visit), item), (visit, item) => progressionOrder(AggregateVisit(visit), item), normalizeLegacyRoutes: false, observationsCoverWholeVisit, candidateProgressionOrder is null ? null : (visit, _, candidate) => ProgressionOrder(AggregateVisit(visit), candidate), candidateExplorationOrder is null ? null : (visit, _, candidate) => ExplorationOrder(AggregateVisit(visit), candidate), intrinsicGoal is null ? null : (visit, item) => intrinsicGoal(AggregateVisit(visit), item), reusableRoute is null ? null : (visit, item, route) => reusableRoute(AggregateVisit(visit), item, route));
    }

    private IEnumerable<AutoPlayEventRoute> UnconfirmedNavigationRoutes(AutoPlayNavigationVisit observation, AutoPlayEventCoverage<TDeferral> scoped, IReadOnlySet<string> valid, Func<AutoPlayNavigationVisit, AutoPlayEvent, AutoPlayEventAvailability?>? readAvailability)
    {
        if (!CanProbeNavigation(scoped))
        {
            return [];
        }
        AutoPlayEvent observed = observation.Events.Single(item => item.Id == scoped.Event.Id);
        AutoPlayEventCoverage<TDeferral> shared = FindEvent(observation.VisitKey, observed.Id);
        IEnumerable<AutoPlayNavigationRoute> recorded = State.NavigationRoutes.Where(edge => edge.SourceKey == observation.Key && edge.EventId == scoped.Event.Id);
        AutoPlayEventAvailability? availability = readAvailability?.Invoke(observation, observed);
        return NavigationTravelRoutes(observed, shared, key => State.Visits.Any(visit => visit.Visit.Key == key), availability: availability, reusable: route => reusableRoute?.Invoke(FindVisit(observation.VisitKey).Visit, observed, route) == true).Where(route => !IsNavigationRouteConfirmed(route, recorded, valid));
    }

    private static bool IsNavigationRouteConfirmed(AutoPlayEventRoute route, IEnumerable<AutoPlayNavigationRoute> recorded, IReadOnlySet<string> valid)
    {
        // Choice observations can acquire a new identity after native local state changes.
        // Connectivity is already proved when this source reached the same destination
        // under the same entry predicate and target, regardless of the older choice key.
        return recorded.Any(edge => valid.Contains(edge.DestinationKey) && edge.Route.DestinationVisitKey == route.DestinationVisitKey && edge.Route.ConditionSignature == route.ConditionSignature && edge.Route.TargetId == route.TargetId && edge.Route.ObservedStoryChanged == route.ObservedStoryChanged);
    }

    private static bool CanProbeNavigation(AutoPlayEventCoverage<TDeferral> scoped)
    {
        return scoped.Available && !scoped.Unavailable && !scoped.PolicyDeferred && scoped.BlockedReason is null;
    }

    private static IEnumerable<AutoPlayEventRoute> NavigationTravelRoutes(AutoPlayEvent observed, AutoPlayEventCoverage<TDeferral> shared, Func<string, bool> visitExists, bool allowHistoricalConditions = false, AutoPlayEventAvailability? availability = null, Func<AutoPlayEventRoute, bool>? reusable = null)
    {
        if (availability?.Unavailable == true)
        {
            return [];
        }
        AutoPlayEventCoverage<TDeferral> candidates = new()
        {
            Event = observed,
            Completed = shared.Completed,
            Routes = shared.Routes,
            UnavailableVariants = availability?.UnavailableVariants ?? shared.UnavailableVariants,
            PolicyDeferredVariants = shared.PolicyDeferredVariants,
            AllowHistoricalTravelConditions = allowHistoricalConditions
        };
        return TravelRoutes(candidates, reusable).Where(route => visitExists(route.DestinationVisitKey));
    }

    private AutoPlayNavigationVisit FindNavigationVisit(string key)
    {
        return State.NavigationVisits.SingleOrDefault(visit => visit.Key == key) ?? throw new InvalidOperationException($"Unknown navigation visit '{key}'.");
    }
}
