namespace Memoria.FF8;

internal sealed record AutoPlayJourneyHop(string Source, string Destination, string EventId, string? Conditions, AutoPlayTravelGoal Goal, int WalkingEvidenceRevision = 0, int WalkingSearchRevision = 0);

internal sealed partial class AutoPlayController
{
    private const int MaximumJourneyHops = 8192;

    private static AutoPlayPlanStep? ResumeDivertedJourney(AutoPlayRunState state, AutoPlayPlanner planner, string navigation, Func<AutoPlayNavigationVisit, bool> isCurrent)
    {
        // A higher-priority goal can divert travel at an intermediate vertex. Only retry
        // a spent first hop when that vertex has never continued toward the original goal.
        if (state.JourneyHops.Count == 0)
        {
            return null;
        }
        bool CanResume(AutoPlayPlanStep step)
        {
            if (step.Goal is not { EventId: not null } goal || state.ResumedJourneyGoals.Contains(goal) || step.Route is not { } route ||
                step.DestinationNavigationKey is not { } intermediate || intermediate == goal.NavigationKey)
            {
                return false;
            }
            int evidence = state.WalkRejections.Count(item => item.Source.VisitKey == route.DestinationVisitKey);
            return state.JourneyHops.Contains(new(navigation, route.DestinationVisitKey, step.Event.Id, step.Event.ConditionSignature, goal, evidence, AutoPlayPlanner.CurrentWalkingSearchRevision)) &&
                state.JourneyHops.Any(hop => hop.Source == intermediate) && !state.JourneyHops.Any(hop => hop.Source == intermediate && hop.Goal == goal);
        }
        AutoPlayPlanStep? plan = planner.PlanNavigation(navigation, isCurrent: isCurrent, canTravel: CanResume);
        if (plan is not { Goal: { } goal, DestinationNavigationKey: not null })
        {
            return null;
        }
        state.ResumedJourneyGoals.Add(goal);
        return plan;
    }

    private Func<AutoPlayPlanStep, bool>? TravelAdmission(string navigation)
    {
        ResetJourneyOnStoryChange();
        if (run.JourneyHops.Count == 0)
        {
            return null;
        }
        Dictionary<string, int> walkingEvidence = run.WalkRejections.CountBy(item => item.Source.VisitKey, StringComparer.Ordinal).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        // A newly rejected approach can expose a different route on the next arrival.
        return step => step.Goal is not { } goal || step.Route is not { } route ||
            !run.JourneyHops.Contains(new(navigation, route.DestinationVisitKey, step.Event.Id, step.Event.ConditionSignature, goal, walkingEvidence.GetValueOrDefault(route.DestinationVisitKey), AutoPlayPlanner.CurrentWalkingSearchRevision));
    }

    private void RecordJourneyHop(string destination, string destinationNavigation)
    {
        int story = ResetJourneyOnStoryChange();
        if (run.ActiveStory != story || run.ActiveTravelRoute is null || run.ActiveTravelGoal is not { } goal || run.ActiveNavigationKey is not { } source ||
            source == destinationNavigation || run.ActiveEvent is not { } eventId)
        {
            return;
        }
        int walkingEvidence = run.WalkRejections.Count(item => item.Source.VisitKey == destination);
        var hop = new AutoPlayJourneyHop(source, destination, eventId, run.ActiveConditionSignature, goal, walkingEvidence, AutoPlayPlanner.CurrentWalkingSearchRevision);
        if (run.JourneyHops.Count >= MaximumJourneyHops && !run.JourneyHops.Contains(hop))
        {
            throw new NotSupportedException("Autoplay exhausted the bounded journey history without story progress.");
        }
        run.JourneyHops.Add(hop);
    }

    private int ResetJourneyOnStoryChange()
    {
        int story = session.State.Variables.GetValueOrDefault(256);
        RefreshJourneyProgress(run, story, HasOccupiedBalambAdmission(story));
        return story;
    }

    // NG-045: The original admission completion also advances the route phase at the same story word.
    private bool HasOccupiedBalambAdmission(int story) => story == 750 && session.State.EventMemory.Read(641, 1).Values is [int flags] && (flags & 8) != 0;

    internal static void RefreshJourneyProgress(AutoPlayRunState state, int story, bool admittedToOccupiedBalamb)
    {
        if (state.TravelStory != story || admittedToOccupiedBalamb && !state.TravelAfterBalambAdmission)
        {
            state.TravelStory = story;
            state.TravelAfterBalambAdmission = admittedToOccupiedBalamb;
            state.JourneyHops.Clear();
            state.ResumedJourneyGoals.Clear();
        }
    }
}
