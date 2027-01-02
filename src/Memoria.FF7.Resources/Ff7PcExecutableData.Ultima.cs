using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Vector3> LoadBattleUltimaSteps(Ff7Installation installation)
    {
        ReadOnlySpan<byte> table = GetNativeImage(installation).ReadVirtual(0x8ADBE8, 24 * 6);
        ImmutableArray<Vector3>.Builder steps = ImmutableArray.CreateBuilder<Vector3>(24);
        for (int i = 0; i < 24; i++)
        {
            short x = BinaryPrimitives.ReadInt16LittleEndian(table[(2 * i)..]);
            short y = BinaryPrimitives.ReadInt16LittleEndian(table[(48 + 2 * i)..]);
            short z = BinaryPrimitives.ReadInt16LittleEndian(table[(96 + 2 * i)..]);
            steps.Add(new((short)(2 * x), (short)(2 * y), (short)(4 * z)));
        }
        return steps.MoveToImmutable();
    }
}
