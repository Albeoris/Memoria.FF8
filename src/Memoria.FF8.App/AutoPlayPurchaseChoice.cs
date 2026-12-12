using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Events;
using static Albeoris.Games.FF8.Jsm.Jsm.Opcode;

namespace Memoria.FF8;

internal readonly record struct AutoPlayPurchaseChoice(int Selection, int Decline, int Price, NativePersistentPredicateRead Predicate, int Mask)
{
    internal static AutoPlayPurchaseChoice? Read(JsmProgram program, int actor, int script, int prompt, int message, int first, int last)
    {
        if ((uint)actor >= program.Objects.Count || program.Objects[actor].Scripts.SingleOrDefault(item => item.Id == script) is not { } owner ||
            AutoPlayBinaryChoice.Read(program, owner, prompt, message, first, last) is not { } choice)
        {
            return null;
        }
        IReadOnlyList<JsmOperation> code = program.Operations;
        int prefix = owner.Start;
        while (prefix < choice.ArgumentsStart)
        {
            int arguments = Has(prefix + 2, PREQEW) ? 2 : Has(prefix + 2, PCTURN) ? 2 : Has(prefix + 4, AMESW) ? 4 : 0;
            if (arguments > 0 && prefix + arguments < choice.ArgumentsStart && Enumerable.Range(prefix, arguments).All(item => Has(item, PSHN_L)))
            {
                prefix += arguments + 1;
            }
            else if (Has(prefix, LBL) || Has(prefix, RANIME))
            {
                prefix++;
            }
            else
            {
                return null;
            }
        }
        int buy = choice.EqualStart;
        int tail = choice.DifferentStart;
        if (!Has(buy, PSHM_L, 72) || !Literal(buy + 1, out int price) || price <= 0 || !Has(buy + 2, CAL, 9) || !Has(buy + 3, JPF))
        {
            return null;
        }
        int paid = JsmProgram.JumpTarget(buy + 3, code[buy + 3].Parameter);
        int failure = buy + 4;
        if (!Presentation(ref failure, paid, allowEffect: false) || !Has(failure, JMP) || JsmProgram.JumpTarget(failure, code[failure].Parameter) != tail || failure + 1 != paid)
        {
            return null;
        }
        int debit = paid;
        if (!Presentation(ref debit, tail, allowEffect: true) || !Has(debit, PSHN_L, price) || !Has(debit + 1, CAL, 5) || !Has(debit + 2, ADDGIL) ||
            !Has(debit + 3, PSHM_B) || !Literal(debit + 4, out int mask) || mask is <= 0 or > 255 || (mask & (mask - 1)) != 0 ||
            !Has(debit + 5, CAL, 13) || !Has(debit + 6, POPM_B, code[debit + 3].Parameter))
        {
            return null;
        }
        int address = code[debit + 3].Parameter;
        if (address < 256 || address >= 1024)
        {
            return null;
        }
        int finish = debit + 7;
        if (!Presentation(ref finish, tail, allowEffect: false))
        {
            return null;
        }
        while (finish < tail && Has(finish, IDUNLOCK))
        {
            finish++;
        }
        if (finish != tail || !Tail(tail))
        {
            return null;
        }
        // Every branch must enter an owned expression at its beginning.
        foreach (int index in owner.ReachableOperations)
        {
            if (code[index].Opcode is JMP or JPF)
            {
                int target = JsmProgram.JumpTarget(index, code[index].Parameter);
                if (target > choice.ArgumentsStart && target <= prompt + 4 || target > buy && target < tail && target != paid)
                {
                    return null;
                }
            }
        }
        return new(first + choice.ComparedAnswer, last - choice.ComparedAnswer, price, new("PSHM_B", address, 1), mask);

        bool Has(int index, Jsm.Opcode opcode, int? parameter = null) => owner.ContainsOperation(index) && code[index].Opcode == opcode && (parameter is null || code[index].Parameter == parameter);
        bool Literal(int index, out int value)
        {
            value = Has(index, PSHN_L) ? code[index].Parameter : 0;
            return Has(index, PSHN_L);
        }
        bool Presentation(ref int index, int limit, bool allowEffect)
        {
            while (index < limit)
            {
                int arguments = Has(index + 4, AMESW) ? 4 : Has(index + 1, WAIT) ? 1 : allowEffect && Has(index + 3, EFFECTPLAY2) ? 3 : 0;
                if (arguments == 0)
                {
                    break;
                }
                if (index + arguments >= limit || !Enumerable.Range(index, arguments).All(item => Has(item, PSHN_L)))
                {
                    return false;
                }
                index += arguments + 1;
            }
            return true;
        }
        bool Tail(int index)
        {
            while (Has(index, PSHN_L) && Has(index + 1, PSHN_L) && Has(index + 2, PREQEW))
            {
                index += 3;
            }
            return Has(index, RET) && index == owner.End - 1;
        }
    }
}
