using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8;

internal readonly record struct AutoPlayReloadAppearance(int CharacterId, byte Dress);

// This proves a native state change, not its usefulness to an autoplay goal.
internal sealed record AutoPlayGuardedReloadChoice(int Selection, IReadOnlySet<int> Declines, NativePersistentPredicateRead Predicate, int RequiredValue, int GateOperation, int WriteOperation, int ReloadOperation)
{
    internal static AutoPlayGuardedReloadChoice? Read(JsmProgram program, int field, int actor, int scriptId, int prompt, int message, int first, int last, Func<NativePersistentPredicateRead, int?> readPersistent, AutoPlayReloadAppearance? requiredAppearance = null)
    {
        if (field is < 72 or >= 0x7FFF || (uint)actor >= program.Objects.Count || program.Objects[actor].Scripts.SingleOrDefault(script => script.Id == scriptId) is not { } owner ||
            AutoPlayBinaryChoice.Read(program, owner, prompt, message, first, last) is not { } choice)
        {
            return null;
        }
        IReadOnlyList<JsmOperation> code = program.Operations;
        Dictionary<int, HashSet<int>> predecessors = [];
        int budget = 8192;
        foreach (int index in owner.ReachableOperations)
        {
            if (--budget < 0)
            {
                return null;
            }
            Jsm.Opcode opcode = code[index].Opcode;
            if (Terminal(opcode))
            {
                continue;
            }
            if (opcode is JMP or JPF)
            {
                Edge(index, JsmProgram.JumpTarget(index, code[index].Parameter));
            }
            if (opcode != JMP)
            {
                Edge(index, index + 1);
            }
        }
        if (!CurrentOfferGates())
        {
            return null;
        }
        List<AutoPlayGuardedReloadChoice> proofs = [];
        foreach (int gate in owner.ReachableOperations.Where(index => index < choice.ArgumentsStart && At(index, PSHM_B) && code[index].Parameter is >= 256 and < 1024 &&
            At(index + 1, PSHN_L) && code[index + 1].Parameter is >= 0 and <= byte.MaxValue && At(index + 2, CAL, 11) && At(index + 3, JPF)))
        {
            int address = code[gate].Parameter;
            int target = code[gate + 1].Parameter;
            NativePersistentPredicateRead predicate = new("PSHM_B", address, 1);
            if (readPersistent(predicate) is not int current || current is < 0 or > byte.MaxValue || current == target ||
                gate + 4 > choice.ArgumentsStart || JsmProgram.JumpTarget(gate + 3, code[gate + 3].Parameter) <= prompt ||
                Enumerable.Range(gate + 1, prompt - gate).Any(index => !OnlyPredecessor(index, index - 1)) ||
                Enumerable.Range(gate + 4, choice.ArgumentsStart - gate - 4).Any(index => !At(index, UCOFF) && !At(index, NOP)) ||
                !Dominates(gate, prompt) || HasEarlierWrite(gate, address))
            {
                continue;
            }
            (int Write, int Reload)? equal = Follow(choice.EqualStart, address, target, positive: true);
            (int Write, int Reload)? different = Follow(choice.DifferentStart, address, target, positive: true);
            if (equal is { } yes && different is null && Follow(choice.DifferentStart, address, target, positive: false) is not null)
            {
                proofs.Add(new(first + choice.ComparedAnswer, new HashSet<int> { last - choice.ComparedAnswer }, predicate, target, gate, yes.Write, yes.Reload));
            }
            else if (different is { } other && equal is null && Follow(choice.EqualStart, address, target, positive: false) is not null)
            {
                proofs.Add(new(last - choice.ComparedAnswer, new HashSet<int> { first + choice.ComparedAnswer }, predicate, target, gate, other.Write, other.Reload));
            }
        }
        return budget >= 0 && proofs is [var proof] ? proof : null;

        bool At(int index, Jsm.Opcode opcode, int? parameter = null) => owner.ContainsOperation(index) && code[index].Opcode == opcode && (parameter is null || code[index].Parameter == parameter);

        void Edge(int source, int destination)
        {
            if (owner.ContainsOperation(destination))
            {
                if (!predecessors.TryGetValue(destination, out HashSet<int>? entries))
                {
                    entries = [];
                    predecessors.Add(destination, entries);
                }
                entries.Add(source);
            }
        }

        bool OnlyPredecessor(int index, int previous) => predecessors.TryGetValue(index, out HashSet<int>? entries) && entries.SetEquals([previous]);

        bool CurrentOfferGates()
        {
            HashSet<int> ancestors = [];
            Stack<int> pending = new([prompt]);
            while (pending.TryPop(out int index))
            {
                if (--budget < 0)
                {
                    return false;
                }
                if (!ancestors.Add(index))
                {
                    continue;
                }
                foreach (int previous in predecessors.GetValueOrDefault(index) ?? [])
                {
                    pending.Push(previous);
                }
            }
            foreach (int gate in ancestors.Where(index => index < choice.ArgumentsStart && code[index].Opcode is PSHM_B or PSHM_W && code[index].Parameter is >= 256 and < 1024 &&
                At(index + 1, PSHN_L) && (At(index + 2, CAL, 6) || At(index + 2, CAL, 11)) && At(index + 3, JPF)))
            {
                int jump = gate + 3;
                bool offeredFallthrough = ancestors.Contains(jump + 1);
                bool offeredJump = ancestors.Contains(JsmProgram.JumpTarget(jump, code[jump].Parameter));
                if (offeredFallthrough == offeredJump || !Dominates(gate, prompt))
                {
                    continue;
                }
                if (!Enumerable.Range(gate + 1, 3).All(index => OnlyPredecessor(index, index - 1)))
                {
                    return false;
                }
                NativePersistentPredicateRead read = new(code[gate].Opcode.ToString(), code[gate].Parameter, code[gate].Opcode == PSHM_W ? 2 : 1);
                if (readPersistent(read) is not int current || (code[gate + 2].Parameter == 6 ? current == code[gate + 1].Parameter : current != code[gate + 1].Parameter) != offeredFallthrough)
                {
                    return false;
                }
            }
            return budget >= 0;
        }

        bool Dominates(int required, int destination)
        {
            HashSet<int> seen = [];
            Stack<int> pending = new([destination]);
            while (pending.TryPop(out int index))
            {
                if (--budget < 0)
                {
                    return false;
                }
                if (index == required || !seen.Add(index))
                {
                    continue;
                }
                if (index == owner.Start)
                {
                    return false;
                }
                foreach (int previous in predecessors.GetValueOrDefault(index) ?? [])
                {
                    pending.Push(previous);
                }
            }
            return true;
        }

        bool HasEarlierWrite(int destination, int address)
        {
            HashSet<int> seen = [];
            Stack<int> pending = new([destination]);
            while (pending.TryPop(out int index))
            {
                if (--budget < 0)
                {
                    return true;
                }
                if (!seen.Add(index))
                {
                    continue;
                }
                int width = code[index].Opcode switch { POPM_B => 1, POPM_W => 2, POPM_L => 4, _ => 0 };
                if (width > 0 && code[index].Parameter <= address && code[index].Parameter + width > address || code[index].Opcode is REQ or REQSW or REQEW or GJMP)
                {
                    return true;
                }
                foreach (int previous in predecessors.GetValueOrDefault(index) ?? [])
                {
                    pending.Push(previous);
                }
            }
            return false;
        }

        (int Write, int Reload)? Follow(int position, int address, int target, bool positive)
        {
            int write = -1;
            int previous = -1;
            bool appearanceWritten = false;
            List<int> literals = [];
            HashSet<int> seen = [];
            while (owner.ContainsOperation(position) && seen.Add(position) && seen.Count <= 512 && --budget >= 0)
            {
                JsmOperation operation = code[position];
                if (!positive)
                {
                    if (operation.Opcode == RET && literals.Count == 0)
                    {
                        return (-1, -1);
                    }
                    if (operation.Opcode is not (UCON or NOP or LBL or JMP))
                    {
                        return null;
                    }
                }
                if (operation.Opcode == PSHN_L)
                {
                    if (literals.Count == 8)
                    {
                        return null;
                    }
                    literals.Add(operation.Parameter);
                }
                else if (operation.Opcode == POPM_B && write < 0 && operation.Parameter == address && previous == position - 1 && At(previous, PSHN_L, target) && literals.SequenceEqual([target]))
                {
                    write = position;
                    literals.Clear();
                }
                else if (operation.Opcode is MAPJUMP or MAPJUMP3)
                {
                    int count = operation.Opcode == MAPJUMP3 ? 5 : 4;
                    return positive && write >= 0 && appearanceWritten == requiredAppearance.HasValue && literals.Count == count && literals[0] == field &&
                        Enumerable.Range(position - count, count).All(index => At(index, PSHN_L) && OnlyPredecessor(index + 1, index)) ? (write, position) : null;
                }
                else if (operation.Opcode == SETDRESS && positive && write >= 0 && !appearanceWritten && requiredAppearance is { } appearance &&
                    literals.SequenceEqual([appearance.CharacterId, appearance.Dress]) && previous == position - 1 && At(position - 1, PSHN_L) && At(position - 2, PSHN_L))
                {
                    appearanceWritten = true;
                    literals.Clear();
                }
                else if (operation.Opcode is FCOLSUB or COLSYNC or EFFECTPLAY2 or WAIT)
                {
                    int count = operation.Opcode switch { FCOLSUB => 7, EFFECTPLAY2 => 3, WAIT => 1, _ => 0 };
                    if (literals.Count != count || operation.Opcode == WAIT && literals[0] is < 0 or > 255)
                    {
                        return null;
                    }
                    literals.Clear();
                }
                else if (operation.Opcode is JMP or UCON or NOP or LBL)
                {
                    if (literals.Count != 0)
                    {
                        return null;
                    }
                }
                else
                {
                    return null;
                }
                previous = position;
                position = operation.Opcode == JMP ? JsmProgram.JumpTarget(position, operation.Parameter) : position + 1;
            }
            return null;
        }
    }

    private static bool Terminal(Jsm.Opcode opcode) => opcode is RET or HALT or GJMP or MAPJUMP or MAPJUMP3 or MAPJUMPO or WORLDMAPJUMP or DISCJUMP;
}
