using System.Text.Json.Serialization;
using Memoria.FF8.Events;

namespace Memoria.FF8;

internal sealed record AutoPlayRequiredReloadIntent(string ChoiceKey, int Story, string SourceNavigationKey, string SourceEventId, string SourceProgramHash, NativePersistentPredicateRead Predicate, int RequiredValue, int Selection, string RequiredVisitKey, string RequiredEventId, string RequiredProgramHash, string RequiredCondition, AutoPlayVisitGuard RequiredGuard);

internal sealed partial class AutoPlayRunState
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AutoPlayRequiredReloadIntent? RequiredReloadChoice { get; set; }
}

internal sealed partial class GameWorld
{
    internal AutoPlayGuardedReloadChoice? ReadAutoPlayRequiredInteractionChoice(DialogueState dialogue)
    {
        if (Field is null || !HasCurrentFieldAllocation || Events.CurrentDialogue != dialogue || dialogue.FirstChoice is not int first || dialogue.LastChoice is not int last)
        {
            return null;
        }
        int field = Events.FieldId;
        int? story = Events.ReadPersistentPredicateValue(new("PSHM_W", 256, 2));
        string hash = ReadAutoPlayFieldProgramHash(field);
        string? eventId = ReadAutoPlayChoiceEvent(field, hash, dialogue.ObjectId, dialogue.ScriptId);
        if (eventId is null || AutoPlayTraversalPolicy.RequiredReloadAppearance($"{field}:{story}", eventId) is not { } appearance ||
            Events.PlayerActor?.CharacterId != appearance.CharacterId)
        {
            return null;
        }
        return AutoPlayGuardedReloadChoice.Read(ReadAutoPlayDepartureProgram(field, hash), field, dialogue.ObjectId, dialogue.ScriptId, dialogue.Operation, dialogue.MessageId, first, last, Events.ReadPersistentPredicateValue, appearance);
    }

    internal AutoPlayGuardedReloadChoice? ReadAutoPlayGuardedReloadChoice(int field, string hash, int actor, int script, int operation, int message, int first, int last)
    {
        return AutoPlayGuardedReloadChoice.Read(ReadAutoPlayDepartureProgram(field, hash), field, actor, script, operation, message, first, last, Events.ReadPersistentPredicateValue);
    }

    internal string? ReadAutoPlayChoiceEvent(int field, string hash, int actor, int script)
    {
        JsmProgram program = ReadAutoPlayDepartureProgram(field, hash);
        if ((uint)actor >= program.Objects.Count)
        {
            return null;
        }
        string? kind = ReadAutoPlayChoiceEventKind(program.Objects[actor], script);
        return kind is null ? null : $"{field}:{kind}:{actor}";
    }
}

internal sealed partial class AutoPlayController
{
    private AutoPlayPlanStep? PlanRequiredReloadChoice(GameWorld world, string visit, string navigation, IReadOnlyList<AutoPlayTarget> targets, Func<string, bool> canApproach, Func<AutoPlayPlanStep, bool>? canTravel, bool discover)
    {
        if (!run.ForwardOnlyDialogue || StoryGoalHints is null)
        {
            return null;
        }
        if (run.RequiredReloadChoice is { } existing && !RequiredReloadIntentCurrent(world, existing))
        {
            run.RequiredReloadChoice = null;
        }
        if (run.RequiredReloadChoice is null && discover)
        {
            run.RequiredReloadChoice = FindRequiredReloadChoice(world, visit, navigation, targets);
        }
        if (run.RequiredReloadChoice is not { } intent)
        {
            return null;
        }
        if (visit == intent.SourceNavigationKey.Split(":nav:")[0] && canApproach(intent.SourceEventId))
        {
            return AvailableProgressionPassage(visit, intent.SourceEventId);
        }
        AutoPlayPlanStep? travel = planner.PlanNavigation(navigation, needsRefresh: item => item.Key == intent.SourceNavigationKey, isCurrent: vertex => IsNavigationResourceCurrent(world, vertex), canTravel: canTravel, preferredGoal: new(intent.SourceNavigationKey), strongPreferredGoal: true);
        return travel?.RefreshVisitKey == intent.SourceNavigationKey ? travel : null;
    }

