using System.Globalization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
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

    internal static bool HasNativeStoryArrivalContext(AutoPlayRunState state, GameState actual)
    {
        if (actual.Scene != SceneKind.Field || !state.ObservedControlLoss || actual.PreviousFieldId != state.ActiveField || actual.FieldLoadContext is not { Origin: NativeFieldLoadOrigin.FieldRequest } load ||
            load.FieldId != actual.FieldId || actual.FieldArrival?.FieldId != actual.FieldId || state.ActiveStory is not int entryStory ||
            state.ActiveTravelRoute is not { Selections: not null, TargetId: not null } route || state.ActiveTargetId != route.TargetId || route.ConditionSignature != state.ActiveConditionSignature ||
            state.ActiveNavigationKey is not string navigation || !state.NavigationReceipts.TryGetValue(navigation, out AutoPlayNavigationReceipt? receipt) || receipt.FieldId != state.ActiveField ||
            state.ActiveVisit is not string visit || receipt.Key(visit) != navigation)
        {
            return false;
        }
        int separator = route.DestinationVisitKey.IndexOf(':');
        int actualStory = ReadStoryWord(actual);
        return separator > 0 && int.TryParse(route.DestinationVisitKey.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out int field) && field == actual.FieldId &&
            int.TryParse(route.DestinationVisitKey.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int expectedStory) && actualStory > expectedStory && actualStory > entryStory;
    }

    private bool CanCorrectNativeStoryArrival()
    {
        return HasNativeStoryArrivalContext(run, session.State) && getWorld().IsAutoPlayNavigationResourceCurrent(run.NavigationReceipts[run.ActiveNavigationKey!]);
    }
}
