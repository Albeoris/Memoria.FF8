using System.Text.Json.Serialization;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum AutoPlayWorldTravelPhase
{
    Traversing = 1,
    AwaitingNativeReturn = 2
}

internal sealed record AutoPlayWorldTravelReturnWitness(string Visit, string Event, string? Conditions, long Frame);
internal sealed record AutoPlayWorldTravelReprobe(string Visit, string Event, string Conditions, string PreviousReason);

internal sealed partial class AutoPlayRunState
{
    public int WorldTravelObservationVersion { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AutoPlayWorldTravelPhase? WorldTravelPhase { get; set; }
    public Dictionary<string, AutoPlayWorldTravelReturnWitness> WorldTravelReturns { get; set; } = new(StringComparer.Ordinal);
    public List<AutoPlayWorldTravelReprobe> WorldTravelReprobes { get; set; } = [];
}

internal sealed partial class AutoPlayController
{
    internal const int CurrentWorldTravelObservationVersion = 1;
    internal const string WorldReturnedWithoutEntry = "The native world event returned control without entering the requested field.";

    internal static void RecoverWorldTravelObservations(AutoPlayRunState state)
    {
        if (state.WorldTravelObservationVersion >= CurrentWorldTravelObservationVersion)
        {
            return;
        }
        foreach (AutoPlayVisitCoverage visit in state.Coverage.Visits.Where(visit => visit.Visit.Key.StartsWith("world:", StringComparison.Ordinal)))
        {
            foreach (AutoPlayEventCoverage item in visit.Events)
            {
                string? signature = item.Event.ConditionSignature;
                if (!item.Event.Id.StartsWith("world-entry:", StringComparison.Ordinal) || signature is null || item.Completed || item.BlockKind is not null ||
                    item.BlockedReason != WorldReturnedWithoutEntry || item.Routes.Count != 0 || item.RetiredRoutes.Count != 0 ||
                    item.ObservedStoryChanged is not null || item.ObservedConditionSignature is not null || item.Conditions?.ConsumedExits.Count > 0 ||
                    item.Unavailable || item.UnavailableAttempts.Count != 0 || item.UnavailableVariants.Count != 0 || item.PolicyDeferred || item.PolicyDeferredVariants.Count != 0 || item.ParticipantPolicyDeferrals.Count != 0 ||
                    HasWorldReturnWitness(state, visit.Visit.Key, item.Event.Id, signature) || HasWorldChoiceEvidence(state, visit.Visit.Key, item.Event.Id))
                {
                    continue;
                }
                // Pre-phase negatives cannot distinguish an interrupted traversal
                // from a completed native event. Retain the retired observation,
                // and permit one ordinary re-probe of only its current predicate.
                state.WorldTravelReprobes.Add(new(visit.Visit.Key, item.Event.Id, signature, item.BlockedReason));
                item.Conditions?.ConsumedEntries.Remove(signature);
                item.BlockedReason = null;
            }
        }
        if (state.WorldTravelPhase is null && state.ActiveVisit is string source && source.StartsWith("world:", StringComparison.Ordinal) &&
            state.ActiveEvent is string eventId && eventId.StartsWith("world-entry:", StringComparison.Ordinal) && state.ActiveTargetId == eventId)
        {
            state.WorldTravelPhase = state.ObservedControlLoss || state.ActiveSelections is { Count: > 0 } ||
                HasWorldReturnWitness(state, source, eventId, state.ActiveConditionSignature) || HasWorldChoiceEvidence(state, source, eventId)
                ? AutoPlayWorldTravelPhase.AwaitingNativeReturn : AutoPlayWorldTravelPhase.Traversing;
        }
        state.WorldTravelObservationVersion = CurrentWorldTravelObservationVersion;
    }

    private static bool HasWorldReturnWitness(AutoPlayRunState state, string visit, string eventId, string? signature)
    {
        return state.WorldTravelReturns.TryGetValue(visit + "|" + eventId, out AutoPlayWorldTravelReturnWitness? witness) &&
            witness.Visit == visit && witness.Event == eventId && witness.Conditions == signature;
    }

    private static bool HasWorldChoiceEvidence(AutoPlayRunState state, string visit, string eventId)
    {
        return state.ActiveVisit == visit && state.ActiveEvent == eventId && state.SceneChoices.Count > 0 ||
            state.Coverage.Choices.Any(choice => choice.BeforeContext is { } context && context.Visit == visit && context.Event == eventId);
    }

    internal static bool IsInterruptedWorldTraversal(AutoPlayRunState state)
    {
        return state.WorldTravelPhase == AutoPlayWorldTravelPhase.Traversing && state.ActiveVisit?.StartsWith("world:", StringComparison.Ordinal) == true &&
            state.ActiveEvent?.StartsWith("world-entry:", StringComparison.Ordinal) == true && state.ActiveTargetId == state.ActiveEvent;
    }

    internal static AutoPlayPlanStep? PlanInterruptedWorldTraversal(AutoPlayRunState state, string visit, string signature, IReadOnlyList<WorldAutoPlayTarget> targets)
    {
        if (!IsInterruptedWorldTraversal(state) || state.ActiveVisit != visit || state.ActiveConditionSignature != signature || !targets.Any(target => target.Id == state.ActiveTargetId))
        {
            return null;
        }
        AutoPlayEventCoverage? item = state.Coverage.Visits.Single(known => known.Visit.Key == visit).Events.FirstOrDefault(item => item.Event.Id == state.ActiveEvent && item.Available && !item.Unavailable && item.BlockedReason is null);
        return item is null ? null : new(visit, item.Event, state.ActiveTravelRoute is not null, state.ActiveTravelRoute, Goal: state.ActiveTravelGoal);
    }

    internal static bool IsWorldTraversalBattleInterruption(WorldAutoPlayTravelResult travel, RandomEncounterRequest? request, BattleEncounterOccurrence? occurrence)
    {
        return !travel.MatchedTarget && travel.Action.Accepted && travel.Action.Trigger.Kind == PlayerTriggerKind.Battle &&
            request is { Scene: SceneKind.WorldMap } && occurrence is { SourceScene: SceneKind.WorldMap, ScriptedOwner: null } &&
            request.FieldId == occurrence.SourceFieldId && request.Frame == occurrence.SourceFrame && request.Formation == occurrence.Formation && request.SourceHash == occurrence.SourceHash;
    }

    internal static bool HasExecutedWorldEntrance(WorldAutoPlayTravelResult travel, GameState state)
    {
        return travel.MatchedTarget && travel.Action.Accepted && (travel.Action.Trigger.Kind is PlayerTriggerKind.FieldTransition or PlayerTriggerKind.Dialogue ||
            state.Scene == SceneKind.WorldMap && state.World?.EventUi is { } ui && (ui.ScriptMode != 0 || !ui.Windows.IsEmpty));
    }

    internal static void RecordWorldTraversalReturn(AutoPlayRunState state, long frame)
    {
        state.WorldTravelPhase = AutoPlayWorldTravelPhase.AwaitingNativeReturn;
        if (state.ActiveVisit is string visit && state.ActiveEvent is string eventId)
        {
            state.WorldTravelReturns[visit + "|" + eventId] = new(visit, eventId, state.ActiveConditionSignature, frame);
        }
    }
}
