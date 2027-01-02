using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<short> LoadBattleStardustRayOffsets(Ff7Installation installation)
    {
        ReadOnlySpan<byte> table = GetNativeImage(installation).ReadVirtual(0x82CCA8, 256 * sizeof(int));
        ImmutableArray<short>.Builder result = ImmutableArray.CreateBuilder<short>(256);
        for (int i = 0; i < result.Capacity; i++)
        {
            int value = BinaryPrimitives.ReadInt32LittleEndian(table[(i * sizeof(int))..]) % 200 - 100;
            result.Add((short)(value > 0 ? value + 70 : value - 70));
        }
        return result.MoveToImmutable();
    }
}
