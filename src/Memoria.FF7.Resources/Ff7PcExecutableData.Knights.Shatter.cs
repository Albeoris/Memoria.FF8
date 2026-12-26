using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Ff7BattleKnightsFace> LoadKnightsShatter(Ff7Installation installation)
    {
        const int count = 244;
        var faces = Ff7BattleSuperNovaStage.ReadFaces(GetNativeImage(installation).ReadVirtual(0x7F3998, 8 + 180 * 8 + count * 16));
        if (faces.Length != count)
        {
            throw new InvalidDataException("FFVII Knights requires the original shatter face table.");
        }
        var result = ImmutableArray.CreateBuilder<Ff7BattleKnightsFace>(count);
        foreach (var face in faces)
        {
            result.Add(Ff7BattleKnightsFace.Create(face.A, face.B, face.C, face.Center));
        }
        return result.MoveToImmutable();
    }
}
