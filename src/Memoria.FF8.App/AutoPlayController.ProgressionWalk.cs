using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8;

internal sealed partial class AutoPlayRunState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, string[]>? AuthoredWalkReinspections { get; set; }
}

internal sealed record AutoPlayAuthoredWalkRetry(string Context, AutoPlayTarget[] Approaches, bool AwaitNativeOutcome = false);

internal sealed partial class AutoPlayController
{
    private const int MaximumAuthoredWalkReinspections = 256;
    private const string GatewayLandingPrefix = "gateway-landing-v2:";

    private static string WalkingBlockContext(string navigation, string eventId, string? condition, AutoPlayVisitGuard? guard, int? landingTriangle = null)
    {
        byte[] identity = JsonSerializer.SerializeToUtf8Bytes(new { Navigation = navigation, Event = eventId, Condition = condition, Guard = guard }, BeforeSnapshotJsonOptions);
        string context = Convert.ToHexString(SHA256.HashData(identity));
        return landingTriangle is int landing ? $"{GatewayLandingPrefix}{landing}:{context}" : context;
    }

    internal static AutoPlayAuthoredWalkRetry? ReadGatewayLandingRetry(AutoPlayRunState state, string visit, string navigation, AutoPlayVisitGuard? guard, int? landingTriangle, AutoPlayEventCoverage item, IReadOnlyList<AutoPlayTarget> targets, Func<AutoPlayTarget, string?> readCondition, bool authoredContact = false)
    {
        if (landingTriangle is not int landing || guard is not { Version: AutoPlayVisitGuard.CurrentVersion } ||
            !state.NavigationReceipts.TryGetValue(navigation, out AutoPlayNavigationReceipt? receipt) ||
            receipt.Key(visit) != navigation || receipt.FieldId != guard.FieldId || receipt.ProgramHash != guard.ProgramHash ||
            item is not { Available: true, Unavailable: false, Event.ConditionSignature: string condition } || !AutoPlayPlanner.IsSoftWalkingBlock(item) ||
            state.AuthoredWalkReinspections?.Count >= MaximumAuthoredWalkReinspections)
        {
            return null;
        }
        string context = WalkingBlockContext(navigation, item.Event.Id, condition, guard, landing);
        if (item.WalkingBlockContext == context || state.AuthoredWalkReinspections?.ContainsKey(context) == true)
        {
            return null;
        }
        // A physically reachable authored passage may be approached differently after a native arrival on another floor.
        // Older blocks lack their arrival identity and get this one bounded reinspection.
        AutoPlayTarget[] approaches = targets.Where(target => (target is { Kind: AutoPlayTargetKind.Gateway, DestinationField: >= 72 and < 0x7FFF } ||
            authoredContact && target.Kind == AutoPlayTargetKind.Contact) &&
            target.CoverageId == item.Event.Id && item.Event.Variants?.Contains(target.Id) == true &&
            !item.UnavailableVariants.Contains(target.Id) && !item.PolicyDeferredVariants.Contains(target.Id) &&
            receipt.ReachableTriangles.Contains(target.ApproachTriangle ?? target.Triangle) && readCondition(target) == condition).ToArray();
        return approaches.Length == 0 ? null : new(context, approaches, AwaitNativeOutcome: true);
    }

