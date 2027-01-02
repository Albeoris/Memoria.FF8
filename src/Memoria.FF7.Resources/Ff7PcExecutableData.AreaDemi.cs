namespace Memoria.FF7.Resources;

public sealed record Ff7BattleAreaDemiResources(Ff7BattleExplosionMesh Sphere, Ff7BattleExplosionMesh Wave);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleAreaDemiResources LoadBattleAreaDemi(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        Ff7BattleExplosionMesh sphere = ReadExplosionMesh(image.ReadVirtual(0x8F20A0, 4 + 49 * 8 + 16 + 24 * 20 + 24 * 24), expectsTextures: false);
        Ff7BattleExplosionMesh wave = ReadExplosionMesh(image.ReadVirtual(0x8F2660, 4 + 48 * 8 + 16 + 48 * 24), expectsTextures: false);
        if (sphere.Vertices.Length != 49 || wave.Vertices.Length != 48 || sphere.Faces.Length != 48 || wave.Faces.Length != 48)
        {
            throw new InvalidDataException("Invalid FFVII area Demi3 polygon counts.");
        }
        return new(sphere, wave);
    }
}
