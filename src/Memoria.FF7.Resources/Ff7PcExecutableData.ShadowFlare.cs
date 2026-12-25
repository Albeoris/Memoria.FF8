using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleShadowFlareTables LoadBattleShadowFlareTables(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ImmutableArray<BattleRotationWords>.Builder directions = ImmutableArray.CreateBuilder<BattleRotationWords>(44);
        ReadOnlySpan<byte> x = image.ReadVirtual(0x8ACB28, 88);
        ReadOnlySpan<byte> y = image.ReadVirtual(0x8ACB88, 88);
        for (int i = 0; i < x.Length; i += 2)
        {
            directions.Add(new(BinaryPrimitives.ReadInt16LittleEndian(x[i..]), BinaryPrimitives.ReadInt16LittleEndian(y[i..]), 0));
        }
        ImmutableArray<short>.Builder frames = ImmutableArray.CreateBuilder<short>(12);
        ReadOnlySpan<byte> sequence = image.ReadVirtual(0x8ACAD0, 24);
        for (int i = 0; i < sequence.Length; i += 2)
        {
            short frame = BinaryPrimitives.ReadInt16LittleEndian(sequence[i..]);
            if ((uint)frame >= 8)
            {
                throw new InvalidDataException("FFVII Shadow Flare has an invalid particle frame.");
            }
            frames.Add(frame);
        }
        return new(directions.MoveToImmutable(), frames.MoveToImmutable());
    }
}
