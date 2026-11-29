namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    private AutoPlayPlanStep? PlanDeclinedChoice(GameWorld world, string visit, string navigation, Func<string, bool> canApproach, Func<AutoPlayPlanStep, bool>? canTravel, Func<AutoPlayVisitGuard, string?> readFingerprint, bool phaseChoice)
    {
        if (!run.ForwardOnlyDialogue)
        {
            return null;
        }

        string currentStory = visit.Split(':')[1];
        foreach (AutoPlayChoiceCoverage coverage in run.Coverage.Choices)
        {
            if (coverage.ReplayDeferredReason != ForwardDialogueCompleted || coverage.OptionCount != 2 || coverage.CompletedOptions.Count != 1 ||
                !run.DialogueSelections.TryGetValue(coverage.Key, out int lastSelected) || !coverage.CompletedOptions.Contains(lastSelected))
            {
                continue;
            }

            string[] key = coverage.Key.Split(':');
            if (key.Length != 8 || key[1] != currentStory || !int.TryParse(key[0], out int field) || !int.TryParse(key[2], out int actor) ||
                !int.TryParse(key[3], out int script) || !int.TryParse(key[4], out int operation) || !int.TryParse(key[5], out int message) ||
                !int.TryParse(key[6], out int first) || !int.TryParse(key[7], out int last))
            {
                continue;
            }

            string source = $"{key[0]}:{key[1]}";
            AutoPlayVisitCoverage? sourceVisit = run.Coverage.Visits.SingleOrDefault(item => item.Visit.Key == source);
            if (sourceVisit is null)
            {
                continue;
            }

            foreach (AutoPlayNavigationVisit vertex in run.Coverage.NavigationVisits.Where(item => item.VisitKey == source))
            {
                if (!run.VisitGuards.TryGetValue(vertex.Key, out AutoPlayVisitGuard? guard) || guard.FieldId != field || guard.Version != AutoPlayVisitGuard.CurrentVersion ||
                    (phaseChoice ? world.ReadAutoPlayFieldProgramHash(field) != guard.ProgramHash : readFingerprint(guard) != guard.Fingerprint) ||
                    world.ReadAutoPlayDeclinedChoiceEvent(guard, actor, script, operation, message, first, last, lastSelected, phaseChoice) is not string eventId)
                {
                    continue;
                }

                AutoPlayEventCoverage? observed = sourceVisit.Events.SingleOrDefault(item => item.Event.Id == eventId);
                if (observed is not { Available: true, Completed: true, BlockedReason: null, Unavailable: false, ObservedStoryChanged: false } || observed.Routes.Count != 0 ||
                    !vertex.Events.Any(item => item.Id == eventId && (phaseChoice || item.ConditionSignature == observed.ObservedConditionSignature)))
                {
                    continue;
                }

                if (vertex.Key == navigation && canApproach(eventId))
                {
                    return AvailableProgressionPassage(visit, eventId);
                }

                AutoPlayPlanStep? travel = planner.PlanNavigation(navigation, needsRefresh: item => item.Key == vertex.Key, isCurrent: item => IsNavigationResourceCurrent(world, item),
                    canTravel: canTravel, preferredGoal: new(vertex.Key), strongPreferredGoal: true);
                if (travel?.RefreshVisitKey == vertex.Key)
                {
                    return travel;
                }
            }
        }
        return null;
    }
}
