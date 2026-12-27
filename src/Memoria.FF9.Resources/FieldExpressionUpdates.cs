using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

internal sealed partial class PartyTableReader
{
    // Both helpers run after peeking at an expression token, before the VM consumes its operands.
    private FieldExpressionUpdate[] ReadMinigameUpdates()
    {
        var score = ReadExpressionSelector("ChanbaraBonusPoints");
        int checkScore = ReadExpressionAddress(Bne_un, out int end);
        RequireTarget(end, score.End);
        int points = ReadExpressionVariable(Stloc_0);
        Expect(Ldloc_0, Ldloc_0);
        int step = Number();
        Expect(Div);
        int bonus = Number();
        Expect(Mul, Add, Stloc_0, Ldloc_0);
        Method(Call, "GetEncoreChanbaraAchievement", "EMinigame");
        BeginExpressionWrite(points);
        Expect(Ldloc_0);
        EndExpressionWrite();
        RequireTarget(index, score.End);
        Expect(Ret);
        if (step <= 0 || bonus <= 0 || index != code.Length)
        {
            throw Invalid();
        }

        var speed = ReadExpressionSelector("SetViviSpeed");
        int first = ReadExpressionAddress(Beq, out int start);
        int second = ReadExpressionAddress(Bne_un, out int slow);
        RequireTarget(index, start);
        int velocity = ReadExpressionVariable(Stloc_0);
        BeginExpressionWrite(velocity);
        int acceleration = Number();
        EndExpressionWrite();
        RequireTarget(BranchTarget(Br), speed.End);
        RequireTarget(index, slow);
        int third = ReadExpressionAddress(Bne_un, out end);
        RequireTarget(end, speed.End);
        RequireTarget(ReadExpressionVariable(Stloc_1), velocity);
        Expect(Ldloc_1);
        RequireTarget(BranchTarget(Brfalse), speed.End);
        Expect(Ldloc_1);
        int minimum = Number();
        RequireTarget(BranchTarget(Bge), speed.End);
        RequireTarget(Number(), minimum);
        Expect(Stloc_1);
        BeginExpressionWrite(velocity);
        Expect(Ldloc_1);
        EndExpressionWrite();
        RequireTarget(index, speed.End);
        Expect(Ret);
        if (index != code.Length || minimum <= 0 || acceleration < minimum)
        {
            throw Invalid();
        }

        return
        [
            new(score.Field, score.Script, checkScore, points, value => value + value / step * bonus),
            new(speed.Field, speed.Script, first, velocity, _ => acceleration),
            new(speed.Field, speed.Script, second, velocity, _ => acceleration),
            new(speed.Field, speed.Script, third, velocity, value => value != 0 && value < minimum ? minimum : value)
        ];
    }

    private (int Field, int Script, int End) ReadExpressionSelector(string methodName)
    {
        Open("EMinigame", methodName);
        Method(Call, "get_Common", "FF9StateSystem");
        ExpectField(Ldfld, "CommonState", "FF9");
        ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
        int field = Number();
        int end = BranchTarget(Bne_un);
        Expect(Ldarg_0);
        Method(Callvirt, "get_sid", "Obj");
        int script = Number();
        RequireTarget(BranchTarget(Bne_un), end);
        if ((uint)field > ushort.MaxValue || (uint)script > byte.MaxValue)
        {
            throw Invalid();
        }
        return (field, script, end);
    }

    private int ReadExpressionAddress(ILOpCode branch, out int target)
    {
        Expect(Ldarg_0);
        Method(Callvirt, "get_ip", "Obj");
        int address = Number();
        target = BranchTarget(branch);
        return address;
    }

    private int ReadExpressionVariable(ILOpCode store)
    {
        Expect(Ldarg_1);
        int variable = Number();
        Method(Callvirt, "getVarManually", "EBin");
        Expect(store);
        return variable;
    }

    private void BeginExpressionWrite(int variable)
    {
        Expect(Ldarg_1);
        RequireTarget(Number(), variable);
    }

    private void EndExpressionWrite()
    {
        Method(Callvirt, "setVarManually", "EBin");
        Expect(Pop);
    }

    private void RequireTarget(int value, int expected)
    {
        if (value != expected)
        {
            throw Invalid();
        }
    }
}
