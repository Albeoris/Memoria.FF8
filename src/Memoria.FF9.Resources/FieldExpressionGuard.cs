using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>The player's expression dispatcher can suppress a single literal store at a specific script address.</summary>
public sealed record FieldExpressionGuard(int Field, int Script, int OperandOffset, int Length)
{
    public IReadOnlyList<FieldExpressionUpdate> Updates { get; init; } = [];
}

public sealed record FieldExpressionUpdate(int Field, int Script, int OperandOffset, int Variable, Func<int, int> Apply);

internal sealed partial class PartyTableReader
{
    internal FieldExpressionGuard ReadFieldExpressionGuard()
    {
        Open("EBin", "expr");
        int entry = ExpressionGuardEntry();
        index = entry;
        Method(Call, "get_Common", "FF9StateSystem");
        ExpectField(Ldfld, "CommonState", "FF9");
        ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
        int field = Number();
        int fallback = BranchTarget(Bne_un);

        ExpectField(Ldsfld, "EBin", "s1");
        Method(Callvirt, "get_sid", "Obj");
        int script = Number();
        if (BranchTarget(Bne_un) != fallback)
        {
            throw Invalid();
        }

        ExpectField(Ldsfld, "EBin", "s1");
        Method(Callvirt, "get_ip", "Obj");
        int operandOffset = Number();
        if (BranchTarget(Bne_un) != fallback)
        {
            throw Invalid();
        }

        // Accept only a fixed IP advance followed by a zero return. All three
        // comparisons must rejoin the regular expression decoder at the same IL instruction.
        ExpectField(Ldsfld, "EBin", "s1");
        Expect(Dup);
        Method(Callvirt, "get_ip", "Obj");
        int length = Number();
        Expect(Add);
        Method(Callvirt, "set_ip", "Obj");
        Expect(Ldc_i4_0, Ret);
        if (index != fallback || (uint)field > ushort.MaxValue || (uint)script > byte.MaxValue || operandOffset is <= 0 or > ushort.MaxValue || length != 7)
        {
            throw Invalid();
        }
        ExpectField(Ldsfld, "EBin", "s1");
        Expect(Ldarg_0);
        Method(Call, "ChanbaraBonusPoints", "EMinigame");
        ExpectField(Ldsfld, "EBin", "s1");
        Expect(Ldarg_0);
        Method(Call, "SetViviSpeed", "EMinigame");
        return new FieldExpressionGuard(field, script, operandOffset, length) { Updates = ReadMinigameUpdates() };
    }

    private int ExpressionGuardEntry()
    {
        // Read instruction boundaries up to the join following the optional settings block.
        // Never scan a token or a literal for bytes resembling a guard.
        while (index < code.Length && !Next(Br))
        {
            ILOpCode opcode = (ILOpCode)Take(1)[0];
            switch (opcode)
            {
                case Ldarg_0 or Ldc_i4_0 or Ldc_i4_1 or Stloc_0:
                    break;
                case Ldfld or Stfld or Ldsfld or Stsfld or Callvirt:
                    Take(4);
                    break;
                default:
                    throw Invalid();
            }
        }
        int loopCondition = BranchTarget(Br);
        int loop = index;
        ExpectField(Ldsfld, "EBin", "s1");
        Method(Callvirt, "getByteIP", "Obj");
        Expect(Conv_i1, Stloc_1);
        while (Next(Ldsfld))
        {
            ExpectField(Ldsfld, "EBin", "s1");
            Method(Callvirt, "get_sid", "Obj");
            Number();
            int target = BranchTarget(Bne_un);
            if (target != index)
            {
                ExpectField(Ldsfld, "EBin", "s1");
                Method(Callvirt, "get_ip", "Obj");
                Number();
                if (BranchTarget(Bne_un) != target || !Next(Br) || target != index + 5)
                {
                    throw Invalid();
                }
                break;
            }
        }
        int guard = BranchTarget(Br);
        Method(Call, "get_Settings", "FF9StateSystem");
        Method(Callvirt, "get_IsFastTrophyMode", "SettingsState");
        if (BranchTarget(Brfalse) != guard || guard < index || guard >= loopCondition)
        {
            throw Invalid();
        }
        index = loopCondition;
        Expect(Ldarg_0);
        ExpectField(Ldfld, "EBin", "exprLoop");
        if (BranchTarget(Brtrue) != loop)
        {
            throw Invalid();
        }
        return guard;
    }

    private int BranchTarget(ILOpCode opcode)
    {
        Expect(opcode);
        int delta = Word();
        if (delta < -index || delta >= code.Length - index)
        {
            throw Invalid();
        }
        return index + delta;
    }

    private void ExpectField(ILOpCode opcode, string owner, string name)
    {
        EntityHandle token = Token(opcode);
        if (token.Kind != HandleKind.FieldDefinition)
        {
            throw Invalid();
        }
        FieldDefinition field = metadata.GetFieldDefinition((FieldDefinitionHandle)token);
        if (!metadata.StringComparer.Equals(field.Name, name) || !metadata.StringComparer.Equals(metadata.GetTypeDefinition(field.GetDeclaringType()).Name, owner))
        {
            throw Invalid();
        }
    }
}
