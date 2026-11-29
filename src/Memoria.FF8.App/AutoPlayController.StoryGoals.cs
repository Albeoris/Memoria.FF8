using Memoria.AutoPlay;
using Memoria.FF8.Events;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    internal AutoPlayGoalHints? StoryGoalHints { get; init; }

    private Func<AutoPlayNavigationVisit, AutoPlayEvent, bool>? CreateStoryGoalPreference(GameWorld world, string visit, string navigation, IReadOnlyList<AutoPlayTarget> targets, string? skippedWalkVariant, Func<AutoPlayVisitGuard, string?> readFingerprint)
    {
        if (!StrategicCombatEnabled || StoryGoalHints is null)
        {
            return null;
        }

        EventPredicateState? ReadReachableLocalCondition(AutoPlayEvent candidate)
        {
            AutoPlayEventCoverage observed = run.Coverage.Visits.Single(v => v.Visit.Key == visit).Events.Single(item => item.Event.Id == candidate.Id);
            IReadOnlyList<int> triangles = run.NavigationReceipts[navigation].ReachableTriangles;
            return targets.Where(target => target.CoverageId == candidate.Id && target.Id != skippedWalkVariant &&
                !observed.UnavailableVariants.Contains(target.Id) && !observed.PolicyDeferredVariants.Contains(target.Id) &&
                triangles.Contains(target.ApproachTriangle ?? target.Triangle))
                .Select(target => world.ReadAutoPlayConditions(target.CoverageId, target.ObjectId))
                .FirstOrDefault(condition => condition.Fingerprint == candidate.ConditionSignature);
        }

        return StoryGoalHints.ForPlan(run, ReadStoryWord(session.State), navigation, world.Events.Scene.PartyBindingMemory, ReadReachableLocalCondition, readFingerprint);
    }
}
