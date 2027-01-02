using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleVertexAnimation LoadBattleDragonDiveAnimation(Ff7Installation installation, PcPolygonModel mesh)
    {
        return ReadSequentialVertexAnimation(GetNativeImage(installation), mesh, 0x806648, 2, 122);
    }
}
