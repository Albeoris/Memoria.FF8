using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleShieldNormal(int X, int Y, int Z)
{
    public Vector3 Offset(int distance, int age)
    {
        int step = distance / 12;
        int Component(int word) => (word * distance >> 12) - age * (word * step >> 12);
        return new(Component(X), Component(Y), Component(Z));
    }
}

public sealed record Ff7BattleShieldResources(Ff7BattleExplosionMesh Mesh, ImmutableArray<Ff7BattleShieldNormal> Normals);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleShieldResources LoadBattleShield(Ff7Installation installation)
    {
        Ff7BattleExplosionMesh mesh = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x8A1218, 4 + 66 * 8 + 16 + Ff7BattlePrimaryEffects.ShieldTriangles * 16));
        if (mesh.Vertices.Length != 66 || mesh.Faces.Length != Ff7BattlePrimaryEffects.ShieldTriangles)
        {
            throw new InvalidDataException("Invalid FFVII Shield polygon counts.");
        }
        ImmutableArray<Ff7BattleShieldNormal>.Builder normals = ImmutableArray.CreateBuilder<Ff7BattleShieldNormal>(mesh.Faces.Length);
        for (int i = 0; i < mesh.Faces.Length; i++)
        {
            Ff7BattleExplosionFace face = mesh.Faces[i];
            if (!face.Textured || face.Quad)
            {
                throw new InvalidDataException("FFVII Shield requires textured triangles.");
            }
            Vector3 a = mesh.Vertices[face.A.Index];
            Vector3 b = mesh.Vertices[face.B.Index];
            Vector3 c = mesh.Vertices[face.C.Index];
            Vector3 normal = Vector3.Cross(b - c, a - b) / 4096f;
            int x = (int)normal.X;
            int y = (int)normal.Y;
            int z = (int)normal.Z;
            float length = MathF.Sqrt(x * x + y * y + z * z);
            float scale = length == 0 ? 0 : (i < mesh.Faces.Length / 2 ? -4096f : 4096f) / length;
            normals.Add(new((int)(x * (double)scale), (int)(y * (double)scale), (int)(z * (double)scale)));
        }
        return new(mesh, normals.MoveToImmutable());
    }
}
