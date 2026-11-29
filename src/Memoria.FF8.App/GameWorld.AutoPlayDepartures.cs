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

    internal bool IsAutoPlayDeclinedDeparture(AutoPlayVisitGuard guard, int actor, int script, int operation, int message, int first, int last, int selected)
    {
        var key = (guard.FieldId, guard.ProgramHash);
        if (!autoPlayDeparturePrograms.TryGetValue(key, out JsmProgram? program))
        {
            program = JsmProgram.Read(assets.ReadFieldProgram(guard.FieldId));
            autoPlayDeparturePrograms.Add(key, program);
        }
        return (uint)actor < program.Objects.Count && program.Objects[actor].Scripts.ElementAtOrDefault(2)?.Id == script &&
            AutoPlayDepartureChoice.Read(program, actor, script, operation, message, first, last) is { } choice && selected == choice.Decline;
    }
}