    private AutoPlayRequiredReloadIntent? FindRequiredReloadChoice(GameWorld world, string visit, string navigation, IReadOnlyList<AutoPlayTarget> targets)
    {
        int story = ReadStoryWord(session.State);
        if (!run.VisitGuards.TryGetValue(navigation, out AutoPlayVisitGuard? requiredGuard) || requiredGuard.Version != AutoPlayVisitGuard.CurrentVersion ||
            world.Events.ReadPersistentSurveyFingerprint(requiredGuard.Reads) != requiredGuard.Fingerprint)
        {
            return null;
        }
        foreach (AutoPlayChoiceCoverage coverage in run.Coverage.Choices)
        {
            if (coverage.ReplayDeferredReason != ForwardDialogueCompleted || coverage.OptionCount != 2 || coverage.CompletedOptions.Count != 1 ||
                !run.DialogueSelections.TryGetValue(coverage.Key, out int selected) || !coverage.CompletedOptions.Contains(selected) || !TryReadReloadChoiceKey(coverage.Key, story, out int[] key))
            {
                continue;
            }
            int field = key[0];
            string hash = world.ReadAutoPlayFieldProgramHash(field);
            AutoPlayGuardedReloadChoice? proof = world.ReadAutoPlayGuardedReloadChoice(field, hash, key[2], key[3], key[4], key[5], key[6], key[7]);
            string? eventId = world.ReadAutoPlayChoiceEvent(field, hash, key[2], key[3]);
            if (proof is null || !proof.Declines.Contains(selected) || eventId is null)
            {
                continue;
            }
            AutoPlayNavigationVisit? source = run.Coverage.NavigationVisits.FirstOrDefault(vertex => vertex.VisitKey == $"{field}:{story}" && vertex.Events.Any(item => item.Id == eventId) &&
                run.VisitGuards.TryGetValue(vertex.Key, out AutoPlayVisitGuard? guard) && guard.Version == AutoPlayVisitGuard.CurrentVersion && guard.ProgramHash == hash && IsNavigationResourceCurrent(world, vertex));
            if (source is null)
            {
                continue;
            }
            foreach (AutoPlayTarget target in targets.DistinctBy(target => (target.CoverageId, target.ObjectId)))
            {
                EventPredicateState? projected = world.ProjectAutoPlayPersistentByteWrite(target.CoverageId, target.ObjectId, proof.Predicate, proof.RequiredValue);
                if (projected is null || !StoryGoalHints!.Contains(visit, target.CoverageId, requiredGuard.ProgramHash, projected.Fingerprint))
                {
                    continue;
                }
                return new(coverage.Key, story, source.Key, eventId, hash, proof.Predicate, proof.RequiredValue, proof.Selection, visit, target.CoverageId, requiredGuard.ProgramHash, projected.Fingerprint, requiredGuard);
            }
        }
        return null;
    }

    private bool RequiredReloadIntentCurrent(GameWorld world, AutoPlayRequiredReloadIntent intent)
    {
        if (ReadStoryWord(session.State) != intent.Story || intent.RequiredGuard.Version != AutoPlayVisitGuard.CurrentVersion || intent.RequiredVisitKey != $"{intent.RequiredGuard.FieldId}:{intent.Story}" || !intent.RequiredGuard.Reads.Contains(intent.Predicate) || StoryGoalHints?.Contains(intent.RequiredVisitKey, intent.RequiredEventId, intent.RequiredProgramHash, intent.RequiredCondition) != true ||
            world.ReadAutoPlayFieldProgramHash(intent.RequiredGuard.FieldId) != intent.RequiredProgramHash || intent.RequiredGuard.ProgramHash != intent.RequiredProgramHash ||
            world.Events.ReadPersistentSurveyFingerprint(intent.RequiredGuard.Reads) != intent.RequiredGuard.Fingerprint || !TryReadReloadChoiceKey(intent.ChoiceKey, intent.Story, out int[] key) ||
            world.ReadAutoPlayFieldProgramHash(key[0]) != intent.SourceProgramHash)
        {
            return false;
        }
        AutoPlayGuardedReloadChoice? proof = world.ReadAutoPlayGuardedReloadChoice(key[0], intent.SourceProgramHash, key[2], key[3], key[4], key[5], key[6], key[7]);
        AutoPlayChoiceCoverage? coverage = run.Coverage.Choices.SingleOrDefault(item => item.Key == intent.ChoiceKey);
        return proof is not null && proof.Predicate == intent.Predicate && proof.RequiredValue == intent.RequiredValue && proof.Selection == intent.Selection &&
            coverage is { ReplayDeferredReason: ForwardDialogueCompleted, CompletedOptions.Count: 1 } && run.DialogueSelections.TryGetValue(intent.ChoiceKey, out int selected) && coverage.CompletedOptions.Contains(selected) && proof.Declines.Contains(selected);
    }

    private int? SelectRequiredReloadChoice(GameWorld world, DialogueState dialogue, string key)
    {
        if (world.ReadAutoPlayRequiredInteractionChoice(dialogue) is { } authored)
        {
            return authored.Selection;
        }
        if (run.RequiredReloadChoice is not { } intent || intent.ChoiceKey != key || !RequiredReloadIntentCurrent(world, intent) || !TryReadReloadChoiceKey(key, intent.Story, out int[] parts) ||
            session.State.FieldId != parts[0] || dialogue.ObjectId != parts[2] || dialogue.ScriptId != parts[3] || dialogue.Operation != parts[4] || dialogue.MessageId != parts[5] || dialogue.FirstChoice != parts[6] || dialogue.LastChoice != parts[7])
        {
            return null;
        }
        return intent.Selection;
    }

    private static bool TryReadReloadChoiceKey(string text, int story, out int[] key)
    {
        string[] fields = text.Split(':');
        key = new int[8];
        if (fields.Length != key.Length)
        {
            return false;
        }
        for (int index = 0; index < key.Length; index++)
        {
            if (!int.TryParse(fields[index], out key[index]))
            {
                return false;
            }
        }
        return key[0] is >= 72 and < 0x7FFF && key[1] == story;
    }
}
