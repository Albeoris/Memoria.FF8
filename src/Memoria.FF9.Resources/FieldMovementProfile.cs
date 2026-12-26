using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

internal sealed partial class PartyTableReader
{
    // The final step normally stores the exact X/Z destination. Read only the
    // two guards branching over those stores, never execute the movement method.
    internal IReadOnlyDictionary<int, int?> ReadFullSteps()
    {
        const string controller = "FieldMapActorController";
        Open("EventEngine", "MoveToward_mixed");
        index = 0x933;
        Expect(Ldloc_s);
        byte distance = Take(1)[0];
        Expect(Ldloc_s);
        byte speed = Take(1)[0];
        Expect(Ldloc_s);
        ExpectLocal(speed);
        Expect(Mul);
        int arrival = BranchTarget(Blt);
        Expect(Ldloc_0);
        ExpectField(Ldfld, "Actor", "actf");
        ExpectField(Ldsfld, "EventEngine", "actMove");
        Expect(And);
        int complete = BranchTarget(Brfalse);
        Expect(Ldloc_s);
        Take(1);
        if (BranchTarget(Brfalse) != complete || index != arrival)
        {
            throw Invalid();
        }

        Expect(Ldloc_s);
        ExpectLocal(distance);
        Expect(Ldloc_s);
        ExpectLocal(speed);
        Expect(Ldloc_s);
        ExpectLocal(speed);
        Expect(Mul);
        int skip = BranchTarget(Bge_un);
        int always = Selector();
        if (BranchTarget(Beq) != skip)
        {
            throw Invalid();
        }
        int conditional = Selector();
        int other = BranchTarget(Bne_un);
        Method(Call, "get_Instance");
        ExpectField(Ldfld, "EventEngine", "eBin");
        if (Number() != 0xdc)
        {
            throw Invalid();
        }
        Method(Callvirt, "getVarManually", "EBin");
        int scenario = Number();
        if ((uint)scenario > ushort.MaxValue || always == conditional || BranchTarget(Beq) != skip || index != other)
        {
            throw Invalid();
        }

        Expect(Ldarg_0);
        ExpectField(Ldfld, "EventEngine", "gMode");
        Expect(Ldc_i4_1);
        if (BranchTarget(Bne_un) != skip)
        {
            throw Invalid();
        }
        Expect(Ldloc_s);
        byte actor = Take(1)[0];
        Expect(Ldnull);
        Method(Call, "op_Inequality");
        if (BranchTarget(Brfalse) != skip)
        {
            throw Invalid();
        }
        Coordinate(Ldarg_1, "x");
        Coordinate(Ldarg_3, "z");
        Expect(Ldloc_s);
        ExpectLocal(actor);
        Method(Callvirt, "SyncPosToTransform", controller);
        if (index != skip)
        {
            throw Invalid();
        }
        Expect(Ldc_i4_0, Stloc_s);
        Take(1);
        if (index != complete)
        {
            throw Invalid();
        }
        return new Dictionary<int, int?> { [always] = null, [conditional] = scenario }.AsReadOnly();

        int Selector()
        {
            Method(Call, "get_Common", "FF9StateSystem");
            ExpectField(Ldfld, "CommonState", "FF9");
            ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
            int field = Number();
            return (uint)field <= ushort.MaxValue ? field : throw Invalid();
        }

        void Coordinate(ILOpCode argument, string axis)
        {
            Expect(Ldloc_s);
            ExpectLocal(actor);
            ExpectField(Ldflda, controller, "curPos");
            Expect(argument);
            EntityHandle token = Token(Stfld);
            if (token.Kind != HandleKind.MemberReference || !metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)token).Name, axis))
            {
                throw Invalid();
            }
        }
    }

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
