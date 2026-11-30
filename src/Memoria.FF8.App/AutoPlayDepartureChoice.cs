using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8;

internal readonly record struct AutoPlayDepartureChoice(int Decline, int Depart)
{
    internal static AutoPlayDepartureChoice? Read(JsmProgram program, int actor, int scriptId, int prompt, int message, int first, int last)
    {
        if ((uint)actor >= program.Objects.Count || last - first != 1 || program.Objects[actor].Scripts.SingleOrDefault(script => script.Id == scriptId) is not { } owner || !owner.ContainsOperation(prompt))
        {
            return null;
        }

        if (AutoPlayBinaryChoice.Read(program, owner, prompt, message, first, last) is not { } choice)
        {
            return null;
        }

        // Require the original script to prepare the same field before offering the choice.
        int preparedField = -1;
        for (int index = choice.ArgumentsStart - 1; index > owner.Start && owner.ContainsOperation(index); index--)
        {
            var operation = program.Operations[index];
            if (operation.Opcode == PREMAPJUMP2 && ReadLiterals(index - 1, 1))
            {
                preparedField = program.Operations[index - 1].Parameter;
                break;
            }
            if (operation.Opcode is JMP or JPF or GJMP or RET or HALT or ASK or AASK or MAPJUMP or MAPJUMP3 or MAPJUMPO or WORLDMAPJUMP)
            {
                break;
            }
        }
        if (preparedField is < 72 or >= 0x7FFF)
        {
            return null;
        }

        int equal = Follow(choice.EqualStart);
        int different = Follow(choice.DifferentStart);
        return (equal, different) switch
        {
            (0, 1) => new(first + choice.ComparedAnswer, last - choice.ComparedAnswer),
            (1, 0) => new(last - choice.ComparedAnswer, first + choice.ComparedAnswer),
            _ => null
        };

        bool ReadLiterals(int start, int count)
        {
            return Enumerable.Range(start, count).All(index => owner.ContainsOperation(index) && program.Operations[index].Opcode == PSHN_L);
        }

        int Follow(int index)
        {
            bool onlyReturnsControl = true;
            HashSet<int> visited = [];
            while (owner.ContainsOperation(index) && visited.Add(index))
            {
                var operation = program.Operations[index];
                switch (operation.Opcode)
                {
                    case RET:
                    case HALT:
                        return onlyReturnsControl ? 0 : -1;
                    case JMP:
                        index = JsmProgram.JumpTarget(index, operation.Parameter);
                        continue;
                    case MAPJUMP:
                    case MAPJUMP3:
                        int count = operation.Opcode == MAPJUMP3 ? 5 : 4;
                        return ReadLiterals(index - count, count) && program.Operations[index - count].Parameter == preparedField ? 1 : -1;
                    case JPF:
                    case GJMP:
                    case ASK:
                    case AASK:
                    case MAPJUMPO:
                    case WORLDMAPJUMP:
                    case DISCJUMP:
                        return -1;
                    case NOP:
                    case LBL:
                    case UCON:
                        break;
                    default:
                        onlyReturnsControl = false;
                        break;
                }
                index++;
            }
            return -1;
        }
    }
}

internal readonly record struct AutoPlayBinaryChoice(int ArgumentsStart, int ComparedAnswer, int EqualStart, int DifferentStart)
{
    internal static AutoPlayBinaryChoice? Read(JsmProgram program, EventScript owner, int prompt, int message, int first, int last)
    {
        if (first < 0 || last - first != 1 || !owner.ContainsOperation(prompt))
        {
            return null;
        }
        IReadOnlyList<JsmOperation> code = program.Operations;
        int arguments = code[prompt].Opcode switch
        {
            ASK => 6,
            AASK => 8,
            _ => 0
        };
        int start = prompt - arguments;
        if (arguments == 0 || !Enumerable.Range(start, arguments).All(index => owner.ContainsOperation(index) && code[index].Opcode == PSHN_L) ||
            code[start + 1].Parameter != message || code[start + 2].Parameter != first || code[start + 3].Parameter != last ||
            !Enumerable.Range(prompt + 1, 4).All(owner.ContainsOperation) ||
            code[prompt + 1] is not { Opcode: PSHI_L, Parameter: 0 } || code[prompt + 2] is not { Opcode: PSHN_L, Parameter: 0 or 1 } answer ||
            code[prompt + 3] is not { Opcode: CAL, Parameter: 6 } || code[prompt + 4] is not { Opcode: JPF } jump)
        {
            return null;
        }
        return new(start, answer.Parameter, prompt + 5, JsmProgram.JumpTarget(prompt + 4, jump.Parameter));
    }
}

internal readonly record struct AutoPlayTransferChoice(string EventId, int FirstDestination, int LastDestination)
{
    internal static AutoPlayTransferChoice? Read(JsmProgram program, int field, int actor, int scriptId, int prompt, int message, int first, int last)
    {
        if ((uint)actor >= program.Objects.Count || program.Objects[actor] is not { IsDoor: true } door || door.Scripts.ElementAtOrDefault(7) is not { } script || script.Id != scriptId ||
            AutoPlayBinaryChoice.Read(program, script, prompt, message, first, last) is not { } choice)
        {
            return null;
        }

        int equal = ReadDestination(choice.EqualStart);
        int different = ReadDestination(choice.DifferentStart);
        if (equal < 0 || different < 0 || equal == different || equal == field || different == field)
        {
            return null;
        }
        return choice.ComparedAnswer == 0 ? new($"{field}:line:{actor}", equal, different) : new($"{field}:line:{actor}", different, equal);

        int ReadDestination(int start)
        {
            int prepared = -1;
            for (int index = start; index >= start && index - start < 48 && script.ContainsOperation(index); index++)
            {
                JsmOperation operation = program.Operations[index];
                switch (operation.Opcode)
                {
                    case PREMAPJUMP2 when prepared < 0 && HasLiterals(index, 1):
                        prepared = program.Operations[index - 1].Parameter;
                        break;
                    case MAPJUMP:
                    case MAPJUMP3:
                        int arguments = operation.Opcode == MAPJUMP3 ? 5 : 4;
                        return prepared is >= 72 and < 0x7FFF && HasLiterals(index, arguments) && program.Operations[index - arguments].Parameter == prepared ? prepared : -1;
                    case NOP:
                    case LBL:
                    case PSHN_L:
                    case REQ when HasLiterals(index, 2):
                    case WAIT when HasLiterals(index, 1):
                    case FADEOUT:
                    case MAPFADEOFF:
                        break;
                    default:
                        return -1;
                }
            }
            return -1;

            bool HasLiterals(int index, int count) => index - count >= start && Enumerable.Range(index - count, count).All(argument => script.ContainsOperation(argument) && program.Operations[argument].Opcode == PSHN_L);
        }
    }
}
