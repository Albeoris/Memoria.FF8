using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleFlareTables LoadBattleFlare(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ReadOnlySpan<byte> table = image.ReadVirtual(0x8B0140, 96 + 44 * 2);
        ImmutableArray<Ff7BattleBraverPoint>.Builder offsets = ImmutableArray.CreateBuilder<Ff7BattleBraverPoint>(44);
        for (int i = 0; i < offsets.Capacity; i++)
        {
            short x = BinaryPrimitives.ReadInt16LittleEndian(table[(i * 2)..]);
            short y = BinaryPrimitives.ReadInt16LittleEndian(table[(96 + i * 2)..]);
            offsets.Add(Ff7BattleFlareTables.Offset(x, y));
        }
        ReadOnlySpan<byte> frames = image.ReadVirtual(0x8B00E8, 24);
        ImmutableArray<short>.Builder sequence = ImmutableArray.CreateBuilder<short>(12);
        for (int i = 0; i < sequence.Capacity; i++)
        {
            short frame = BinaryPrimitives.ReadInt16LittleEndian(frames[(i * 2)..]);
            if ((uint)frame >= 8)
            {
                throw new InvalidDataException("FFVII Flare references an invalid spark frame.");
            }
            sequence.Add(frame);
        }
        return new(offsets.MoveToImmutable(), sequence.MoveToImmutable());
    }
}
