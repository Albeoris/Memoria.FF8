namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleExplosionMesh LoadBattleQuestionMarks(Ff7Installation installation)
    {
        return ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x8AB020, 4 + 74 * 8 + 16 + 36 * 20 + 24 * 20 + 60 * 24));
    }
}
