using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleVertexAnimation LoadBattleHyperJumpAnimation(Ff7Installation installation, PcPolygonModel mesh, int resource)
    {
        uint address = resource switch
        {
            5 => 0x807C90,
            6 => 0x8083B0,
            _ => throw new ArgumentOutOfRangeException(nameof(resource))
        };
        return ReadSequentialVertexAnimation(GetNativeImage(installation), mesh, address, 2, 114);
    }

    public static Ff7BattleExplosionMesh LoadBattleHyperJumpBurst(Ff7Installation installation)
    {
        Ff7BattleExplosionMesh mesh = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x806E68, 4 + 98 * 8 + 16 + 176 * 16));
        if (mesh.Faces.Length != 176 || mesh.Faces.Any(face => face.Quad || !face.Textured || face.A.Red != 128))
        {
            throw new InvalidDataException("FFVII Hyper Jump requires 176 textured fragment triangles of neutral brightness.");
        }
        return mesh;
    }
}
