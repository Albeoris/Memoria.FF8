using System.Text.Json.Serialization;

namespace Memoria.AutoPlay;

public enum AutoPlayEventKind
{
    Interaction,
    Transition
}

public enum AutoPlayBlockKind
{
    Walking
}

public sealed record AutoPlayVisit(string Key, string Region);

/// <summary>ChangesStory is supplied by script-write analysis; Order permits explicit policy overrides.</summary>
public sealed record AutoPlayEvent(string Id, AutoPlayEventKind Kind, string? DestinationVisitKey = null, bool ChangesStory = false, int Order = 0, string? ConditionSignature = null, IReadOnlyList<string>? Variants = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? EffectFingerprint { get; init; }
}

public sealed class AutoPlayConditionCoverage
{
    public HashSet<string> ConsumedEntries { get; set; } = new(StringComparer.Ordinal);
    public HashSet<string> ConsumedExits { get; set; } = new(StringComparer.Ordinal);
    public string? ActiveEntry { get; set; }

    public bool HasExecutedEntry(string signature) => ConsumedEntries.Contains(signature);
}

public sealed record AutoPlayChoiceSelection(string Key, int Selection);
public sealed record AutoPlayEventRoute(string DestinationVisitKey, string? ConditionSignature, bool? ObservedStoryChanged, IReadOnlyList<AutoPlayChoiceSelection>? Selections, string? TargetId = null);
public sealed record AutoPlayRetiredRoute(AutoPlayEventRoute Route, string ActualChoiceKey, int FirstChoice, int LastChoice, IReadOnlyList<AutoPlayChoiceSelection> ExecutedPrefix);
public sealed record AutoPlayTravelGoal(string NavigationKey, string? EventId = null, string? Conditions = null);
public sealed record AutoPlayPlanStep(string VisitKey, AutoPlayEvent Event, bool IsTravel, AutoPlayEventRoute? Route = null, string? RefreshVisitKey = null, AutoPlayTravelGoal? Goal = null)
{
    public bool IsNavigationProbe { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DestinationNavigationKey { get; init; }
}
public sealed record AutoPlayEventAvailability(bool Unavailable, HashSet<string> UnavailableVariants, string? Fingerprint)
{
    public IReadOnlySet<string>? AttemptedConditions { get; init; }
}
public sealed record AutoPlayUnavailableAttempt(string SourceConditionSignature, string DestinationVisitKey, string GuardKey, string GuardFingerprint, string? TargetId = null);

public sealed class AutoPlayEventCoverage<TDeferral> where TDeferral : class, IAutoPlayParticipantPolicyDeferral
{
    public AutoPlayEvent Event { get; set; } = new(string.Empty, AutoPlayEventKind.Interaction);
    public bool Available { get; set; }
    public bool Completed { get; set; }
    public string? BlockedReason { get; set; }
    public AutoPlayBlockKind? BlockKind { get; set; }
    public int? WalkingSearchRevision { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WalkingBlockContext { get; set; }
    public AutoPlayConditionCoverage? Conditions { get; set; }
    public bool? ObservedStoryChanged { get; set; }
    public string? ObservedConditionSignature { get; set; }
    public List<AutoPlayEventRoute> Routes { get; set; } = [];
    public List<AutoPlayRetiredRoute> RetiredRoutes { get; set; } = [];
    public bool RouteNeedsRediscovery { get; set; }
    /// <summary>An explicit route invalidation overrides optional component observations until native completion.</summary>
    public bool GlobalRouteRediscovery { get; set; }
    public List<AutoPlayUnavailableAttempt> UnavailableAttempts { get; set; } = [];
    public bool Unavailable { get; set; }
    public HashSet<string> UnavailableVariants { get; set; } = new(StringComparer.Ordinal);
    public string? AvailabilityFingerprint { get; set; }
    public HashSet<string> CompletedAvailabilityFingerprints { get; set; } = new(StringComparer.Ordinal);
    public List<TDeferral> ParticipantPolicyDeferrals { get; set; } = [];
    public HashSet<string> PolicyDeferredVariants { get; set; } = new(StringComparer.Ordinal);
    public bool PolicyDeferred { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    internal bool AllowHistoricalTravelConditions { get; set; }
}

public sealed class AutoPlayVisitCoverage<TDeferral> where TDeferral : class, IAutoPlayParticipantPolicyDeferral
{
    public AutoPlayVisit Visit { get; set; } = new(string.Empty, string.Empty);
    public List<AutoPlayEventCoverage<TDeferral>> Events { get; set; } = [];
}

public enum AutoPlayChoiceStepKind
{
    SaveBeforeChoice,
    Select,
    Replay,
    RestoreContinuation,
    Complete,
    PolicyDeferred
}

public sealed record AutoPlayChoiceStep(AutoPlayChoiceStepKind Kind, int? Selection = null, string? Checkpoint = null);
public sealed record AutoPlayPolicyChoiceCheckpoint(string? BeforeCheckpoint, bool InputCheckpointPrepared, string? ContinuationCheckpoint, IReadOnlyList<AutoPlayChoiceSelection>? BeforeSelections, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AutoPlayInputSearchContext? BeforeContext = null);

public sealed class AutoPlayChoiceCoverage
{
    public string Key { get; set; } = string.Empty;
    public int OptionCount { get; set; }
    public int FirstOption { get; set; }
    public string? BeforeCheckpoint { get; set; }
    public bool InputCheckpointPrepared { get; set; }
    public string? SupersededInputDomain { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ReplayDeferredReason { get; set; }
    public string? ContinuationCheckpoint { get; set; }
    public List<int> CompletedOptions { get; set; } = [];
    public int? ActiveOption { get; set; }
    public bool Finished { get; set; }
    public List<AutoPlayChoiceSelection>? BeforeSelections { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AutoPlayInputSearchContext? BeforeContext { get; set; }
    public HashSet<int> PolicyDeferredOptions { get; set; } = [];
    public bool PolicyExhausted { get; set; }
    public string? PolicyScope { get; set; }
    public Dictionary<string, AutoPlayPolicyChoiceCheckpoint> PolicyCheckpoints { get; set; } = new(StringComparer.Ordinal);
}

public sealed class AutoPlayPlannerState<TDeferral> where TDeferral : class, IAutoPlayParticipantPolicyDeferral
{
    public List<AutoPlayVisitCoverage<TDeferral>> Visits { get; set; } = [];
    public List<AutoPlayChoiceCoverage> Choices { get; set; } = [];
    public List<AutoPlayNavigationVisit> NavigationVisits { get; set; } = [];
    public List<AutoPlayNavigationRoute> NavigationRoutes { get; set; } = [];
    public List<AutoPlayRetiredNavigationRoute> NavigationRetirements { get; set; } = [];
}

/// <summary>A deterministic frontier planner with stable visit graphs and separately consumed event conditions.</summary>
public sealed partial class AutoPlayPlanner<TDeferral> where TDeferral : class, IAutoPlayParticipantPolicyDeferral
{
    public const int CurrentWalkingSearchRevision = 6;
    private readonly Func<AutoPlayVisit, AutoPlayEvent, int> phaseOrder;
    private readonly Func<AutoPlayVisit, AutoPlayEvent, int> progressionOrder;
    private readonly Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventCoverage<TDeferral>, int>? candidateProgressionOrder;
    private readonly Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventCoverage<TDeferral>, int>? candidateExplorationOrder;
    private readonly bool observationsCoverWholeVisit;
    private readonly Func<AutoPlayVisit, AutoPlayEvent, bool>? intrinsicGoal;
    private readonly Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventRoute, bool>? reusableRoute;
    private sealed record PlanCandidate(AutoPlayVisitCoverage<TDeferral> Visit, AutoPlayEventCoverage<TDeferral> Coverage);

    public AutoPlayPlannerState<TDeferral> State { get; }

    public AutoPlayPlanner(AutoPlayPlannerState<TDeferral>? state = null, Func<AutoPlayVisit, AutoPlayEvent, int>? phaseOrder = null, Func<AutoPlayVisit, AutoPlayEvent, int>? progressionOrder = null, bool observationsCoverWholeVisit = false, Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventCoverage<TDeferral>, int>? candidateProgressionOrder = null, Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventCoverage<TDeferral>, int>? candidateExplorationOrder = null, Func<AutoPlayVisit, AutoPlayEvent, bool>? intrinsicGoal = null, Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventRoute, bool>? reusableRoute = null) : this(state, phaseOrder, progressionOrder, normalizeLegacyRoutes: true, observationsCoverWholeVisit, candidateProgressionOrder, candidateExplorationOrder, intrinsicGoal, reusableRoute)
    {
    }

    private AutoPlayPlanner(AutoPlayPlannerState<TDeferral>? state, Func<AutoPlayVisit, AutoPlayEvent, int>? phaseOrder, Func<AutoPlayVisit, AutoPlayEvent, int>? progressionOrder, bool normalizeLegacyRoutes, bool observationsCoverWholeVisit, Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventCoverage<TDeferral>, int>? candidateProgressionOrder = null, Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventCoverage<TDeferral>, int>? candidateExplorationOrder = null, Func<AutoPlayVisit, AutoPlayEvent, bool>? intrinsicGoal = null, Func<AutoPlayVisit, AutoPlayEvent, AutoPlayEventRoute, bool>? reusableRoute = null)
    {
        State = state ?? new AutoPlayPlannerState<TDeferral>();
        this.phaseOrder = phaseOrder ?? ((_, _) => 0);
        this.progressionOrder = progressionOrder ?? ((_, _) => 0);
        this.candidateProgressionOrder = candidateProgressionOrder;
        this.candidateExplorationOrder = candidateExplorationOrder;
        this.observationsCoverWholeVisit = observationsCoverWholeVisit;
        this.intrinsicGoal = intrinsicGoal;
        this.reusableRoute = reusableRoute;
        if (normalizeLegacyRoutes)
        {
            foreach (AutoPlayEventCoverage<TDeferral> item in State.Visits.SelectMany(visit => visit.Events))
            {
                NormalizeLegacyRoute(item);
            }
        }
    }

    public void Observe(AutoPlayVisit visit, IReadOnlyList<AutoPlayEvent> events)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(visit.Key);
        if (events.Select(item => item.Id).Distinct(StringComparer.Ordinal).Count() != events.Count)
        {
            throw new ArgumentException("Event identifiers must be unique within a visit.", nameof(events));
        }
        AutoPlayVisitCoverage<TDeferral>? coverage = State.Visits.SingleOrDefault(item => item.Visit.Key == visit.Key);
        if (coverage is null)
        {
            coverage = new AutoPlayVisitCoverage<TDeferral> { Visit = visit };
            State.Visits.Add(coverage);
        }
        coverage.Visit = visit;
        foreach (AutoPlayEventCoverage<TDeferral> item in coverage.Events)
        {
            item.Available = false;
        }
        foreach (AutoPlayEvent item in events.OrderBy(item => item.Id, StringComparer.Ordinal))
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(item.Id);
            AutoPlayEventCoverage<TDeferral>? previous = coverage.Events.SingleOrDefault(candidate => candidate.Event.Id == item.Id);
            if (previous is null)
            {
                coverage.Events.Add(new AutoPlayEventCoverage<TDeferral> { Event = item, Available = true, Conditions = item.ConditionSignature is null ? null : new AutoPlayConditionCoverage() });
            }
            else
            {
                if (!StringComparer.Ordinal.Equals(item.ConditionSignature, previous.ObservedConditionSignature))
                {
                    previous.ObservedStoryChanged = null;
                    previous.ObservedConditionSignature = null;
                }
                previous.Event = item with { DestinationVisitKey = item.DestinationVisitKey ?? previous.Event.DestinationVisitKey, Kind = previous.Event.DestinationVisitKey is not null ? AutoPlayEventKind.Transition : item.Kind };
                previous.Available = true;
                if (!previous.UnavailableAttempts.Any(attempt => attempt.SourceConditionSignature == item.ConditionSignature))
                {
                    previous.Unavailable = false;
                    previous.UnavailableVariants.Clear();
                    previous.AvailabilityFingerprint = null;
                }
                else
                {
                    previous.Unavailable = ObservedVariants(previous).All(previous.UnavailableVariants.Contains);
                }
                if (item.ConditionSignature is string signature)
                {
                    if (previous.Conditions is null)
                    {
                        previous.Conditions = new AutoPlayConditionCoverage();
                        if (previous.Completed || previous.BlockedReason is not null)
                        {
                            // Legacy completion has no evidence that this newly observed predicate was an executed entry.
                            previous.Conditions.ConsumedExits.Add(signature);
                        }
                    }
                    else if (!previous.Conditions.HasExecutedEntry(signature))
                    {
                        previous.BlockedReason = null;
                        previous.BlockKind = null;
                        previous.WalkingSearchRevision = null;
                        previous.WalkingBlockContext = null;
                    }
                }
            }
        }
    }

    public void BeginEvent(string visitKey, string eventId)
    {
        AutoPlayEventCoverage<TDeferral> item = FindEvent(visitKey, eventId);
        if (item.Event.ConditionSignature is string signature)
        {
            item.Conditions ??= new AutoPlayConditionCoverage();
            item.Conditions.ActiveEntry = signature;
        }
    }

    public void Completed(string visitKey, string eventId, string? destinationVisitKey = null, string? exitSignature = null, bool? observedStoryChanged = null, IReadOnlyList<AutoPlayChoiceSelection>? selections = null, string? entrySignature = null, bool entrySignatureAuthoritative = false, string? entryAvailabilityFingerprint = null, bool availabilityFingerprintAuthoritative = false, string? targetId = null)
    {
        AutoPlayEventCoverage<TDeferral> item = FindEvent(visitKey, eventId);
        item.Completed = true;
        item.RouteNeedsRediscovery = false;
        item.GlobalRouteRediscovery = false;
        item.BlockedReason = null;
        item.BlockKind = null;
        item.WalkingSearchRevision = null;
        item.WalkingBlockContext = null;
        item.Unavailable = false;
        string? completedAvailability = availabilityFingerprintAuthoritative ? entryAvailabilityFingerprint : item.AvailabilityFingerprint;
        if (completedAvailability is string availability)
        {
            item.CompletedAvailabilityFingerprints.Add(availability);
        }
        item.ObservedStoryChanged = observedStoryChanged;
        string? entry = entrySignatureAuthoritative ? entrySignature : entrySignature ?? item.Conditions?.ActiveEntry ?? item.Event.ConditionSignature;
        item.ObservedConditionSignature = observedStoryChanged is null ? null : entry;
        ConsumeConditions(item, exitSignature, entry, entrySignatureAuthoritative: true);
        if (destinationVisitKey is not null)
        {
            AutoPlayEventRoute route = new(destinationVisitKey, entry, observedStoryChanged, selections?.ToArray(), targetId);
            item.Routes.RemoveAll(previous => previous.DestinationVisitKey == route.DestinationVisitKey && previous.ConditionSignature == route.ConditionSignature && previous.TargetId == route.TargetId && (previous.Selections is null ? route.Selections is null : route.Selections is not null && previous.Selections.SequenceEqual(route.Selections)));
            item.Routes.Add(route);
            item.Event = item.Event with { DestinationVisitKey = destinationVisitKey, Kind = AutoPlayEventKind.Transition };
        }
        if (!entrySignatureAuthoritative)
        {
            NormalizeLegacyRoute(item);
        }
    }

    public void Block(string visitKey, string eventId, string reason, AutoPlayBlockKind? kind = null)
    {
        Block(visitKey, eventId, reason, kind, CurrentWalkingSearchRevision);
    }

    public void Block(string visitKey, string eventId, string reason, AutoPlayBlockKind? kind, int walkingSearchRevision)
    {
        Block(visitKey, eventId, reason, kind, walkingSearchRevision, null);
    }

    public void Block(string visitKey, string eventId, string reason, AutoPlayBlockKind? kind, int walkingSearchRevision, string? walkingBlockContext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        AutoPlayEventCoverage<TDeferral> item = FindEvent(visitKey, eventId);
        item.BlockedReason = reason;
        item.BlockKind = kind;
        item.WalkingSearchRevision = kind == AutoPlayBlockKind.Walking ? walkingSearchRevision : null;
        item.WalkingBlockContext = kind == AutoPlayBlockKind.Walking ? walkingBlockContext : null;
        ConsumeConditions(item, null);
    }

    public static bool IsSoftWalkingBlock(AutoPlayEventCoverage<TDeferral> item)
    {
        if (item.BlockedReason is null || item.Unavailable || item.UnavailableAttempts.Any(attempt => attempt.SourceConditionSignature == item.Event.ConditionSignature))
        {
            return false;
        }
        return item.BlockKind == AutoPlayBlockKind.Walking || item.BlockKind is null && item.BlockedReason is "No discovered approach selects this actor with the ordinary talk query." or "None of the discovered coordinate approaches activated a native contact callback." or "No native walking approach reached and selected this actor with the ordinary talk query." or "No native walking approach activated the intended contact callback.";
    }

    public void RetireTravelRoute(string visitKey, string eventId, AutoPlayEventRoute route, string actualChoiceKey, int first, int last, IReadOnlyList<AutoPlayChoiceSelection>? executedPrefix)
    {
        ArgumentNullException.ThrowIfNull(route);
        ArgumentException.ThrowIfNullOrWhiteSpace(actualChoiceKey);
        ArgumentOutOfRangeException.ThrowIfNegative(first);
        ArgumentOutOfRangeException.ThrowIfLessThan(last, first);
        AutoPlayEventCoverage<TDeferral> item = FindEvent(visitKey, eventId);
        if (route.Selections is null || executedPrefix is null || executedPrefix.Count > route.Selections.Count || !route.Selections.Take(executedPrefix.Count).SequenceEqual(executedPrefix))
        {
            throw new InvalidOperationException("Route retirement requires the exact authenticated executed prefix of its recorded choices.");
        }
        if (executedPrefix.Count < route.Selections.Count)
        {
            AutoPlayChoiceSelection expected = route.Selections[executedPrefix.Count];
            if (expected.Key == actualChoiceKey && expected.Selection >= first && expected.Selection <= last)
            {
                throw new InvalidOperationException("The actual next choice still admits the recorded route selection.");
            }
        }
        if (!OrderedEvents(FindVisit(visitKey)).Contains(item) || !TravelRoutes(item, route => reusableRoute?.Invoke(FindVisit(visitKey).Visit, item.Event, route) == true).Any(candidate => SameTravelRoute(candidate, route)))
        {
            throw new InvalidOperationException("Only an exact known eligible travel route can be retired.");
        }
        AutoPlayEventRoute recorded = item.Routes.Single(candidate => SameTravelRoute(candidate, route));
        item.RetiredRoutes.Add(new(recorded with { Selections = recorded.Selections!.ToArray() }, actualChoiceKey, first, last, executedPrefix.ToArray()));
        item.Routes.Remove(recorded);
        MarkRouteNeedsRediscovery(visitKey, eventId);
    }

    public void MarkRouteNeedsRediscovery(string visitKey, string eventId)
    {
        AutoPlayEventCoverage<TDeferral> item = FindEvent(visitKey, eventId);
        item.RouteNeedsRediscovery = true;
        item.GlobalRouteRediscovery = true;
    }

    private static bool SameTravelRoute(AutoPlayEventRoute left, AutoPlayEventRoute right)
    {
        return left.DestinationVisitKey == right.DestinationVisitKey && left.ConditionSignature == right.ConditionSignature && left.ObservedStoryChanged == right.ObservedStoryChanged && left.TargetId == right.TargetId && (left.Selections is null ? right.Selections is null : right.Selections is not null && left.Selections.SequenceEqual(right.Selections));
    }

    public void MarkUnavailable(string visitKey, string eventId, AutoPlayUnavailableAttempt attempt)
    {
        AutoPlayEventCoverage<TDeferral> item = FindEvent(visitKey, eventId);
        string targetId = attempt.TargetId ?? item.Event.Id;
        if (item.Event.ConditionSignature != attempt.SourceConditionSignature || string.IsNullOrWhiteSpace(attempt.GuardKey) || string.IsNullOrWhiteSpace(attempt.GuardFingerprint) || !ObservedVariants(item).Contains(targetId, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("Native unavailability requires its exact current source condition and a known destination guard.");
        }
        attempt = attempt with { TargetId = targetId };
        if (!item.UnavailableAttempts.Contains(attempt))
        {
            item.UnavailableAttempts.Add(attempt);
        }
        item.UnavailableVariants.Add(targetId);
        item.Unavailable = ObservedVariants(item).All(item.UnavailableVariants.Contains);
        if (item.Conditions is not null)
        {
            item.Conditions.ActiveEntry = null;
        }
    }

    public void RefreshUnavailable(string visitKey, IReadOnlyDictionary<string, string> guardFingerprints)
    {
        AutoPlayVisitCoverage<TDeferral> visit = FindVisit(visitKey);
        var updates = visit.Events.Where(item => item.Available).Select(item => (Event: item, Availability: ReadAvailability(item, guardFingerprints))).ToArray();
        foreach (var update in updates)
        {
            update.Event.UnavailableVariants = update.Availability.UnavailableVariants;
            update.Event.Unavailable = update.Availability.Unavailable;
            update.Event.AvailabilityFingerprint = update.Availability.Fingerprint;
        }
    }

    /// <summary>Projects native eligibility facts without changing event coverage or consuming execution.</summary>
    public static AutoPlayEventAvailability ReadAvailability(AutoPlayEventCoverage<TDeferral> item, IReadOnlyDictionary<string, string> guardFingerprints)
    {
        AutoPlayUnavailableAttempt[] attempts = item.UnavailableAttempts.Where(attempt => attempt.SourceConditionSignature == item.Event.ConditionSignature && ObservedVariants(item).Contains(attempt.TargetId ?? item.Event.Id, StringComparer.Ordinal)).ToArray();
        if (attempts.Length == 0)
        {
            return new(false, new(StringComparer.Ordinal), null);
        }
        foreach (string key in attempts.Select(attempt => attempt.GuardKey).Distinct(StringComparer.Ordinal))
        {
            if (!guardFingerprints.TryGetValue(key, out string? fingerprint) || string.IsNullOrWhiteSpace(fingerprint))
            {
                throw new InvalidOperationException("A destination eligibility dependency is unknown; native unavailability cannot be refreshed.");
            }
        }
        HashSet<string> unavailable = attempts.Where(attempt => guardFingerprints[attempt.GuardKey] == attempt.GuardFingerprint).Select(attempt => attempt.TargetId ?? item.Event.Id).Where(target => ObservedVariants(item).Contains(target, StringComparer.Ordinal)).ToHashSet(StringComparer.Ordinal);
        string signature = item.Event.ConditionSignature + "|" + string.Join('|', attempts.Select(attempt => attempt.GuardKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(key => key + "=" + guardFingerprints[key]));
        return new(ObservedVariants(item).All(unavailable.Contains), unavailable, signature);
    }

    private static IReadOnlyList<string> ObservedVariants(AutoPlayEventCoverage<TDeferral> item)
    {
        return item.Event.Variants is { Count: > 0 } variants ? variants : [item.Event.Id];
    }

    /// <summary>Uses recorded routes for frontiers and optional remote refreshes; returns null when neither is reachable.</summary>
    public AutoPlayPlanStep? Plan(string currentVisitKey, Func<AutoPlayVisit, bool>? needsRefresh = null, string? refreshVisitKey = null, Func<AutoPlayVisit, AutoPlayEvent, int>? frontierPriority = null, Func<AutoPlayPlanStep, bool>? canTravel = null, AutoPlayTravelGoal? preferredGoal = null, bool strongPreferredGoal = false, Func<AutoPlayVisit, AutoPlayEvent, bool>? preferFrontier = null, IReadOnlyDictionary<string, string>? localTieOrder = null)
    {
        Dictionary<string, AutoPlayVisitCoverage<TDeferral>> visits = IndexVisits(State.Visits, item => item.Visit.Key);
        if (!visits.TryGetValue(currentVisitKey, out AutoPlayVisitCoverage<TDeferral>? current))
        {
            throw new InvalidOperationException($"Unknown visit '{currentVisitKey}'.");
        }
        Dictionary<string, AutoPlayPlanStep?> routes = new(StringComparer.Ordinal) { [currentVisitKey] = null };
        Dictionary<string, int> distances = new(StringComparer.Ordinal) { [currentVisitKey] = 0 };
        List<PlanCandidate> candidates = [];
        Queue<string> pending = new();
        pending.Enqueue(currentVisitKey);
        while (pending.TryDequeue(out string? key))
        {
            AutoPlayVisitCoverage<TDeferral> visit = visits[key];
            foreach (AutoPlayEventCoverage<TDeferral> edge in OrderedEvents(visit))
            {
                if (NeedsExecution(edge) && intrinsicGoal?.Invoke(visit.Visit, edge.Event) != false)
                {
                    candidates.Add(new(visit, edge));
                }
                foreach (AutoPlayEventRoute route in TravelRoutes(edge, route => reusableRoute?.Invoke(visit.Visit, edge.Event, route) == true))
                {
                    string destination = route.DestinationVisitKey;
                    if (routes.ContainsKey(destination) || !visits.ContainsKey(destination))
                    {
                        continue;
                    }
                    routes.Add(destination, routes[key] ?? new AutoPlayPlanStep(key, edge.Event with { DestinationVisitKey = destination }, true, route));
                    distances.Add(destination, distances[key] + 1);
                    pending.Enqueue(destination);
                }
            }
        }
        AutoPlayPlanStep? TravelToEvent(PlanCandidate candidate) => routes[candidate.Visit.Visit.Key] is { } first ? first with { Goal = new(candidate.Visit.Visit.Key, candidate.Coverage.Event.Id, candidate.Coverage.Event.ConditionSignature) } : null;
        AutoPlayPlanStep RefreshPlan(string key) => routes[key]! with { RefreshVisitKey = key, Goal = new(key) };
        bool CanReach(PlanCandidate candidate) => canTravel is null || TravelToEvent(candidate) is not { } first || canTravel(first);
        bool CanRefresh(string key) => key != currentVisitKey && routes.ContainsKey(key) && (canTravel is null || canTravel(RefreshPlan(key)));
        bool PreferredFrontier(PlanCandidate candidate) => preferFrontier is not null && ProgressionOrder(candidate.Visit.Visit, candidate.Coverage) <= 0 && preferFrontier(candidate.Visit.Visit, candidate.Coverage.Event);
        bool HasHigherPriorityProgression(int priority)
        {
            return candidates.Any(item =>
            {
                int order = ProgressionOrder(item.Visit.Visit, item.Coverage);
                return (order < priority || order == priority && PreferredFrontier(item)) && CanReach(item);
            });
        }
        bool HasHigherPriorityContinuation(PlanCandidate continuation)
        {
            var priority = (ProgressionOrder(continuation.Visit.Visit, continuation.Coverage), ExplorationOrder(continuation.Visit.Visit, continuation.Coverage));
            return candidates.Any(item => (ProgressionOrder(item.Visit.Visit, item.Coverage), ExplorationOrder(item.Visit.Visit, item.Coverage)).CompareTo(priority) < 0 && CanReach(item));
        }
        if (preferredGoal is { EventId: not null } goal)
        {
            PlanCandidate? continuation = candidates.FirstOrDefault(item => item.Visit.Visit.Key == goal.NavigationKey && item.Coverage.Event.Id == goal.EventId && item.Coverage.Event.ConditionSignature == goal.Conditions && CanReach(item));
            if (continuation is not null && (strongPreferredGoal || !HasHigherPriorityContinuation(continuation)))
            {
                return TravelToEvent(continuation) ?? new AutoPlayPlanStep(currentVisitKey, continuation.Coverage.Event, false);
            }
        }
        else if (preferredGoal is { NavigationKey: string refreshGoal } && needsRefresh is not null && CanRefresh(refreshGoal) && (refreshVisitKey == refreshGoal || needsRefresh(visits[refreshGoal].Visit)) && (strongPreferredGoal || !HasHigherPriorityProgression(0)))
        {
            return RefreshPlan(refreshGoal);
        }
        var ordered = candidates.Where(CanReach).OrderBy(item => ProgressionOrder(item.Visit.Visit, item.Coverage))
            .ThenBy(item => ExplorationOrder(item.Visit.Visit, item.Coverage))
            .ThenBy(item => frontierPriority?.Invoke(item.Visit.Visit, item.Coverage.Event) ?? 0)
            .ThenByDescending(PreferredFrontier)
            .ThenBy(item => item.Coverage.Event.ChangesStory)
            .ThenBy(item => phaseOrder(item.Visit.Visit, item.Coverage.Event))
            .ThenBy(item => item.Visit.Visit.Region != current.Visit.Region)
            .ThenBy(item => item.Coverage.Event.Order)
            .ThenBy(item => item.Coverage.Event.Kind)
            .ThenBy(item => distances[item.Visit.Visit.Key])
            .ThenBy(item => item.Visit.Visit.Key, StringComparer.Ordinal)
            .ThenBy(item => item.Visit.Visit.Key == currentVisitKey ? localTieOrder?.GetValueOrDefault(item.Coverage.Event.Id, item.Coverage.Event.Id) ?? item.Coverage.Event.Id : item.Coverage.Event.Id, StringComparer.Ordinal);
        var selected = ordered.FirstOrDefault();
        if (needsRefresh is not null && (selected is null || ProgressionOrder(selected.Visit.Visit, selected.Coverage) >= 0 && !PreferredFrontier(selected)))
        {
            int selectedPriority = selected is null ? int.MaxValue : frontierPriority?.Invoke(selected.Visit.Visit, selected.Coverage.Event) ?? 0;
            var ordinary = ordered.FirstOrDefault(item => !item.Coverage.Event.ChangesStory && ProgressionOrder(item.Visit.Visit, item.Coverage) <= 0 && (frontierPriority?.Invoke(item.Visit.Visit, item.Coverage.Event) ?? 0) <= selectedPriority);
            if (ordinary is not null)
            {
                selected = ordinary;
            }
            else
            {
                string? refresh = refreshVisitKey is not null && CanRefresh(refreshVisitKey) ? refreshVisitKey : routes.Keys.Where(key => key != currentVisitKey && needsRefresh(visits[key].Visit) && CanRefresh(key))
                    .OrderBy(key => phaseOrder(visits[key].Visit, routes[key]!.Event))
                    .ThenBy(key => visits[key].Visit.Region != current.Visit.Region)
                    .ThenBy(key => distances[key])
                    .ThenBy(key => key, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (refresh is not null)
                {
                    return RefreshPlan(refresh);
                }
            }
        }
        if (selected is null)
        {
            return null;
        }
        return TravelToEvent(selected) ?? new AutoPlayPlanStep(selected.Visit.Visit.Key, selected.Coverage.Event, false);
    }

    public int ReachableFrontierCount(string currentVisitKey, string? excludedVisit = null, string? excludedEvent = null, Func<AutoPlayVisit, bool>? needsRefresh = null)
    {
        HashSet<string> reached = [];
        Queue<string> pending = new();
        pending.Enqueue(currentVisitKey);
        int count = 0;
        while (pending.TryDequeue(out string? key))
        {
            if (!reached.Add(key))
            {
                continue;
            }
            AutoPlayVisitCoverage<TDeferral>? visit = State.Visits.SingleOrDefault(item => item.Visit.Key == key);
            if (visit is null)
            {
                continue;
            }
            if (key != currentVisitKey && key != excludedVisit && needsRefresh?.Invoke(visit.Visit) == true)
            {
                count++;
            }
            foreach (AutoPlayEventCoverage<TDeferral> item in OrderedEvents(visit))
            {
                if ((key != excludedVisit || item.Event.Id != excludedEvent) && NeedsExecution(item) && intrinsicGoal?.Invoke(visit.Visit, item.Event) != false)
                {
                    count++;
                }
                foreach (AutoPlayEventRoute route in TravelRoutes(item, route => reusableRoute?.Invoke(visit.Visit, item.Event, route) == true))
                {
                    pending.Enqueue(route.DestinationVisitKey);
                }
            }
        }
        return count;
    }

    /// <summary>Keys identify the choice and relevant story state, never the history of alternative selections.</summary>
    public void ObserveChoice(string key, int optionCount, int firstOption = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentOutOfRangeException.ThrowIfLessThan(optionCount, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(firstOption);
        AutoPlayChoiceCoverage? choice = State.Choices.SingleOrDefault(item => item.Key == key);
        if (choice is null)
        {
            State.Choices.Add(new AutoPlayChoiceCoverage { Key = key, OptionCount = optionCount, FirstOption = firstOption });
        }
        else if (choice.OptionCount != optionCount || choice.FirstOption != firstOption)
        {
            throw new InvalidOperationException("A changed choice requires a distinct state key.");
        }
    }

    public AutoPlayChoiceStep PlanChoice(string key)
    {
        AutoPlayChoiceCoverage choice = FindChoice(key);
        if (choice.Finished || choice.PolicyExhausted || choice.ReplayDeferredReason is not null)
        {
            return new AutoPlayChoiceStep(AutoPlayChoiceStepKind.Complete);
        }
        if (choice.ActiveOption is not null)
        {
            throw new InvalidOperationException("Wait for the active choice to return control before planning another option.");
        }
        if (choice.BeforeCheckpoint is null)
        {
            return new AutoPlayChoiceStep(AutoPlayChoiceStepKind.SaveBeforeChoice);
        }
        int selection = Enumerable.Range(choice.FirstOption, choice.OptionCount).FirstOrDefault(index => !choice.CompletedOptions.Contains(index) && !choice.PolicyDeferredOptions.Contains(index), -1);
        if (selection < 0)
        {
            return choice.CompletedOptions.Count == 0 ? new AutoPlayChoiceStep(AutoPlayChoiceStepKind.PolicyDeferred) : new AutoPlayChoiceStep(AutoPlayChoiceStepKind.RestoreContinuation, Checkpoint: choice.ContinuationCheckpoint);
        }
        return new AutoPlayChoiceStep(selection == choice.FirstOption ? AutoPlayChoiceStepKind.Select : AutoPlayChoiceStepKind.Replay, selection, selection == choice.FirstOption ? null : choice.BeforeCheckpoint);
    }

    public void RegisterChoiceCheckpoint(string key, string checkpoint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(checkpoint);
        AutoPlayChoiceCoverage choice = FindChoice(key);
        if (choice.BeforeCheckpoint is not null)
        {
            throw new InvalidOperationException("The original choice checkpoint must be preserved.");
        }
        choice.BeforeCheckpoint = checkpoint;
    }

    public void BeginChoiceOption(string key, int selection)
    {
        AutoPlayChoiceStep next = PlanChoice(key);
        if (next.Selection != selection)
        {
            throw new InvalidOperationException("The option does not match the next planned choice.");
        }
        FindChoice(key).ActiveOption = selection;
    }

    public void CompleteChoiceAtControlReturn(string key, string? continuationCheckpoint = null)
    {
        AutoPlayChoiceCoverage choice = FindChoice(key);
        int selection = choice.ActiveOption ?? throw new InvalidOperationException("No choice option is active.");
        if (choice.ContinuationCheckpoint is null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(continuationCheckpoint);
            choice.ContinuationCheckpoint = continuationCheckpoint;
        }
        choice.CompletedOptions.Add(selection);
        choice.ActiveOption = null;
    }

    public void FinishChoice(string key)
    {
        if (PlanChoice(key).Kind != AutoPlayChoiceStepKind.RestoreContinuation)
        {
            throw new InvalidOperationException("Every option must return control before restoring the continuation.");
        }
        AutoPlayChoiceCoverage choice = FindChoice(key);
        choice.PolicyExhausted = choice.PolicyDeferredOptions.Count > 0;
        choice.Finished = !choice.PolicyExhausted;
        if (choice.Finished)
        {
            choice.BeforeContext = null;
        }
    }

    public void FinishPolicyDeferredChoice(string key)
    {
        if (PlanChoice(key).Kind != AutoPlayChoiceStepKind.PolicyDeferred)
        {
            throw new InvalidOperationException("Every remaining option must have an explicit participant-policy deferral.");
        }
        FindChoice(key).PolicyExhausted = true;
    }

    public void RefreshParticipantChoice(string key, string scope, IReadOnlyCollection<int> deferred)
    {
        AutoPlayChoiceCoverage choice = FindChoice(key);
        if (choice.ActiveOption is not null)
        {
            throw new InvalidOperationException("An active alternative cannot change its policy scope.");
        }
        if (choice.PolicyScope is not null && choice.PolicyScope != scope)
        {
            choice.PolicyCheckpoints[choice.PolicyScope] = new(choice.BeforeCheckpoint, choice.InputCheckpointPrepared, choice.ContinuationCheckpoint, choice.BeforeSelections?.ToArray(), choice.BeforeContext);
            choice.PolicyCheckpoints.TryGetValue(scope, out AutoPlayPolicyChoiceCheckpoint? checkpoint);
            choice.BeforeCheckpoint = checkpoint?.BeforeCheckpoint;
            choice.ContinuationCheckpoint = checkpoint?.ContinuationCheckpoint;
            choice.BeforeSelections = checkpoint?.BeforeSelections?.ToList();
            choice.BeforeContext = checkpoint?.BeforeContext;
            choice.InputCheckpointPrepared = checkpoint?.InputCheckpointPrepared ?? false;
        }
        choice.PolicyScope = scope;
        choice.PolicyDeferredOptions = deferred.ToHashSet();
        choice.PolicyExhausted = !choice.Finished && deferred.Count > 0 && Enumerable.Range(choice.FirstOption, choice.OptionCount).All(option => choice.CompletedOptions.Contains(option) || deferred.Contains(option));
    }

    public bool DeferParticipantAction(string visitKey, string eventId, TDeferral deferral)
    {
        AutoPlayEventCoverage<TDeferral> item = FindEvent(visitKey, eventId);
        if (item.ParticipantPolicyDeferrals.Any(previous => previous.TargetId == deferral.TargetId && previous.SourceConditionSignature == deferral.SourceConditionSignature && previous.GuardFingerprint == deferral.GuardFingerprint && previous.Selections.SequenceEqual(deferral.Selections)))
        {
            return false;
        }
        item.ParticipantPolicyDeferrals.Add(deferral);
        return true;
    }

    public void RefreshParticipantPolicy(string visitKey, Func<TDeferral, bool> matches)
    {
        AutoPlayVisitCoverage<TDeferral> visit = State.Visits.Single(item => item.Visit.Key == visitKey);
        foreach (AutoPlayEventCoverage<TDeferral> item in visit.Events)
        {
            TDeferral[] current = item.ParticipantPolicyDeferrals.Where(attempt => attempt.SourceConditionSignature == item.Event.ConditionSignature && matches(attempt)).ToArray();
            item.PolicyDeferredVariants = current.GroupBy(attempt => attempt.TargetId).Where(group => group.Any(attempt => attempt.Selections.Count == 0) || group.Where(attempt => attempt.Selections.Count == 1 && attempt.ChoiceKey is not null).GroupBy(attempt => (attempt.ChoiceKey, attempt.FirstOption, attempt.OptionCount)).Any(options => Enumerable.Range(options.Key.FirstOption, options.Key.OptionCount).All(option => options.Any(attempt => attempt.Selections[0].Selection == option)))).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
            item.PolicyDeferred = ObservedVariants(item).All(item.PolicyDeferredVariants.Contains);
        }
    }

    private int ProgressionOrder(AutoPlayVisit visit, AutoPlayEventCoverage<TDeferral> candidate)
    {
        return candidateProgressionOrder?.Invoke(visit, candidate.Event, candidate) ?? progressionOrder(visit, candidate.Event);
    }

    private int ExplorationOrder(AutoPlayVisit visit, AutoPlayEventCoverage<TDeferral> candidate)
    {
        return candidateExplorationOrder?.Invoke(visit, candidate.Event, candidate) ?? 0;
    }

    private static IOrderedEnumerable<AutoPlayEventCoverage<TDeferral>> OrderedEvents(AutoPlayVisitCoverage<TDeferral> visit)
    {
        return visit.Events.Where(item => item.Available && !item.Unavailable && !item.PolicyDeferred && item.BlockedReason is null).OrderBy(item => item.Event.Order).ThenBy(item => item.Event.Kind).ThenBy(item => item.Event.Id, StringComparer.Ordinal);
    }

    public static bool NeedsExecution(AutoPlayEventCoverage<TDeferral> item)
    {
        bool conditionsChanged = item.Event.ConditionSignature is string signature && item.Conditions is not null ? !item.Conditions.HasExecutedEntry(signature) : !item.Completed;
        return item.RouteNeedsRediscovery || conditionsChanged || item.AvailabilityFingerprint is string availability && !item.CompletedAvailabilityFingerprints.Contains(availability);
    }

    private static IEnumerable<AutoPlayEventRoute> TravelRoutes(AutoPlayEventCoverage<TDeferral> item, Func<AutoPlayEventRoute, bool>? reusable = null)
    {
        return item.Routes.Where(route => item.Completed && (item.AllowHistoricalTravelConditions || StringComparer.Ordinal.Equals(route.ConditionSignature, item.Event.ConditionSignature) || reusable?.Invoke(route) == true) && !(route.ObservedStoryChanged ?? item.Event.ChangesStory) && (route.TargetId is null ? item.UnavailableVariants.Count == 0 && item.PolicyDeferredVariants.Count == 0 : ObservedVariants(item).Contains(route.TargetId, StringComparer.Ordinal) && !item.UnavailableVariants.Contains(route.TargetId) && !item.PolicyDeferredVariants.Contains(route.TargetId))).OrderBy(route => route.DestinationVisitKey, StringComparer.Ordinal).ThenBy(route => route.TargetId, StringComparer.Ordinal).ThenBy(route => route.Selections is null ? string.Empty : string.Join('|', route.Selections.Select(selection => $"{selection.Key}={selection.Selection}")), StringComparer.Ordinal);
    }

    private static void NormalizeLegacyRoute(AutoPlayEventCoverage<TDeferral> item)
    {
        if (item.Completed && item.Routes.Count == 0 && item.RetiredRoutes.Count == 0 && item.Event.DestinationVisitKey is string destination)
        {
            bool? observed = StringComparer.Ordinal.Equals(item.ObservedConditionSignature, item.Event.ConditionSignature) ? item.ObservedStoryChanged : null;
            item.Routes.Add(new(destination, item.Event.ConditionSignature, observed, null));
        }
    }

    private static void ConsumeConditions(AutoPlayEventCoverage<TDeferral> item, string? exitSignature, string? entrySignature = null, bool entrySignatureAuthoritative = false)
    {
        if (item.Event.ConditionSignature is not string && !entrySignatureAuthoritative)
        {
            return;
        }
        item.Conditions ??= new AutoPlayConditionCoverage();
        string? entry = entrySignatureAuthoritative ? entrySignature : item.Conditions.ActiveEntry ?? item.Event.ConditionSignature;
        if (entry is not null)
        {
            item.Conditions.ConsumedEntries.Add(entry);
        }
        if (exitSignature is not null)
        {
            // An exit observation is history, not proof that the event ran from that predicate.
            item.Conditions.ConsumedExits.Add(exitSignature);
        }
        item.Conditions.ActiveEntry = null;
    }

    private AutoPlayVisitCoverage<TDeferral> FindVisit(string key)
    {
        return State.Visits.SingleOrDefault(item => item.Visit.Key == key) ?? throw new InvalidOperationException($"Unknown visit '{key}'.");
    }

    private static Dictionary<string, TVisit> IndexVisits<TVisit>(IEnumerable<TVisit> visits, Func<TVisit, string> key)
    {
        try
        {
            return visits.ToDictionary(key, StringComparer.Ordinal);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException("The autoplay graph contains an invalid or duplicate visit key.", exception);
        }
    }

    private AutoPlayEventCoverage<TDeferral> FindEvent(string visitKey, string eventId)
    {
        return FindVisit(visitKey).Events.SingleOrDefault(item => item.Event.Id == eventId) ?? throw new InvalidOperationException($"Unknown event '{eventId}'.");
    }

    private AutoPlayChoiceCoverage FindChoice(string key)
    {
        return State.Choices.SingleOrDefault(item => item.Key == key) ?? throw new InvalidOperationException($"Unknown choice '{key}'.");
    }
}
