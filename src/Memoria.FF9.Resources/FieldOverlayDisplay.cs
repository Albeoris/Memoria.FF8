using Memoria.FF9.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

internal sealed record FieldOverlayDisplay(string OpaqueMap, int OpaqueIndex, string ScrollingMap, float ScrollOffsetX)
{
    public FieldBackground Apply(string background, FieldBackground scene)
    {
        if (!string.Equals(background, OpaqueMap, StringComparison.OrdinalIgnoreCase))
        {
            return scene;
        }
        if ((uint)OpaqueIndex >= scene.Overlays.Count)
        {
            throw new InvalidDataException($"Missing material override layer {OpaqueIndex} on {background}.");
        }
        FieldOverlay[] layers = scene.Overlays.ToArray();
        FieldOverlay layer = layers[OpaqueIndex];
        layers[OpaqueIndex] = layer with { Sprites = layer.Sprites.Select(s => s with { Blend = FieldBlend.Normal }).ToArray() };
        return scene with { Overlays = layers };
    }
}

internal sealed partial class PartyTableReader
{
    private FieldOverlayDisplay ReadOverlayDisplay()
    {
        // The individual and combined scene paths must agree on the material
        // assigned in place of the texture-page blend bits.
        (string background, int overlay) = ReadOpaqueLayer("CreateScene", 0x6ad, 10);
        if (ReadOpaqueLayer("CreateSceneCombined", 0x87b, 12) != (background, overlay) ||
            ReadOpaqueLayer("CreateSeparateOverlay", 0x4a2, -1) != (background, overlay) ||
            ReadOpaqueLayer("CreateSeparateSprites", 0x408, -1) != (background, overlay))
        {
            throw Invalid();
        }

        Open("FieldMap", "UpdateOverlay");
        index = 0x1bb;
        Expect(Ldarg_0);
        Field(Ldfld, "mapName");
        string scroll = Text() ?? throw Invalid();
        Method(Call, "op_Equality");
        Expect(Stloc_s);
        byte local = Take(1)[0];
        index = 0x39a;
        Expect(Ldloc_s);
        ExpectLocal(local);
        int next = BranchTarget(Brfalse);
        Expect(Ldloca_s);
        ExpectLocal(18);
        Expect(Dup);
        Token(Ldfld);
        float offset = FloatValue();
        Expect(Add);
        Token(Stfld);
        if (index != next)
        {
            throw Invalid();
        }
        return new FieldOverlayDisplay(background, overlay, scroll, offset);
    }

    private (string, int) ReadOpaqueLayer(string source, int start, int local)
    {
        Open("BGSCENE_DEF", source);
        index = start;
        Expect(Ldarg_1);
        Field(Ldfld, "mapName");
        string background = Text() ?? throw Invalid();
        Method(Call, "op_Equality");
        int next = BranchTarget(Brfalse);
        if (local < 0)
        {
            Expect(Ldarg_3);
        }
        else
        {
            Expect(Ldloc_s);
            ExpectLocal((byte)local);
        }
        int overlay = Number();
        if (BranchTarget(Bne_un) != next || Text() != "abr_none")
        {
            throw Invalid();
        }
        Expect(Stloc_s);
        Take(1);
        if (index != next)
        {
            throw Invalid();
        }
        return (background, overlay);
    }
}
