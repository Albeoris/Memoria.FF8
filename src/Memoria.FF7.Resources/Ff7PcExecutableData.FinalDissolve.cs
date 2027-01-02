using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Ff7BattleExplosionMesh?> LoadBattleFinalDissolve(Ff7Installation installation)
    {
        var parts = ReadBattleEffectBody(File.ReadAllBytes(installation.ResolveDataFile("battle/enemy331.dat")));
        if (parts.Sum(part => part?.Faces.Length ?? 0) != Ff7BattleFinalDissolveBody.FaceCount)
        {
            throw new InvalidDataException("FFVII final dissolve requires the complete body geometry.");
        }
        return parts;
    }

    private static IReadOnlyList<short> ReadFinalDissolveFlashes(Ff7PcExecutableImage image)
    {
        IReadOnlyList<short> times = ReadSummonCamera(image, 0x7E2D80, 34);
        if (times[^1] != -1)
        {
            throw new InvalidDataException("FFVII final dissolve pulse list has no terminator.");
        }
        for (int i = 0; i < times.Count - 1; i++)
        {
            if (times[i] < 0 || i > 0 && times[i] <= times[i - 1])
            {
                throw new InvalidDataException("FFVII final dissolve pulse times must increase.");
            }
        }
        return times;
    }
}
