namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleExplosionMesh LoadBattleStoneStare(Ff7Installation installation)
    {
        return ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x89CB10, 4 + 42 * 8 + 16 + 80 * 16));
    }
}
