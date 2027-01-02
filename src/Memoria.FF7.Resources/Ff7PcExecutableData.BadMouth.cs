namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleExplosionMesh LoadBattleBadMouth(Ff7Installation installation)
    {
        Ff7BattleExplosionMesh mesh = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x8A5338, 4 + 60 * 8 + 16 + 116 * 20), expectsTextures: false);
        if (mesh.Faces.Length != 116 || mesh.Faces.Any(face => face.Quad))
        {
            throw new InvalidDataException("FFVII Bad Mouth requires 116 fragment triangles.");
        }
        return mesh;
    }
}
