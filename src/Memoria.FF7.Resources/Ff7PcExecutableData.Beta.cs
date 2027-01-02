using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleBetaField LoadBattleBeta(Ff7Installation installation)
    {
        ReadOnlySpan<byte> table = GetNativeImage(installation).ReadVirtual(0x8ADCE8, 16 * 16);
        ImmutableArray<Ff7BattleBetaVector>.Builder vectors = ImmutableArray.CreateBuilder<Ff7BattleBetaVector>(16);
        for (int i = 0; i < 16; i++)
        {
            ReadOnlySpan<byte> row = table.Slice(16 * i, 16);
            vectors.Add(new(Point(row), Point(row[8..])));
        }
        return new(vectors.MoveToImmutable());

        static Ff7BattleBraverPoint Point(ReadOnlySpan<byte> source)
        {
            return new(BinaryPrimitives.ReadInt16LittleEndian(source), BinaryPrimitives.ReadInt16LittleEndian(source[2..]), BinaryPrimitives.ReadInt16LittleEndian(source[4..]));
        }
    }
}
