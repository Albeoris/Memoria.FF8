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
                    (phaseChoice ? world.ReadAutoPlayFieldProgramHash(field) != guard.ProgramHash : readFingerprint(guard) != guard.Fingerprint))
                {
                    continue;
                }

                AutoPlayTransferChoice? transfer = phaseChoice && readFingerprint(guard) == guard.Fingerprint ? world.ReadAutoPlayTransferChoice(field, guard.ProgramHash, actor, script, operation, message, first, last) : null;
                string? eventId = transfer?.EventId ?? world.ReadAutoPlayDeclinedChoiceEvent(guard, actor, script, operation, message, first, last, lastSelected, phaseChoice);
                AutoPlayEventCoverage? observed = sourceVisit.Events.SingleOrDefault(item => item.Event.Id == eventId);
                if (eventId is null || observed is not { Available: true, Completed: true, BlockedReason: null, Unavailable: false, ObservedStoryChanged: false } ||
                    !vertex.Events.Any(item => item.Id == eventId && (phaseChoice && transfer is null || item.ConditionSignature == observed.ObservedConditionSignature)) ||
                    (transfer is { } authored ? UnvisitedTransferRow(run, authored, observed, coverage.Key, lastSelected, first, last, currentStory) is null : observed.Routes.Count != 0))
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
                if (PlanNativeRouteBridge(world, visit, navigation, vertex.Key, canApproach, canTravel, readFingerprint) is { } bridge)
                {
                    return bridge;
                }
            }
        }
        return null;
    }

    private int? SelectUnvisitedTransfer(GameWorld world, Memoria.FF8.Events.DialogueState dialogue, string key, int first, int last)
    {
        if (last - first != 1 || run.ActiveVisit is not string visit || run.ActiveEvent is not string eventId || run.ActiveBeforeCheckpoint is null ||
            !run.DialogueSelections.TryGetValue(key, out int selected) || run.Coverage.Choices.SingleOrDefault(choice => choice.Key == key) is not { ReplayDeferredReason: ForwardDialogueCompleted, CompletedOptions: [var completed] } || selected != completed)
        {
            return null;
        }
        int field = world.Events.FieldId;
        if (world.ReadAutoPlayTransferChoice(field, world.ReadAutoPlayFieldProgramHash(field), dialogue.ObjectId, dialogue.ScriptId, dialogue.Operation, dialogue.MessageId, first, last) is not { } transfer || transfer.EventId != eventId ||
            run.Coverage.Visits.Single(item => item.Visit.Key == visit).Events.SingleOrDefault(item => item.Event.Id == eventId) is not { } observed || run.ActiveConditionSignature != observed.ObservedConditionSignature)
        {
            return null;
        }
        return UnvisitedTransferRow(run, transfer, observed, key, selected, first, last, visit.Split(':')[1]);
    }

    internal static int? UnvisitedTransferRow(AutoPlayRunState state, AutoPlayTransferChoice transfer, AutoPlayEventCoverage observed, string key, int selected, int first, int last, string story)
    {
        if (selected != first && selected != last)
        {
            return null;
        }
        int alternative = selected == first ? last : first;
        string previousVisit = $"{(selected == first ? transfer.FirstDestination : transfer.LastDestination)}:{story}";
        string proposedVisit = $"{(alternative == first ? transfer.FirstDestination : transfer.LastDestination)}:{story}";
        return observed.Routes.Any(route => route is { ObservedStoryChanged: false, Selections: [var selection] } && route.ConditionSignature == observed.ObservedConditionSignature && route.DestinationVisitKey == previousVisit && selection.Key == key && selection.Selection == selected) &&
            !state.Coverage.Visits.Any(visit => visit.Visit.Key == proposedVisit) ? alternative : null;
    }
}
