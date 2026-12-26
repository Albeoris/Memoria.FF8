using System.Numerics;
using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>Ground plate offsets in field space, where Y increases downward.</summary>
public readonly record struct FieldShadowDisplay(Vector3 Offset, bool AtActorOrigin, bool ScaleWithActor);

internal sealed partial class PartyTableReader
{
    private void ReadShadowRules(FieldActorDisplay profile)
    {
        Open("FieldMapActor", ".ctor");
        index = 0x1d;
        Expect(Ldarg_0);
        profile.ShadowHeight = FloatValue();
        ExpectField(Stfld, "FieldMapActor", "shadowHeightOffset");

        Open("FieldMapActor", "HonoLateUpdate");
        index = 0x3b8;
        int finish = -1;
        while (index != finish)
        {
            int field = FieldMapNumber();
            int skip = BranchTarget(Bne_un);
            List<int> actors = [];
            int apply = -1;
            while (true)
            {
                actors.Add(ActorId());
                if (Next(Bne_un))
                {
                    if (BranchTarget(Bne_un) != skip || apply >= 0 && apply != index)
                    {
                        throw Invalid();
                    }
                    break;
                }
                int target = BranchTarget(Beq);
                if (apply >= 0 && target != apply)
                {
                    throw Invalid();
                }
                apply = target;
            }

            Expect(Ldloca_s);
            ExpectLocal(19);
            Vector3 offset = new(FloatValue(), -FloatValue(), FloatValue());
            Method(Call, ".ctor");
            foreach (int id in actors)
            {
                profile.ShadowOffsets.Add((field, id), offset);
            }
            if (Next(Br))
            {
                int target = BranchTarget(Br);
                if (target <= index || finish >= 0 && finish != target)
                {
                    throw Invalid();
                }
                finish = target;
            }
            if (index != skip || finish < skip)
            {
                throw Invalid();
            }
        }

        Expect(Ldarg_0);
        Method(Call, "GetShadowCurrentPos", "FieldMapActor");
        Expect(Stloc_s);
        ExpectLocal(20);
        int first = FieldMapNumber();
        int other = BranchTarget(Bne_un);
        profile.ShadowAtOrigin.Add((first, ActorId()));
        int origin = BranchTarget(Beq);
        if (index != other)
        {
            throw Invalid();
        }
        int second = FieldMapNumber();
        int end = BranchTarget(Bne_un);
        profile.ShadowAtOrigin.Add((second, ActorId()));
        if (BranchTarget(Bne_un) != end || index != origin)
        {
            throw Invalid();
        }
        Expect(Ldarg_0);
        Method(Call, "get_transform");
        Method(Callvirt, "get_position");
        Expect(Stloc_s);
        ExpectLocal(20);
        Expect(Ldloca_s);
        ExpectLocal(20);
        if (FloatValue() != 0)
        {
            throw Invalid();
        }
        Axis(Stfld, "y");
        if (index != end)
        {
            throw Invalid();
        }

        Open("EventEngine", "SetRenderer");
        index = 0x435;
        int map = FieldMapNumber();
        int normal = BranchTarget(Bne_un);
        Expect(Ldloc_s);
        ExpectLocal(41);
        Method(Callvirt, "get_uid");
        int actor = Number();
        if (BranchTarget(Bne_un) != normal)
        {
            throw Invalid();
        }
        index = 0x475;
        Expect(Ldloc_s);
        ExpectLocal(41);
        Field(Ldfld, "fieldMapActor");
        Method(Callvirt, "get_transform");
        Method(Callvirt, "get_localScale");
        Expect(Stloc_s);
        ExpectLocal(53);
        Expect(Ldloca_s);
        ExpectLocal(53);
        Axis(Ldfld, "z");
        Method(Call, "op_Multiply");
        Method(Callvirt, "set_localScale");
        if (BranchTarget(Br) <= normal || index != normal)
        {
            throw Invalid();
        }
        profile.ScaledShadow = (map, actor);

        int ActorId()
        {
            Expect(Ldarg_0);
            Field(Ldfld, "actor");
            Method(Callvirt, "get_uid");
            return Number();
        }

        void Axis(ILOpCode op, string axis)
        {
            EntityHandle member = Token(op);
            if (member.Kind != HandleKind.MemberReference || !metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)member).Name, axis))
            {
                throw Invalid();
            }
        }
    }
}
