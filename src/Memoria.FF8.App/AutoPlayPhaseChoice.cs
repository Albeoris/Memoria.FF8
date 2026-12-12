using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8;

internal sealed record AutoPlayPhaseChoice(int Selection, IReadOnlySet<int> Declines)
{
    [Flags]
    private enum Outcomes
    {
        None = 0,
        Decline = 1,
        Advance = 2,
        Other = 4
    }

    private readonly record struct Branch(int Position, int? Answer, byte? Flag, bool ReplyOnly);

    internal static AutoPlayPhaseChoice? Read(JsmProgram program, EventScript script, int prompt, int message, int first, int last, Func<int, int?> readWord)
    {
        if (!ReadChoice(prompt, out int originalMessage, out int originalFirst, out int originalLast) || (message, first, last) != (originalMessage, originalFirst, originalLast))
        {
            return null;
        }
        if (ReadDirectAdvance() is { } direct)
        {
            return direct;
        }

        // Admit a persistent word advance only when the native script tests the same word
        // before offering the question, and guards its literal write with a local byte flag.
        int[] commits = script.ReachableOperations.Where(index => index > prompt && At(index, POPM_W) && At(index - 1, PSHN_L) && At(index - 2, JPF) &&
            At(index - 3, CAL, 7) && At(index - 4, PSHN_L, 0) && At(index - 5, PSHM_B) && Op(index - 5).Parameter is >= 1024 and < 1280 &&
            Op(index).Parameter is >= 256 and < 1023).ToArray();
        if (commits is not [int commit])
        {
            return ReadRequestedAdvance();
        }
        int word = Op(commit).Parameter;
        int phase = Op(commit - 1).Parameter;
        int flag = Op(commit - 5).Parameter;
        if (readWord(word) is not int current || current >= phase || script.ReachableOperations.Any(index => index != commit && WritesPhaseWord(index, word)))
        {
            return null;
        }

        int[] gates = script.ReachableOperations.Where(index => index < prompt && At(index, PSHM_W, word) && At(index + 1, PSHN_L, phase) &&
            At(index + 2, CAL, 9) && At(index + 3, JPF) && JsmProgram.JumpTarget(index + 3, Op(index + 3).Parameter) > prompt).ToArray();
        int[] initializers = script.ReachableOperations.Where(index => index < prompt && At(index, POPM_B, flag)).ToArray();
        if (gates is not [int gate] || initializers is not [int initializer] || !At(initializer - 1, PSHN_L, 0) || script.ReachableOperations.Any(index => index < prompt && At(index, GJMP)) ||
            ReachableWithout(prompt, gate + 4) || ReachableWithout(prompt, initializer + 1))
        {
            return null;
        }

        Dictionary<Branch, Outcomes> analyzed = [];
        HashSet<Branch> open = [];
        int budget = 8192;
        int depth = 0;
        bool incomplete = false;
        var branches = Enumerable.Range(first, last - first + 1).Select(row => (Row: row, Outcome: Follow(new(prompt + 1, row - first, 0, true)))).ToArray();
        int[] certain = branches.Where(branch => branch.Outcome == Outcomes.Advance).Select(branch => branch.Row).ToArray();
        int[] possible = branches.Where(branch => branch.Outcome.HasFlag(Outcomes.Advance)).Select(branch => branch.Row).ToArray();
        int[] selected = certain.Length == 0 ? possible : certain;
        return !incomplete && selected is [int selection]
            ? new(selection, branches.Where(branch => branch.Outcome == Outcomes.Decline).Select(branch => branch.Row).ToHashSet())
            : null;

        bool At(int index, Jsm.Opcode opcode, int? operand = null)
        {
            return script.ContainsOperation(index) && Op(index).Opcode == opcode && (operand is null || Op(index).Parameter == operand);
        }

        JsmOperation Op(int index) => program.Operations[index];

        AutoPlayPhaseChoice? ReadDirectAdvance()
        {
            // Prove the current question's phase owner and both answer paths. Other
            // phases in the same native script do not belong to this continuation.
            if (last - first != 1 || ReachableWithout(prompt, prompt - (At(prompt, AASK) ? 8 : 6)))
            {
                return null;
            }
            HashSet<int> reachable = [];
            Stack<int> pending = new([prompt + 1]);
            int budget = 8192;
            while (pending.TryPop(out int index))
            {
                if (--budget < 0 || !script.ContainsOperation(index))
                {
                    return null;
                }
                if (!reachable.Add(index))
                {
                    continue;
                }
                Jsm.Opcode opcode = Op(index).Opcode;
                if (opcode is RET or HALT or GJMP or MAPJUMP or MAPJUMP3 or MAPJUMPO or WORLDMAPJUMP or DISCJUMP)
                {
                    continue;
                }
                if (opcode is JMP or JPF)
                {
                    pending.Push(JsmProgram.JumpTarget(index, Op(index).Parameter));
                }
                if (opcode != JMP)
                {
                    pending.Push(index + 1);
                }
            }
            int[] writes = reachable.Where(index => At(index, POPM_W) && At(index - 1, PSHN_L) && Op(index).Parameter is >= 256 and < 1023).ToArray();
            List<AutoPlayPhaseChoice> choices = [];
            foreach (int write in writes)
            {
                int address = Op(write).Parameter;
                int nextPhase = Op(write - 1).Parameter;
                if (readWord(address) is not int currentPhase || nextPhase <= currentPhase || nextPhase > ushort.MaxValue ||
                    reachable.Any(index => index != write && WritesPhaseWord(index, address)) ||
                    script.ReachableOperations.Any(index => index < prompt && WritesPhaseWord(index, address)))
                {
                    continue;
                }
                int[] gates = script.ReachableOperations.Where(index => index < prompt && At(index, PSHM_W, address) && At(index + 1, PSHN_L, currentPhase) &&
                    At(index + 2, CAL, 6) && At(index + 3, JPF) && JsmProgram.JumpTarget(index + 3, Op(index + 3).Parameter) > prompt &&
                    !ReachableWithout(prompt, index) && !ReachableWithout(prompt, index + 4)).ToArray();
                if (gates.Length != 1)
                {
                    continue;
                }
                Outcomes firstOutcome = Answer(0);
                Outcomes lastOutcome = Answer(1);
                if (firstOutcome == Outcomes.Advance && lastOutcome == Outcomes.Decline)
                {
                    choices.Add(new(first, new HashSet<int> { last }));
                }
                else if (firstOutcome == Outcomes.Decline && lastOutcome == Outcomes.Advance)
                {
                    choices.Add(new(last, new HashSet<int> { first }));
                }

                Outcomes Answer(int answer)
                {
                    int position = prompt + 1;
                    int previous = -1;
                    bool replyOnly = true;
                    HashSet<int> seen = [];
                    while (script.ContainsOperation(position) && seen.Add(position) && seen.Count <= 512)
                    {
                        if (position == write)
                        {
                            return previous == write - 1 ? Outcomes.Advance : Outcomes.Other;
                        }
                        if (At(position, PSHI_L, 0) && At(position + 1, PSHN_L) && At(position + 2, CAL, 6) && At(position + 3, JPF))
                        {
                            int jump = position + 3;
                            previous = jump;
                            position = answer == Op(position + 1).Parameter ? jump + 1 : JsmProgram.JumpTarget(jump, Op(jump).Parameter);
                            continue;
                        }
                        if (At(position, JMP))
                        {
                            previous = position;
                            position = JsmProgram.JumpTarget(position, Op(position).Parameter);
                            continue;
                        }
                        if (At(position, RET) || At(position, HALT))
                        {
                            return replyOnly ? Outcomes.Decline : Outcomes.Other;
                        }
                        Jsm.Opcode opcode = Op(position).Opcode;
                        if (opcode is ASK or AASK or JPF or POPM_B or POPM_W or POPM_L ||
                            !IsReplyOperation(opcode) && opcode is not (FCOLSUB or INITSOUND or COLSYNC or EFFECTPLAY2))
                        {
                            return Outcomes.Other;
                        }
                        replyOnly &= IsReplyOperation(opcode);
                        previous = position;
                        position++;
                    }
                    return Outcomes.Other;
                }
            }
            return choices is [var choice] ? choice : null;
        }

        AutoPlayPhaseChoice? ReadRequestedAdvance()
        {
            if (last - first != 1)
            {
                return null;
            }

            // A binary reply can advance the phase in a synchronous request to another actor.
            int gate = prompt - (At(prompt, AASK) ? 8 : 6) - 4;
            if (!At(gate, PSHM_W) || Op(gate).Parameter is < 256 or >= 1023 || !At(gate + 1, PSHN_L) || !At(gate + 2, CAL, 6) ||
                !At(gate + 3, JPF) || JsmProgram.JumpTarget(gate + 3, Op(gate + 3).Parameter) <= prompt || ReachableWithout(prompt, gate))
            {
                return null;
            }
            int address = Op(gate).Parameter;
            int phase = Op(gate + 1).Parameter;
            if (readWord(address) != phase || script.ReachableOperations.Any(index => index < prompt && (WritesPhaseWord(index, address) || At(index, GJMP))))
            {
                return null;
            }

            return (ReadAnswer(0), ReadAnswer(1)) switch
            {
                (Outcomes.Advance, Outcomes.Decline) => new(first, new HashSet<int> { last }),
                (Outcomes.Decline, Outcomes.Advance) => new(last, new HashSet<int> { first }),
                _ => null
            };

            Outcomes ReadAnswer(int answer)
            {
                int position = prompt + 1;
                bool requestedReply = false;
                for (int i = 0; i < 128 && script.ContainsOperation(position); i++)
                {
                    if (At(position, PSHI_L, 0) && At(position + 1, PSHN_L) && At(position + 2, CAL, 6) && At(position + 3, JPF))
                    {
                        int jump = position + 3;
                        int destination = answer == Op(position + 1).Parameter ? jump + 1 : JsmProgram.JumpTarget(jump, Op(jump).Parameter);
                        if (destination <= jump)
                        {
                            return Outcomes.Other;
                        }
                        position = destination;
                        continue;
                    }
                    if (At(position, PSHN_L) && Op(position).Parameter is >= 0 and <= 7 && At(position + 1, PSHN_L) && At(position + 2, REQEW))
                    {
                        Outcomes request = ReadRequest(Op(position + 2).Parameter, Op(position + 1).Parameter);
                        if (request != Outcomes.Decline)
                        {
                            return request;
                        }
                        requestedReply = true;
                        position += 3;
                        continue;
                    }
                    if (At(position, JMP))
                    {
                        int destination = JsmProgram.JumpTarget(position, Op(position).Parameter);
                        if (destination <= position)
                        {
                            return Outcomes.Other;
                        }
                        position = destination;
                        continue;
                    }
                    if (At(position, RET, 8))
                    {
                        return requestedReply ? Outcomes.Decline : Outcomes.Other;
                    }
                    if (!At(position, NOP) && !At(position, UCON))
                    {
                        return Outcomes.Other;
                    }
                    position++;
                }
                return Outcomes.Other;
            }

            Outcomes ReadRequest(int target, int selector)
            {
                if ((uint)target >= program.NativeObjects.Count || (uint)selector > ushort.MaxValue)
                {
                    return Outcomes.Other;
                }
                IReadOnlyList<EventScript> scripts = program.Objects[program.NativeObjects[target]].Scripts;
                if (scripts.Contains(script) || scripts.SingleOrDefault(candidate => candidate.Id == selector) is not { } child)
                {
                    return Outcomes.Other;
                }

                bool advanced = false;
                for (int position = child.Start; child.ContainsOperation(position) && position - child.Start < 128; position++)
                {
                    JsmOperation operation = Op(position);
                    if (operation.Opcode == RET && operation.Parameter == 8)
                    {
                        return advanced ? Outcomes.Advance : Outcomes.Decline;
                    }
                    if (operation.Opcode == POPM_W && operation.Parameter == address && !advanced && position > child.Start && Op(position - 1) is { Opcode: PSHN_L } literal &&
                        literal.Parameter > phase && literal.Parameter <= ushort.MaxValue)
                    {
                        advanced = true;
                    }
                    else if (operation.Opcode is not (LBL or NOP or PSHN_L or AMESW or MESW or RANIME or RANIMEKEEP or ANIMESYNC or MESSYNC or UCON))
                    {
                        return Outcomes.Other;
                    }
                }
                return Outcomes.Other;
            }
        }

        bool ReadChoice(int index, out int text, out int low, out int high)
        {
            text = low = high = -1;
            int count = At(index, ASK) ? 6 : At(index, AASK) ? 8 : 0;
            if (count == 0 || !Enumerable.Range(index - count, count).All(argument => At(argument, PSHN_L)))
            {
                return false;
            }
            text = Op(index - count + 1).Parameter;
            low = Op(index - count + 2).Parameter;
            high = Op(index - count + 3).Parameter;
            return low >= 0 && high > low && high - low < 8;
        }

        bool ReachableWithout(int destination, int required)
        {
            HashSet<int> seen = [];
            Stack<int> pending = new([script.Start]);
            while (pending.TryPop(out int index))
            {
                if (index == required || !script.ContainsOperation(index) || !seen.Add(index))
                {
                    continue;
                }
                if (index == destination)
                {
                    return true;
                }
                JsmOperation operation = Op(index);
                if (operation.Opcode is RET or HALT or GJMP)
                {
                    continue;
                }
                if (operation.Opcode is JMP or JPF)
                {
                    pending.Push(JsmProgram.JumpTarget(index, operation.Parameter));
                }
                if (operation.Opcode != JMP)
                {
                    pending.Push(index + 1);
                }
            }
            return false;
        }

        Outcomes Follow(Branch branch)
        {
            if (analyzed.TryGetValue(branch, out Outcomes known))
            {
                return known;
            }
            if (--budget < 0 || depth == 512)
            {
                incomplete = true;
                return Outcomes.Other;
            }
            if (!script.ContainsOperation(branch.Position) || !open.Add(branch))
            {
                return Outcomes.Other;
            }
            depth++;
            Outcomes outcome = Advance(branch);
            depth--;
            open.Remove(branch);
            analyzed.Add(branch, outcome);
            return outcome;
        }

        Outcomes Advance(Branch branch)
        {
            int index = branch.Position;
            JsmOperation operation = Op(index);
            Branch next = branch with { Position = index + 1 };
            switch (operation.Opcode)
            {
                case RET:
                case HALT:
                    return branch.ReplyOnly ? Outcomes.Decline : Outcomes.Other;
                case JMP:
                    return Follow(next with { Position = JsmProgram.JumpTarget(index, operation.Parameter) });
                case JPF:
                    Branch jump = next with { Position = JsmProgram.JumpTarget(index, operation.Parameter) };
                    bool? test = Compare(index, branch);
                    return test is bool condition ? Follow(condition ? next : jump) : Follow(next) | Follow(jump);
                case ASK:
                case AASK:
                    if (!ReadChoice(index, out _, out int low, out int high))
                    {
                        return Outcomes.Other;
                    }
                    Outcomes alternatives = Outcomes.None;
                    for (int row = low; row <= high; row++)
                    {
                        alternatives |= Follow(next with { Answer = row - low, ReplyOnly = false });
                    }
                    return alternatives;
                case POPM_B when operation.Parameter == flag:
                    return Follow(next with { Flag = At(index - 1, PSHN_L) ? unchecked((byte)Op(index - 1).Parameter) : null });
                case POPM_W when index == commit:
                    return Outcomes.Advance;
                case REQEW:
                    return Follow(next with { ReplyOnly = next.ReplyOnly && IsReplyRequest(index, operation.Parameter) });
                case HOWMANYCARD:
                case RND:
                    return Follow(next with { Answer = null, ReplyOnly = false });
                case MAPJUMP:
                case MAPJUMP3:
                case MAPJUMPO:
                case WORLDMAPJUMP:
                case DISCJUMP:
                case GJMP:
                    return Outcomes.Other;
                default:
                    return IsReplyOperation(operation.Opcode)
                        ? Follow(next)
                        : Follow(next with { Answer = null, ReplyOnly = false });
            }
        }

        bool? Compare(int jump, Branch branch)
        {
            if (!At(jump - 1, CAL) || !At(jump - 2, PSHN_L))
            {
                return null;
            }
            int? left = At(jump - 3, PSHI_L, 0) ? branch.Answer : At(jump - 3, PSHM_B, flag) ? branch.Flag :
                At(jump - 3, PSHM_W, word) ? current : null;
            if (left is not int value)
            {
                return null;
            }
            int literal = Op(jump - 2).Parameter;
            return Op(jump - 1).Parameter switch
            {
                6 => value == literal,
                7 => value > literal,
                9 => value < literal,
                _ => null
            };
        }

        bool WritesPhaseWord(int index, int address)
        {
            JsmOperation operation = Op(index);
            int width = operation.Opcode switch { POPM_B => 1, POPM_W => 2, POPM_L => 4, _ => 0 };
            return width > 0 && operation.Parameter < address + 2 && operation.Parameter + width > address;
        }

        bool IsReplyRequest(int index, int objectIndex)
        {
            if ((uint)objectIndex >= program.NativeObjects.Count || !At(index - 1, PSHN_L))
            {
                return false;
            }
            EventObject target = program.Objects[program.NativeObjects[objectIndex]];
            EventScript? reply = target.Scripts.SingleOrDefault(candidate => candidate.Id == unchecked((ushort)Op(index - 1).Parameter));
            return reply is not null && reply.ReachableOperations.All(position => IsReplyOperation(Op(position).Opcode));
        }
    }

    private static bool IsReplyOperation(Jsm.Opcode opcode)
    {
        return opcode is LBL or NOP or RET or HALT or JMP or JPF or CAL or PSHN_L or PSHI_L or PSHM_B or PSHM_W or PSHM_L or
            UCOFF or UCON or AMESW or MESW or RANIMEKEEP or RANIME or RCANIMEKEEP or ANIMEKEEP or AMES or MES or WINCLOSE or MESSYNC or WAIT;
    }
}
