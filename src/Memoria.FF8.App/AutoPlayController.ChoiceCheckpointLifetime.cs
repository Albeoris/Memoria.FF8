using Memoria.FF8.Events;

namespace Memoria.FF8;

internal sealed partial class AutoPlayController
{
    internal static int RetireClosedForwardInputChoiceCheckpoints(AutoPlayRunState state)
    {
        if (!state.ForwardOnlyDialogue || state.InputSearch is { Closed: false } || state.InputSearchHistory.Any(search => !search.Closed) || state.SceneChoices.Count != 0 || state.ParticipantPolicyResumeChoice is not null)
        {
            return 0;
        }
        if (!state.Coverage.Choices.Any(choice => choice.Key.StartsWith("input:", StringComparison.Ordinal) && choice.BeforeCheckpoint is not null && choice.ContinuationCheckpoint is not null))
        {
            return 0;
        }

        IEnumerable<AutoPlayInputSearch> searches = state.InputSearch is { } current ? state.InputSearchHistory.Append(current) : state.InputSearchHistory;
        var frames = searches.Where(search => search.Closed).SelectMany(search => search.Frames).Where(frame => frame.Prepared && frame.Input is { ObservedQueriesProven: true }).ToLookup(frame => frame.Key, StringComparer.Ordinal);
        HashSet<string> selected = new(state.ActiveSelections?.Select(selection => selection.Key) ?? [], StringComparer.Ordinal);
        int retired = 0;
        foreach (AutoPlayChoiceCoverage choice in state.Coverage.Choices)
        {
            if (!choice.Key.StartsWith("input:", StringComparison.Ordinal) || choice.ActiveOption is not null || selected.Contains(choice.Key) || choice.BeforeCheckpoint is null || choice.ContinuationCheckpoint is null || choice.BeforeContext is not { } context ||
                !choice.InputCheckpointPrepared || choice.PolicyScope is not null || choice.PolicyDeferredOptions.Count != 0 || choice.PolicyCheckpoints.Count != 0 || choice.SupersededInputDomain is not null ||
                !state.InputSearchChoiceKeys.Contains(choice.Key) || !state.ScriptedChoiceInputs.TryGetValue(choice.Key, out ScriptedInputMetadata? input) || !input.ObservedQueriesProven)
            {
                continue;
            }

            bool returned = frames[choice.Key].Any(frame =>
                MatchesObservedInputChoiceFrame(frame, choice, input, context) && (choice.BeforeCheckpoint == frame.Checkpoint || choice.BeforeCheckpoint == frame.Id + ".json") && frame.Trials.Any(trial =>
                    trial.Outcome == AutoPlayInputTrialOutcome.ControlReturn && trial.Sampled && trial.Selection >= 0 && trial.Selection < input.Masks.Count && trial.Mask == input.Masks[trial.Selection] &&
                    trial.SampledQuery is { } query && input.Queries.Contains(query) && choice.CompletedOptions.Contains(trial.Selection)));
            if (!returned)
            {
                continue;
            }

            // Forward-only continuation never globally restores these closed input
            // episodes. A later real occurrence captures its own recovery owner.
            choice.BeforeCheckpoint = null;
            choice.ContinuationCheckpoint = null;
            choice.BeforeContext = new()
            {
                Visit = context.Visit,
                Navigation = context.Navigation,
                NavigationSource = context.NavigationSource,
                Event = context.Event,
                Field = context.Field,
                Story = context.Story,
                ObjectId = context.ObjectId,
                Conditions = context.Conditions,
                Target = context.Target,
                AbsenceGuard = context.AbsenceGuard,
                Availability = context.Availability,
                ObservedControlLoss = context.ObservedControlLoss,
                SceneChoices = context.SceneChoices.ToList()
            };
            retired++;
        }
        return retired;
    }
}
