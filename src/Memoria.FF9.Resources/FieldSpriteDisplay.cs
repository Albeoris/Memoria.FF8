using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public readonly record struct FieldSpriteProjection(float PositionScale, float AngleDivisor);

internal sealed record FieldSpriteDisplay(
    int ProjectedField,
    FieldSpriteProjection Projection,
    int HiddenField,
    IReadOnlySet<int> HiddenReferences,
    IReadOnlySet<int> ResetFields,
    IReadOnlySet<int> ResetReferences);

public sealed partial record FieldResources
{
    public FieldSpriteProjection? SpriteProjection => Visuals?.Sprites is { } display && Id == display.ProjectedField ? display.Projection : null;
    public bool RequiresSpritePositionTarget => Visuals?.Sprites.ResetFields.Contains(Id) == true;

    public bool SuppressesSprite(int reference)
    {
        return Visuals?.Sprites is { } display && Id == display.HiddenField && display.HiddenReferences.Contains(reference);
    }

    public bool ResetsSpriteTransform(int reference)
    {
        return Visuals?.Sprites is { } display && display.ResetFields.Contains(Id) && display.ResetReferences.Contains(reference);
    }
}

internal sealed partial class PartyTableReader
{
    internal FieldSpriteDisplay ReadSpriteDisplay()
    {
        Open("FieldSPS", "_GenerateSPSMesh");
        index = 0x3f;
        int projected = FieldSelector();
        int skip = BranchTarget(Bne_un);
        Expect(Ldc_i4_1, Stloc_0);
        if (index != skip)
        {
            throw Invalid();
        }
        Expect(Ldloc_0);
        int billboard = BranchTarget(Brfalse);
        if (FieldSelector() != projected || BranchTarget(Bne_un) >= billboard)
        {
            throw Invalid();
        }
        Expect(Ldarg_0);
        ExpectField(Ldfld, "FieldSPS", "pos");
        float scale = FloatValue();
        Method(Call, "op_Multiply");
        float angle = 0;
        foreach (string axis in new[] { "x", "y", "z" })
        {
            Expect(Ldarg_0);
            ExpectField(Ldflda, "FieldSPS", "rot");
            EntityHandle member = Token(Ldfld);
            if (member.Kind != HandleKind.MemberReference || !metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)member).Name, axis))
            {
                throw Invalid();
            }
            if (axis != "z")
            {
                Expect(Neg);
            }
            float divisor = FloatValue();
            if (divisor <= 0 || angle != 0 && angle != divisor)
            {
                throw Invalid();
            }
            angle = divisor;
            Expect(Div);
        }
        Method(Call, "Euler");
        if (scale <= 0)
        {
            throw Invalid();
        }

        Open("FieldSPSSystem", "FF9FieldSPSSetObjParm");
        index = 0x74;
        int hidden = FieldSelector();
        int end = BranchTarget(Bne_un);
        HashSet<int> hiddenReferences = SpriteReferences(end);
        Expect(Ldloc_0, Ldnull);
        ExpectField(Stfld, "FieldSPS", "spsBin");
        if (index != end)
        {
            throw Invalid();
        }
        BranchTarget(Br);
        (HashSet<int> reset, int clear) = VisualFields();
        HashSet<int> resetReferences = SpriteReferences(clear);
        Expect(Ldloc_0);
        Method(Call, "get_zero");
        ExpectField(Stfld, "FieldSPS", "pos");
        Expect(Ldloc_0);
        if (Number() != 4096)
        {
            throw Invalid();
        }
        ExpectField(Stfld, "FieldSPS", "scale");
        foreach (string property in new[] { "rot", "rotArg" })
        {
            Expect(Ldloc_0);
            Method(Call, "get_zero");
            ExpectField(Stfld, "FieldSPS", property);
        }
        if (index != clear)
        {
            throw Invalid();
        }
        index = 0x250;
        (HashSet<int> needsTarget, _) = VisualFields();
        Expect(Ldloc_0);
        ExpectField(Ldfld, "FieldSPS", "spsBin");
        if (!reset.SetEquals(needsTarget) || !Next(Brfalse))
        {
            throw Invalid();
        }
        return new FieldSpriteDisplay(projected, new FieldSpriteProjection(scale, angle), hidden, hiddenReferences, reset, resetReferences);

        int FieldSelector()
        {
            Method(Call, "get_Common", "FF9StateSystem");
            ExpectField(Ldfld, "CommonState", "FF9");
            ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
            return Number();
        }

        HashSet<int> SpriteReferences(int skip)
        {
            HashSet<int> references = [];
            int target = -1;
            while (true)
            {
                Expect(Ldloc_0);
                ExpectField(Ldfld, "FieldSPS", "refNo");
                if (!references.Add(Number()))
                {
                    throw Invalid();
                }
                if (Next(Bne_un))
                {
                    if (BranchTarget(Bne_un) != skip || index != target)
                    {
                        throw Invalid();
                    }
                    return references;
                }
                int matched = BranchTarget(Beq);
                if (target >= 0 && target != matched)
                {
                    throw Invalid();
                }
                target = matched;
            }
        }
    }
}
