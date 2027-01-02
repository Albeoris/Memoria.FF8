using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Vector3> LoadBattleSuperNovaSun(Ff7Installation installation, PcPolygonModel model)
    {
        return ReadEffectShapes(installation, model, 0x7D7790, 624, 640, 8);
    }
}
