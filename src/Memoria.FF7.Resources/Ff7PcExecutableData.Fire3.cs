namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleExplosionMesh LoadBattleFire3Explosion(Ff7Installation installation)
    {
        return ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x8A9070, 0x13DC));
    }
}
