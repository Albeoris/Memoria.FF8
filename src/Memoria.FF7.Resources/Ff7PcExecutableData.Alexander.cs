using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleAlexanderGeometry(Ff7BattleExplosionMesh Surface, Ff7BattleSummonTerrain Terrain, ImmutableArray<Ff7BattleExplosionMesh> Rocks, Ff7BattleExplosionMesh Ray);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleAlexanderGeometry LoadBattleAlexander(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        var surface = ReadSurface(0x87B768, 887, 205, 550);
        var terrain = ReadSummonTerrain(image, surface.Vertices, 0x897CF8, [4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0, 4, 0], interpolateEndpoints: true);
        ImmutableArray<Ff7BattleExplosionMesh> rocks = [ReadSurface(0x8973C8, 12, 20, 0), ReadSurface(0x897580, 12, 20, 0), ReadSurface(0x897738, 12, 20, 0)];
        var ray = ReadExplosionMesh(image.ReadVirtual(0x897D88, 4 + 6 * 8 + 16 + 4 * 20), expectsTextures: false, expectedBlend: 0);
        return new(surface, terrain, rocks, ray);

        Ff7BattleExplosionMesh ReadSurface(uint address, int vertices, int triangles, int quads)
        {
            var mesh = ReadExplosionMesh(image.ReadVirtual(address, 4 + vertices * 8 + 16 + triangles * 16 + quads * 20));
            if (mesh.Vertices.Length != vertices || mesh.Faces.Length != triangles + quads || mesh.Clut != 0)
            {
                throw new InvalidDataException("Invalid Alexander terrain geometry.");
            }
            var faces = mesh.Faces.ToBuilder();
            for (int i = 0; i < faces.Count; i++)
            {
                var face = faces[i];
                faces[i] = face with { A = Corner(face.A), B = Corner(face.B), C = Corner(face.C), D = face.Quad ? Corner(face.D) : default };
            }
            return mesh with { Faces = faces.MoveToImmutable() };
        }

        static Ff7BattleExplosionCorner Corner(Ff7BattleExplosionCorner corner)
        {
            if (corner.U < 64)
            {
                throw new InvalidDataException("Alexander terrain face falls outside the captured page.");
            }
            return corner with { U = (byte)(corner.U - 64) };
        }
    }
}
