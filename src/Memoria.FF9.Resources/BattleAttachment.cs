using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public readonly record struct BattleAttachment(int Parent, int Child, int Bone, int Offset);

internal sealed partial class PartyTableReader
{
    internal (string Model, int Mesh) ReadWeaponMesh()
    {
        Open("HonoluluBattleMain", "CreateBattleData");
        LocateCall("ModelFactory", "IsUseAsEnemyCharacter");
        Branch(Brfalse);
        Expect(Ldloc_s);
        Take(1);
        string model = Text() ?? throw Invalid();
        Method(Callvirt, "Contains");
        int next = BranchTarget(Brfalse);
        Locate([(byte)Ldstr]);
        string part = Text() ?? throw Invalid();
        Method(Callvirt, "FindChild");
        Expect(Stloc_s);
        byte local = Take(1)[0];
        Expect(Ldloc_s);
        if (Take(1)[0] != local || !part.StartsWith("mesh", StringComparison.Ordinal) || !int.TryParse(part.AsSpan(4), out int mesh) || (uint)mesh >= 32)
        {
            throw Invalid();
        }
        Method(Callvirt, "get_gameObject");
        Expect(Ldc_i4_0);
        Method(Callvirt, "SetActive");
        return index == next ? (model, mesh) : throw Invalid();
    }

    internal IReadOnlyDictionary<string, BattleAttachment> ReadBattleAttachments()
    {
        Open("HonoluluBattleMain", "InitBattleScene");
        do
        {
            LocateField(Ldsfld, "battleSceneName", "HonoluluBattleMain");
        }
        while (!Next(Ldstr));
        string first = Name();
        int match = BranchTarget(Brtrue);
        Field(Ldsfld, "battleSceneName");
        string second = Name();
        int outside = BranchTarget(Brfalse);
        if (match != index)
        {
            throw Invalid();
        }

        (int parent, byte owner) = Unit();
        (int child, byte subject) = Unit();
        Expect(Ldarg_0);
        GameObject(subject);
        GameObject(owner);
        int bone = Number();
        Method(Call, "GeoBattleAttach", "HonoluluBattleMain");
        Local(subject);
        int offset = Number();
        Field(Stfld, "attachOffset");
        if (outside != index || parent == child || (uint)bone > byte.MaxValue)
        {
            throw Invalid();
        }

        BattleAttachment attachment = new(parent, child, bone, offset);
        return new Dictionary<string, BattleAttachment>(StringComparer.OrdinalIgnoreCase)
        {
            [first] = attachment,
            [second] = attachment
        };

        string Name()
        {
            string key = Text() ?? throw Invalid();
            Method(Call, "op_Equality");
            return "EVT_BATTLE_" + key;
        }

        (int Slot, byte Local) Unit()
        {
            Method(Call, "get_Battle");
            Field(Ldfld, "FF9Battle");
            Field(Ldfld, "btl_data");
            int slot = Number();
            Expect(Ldelem_ref, Stloc_s);
            return ((uint)slot < 8 ? slot : throw Invalid(), Take(1)[0]);
        }

        void Local(byte id)
        {
            Expect(Ldloc_s);
            if (Take(1)[0] != id)
            {
                throw Invalid();
            }
        }

        void GameObject(byte id)
        {
            Local(id);
            Field(Ldfld, "gameObject");
        }
    }
}
