using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

internal sealed partial class PartyTableReader
{
    // A controller which copies its current position before the walkmesh pass
    // has no remaining displacement for that pass. Read both controller paths.
    internal IReadOnlyDictionary<(int Field, bool Player), int?> ReadPositionCopies()
    {
        const string controller = "FieldMapActorController";
        Dictionary<(int, bool), int?> copies = [];
        Open(controller, "UpdateMovement");
        Expect(Ldarg_0);
        Method(Call, "get_name");
        Expect(Stloc_0, Ldarg_0, Ldc_r4);
        Take(4);
        ExpectField(Stfld, controller, "cTime");
        Expect(Ldarg_0, Ldc_i4_0);
        ExpectField(Stfld, controller, "isMoving");
        Expect(Ldarg_0);
        ExpectField(Ldfld, controller, "isPlayer");
        int npc = BranchTarget(Brfalse);
        Method(Call, "get_Instance");
        Method(Callvirt, "GetUserControl", "EventEngine");
        ReadConditions(true, BranchTarget(Brtrue));
        if (index >= npc)
        {
            throw Invalid();
        }

        index = npc;
        ReadConditions(false, null);
        Expect(Ldc_i4_0, Stloc_1);
        Open(controller, "CopyLastPos");
        Expect(Ldarg_0, Ldarg_0);
        ExpectField(Ldfld, controller, "curPos");
        ExpectField(Stfld, controller, "lastPos");
        Expect(Ret);
        return copies.AsReadOnly();

        void ReadConditions(bool player, int? copy)
        {
            int move;
            while (true)
            {
                Method(Call, "get_Common", "FF9StateSystem");
                ExpectField(Ldfld, "CommonState", "FF9");
                ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
                int field = Number();
                int? script = null;
                int? next = null;
                if (Next(Bne_un))
                {
                    next = BranchTarget(Bne_un);
                    Expect(Ldarg_0);
                    ExpectField(Ldfld, controller, "originalActor");
                    Method(Callvirt, "get_sid", "Obj");
                    script = Number();
                }
                if ((uint)field > ushort.MaxValue || script is < 0 or > byte.MaxValue || !copies.TryAdd((field, player), script))
                {
                    throw Invalid();
                }
                if (Next(Bne_un))
                {
                    move = BranchTarget(Bne_un);
                    if (index != copy || next != move)
                    {
                        throw Invalid();
                    }
                    break;
                }

                int match = BranchTarget(Beq);
                copy ??= match;
                if (match != copy || next.HasValue && next.Value != index)
                {
                    throw Invalid();
                }
            }

            Expect(Ldarg_0);
            Method(Call, "CopyLastPos", controller);
            if (index != move)
            {
                throw Invalid();
            }
            Expect(Ldarg_0);
            Method(Call, player ? "MovePC" : "MoveNPC", controller);
        }
    }
}
