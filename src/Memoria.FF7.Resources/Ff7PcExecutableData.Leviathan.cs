using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleLeviathanSurface(Ff7BattleExplosionMesh Mesh, ImmutableArray<Vector3> Steps);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleLeviathanSurface LoadBattleLeviathanSurface(Ff7Installation installation)
    {
        Ff7BattleExplosionMesh mesh = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x8F36F0, 4 + 146 * 8 + 16 + 160 * 20));
        if (mesh.Vertices.Length != 146 || mesh.Faces.Length != 160 || mesh.Clut != 0x7888)
        {
            throw new InvalidDataException("Invalid FFVII Leviathan fragment surface.");
        }
        var steps = ImmutableArray.CreateBuilder<Vector3>(mesh.Faces.Length);
        foreach (var face in mesh.Faces)
        {
            Vector3 sum = mesh.Vertices[face.A.Index] + mesh.Vertices[face.B.Index] + mesh.Vertices[face.C.Index];
            int divisor = 6;
            if (face.Quad)
            {
                sum += mesh.Vertices[face.D.Index];
                divisor = 8;
            }
            steps.Add(new((int)sum.X / divisor, (int)sum.Y / divisor, (int)sum.Z / divisor));
        }
        return new(mesh, steps.MoveToImmutable());
    }

    public static ImmutableArray<Vector3> LoadBattleLeviathanWave(Ff7Installation installation, PcPolygonModel model)
    {
        const int count = 1292;
        var shapes = ReadEffectShapes(installation, model, 0x8FC0D0, 480, count, 8);
        var poses = ImmutableArray.CreateBuilder<Vector3>(shapes.Length);
        for (int i = 0; i < shapes.Length; i++)
        {
            Vector3 start = model.Vertices[i % count];
            Vector3 half = (shapes[i] - start) * 0.5f;
            poses.Add(start + new Vector3((short)half.X, (short)half.Y, (short)half.Z));
        }
        return poses.MoveToImmutable();
    }
}
