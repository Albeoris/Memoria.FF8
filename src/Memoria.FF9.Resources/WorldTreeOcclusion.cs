using System.Numerics;
using Memoria.FF9.Formats;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>Object layers hidden when a vehicle camera passes inside the Iifa Tree.</summary>
public sealed record WorldTreeOcclusion(Vector3 Center, float Radius, int FirstFrame, IReadOnlySet<int> Blocks)
{
    public bool Contains(Vector3 eye, int frame)
    {
        if (frame < FirstFrame)
        {
            return false;
        }
        Vector2 position = WorldGrid.Wrap(eye.X, eye.Z);
        return Vector3.Distance(new Vector3(position.X, eye.Y, position.Y), Center) < Radius;
    }
}

internal sealed partial class PartyTableReader
{
    internal WorldTreeOcclusion TreeOcclusion(Vector3 core)
    {
        Open("WMWorld", "OnUpdate20FPS");
        index = 0x151;
        ExpectField(Ldsfld, "ff9", "w_effectLastPos");
        Vector3 offset = new(FloatValue(), FloatValue(), FloatValue());
        Method(Newobj, ".ctor");
        Method(Call, "op_Addition");
        Expect(Stloc_2);
        ExpectField(Ldsfld, "ff9", "w_movePlanePtr");
        Expect(Ldnull);
        Method(Call, "op_Inequality");
        int finish = BranchTarget(Brfalse);
        ExpectField(Ldsfld, "ff9", "w_frameCounter");
        int first = Number();
        if (first < 0 || BranchTarget(Blt) != finish)
        {
            throw Invalid();
        }
        Expect(Ldarg_0);
        ExpectField(Ldsfld, "ff9", "w_frameCameraPtr");
        Method(Callvirt, "get_transform");
        Method(Callvirt, "get_position");
        Method(Call, "GetAbsolutePositionOf");
        Expect(Stloc_3, Ldloc_3, Ldloc_2);
        Method(Call, "Distance");
        Expect(Stloc_s);
        byte distance = Take(1)[0];
        Expect(Ldloc_s);
        ExpectLocal(distance);
        float radius = FloatValue();
        int outside = BranchTarget(Bge_un);
        if (radius <= 0 || outside <= index || finish <= outside)
        {
            throw Invalid();
        }

        index = 0x1cf;
        Expect(Ldarg_0);
        int count = Number();
        Token(Newarr);
        Field(Stfld, "treeMeshRenderers");
        if (count <= 0 || count > WorldGrid.Rows * WorldGrid.Columns)
        {
            throw Invalid();
        }

        HashSet<int> blocks = [];
        for (int i = 0; i < count; i++)
        {
            Expect(Ldarg_0);
            Field(Ldfld, "treeMeshRenderers");
            if (Number() != i)
            {
                throw Invalid();
            }
            Expect(Ldelem_ref, Ldnull);
            Method(Call, "op_Equality");
            int skip = BranchTarget(Brfalse);
            Expect(Ldarg_0);
            Method(Call, "get_InitialBlocks");
            int x = Number();
            int y = Number();
            if ((uint)x >= WorldGrid.Columns || (uint)y >= WorldGrid.Rows || !blocks.Add(y * WorldGrid.Columns + x))
            {
                throw Invalid();
            }
            Method(Call, "Get");
            Expect(Stloc_s);
            byte block = Take(1)[0];
            Expect(Ldloc_s);
            ExpectLocal(block);
            Method(Callvirt, "get_transform");
            Method(Callvirt, "get_childCount");
            if (BranchTarget(Brfalse) != skip)
            {
                throw Invalid();
            }
            Expect(Ldloc_s);
            ExpectLocal(block);
            Method(Callvirt, "get_transform");
            if (Text() != "Object")
            {
                throw Invalid();
            }
            Method(Callvirt, "FindChild");
            index = skip;
        }
        Expect(Ldc_i4_0, Stloc_s);
        byte item = Take(1)[0];
        Branch(Br);
        Expect(Ldarg_0);
        Field(Ldfld, "treeMeshRenderers");
        Expect(Ldloc_s);
        ExpectLocal(item);
        Expect(Ldelem_ref, Ldc_i4_0);
        Method(Callvirt, "set_enabled");
        if (index >= outside)
        {
            throw Invalid();
        }
        return new WorldTreeOcclusion(core + offset, radius, first, blocks);
    }
}
