using Memoria.FF9.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>Local Z selection on the independently transformed sprites in a combined scene.</summary>
internal sealed record FieldTileDepth(int Field, int MaximumCombinedRange, IReadOnlySet<int> Indices, int Depth)
{
    internal FieldBackground Apply(FieldBackground scene)
    {
        FieldOverlay[] layers = scene.Overlays.ToArray();
        for (int i = 0; i < layers.Length; i++)
        {
            FieldOverlay layer = layers[i];
            if (layer.Sprites.Count == 0)
            {
                continue;
            }

            FieldSprite[]? sprites = null;
            foreach (int index in Indices)
            {
                if ((uint)index < layer.Sprites.Count && layer.Sprites[index].Depth != Depth)
                {
                    sprites ??= layer.Sprites.ToArray();
                    sprites[index] = sprites[index] with { Depth = Depth };
                }
            }
            if (sprites == null)
            {
                continue;
            }

            // Looping, offset-scrolling and wide depth ranges begin with separate meshes.
            // A script can split another layer in place without reloading the scene.
            bool separate = (layer.Flags & (4 | 128)) != 0 || layer.Sprites.Max(s => s.Depth) - layer.Sprites.Min(s => s.Depth) > MaximumCombinedRange;
            layers[i] = separate ? layer with { Sprites = sprites } : layer with { SeparateSprites = sprites };
        }
        return scene with { Overlays = layers };
    }
}

internal sealed partial class PartyTableReader
{
    private FieldTileDepth ReadTileDepth()
    {
        Open("BGSCENE_DEF", "CreateSeparateOverlay");
        index = 0xac;
        int field = FieldMapNumber();
        int skip = BranchTarget(Bne_un);
        Expect(Ldloc_s);
        ExpectLocal(8);
        Expect(Stloc_s);
        byte local = Take(1)[0];
        Expect(Ldloc_s);
        ExpectLocal(local);
        int start = Number();
        Expect(Sub, Switch);
        int count = Word();
        if (start < 0 || count <= 0 || count > (code.Length - index) / 4)
        {
            throw Invalid();
        }

        HashSet<int> indices = [];
        int basis = index + count * 4;
        int apply = -1;
        for (int i = 0; i < count; i++)
        {
            int target = checked(basis + Word());
            if (i != 0 && target != apply)
            {
                throw Invalid();
            }
            apply = target;
            indices.Add(checked(start + i));
        }
        while (Next(Ldloc_s))
        {
            Expect(Ldloc_s);
            ExpectLocal(local);
            int item = Number();
            if (item < 0 || !indices.Add(item) || BranchTarget(Beq) != apply)
            {
                throw Invalid();
            }
        }
        int forward = BranchTarget(Br);
        if (forward != index || BranchTarget(Br) != skip || index != apply)
        {
            throw Invalid();
        }
        int depth = Number();
        Expect(Stloc_s);
        ExpectLocal(10);
        if (BranchTarget(Br) != skip || index != skip || (uint)depth > 4095)
        {
            throw Invalid();
        }

        Open("BGSCENE_DEF", "LoadEBG");
        index = 0x1f1;
        bool combined = false;
        while (index < 0x2d5)
        {
            Expect(Ldloc_s);
            ExpectLocal(7);
            combined |= Number() == field;
            Method(Callvirt, "Add");
        }
        if (!combined || index != 0x2d5)
        {
            throw Invalid();
        }
        Open("FieldMap", "GetCurrentCombineMeshData");
        Expect(Ldnull, Ret);
        Open("FieldMap", "IsCurrentFieldMapHasCombineMeshProblem");
        Expect(Ldc_i4_0, Ret);
        Open("BGSCENE_DEF", "CreateSceneCombined");
        index = 0x34c;
        int range = Number();
        Expect(Stloc_s);
        ExpectLocal(18);
        if ((uint)range > 4095)
        {
            throw Invalid();
        }
        return new FieldTileDepth(field, range, indices, depth);
    }
}
