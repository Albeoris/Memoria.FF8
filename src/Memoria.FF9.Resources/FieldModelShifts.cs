using System.Numerics;
using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed partial class FieldActorDisplay
{
    internal Dictionary<int, Vector3> ModelShifts { get; } = [];
    internal Dictionary<(int Field, int Model), Vector3> FieldShifts { get; } = [];
    internal (int Model, float Low, Vector3 AtLow, float High, Vector3 AtHigh) ReflectedShift { get; set; }

    /// <summary>Local bone directions in the installed player's Y-up coordinates.</summary>
    public Vector3 RootShift(int field, int model, float scaleY)
    {
        if (model == ReflectedShift.Model)
        {
            if (scaleY <= ReflectedShift.Low)
            {
                return ReflectedShift.AtLow;
            }
            if (scaleY >= ReflectedShift.High)
            {
                return ReflectedShift.AtHigh;
            }
        }
        return ModelShifts.TryGetValue(model, out Vector3 offset) ? offset : FieldShifts.GetValueOrDefault((field, model));
    }
}

internal sealed partial class PartyTableReader
{
    private void ReadModelShifts(FieldActorDisplay profile)
    {
        Open("FieldMapActorController", "CheckOffsetPosModel");
        while (index < 0xc9)
        {
            int model = Model();
            int skip = BranchTarget(Bne_un);
            profile.ModelShifts.Add(model, Displacement());
            if (index != skip)
            {
                throw Invalid();
            }
        }
        int prop = Model();
        int other = BranchTarget(Bne_un);
        int scene = FieldMapNumber();
        if (BranchTarget(Bne_un) != other)
        {
            throw Invalid();
        }
        profile.FieldShifts.Add((scene, prop), Displacement() + Displacement());
        if (index != other)
        {
            throw Invalid();
        }

        int reflected = Model();
        int end = BranchTarget(Bne_un);
        index = 0x17f;
        float low = FloatValue();
        int next = BranchTarget(Bgt_un);
        Vector3 negative = Displacement();
        if (BranchTarget(Br) != end || index != next)
        {
            throw Invalid();
        }
        index = 0x1da;
        float high = FloatValue();
        if (BranchTarget(Blt_un) != end || !(low < high))
        {
            throw Invalid();
        }
        Vector3 positive = Displacement();
        if (index != end)
        {
            throw Invalid();
        }
        profile.ReflectedShift = (reflected, low, negative, high, positive);

        int field = FieldMapNumber();
        int skipAll = BranchTarget(Bne_un);
        List<int> models = [];
        int apply = -1;
        while (true)
        {
            models.Add(Model());
            if (Next(Bne_un))
            {
                if (BranchTarget(Bne_un) != skipAll || index != apply)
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
        Vector3 shift = Displacement();
        if (index != skipAll)
        {
            throw Invalid();
        }
        foreach (int model in models)
        {
            profile.FieldShifts.Add((field, model), shift);
        }

        int Model()
        {
            Expect(Ldarg_0);
            Field(Ldfld, "originalActor");
            Field(Ldfld, "model");
            return Number();
        }

        Vector3 Displacement()
        {
            Expect(Ldarg_0);
            Field(Ldfld, "originalActor");
            Field(Ldfld, "go");
            Method(Callvirt, "get_transform");
            if (Text() != "bone000")
            {
                throw Invalid();
            }
            Method(Callvirt, "FindChild");
            EntityHandle token = Token(Call);
            if (token.Kind != HandleKind.MemberReference)
            {
                throw Invalid();
            }
            MemberReference direction = metadata.GetMemberReference((MemberReferenceHandle)token);
            Vector3 axis = metadata.GetString(direction.Name) switch
            {
                "get_forward" => Vector3.UnitZ,
                "get_back" => -Vector3.UnitZ,
                "get_up" => Vector3.UnitY,
                "get_left" => -Vector3.UnitX,
                "get_right" => Vector3.UnitX,
                _ => throw Invalid()
            };
            float units = FloatValue();
            Method(Call, "op_Multiply");
            Method(Callvirt, "Translate");
            return axis * units;
        }
    }
}
