using System.Globalization;
using System.Numerics;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal enum AutoPlayNativeStoryArrival
{
    Unproved,
    RecordedField,
    ProgressedFromLocalReturn
}

internal sealed partial class AutoPlayController
{
    internal static IReadOnlyDictionary<string, string>? OrderOrdinaryGatewayFrontiers(IReadOnlyList<AutoPlayTarget> targets, IEnumerable<string> observedVisits, int story, Vector3 player)
    {
        var gateways = targets.Where(target => target.Kind == AutoPlayTargetKind.Gateway && target.DestinationField is >= 72 and < 0x7FFF)
            .GroupBy(target => target.CoverageId, StringComparer.Ordinal)
            .Select(group => new
            {
                Id = group.Key,
                Destination = FormattableString.Invariant($"{group.First().DestinationField}:{story}"),
                Distance = group.Min(target => Vector3.DistanceSquared(player, new(target.ApproachX ?? target.X, target.ApproachY ?? target.Y, target.ApproachZ ?? target.Z)))
            }).ToArray();
        if (gateways.Length < 2)
        {
            return null;
        }

        HashSet<string> observed = observedVisits.ToHashSet(StringComparer.Ordinal);
        string[] slots = gateways.Select(gateway => gateway.Id).Order(StringComparer.Ordinal).ToArray();
        // Reuse only the ordinary gateway sort slots. All stronger planner ranks
        // and goal admission remain ahead of this local tie-break.
        return gateways.OrderBy(gateway => observed.Contains(gateway.Destination)).ThenBy(gateway => gateway.Distance).ThenBy(gateway => gateway.Id, StringComparer.Ordinal)
            .Zip(slots).ToDictionary(pair => pair.First.Id, pair => pair.Second, StringComparer.Ordinal);
    }

    private void ObserveTravelForwarding(GameWorld world)
    {
        GameState actual = session.State;
        if (run.ActiveTravelRoute is null || actual.Scene != SceneKind.Field)
        {
            return;
        }
        if (world.Field?.Id == world.Events.FieldId)
        {
            ObserveNativeTravelFieldTransition(run, actual, world.Events.FieldId, world.Events.Variables.GetValueOrDefault(256));
        }
        if (ForwardedWorldGateway(run, actual))
        {
            run.ActiveTravelForwarded = true;
        }
    }

    internal static void ObserveNativeTravelFieldTransition(AutoPlayRunState state, GameState arrival, int previousField, int previousStory)
    {
        if (state.ActiveTravelRoute is not { } route || !IsNativeFieldTravelArrival(arrival, previousField))
        {
            return;
        }
        // The destination's initialization script can change the story before it issues another field request.
        string intermediateVisit = state.ActiveTravelArrivalVisit ?? $"{previousField}:{previousStory}";
        if (previousField != state.ActiveField && intermediateVisit.StartsWith($"{previousField}:", StringComparison.Ordinal) && route.DestinationVisitKey == intermediateVisit)
        {
            state.ActiveTravelForwarded = true;
        }
        state.ActiveTravelArrivalVisit = $"{arrival.FieldId}:{ReadStoryWord(arrival)}";
    }

    internal static void RecoverNativeTravelArrival(AutoPlayRunState state, GameState arrival)
    {
        if (state.ActiveTravelArrivalVisit is null && state.ActiveTravelRoute is { TargetId: not null } route && state.ActiveVisit is not null && state.ActiveEvent is not null &&
            route.TargetId == state.ActiveTargetId && route.ConditionSignature == state.ActiveConditionSignature && IsNativeFieldTravelArrival(arrival, state.ActiveField) &&
            route.DestinationVisitKey == $"{arrival.FieldId}:{ReadStoryWord(arrival)}")
        {
            state.ActiveTravelArrivalVisit = route.DestinationVisitKey;
        }
    }

    private static bool IsNativeFieldTravelArrival(GameState arrival, int previousField)
    {
        return arrival.Scene == SceneKind.Field && arrival.FieldId != previousField && arrival.PreviousFieldId == previousField &&
            arrival.FieldLoadContext is { Origin: NativeFieldLoadOrigin.FieldRequest } load && load.FieldId == arrival.FieldId && arrival.FieldArrival?.FieldId == arrival.FieldId;
    }

    private static bool ForwardedWorldGateway(AutoPlayRunState state, GameState actual)
    {
        return actual.FieldLoadContext?.Origin == NativeFieldLoadOrigin.WorldReturn && actual.PreviousFieldId == state.ActiveField && actual.DepartingWorldState is not null && state.ActiveEvent is string eventId && eventId.StartsWith($"{state.ActiveField}:gateway:", StringComparison.Ordinal) && state.ActiveTravelRoute?.DestinationVisitKey == $"world:{state.ActiveStory}";
    }

    internal static bool HasNativeGatewayDestinationContext(AutoPlayRunState state, GameState actual, out int gateway)
    {
        gateway = -1;
        if (actual.Scene != SceneKind.Field || actual.PreviousFieldId != state.ActiveField || state.ActiveTravelRoute is not { Selections.Count: 0 } route || state.ActiveSelections is not { Count: 0 } || route.ConditionSignature != state.ActiveConditionSignature || state.ActiveNavigationKey is not string navigation || !state.NavigationReceipts.TryGetValue(navigation, out AutoPlayNavigationReceipt? receipt) || receipt.FieldId != state.ActiveField || state.ActiveVisit is not string visit || receipt.Key(visit) != navigation || state.ActiveEvent is not string eventId || state.ActiveTargetId is not string target)
        {
            return false;
        }
        string prefix = state.ActiveField.ToString(CultureInfo.InvariantCulture) + ":gateway:";
        return eventId.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(eventId.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out gateway) && gateway >= 0 && target.StartsWith(eventId + ":", StringComparison.Ordinal) && route.TargetId is string recordedTarget && recordedTarget.StartsWith(eventId + ":", StringComparison.Ordinal);
    }

