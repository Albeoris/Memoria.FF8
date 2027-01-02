using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Vector3> LoadBattleGreatGospelPoses(Ff7Installation installation, PcPolygonModel model)
    {
        return ReadEffectShapes(installation, model, 0x7F3530, 259, 288, 10);
    }
}
