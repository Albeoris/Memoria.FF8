using System.Numerics;
using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>Scene-specific rain emitter. Upper bounds are exclusive and the source uses positive upward Y.</summary>
public sealed record FieldRainVolume(string Background, Vector3 Minimum, Vector3 Maximum, int InputStrength, int InputSpeed, int Count, int Step);

internal sealed partial class PartyTableReader
{
    internal FieldRainVolume ReadRainVolume()
    {
        const string type = "FieldRainRenderer";
        Open(type, "InitRain");
        index = 0x98;
        string background = Text() ?? throw Invalid();
        Expect(Stloc_1, Ldarg_0, Ldc_i4_0);
        ExpectField(Stfld, type, "isIifaTreeMap");
        Expect(Ldarg_0);
        Method(Call, "get_zero");
        ExpectField(Stfld, type, "posOffset");
        Method(Call, "get_Field");
        Field(Ldfld, "SceneName");
        Expect(Ldloc_1);
        Method(Call, "op_Equality");
        int end = BranchTarget(Brfalse);
        Expect(Ldarg_0, Ldc_i4_1);
        ExpectField(Stfld, type, "isIifaTreeMap");
        Expect(Ldarg_0);
        Vector3 offset = new(FloatValue(), FloatValue(), FloatValue());
        Method(Newobj, ".ctor");
        ExpectField(Stfld, type, "posOffset");
        if (index != end)
        {
            throw Invalid();
        }

        Open(type, "SetRainParam");
        index = 0x7a;
        Expect(Ldarg_0);
        ExpectField(Ldfld, type, "isIifaTreeMap");
        end = BranchTarget(Brfalse);
        Expect(Ldarg_1);
        int inputStrength = Number();
        if (BranchTarget(Bne_un) != end)
        {
            throw Invalid();
        }
        Expect(Ldarg_2);
        int inputSpeed = Number();
        if (BranchTarget(Bne_un) != end)
        {
            throw Invalid();
        }
        Expect(Ldarg_0);
        int count = Number();
        ExpectField(Stfld, type, "strength");
        Expect(Ldarg_0);
        int step = Number();
        ExpectField(Stfld, type, "speed");
        if (index != end || count is <= 0 or > 222 || step is <= 0 or > 65535)
        {
            throw Invalid();
        }

        Open(type, "_GenerateRain");
        index = 0xa6;
        Expect(Ldarg_0);
        ExpectField(Ldfld, type, "isIifaTreeMap");
        end = BranchTarget(Brfalse);
        Vector3 minimum = offset;
        Vector3 maximum = offset;
        for (int i = 0; i < 3; i++)
        {
            Expect(Ldarg_0);
            ExpectField(Ldfld, type, "rainList");
            Expect(Ldloc_2, Ldelem_ref);
            Field(Ldflda, "pos");
            int min = Number();
            int max = Number();
            Method(Call, "Range");
            Expect(Conv_r4, Ldarg_0);
            ExpectField(Ldflda, type, "posOffset");
            EntityHandle member = Token(Ldfld);
            if (max <= min || member.Kind != HandleKind.MemberReference || !metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)member).Name, "xyz"[i].ToString()))
            {
                throw Invalid();
            }
            Expect(Add);
            if (Token(Stfld) != member)
            {
                throw Invalid();
            }
            minimum[i] += min;
            maximum[i] += max;
        }
        if (BranchTarget(Br) <= end || index != end || !float.IsFinite(minimum.LengthSquared() + maximum.LengthSquared()) || minimum.Y <= 0)
        {
            throw Invalid();
        }
        return new FieldRainVolume(background, minimum, maximum, inputStrength, inputSpeed, count, step);
    }
}
