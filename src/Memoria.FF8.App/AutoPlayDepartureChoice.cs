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

        int arguments = program.Operations[prompt].Opcode switch
        {
            ASK => 6,
            AASK => 8,
            _ => 0
        };
        if (arguments == 0 || !ReadLiterals(prompt - arguments, arguments) ||
            program.Operations[prompt - arguments + 1].Parameter != message ||
            program.Operations[prompt - arguments + 2].Parameter != first ||
            program.Operations[prompt - arguments + 3].Parameter != last ||
            !owner.ContainsOperation(prompt + 4) ||
            program.Operations[prompt + 1] is not { Opcode: PSHI_L, Parameter: 0 } ||
            program.Operations[prompt + 2] is not { Opcode: PSHN_L, Parameter: 0 or 1 } answer ||
            program.Operations[prompt + 3] is not { Opcode: CAL, Parameter: 6 } ||
            program.Operations[prompt + 4] is not { Opcode: JPF } jump)
        {
            return null;
        }

        // Require the original script to prepare the same field before offering the choice.
        int preparedField = -1;
        for (int index = prompt - arguments - 1; index > owner.Start && owner.ContainsOperation(index); index--)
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

        int equal = Follow(prompt + 5);
        int different = Follow(JsmProgram.JumpTarget(prompt + 4, jump.Parameter));
        return (equal, different) switch
        {
            (0, 1) => new(first + answer.Parameter, last - answer.Parameter),
            (1, 0) => new(last - answer.Parameter, first + answer.Parameter),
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
