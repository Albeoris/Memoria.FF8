using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleSummonTerrain LoadBattleRamuhRock(Ff7Installation installation)
    {
        var image = GetNativeImage(installation);
        ReadOnlySpan<byte> rows = image.ReadVirtual(0x8C4970, 16);
        Span<short> times = stackalloc short[8];
        for (int i = 0; i < times.Length; i++)
        {
            times[i] = BinaryPrimitives.ReadInt16LittleEndian(rows[(i * 2)..]);
        }
        ReadOnlySpan<short> expected = [15, 5, 0, 0, 15, 5, 15, 119];
        if (!times.SequenceEqual(expected))
        {
            throw new InvalidDataException("Invalid FFVII Ramuh terrain timing.");
        }
        return ReadSummonTerrain(image, ReadEffectPositions(image.ReadVirtual(0x8C1F8C, 136 * 8)), 0x8C4960, times);
    }

    public static Ff7BattleExplosionMesh LoadBattleRamuhSurface(Ff7Installation installation)
    {
        var surface = ReadExplosionMesh(GetNativeImage(installation).ReadVirtual(0x8C1F88, 5412), alternateClut: 0x7888);
        if (surface.Vertices.Length != 136 || surface.Faces.Length != 264 || surface.Clut != 0x7988)
        {
            throw new InvalidDataException("Invalid FFVII Ramuh rock mesh.");
        }
        return surface;
    }

    public static IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> LoadBattleRamuhBolt(Ff7Installation installation, int resource)
    {
        (uint address, int size) = resource switch
        {
            0 => (0x8C0620u, 184),
            6 => (0x8C06D8u, 104),
            8 => (0x8C0740u, 104),
            11 => (0x8C07A8u, 692),
            _ => throw new InvalidDataException("Unknown FFVII Ramuh lightning sheet.")
        };
        return BattleBillboard.Read(GetNativeImage(installation).ReadVirtual(address, size));
    }
}
