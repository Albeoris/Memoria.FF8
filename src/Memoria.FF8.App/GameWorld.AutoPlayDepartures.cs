using Memoria.FF8.Events;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private readonly Dictionary<(int Field, string ProgramHash), JsmProgram> autoPlayDeparturePrograms = [];

    internal AutoPlayDepartureChoice? ReadAutoPlayDepartureChoice(DialogueState dialogue)
    {
        if (Field is null || !HasCurrentFieldAllocation || dialogue.FirstChoice is not int first || dialogue.LastChoice is not int last)
        {
            return null;
        }
        EnsureAutoPlayConditionSource();
        return AutoPlayDepartureChoice.Read(autoPlayConditionProgram!, dialogue.ObjectId, dialogue.ScriptId, dialogue.Operation, dialogue.MessageId, first, last);
    }

    internal AutoPlayPhaseChoice? ReadAutoPlayPhaseChoice(DialogueState dialogue)
    {
        if (Field is null || !HasCurrentFieldAllocation || dialogue.FirstChoice is not int first || dialogue.LastChoice is not int last)
        {
            return null;
        }
        EnsureAutoPlayConditionSource();
        JsmProgram program = autoPlayConditionProgram!;
        if ((uint)dialogue.ObjectId >= program.Objects.Count || program.Objects[dialogue.ObjectId].Scripts.SingleOrDefault(candidate => candidate.Id == dialogue.ScriptId) is not { } script)
        {
            return null;
        }
        return AutoPlayPhaseChoice.Read(program, script, dialogue.Operation, dialogue.MessageId, first, last, ReadAutoPlayPhaseWord);
    }

    internal string? ReadAutoPlayDeclinedChoiceEvent(AutoPlayVisitGuard guard, int actor, int script, int operation, int message, int first, int last, int selected, bool phaseChoice)
    {
        JsmProgram program = ReadAutoPlayDepartureProgram(guard.FieldId, guard.ProgramHash);
        if ((uint)actor >= program.Objects.Count)
        {
            return null;
        }
        EventObject owner = program.Objects[actor];
        IReadOnlyList<EventScript> scripts = owner.Scripts;
        string? kind = ReadAutoPlayChoiceEventKind(owner, script);
        if (kind is null)
        {
            return null;
        }
        bool declined = phaseChoice
            ? AutoPlayPhaseChoice.Read(program, scripts.Single(candidate => candidate.Id == script), operation, message, first, last, ReadAutoPlayPhaseWord)?.Declines.Contains(selected) == true
            : kind == "talk" && AutoPlayDepartureChoice.Read(program, actor, script, operation, message, first, last)?.Decline == selected;
        string eventId = $"{guard.FieldId}:{kind}:{actor}";
        if (!declined && phaseChoice && AutoPlayTraversalPolicy.RequiredReloadAppearance($"{guard.FieldId}:{ReadAutoPlayPhaseWord(256)}", eventId) is { } appearance)
        {
            declined = AutoPlayGuardedReloadChoice.Read(program, guard.FieldId, actor, script, operation, message, first, last, Events.ReadPersistentPredicateValue, appearance)?.Declines.Contains(selected) == true;
        }
        return declined ? eventId : null;
    }

    internal static string? ReadAutoPlayChoiceEventKind(EventObject owner, int script)
    {
        if (owner.IsDoor && owner.Scripts.Skip(3).Take(5).Any(candidate => candidate.Id == script))
        {
            return "line";
        }
        return owner.Scripts.ElementAtOrDefault(2)?.Id == script ? "talk" : owner.Scripts.ElementAtOrDefault(3)?.Id == script ? "push" : null;
    }

    internal AutoPlayTransferChoice? ReadAutoPlayTransferChoice(int field, string programHash, int actor, int script, int operation, int message, int first, int last)
    {
        return AutoPlayTransferChoice.Read(ReadAutoPlayDepartureProgram(field, programHash), field, actor, script, operation, message, first, last);
    }

    private JsmProgram ReadAutoPlayDepartureProgram(int field, string programHash)
    {
        var key = (field, programHash);
        if (!autoPlayDeparturePrograms.TryGetValue(key, out JsmProgram? program))
        {
            Assets.FieldScriptInputs input = assets.ReadFieldScriptInputs(field);
            program = JsmProgram.Read(input.Program, input.ScriptActors.Count);
            autoPlayDeparturePrograms.Add(key, program);
        }
        return program;
    }

    private int? ReadAutoPlayPhaseWord(int address) => Events.ReadPersistentPredicateValue(new("PSHM_W", address, 2));
}
