using System.Numerics;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed partial class FieldActorDisplay
{
    internal HashSet<int> LinkedMotionFields { get; } = [];
    internal HashSet<(int Field, int Script)> RiderScripts { get; } = [];
    internal Vector3 RiderHeight { get; set; }

    public bool RefreshLinkedClip(int field) => LinkedMotionFields.Contains(field);
    public Vector3? RiderOffset(int field, int script) => RiderScripts.Contains((field, script)) ? RiderHeight : null;
}

internal sealed partial class PartyTableReader
{
    private void ReadRiderRules(FieldActorDisplay profile)
    {
        Open("EventEngine", "ProcessAnime");
        index = 0x116;
        while (true)
        {
            int field = FieldMapNumber();
            if (!profile.LinkedMotionFields.Add(field))
            {
                throw Invalid();
            }
            if (!Next(Beq))
            {
                Expect(Ceq, Br_s);
                if (Take(1)[0] != 1 || index != 0x1ab)
                {
                    throw Invalid();
                }
                Expect(Ldc_i4_1);
                break;
            }
            if (BranchTarget(Beq) != 0x1ab)
            {
                throw Invalid();
            }
        }
        index = 0x27e;
        profile.RiderScripts.UnionWith(Scripts(0x33c, 0x364, false));
        Expect(Ldarg_1, Dup);
        Field(Ldfld, "animFrame");
        Expect(Ldc_i4_1, Add, Conv_u1);
        Field(Stfld, "animFrame");
        Expect(Ldarg_1, Dup);
        Field(Ldfld, "animFrame");
        Expect(Ldarg_1);
        Field(Ldfld, "frameN");
        Expect(Rem, Conv_u1);
        Field(Stfld, "animFrame");

        Open("FieldMapActorController", "LateUpdate");
        index = 0xff;
        if (!profile.RiderScripts.SetEquals(Scripts(0x1d6, 0x1dc, true)))
        {
            throw Invalid();
        }
        Expect(Ldarg_0);
        Method(Call, "PretendChocoboOffset");

        Open("FieldMapActorController", "PretendChocoboOffset");
        index = 0x38;
        Root();
        index = 0x53;
        Root();
        Expect(Stloc_1, Ldloc_1, Ldloc_0);
        Method(Callvirt, "get_position");
        profile.RiderHeight = new Vector3(FloatValue(), -FloatValue(), FloatValue());
        Method(Newobj, ".ctor");
        Method(Call, "op_Addition");
        Method(Callvirt, "set_position");

        HashSet<(int Field, int Script)> Scripts(int selected, int other, bool controller)
        {
            HashSet<(int Field, int Script)> scripts = [];
            while (index < selected)
            {
                int field = FieldMapNumber();
                int next = BranchTarget(Bne_un);
                if (controller)
                {
                    Expect(Ldarg_0);
                    Field(Ldfld, "originalActor");
                }
                else
                {
                    Expect(Ldarg_1);
                }
                Method(Callvirt, "get_sid");
                int script = Number();
                if (!profile.LinkedMotionFields.Contains(field) || !scripts.Add((field, script)))
                {
                    throw Invalid();
                }
                if (next == other)
                {
                    if (BranchTarget(Bne_un) != other || index != selected)
                    {
                        throw Invalid();
                    }
                }
                else if (BranchTarget(Beq) != selected || index != next)
                {
                    throw Invalid();
                }
            }
            return scripts;
        }

        void Root()
        {
            if (Text() != "bone000")
            {
                throw Invalid();
            }
            Method(Callvirt, "FindChild");
        }
    }
}
