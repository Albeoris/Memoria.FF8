using System.Buffers.Binary;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed partial class FieldActorDisplay
{
    internal Dictionary<int, int> TurnModels { get; } = [];
    internal (int Field, int Index, int Model) IndexedTurn { get; set; }
    internal (int First, int Last) TurnRange { get; set; }
    internal (int First, int Last, int Model) ModelTurnRange { get; set; }

    /// <summary>Selects turn clips whose final root must meet the actor's idle pose.</summary>
    public bool ShiftOnTurn(int field, int model, ReadOnlySpan<byte> globals)
    {
        if (field == IndexedTurn.Field && model == IndexedTurn.Model)
        {
            return BinaryPrimitives.ReadInt16LittleEndian(globals[Attachment.Address..]) == IndexedTurn.Index;
        }
        return TurnModels.TryGetValue(field, out int selected) && model == selected ||
            field >= TurnRange.First && field <= TurnRange.Last ||
            field >= ModelTurnRange.First && field <= ModelTurnRange.Last && model == ModelTurnRange.Model;
    }
}

internal sealed partial class PartyTableReader
{
    private void ReadTurnShifts(FieldActorDisplay profile)
    {
        Open("EventEngine", "IsCaseShiftWhenTurn");
        index = 0x25;
        Method(Call, "get_Instance");
        Field(Ldfld, "eBin");
        ExpectField(Ldsfld, "EBin", "MAP_INDEX_SVR");
        Method(Callvirt, "getVarManually");
        Expect(Stloc_2);

        int first = LocalField();
        int match = BranchTarget(Beq);
        int second = LocalField();
        if (BranchTarget(Beq) != match)
        {
            throw Invalid();
        }
        int third = LocalField();
        int next = BranchTarget(Bne_un);
        if (index != match)
        {
            throw Invalid();
        }
        int model = Model(next);
        Selected(next);
        profile.TurnModels.Add(first, model);
        profile.TurnModels.Add(second, model);
        profile.TurnModels.Add(third, model);

        int fourth = LocalField();
        next = BranchTarget(Bne_un);
        profile.TurnModels.Add(fourth, Model(next));
        Selected(next);

        int field = LocalField();
        next = BranchTarget(Bne_un);
        Expect(Ldloc_2);
        int mapIndex = Number();
        if (BranchTarget(Bne_un) != next)
        {
            throw Invalid();
        }
        profile.IndexedTurn = (field, mapIndex, Model(next));
        Selected(next);

        // The first interval jumps directly to success. Only the second checks a model.
        int low = LocalField();
        int other = BranchTarget(Blt);
        int high = LocalField();
        int all = BranchTarget(Ble);
        if (index != other || high < low)
        {
            throw Invalid();
        }
        profile.TurnRange = (low, high);
        low = LocalField();
        int end = BranchTarget(Blt);
        high = LocalField();
        if (BranchTarget(Bgt) != end || high < low)
        {
            throw Invalid();
        }
        profile.ModelTurnRange = (low, high, Model(end));
        if (index != all)
        {
            throw Invalid();
        }
        Selected(end);
        Expect(Ldc_i4_0, Ret);

        int LocalField()
        {
            Expect(Ldloc_0);
            return Number();
        }

        int Model(int skip)
        {
            Expect(Ldarg_1);
            Field(Ldfld, "model");
            int id = Number();
            if (BranchTarget(Bne_un) != skip)
            {
                throw Invalid();
            }
            return id;
        }

        void Selected(int skip)
        {
            Expect(Ldc_i4_1, Ret);
            if (index != skip)
            {
                throw Invalid();
            }
        }
    }
}