    internal static AutoPlayAuthoredWalkRetry? ReadAuthoredWalkRetry(AutoPlayRunState state, string visit, string navigation, AutoPlayVisitGuard? guard, AutoPlayEventCoverage item, IReadOnlyList<AutoPlayTarget> targets, string? skippedVariant, Func<AutoPlayTarget, string?> readCondition)
    {
        if (guard is not { Version: AutoPlayVisitGuard.CurrentVersion } || !state.NavigationReceipts.TryGetValue(navigation, out AutoPlayNavigationReceipt? receipt) ||
            receipt.Key(visit) != navigation || receipt.FieldId != guard.FieldId || receipt.ProgramHash != guard.ProgramHash ||
            item is not { Available: true, WalkingBlockContext: null, Event.ConditionSignature: string condition } || !AutoPlayPlanner.IsSoftWalkingBlock(item) ||
            state.AuthoredWalkReinspections?.Count >= MaximumAuthoredWalkReinspections)
        {
            return null;
        }
        string context = WalkingBlockContext(navigation, item.Event.Id, condition, guard);
        if (state.AuthoredWalkReinspections?.ContainsKey(context) == true)
        {
            return null;
        }
        AutoPlayTarget[] approaches = targets.Where(target => target.Kind == AutoPlayTargetKind.Contact && target.CoverageId == item.Event.Id &&
            item.Event.Variants?.Contains(target.Id) == true &&
            target.Id != skippedVariant && !item.UnavailableVariants.Contains(target.Id) && !item.PolicyDeferredVariants.Contains(target.Id) &&
            receipt.ReachableTriangles.Contains(target.ApproachTriangle ?? target.Triangle) && readCondition(target) == condition).ToArray();
        return approaches.Length == 0 ? null : new(context, approaches);
    }

    internal static AutoPlayAuthoredWalkRetry? ReadObservedGatewayRetry(AutoPlayRunState state, string visit, string navigation, AutoPlayVisitGuard? guard, int landingTriangle, AutoPlayEventCoverage item, IReadOnlyList<AutoPlayTarget> targets, Func<AutoPlayTarget, string?> readCondition, int? contactDestination = null)
    {
        if (guard is not { Version: AutoPlayVisitGuard.CurrentVersion } || !state.NavigationReceipts.TryGetValue(navigation, out AutoPlayNavigationReceipt? receipt) ||
            receipt.Key(visit) != navigation || receipt.FieldId != guard.FieldId || receipt.ProgramHash != guard.ProgramHash ||
            item is not { Available: true, Unavailable: false, Event.ConditionSignature: string condition } || !AutoPlayPlanner.IsSoftWalkingBlock(item) ||
            state.AuthoredWalkReinspections?.Count >= MaximumAuthoredWalkReinspections)
        {
            return null;
        }
        string context = $"landing:{landingTriangle}:{WalkingBlockContext(navigation, item.Event.Id, condition, guard)}";
        if (state.AuthoredWalkReinspections?.ContainsKey(context) == true)
        {
            return null;
        }
        AutoPlayTarget[] approaches = targets.Where(target => (target.Kind == AutoPlayTargetKind.Gateway ? target.DestinationField : target.Kind == AutoPlayTargetKind.Contact ? contactDestination : null) is int destination && target.CoverageId == item.Event.Id &&
            item.Routes.Any(route => route.TargetId == target.Id && route.DestinationVisitKey.StartsWith($"{destination}:", StringComparison.Ordinal)) &&
            !item.UnavailableVariants.Contains(target.Id) && receipt.ReachableTriangles.Contains(target.ApproachTriangle ?? target.Triangle) && readCondition(target) == condition).ToArray();
        return approaches.Length == 0 ? null : new(context, approaches);
    }

    internal static void RememberAuthoredWalkRetry(AutoPlayRunState state, AutoPlayAuthoredWalkRetry retry)
    {
        (state.AuthoredWalkReinspections ??= new(StringComparer.Ordinal)).Add(retry.Context, retry.Approaches.Select(target => target.Id).Order(StringComparer.Ordinal).ToArray());
    }

    private static bool IsRetriedWalkingFailure(AutoPlayRunState state, string navigation, AutoPlayEventCoverage item)
    {
        if (item.WalkingBlockContext is not string context || state.AuthoredWalkReinspections?.ContainsKey(context) != true ||
            !state.VisitGuards.TryGetValue(navigation, out AutoPlayVisitGuard? guard))
        {
            return false;
        }
        string expected = WalkingBlockContext(navigation, item.Event.Id, item.Event.ConditionSignature, guard);
        return context == expected || context.StartsWith(GatewayLandingPrefix, StringComparison.Ordinal) && context.EndsWith(":" + expected, StringComparison.Ordinal);
    }
}