    private bool CanCorrectNativeGatewayDestination()
    {
        return HasNativeGatewayDestinationContext(run, session.State, out int gateway) && getWorld().IsAutoPlayNavigationResourceCurrent(run.NavigationReceipts[run.ActiveNavigationKey!]) && getWorld().VerifyAutoPlayGatewayDestination(run.ActiveField, gateway, session.State.FieldId);
    }

    internal static AutoPlayNativeStoryArrival ClassifyNativeStoryArrival(AutoPlayRunState state, GameState actual)
    {
        if (actual.Scene != SceneKind.Field || !state.ObservedControlLoss || actual.PreviousFieldId != state.ActiveField || actual.FieldLoadContext is not { Origin: NativeFieldLoadOrigin.FieldRequest } load ||
            load.FieldId != actual.FieldId || actual.FieldArrival?.FieldId != actual.FieldId || state.ActiveStory is not int entryStory ||
            state.ActiveTravelRoute is not { Selections: not null, TargetId: not null } route || state.ActiveTargetId != route.TargetId || route.ConditionSignature != state.ActiveConditionSignature ||
            state.ActiveNavigationKey is not string navigation || !state.NavigationReceipts.TryGetValue(navigation, out AutoPlayNavigationReceipt? receipt) || receipt.FieldId != state.ActiveField ||
            state.ActiveVisit is not string visit || receipt.Key(visit) != navigation)
        {
            return AutoPlayNativeStoryArrival.Unproved;
        }
        int separator = route.DestinationVisitKey.IndexOf(':');
        int actualStory = ReadStoryWord(actual);
        if (separator <= 0 || !int.TryParse(route.DestinationVisitKey.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out int field) ||
            !int.TryParse(route.DestinationVisitKey.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int expectedStory) || actualStory <= expectedStory || actualStory <= entryStory)
        {
            return AutoPlayNativeStoryArrival.Unproved;
        }
        if (field == actual.FieldId)
        {
            return AutoPlayNativeStoryArrival.RecordedField;
        }
        // A previously local return can move the story on its next native execution. Its local edge remains valid from the original component.
        if (field == state.ActiveField && expectedStory == entryStory && route.DestinationVisitKey == visit && route.ObservedStoryChanged == false &&
            state.ActiveTravelArrivalVisit == $"{actual.FieldId}:{actualStory}" && actual.FieldRequestPacket is { Kind: 0 } packet && packet.FieldId == actual.FieldId &&
            state.ActiveEvent is string eventId && state.ActiveNavigationSource == new AutoPlayNavigationEventSource(navigation, eventId, route.ConditionSignature, route.TargetId) &&
            state.Coverage.NavigationVisits.SingleOrDefault(item => item.Key == navigation)?.Events.Any(item => item.Id == eventId && item.ChangesStory) == true)
        {
            return AutoPlayNativeStoryArrival.ProgressedFromLocalReturn;
        }
        return AutoPlayNativeStoryArrival.Unproved;
    }

    private AutoPlayNativeStoryArrival ReadNativeStoryArrival()
    {
        AutoPlayNativeStoryArrival arrival = ClassifyNativeStoryArrival(run, session.State);
        return arrival != AutoPlayNativeStoryArrival.Unproved && getWorld().IsAutoPlayNavigationResourceCurrent(run.NavigationReceipts[run.ActiveNavigationKey!])
            ? arrival
            : AutoPlayNativeStoryArrival.Unproved;
    }

    // Older saves attached the earlier visit's choices to a tentative component rediscovery.
    internal static bool CanRecordNativeProgressFromLocalProbe(AutoPlayRunState state)
    {
        if (!state.ObservedControlLoss || state.ActiveVisit is not string visit || state.ActiveStory is not int entryStory || visit != $"{state.ActiveField}:{entryStory}" ||
            state.ActiveEvent is not string eventId || state.ActiveNavigationKey is not string navigation || state.ActiveBeforeCheckpoint is null ||
            state.ActiveTravelRoute is not { ObservedStoryChanged: false, TargetId: not null, Selections: { Count: > 0 } expected } local ||
            state.ActiveSelections is not { } executed || executed.Count >= expected.Count || !expected.Take(executed.Count).SequenceEqual(executed) ||
            local.DestinationVisitKey != visit || local.ConditionSignature != state.ActiveConditionSignature || local.TargetId != state.ActiveTargetId ||
            state.ActiveNavigationSource != new AutoPlayNavigationEventSource(navigation, eventId, local.ConditionSignature, local.TargetId))
        {
            return false;
        }

        bool SameLocalRoute(AutoPlayEventRoute route) => route.DestinationVisitKey == visit && route.ObservedStoryChanged == false && route.ConditionSignature == local.ConditionSignature && route.TargetId == local.TargetId;
        return state.Coverage.NavigationVisits.Any(observation => observation.Key == navigation && observation.VisitKey == visit &&
                observation.Events.Any(item => item.Id == eventId && item.ConditionSignature == local.ConditionSignature && item.Variants?.Contains(local.TargetId) == true)) &&
            !state.Coverage.NavigationRoutes.Any(edge => edge.SourceKey == navigation && edge.EventId == eventId && SameLocalRoute(edge.Route)) &&
            state.Coverage.Visits.SingleOrDefault(item => item.Visit.Key == visit)?.Events.SingleOrDefault(item => item.Event.Id == eventId)?.Routes.Any(route =>
                SameLocalRoute(route) && route.Selections?.SequenceEqual(expected) == true) == true;
    }
}
