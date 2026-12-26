using System.Collections.Immutable;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleFrozenShell(Ff7BattleExplosionMesh Mesh, ImmutableArray<int> FallRanks);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleFrozenShell LoadBattleFrozenShell(Ff7Installation installation, bool avalanche)
    {
        int count = avalanche ? 36 : 80;
        int vertices = avalanche ? 20 : 42;
        Ff7BattleExplosionMesh mesh = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(avalanche ? 0x89EF58u : 0x8A04F0u, 4 + vertices * 8 + 16 + count * 16));
        if (mesh.Faces.Length != count || mesh.Faces.Any(face => face.Quad || !face.Textured))
        {
            throw new InvalidDataException("Invalid FFVII frozen shell face bank.");
        }
        int[] ranks = new int[count];
        int rank = 0;
        foreach (int i in Enumerable.Range(0, count).OrderByDescending(index => mesh.Vertices[mesh.Faces[index].A.Index].Y))
        {
            ranks[i] = rank++;
        }
        return new(mesh, ImmutableArray.Create(ranks));
    }
}
