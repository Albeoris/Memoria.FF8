using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleTimeMagicResources(IReadOnlyList<Vector3> HasteFirst, IReadOnlyList<Vector3> HasteSecond, IReadOnlyList<Vector3> HasteThird, IReadOnlyList<Vector3> SlowFirst, IReadOnlyList<Vector3> SlowSecond);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleTimeMagicResources LoadBattleTimeMagic(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        return new(ReadPoints(0x8B32D8, 130), ReadPoints(0x8B36E8, 130), ReadPoints(0x8B3AF8, 130), ReadPoints(0x8FC600, 274), ReadPoints(0x8FCE90, 274));

        IReadOnlyList<Vector3> ReadPoints(uint address, int count)
        {
            ReadOnlySpan<byte> table = image.ReadVirtual(address, count * 8);
            Vector3[] points = new Vector3[count];
            for (int index = 0; index < count; index++)
            {
                ReadOnlySpan<byte> row = table.Slice(index * 8, 8);
                points[index] = new(BinaryPrimitives.ReadInt16LittleEndian(row), BinaryPrimitives.ReadInt16LittleEndian(row[2..]), BinaryPrimitives.ReadInt16LittleEndian(row[4..]));
            }
            return Array.AsReadOnly(points);
        }
    }
}
