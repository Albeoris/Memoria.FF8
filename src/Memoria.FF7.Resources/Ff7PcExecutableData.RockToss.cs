namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleExplosionMesh LoadBattleRockToss(Ff7Installation installation)
    {
        Ff7BattleExplosionMesh mesh = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x7E2F10, 4 + 12 * 8 + 16 + 20 * 16));
        if (mesh.Faces.Length != 20 || mesh.Faces.Any(face => face.Quad || !face.Textured))
        {
            throw new InvalidDataException("FFVII Rock Toss requires 20 textured triangles.");
        }
        return mesh;
    }
}
