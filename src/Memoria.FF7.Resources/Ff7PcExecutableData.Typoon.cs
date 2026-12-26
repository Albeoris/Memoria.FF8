using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleTypoonLayout LoadBattleTypoonLayout(Ff7Installation installation)
    {
        var image = GetNativeImage(installation);
        ReadOnlySpan<byte> table = image.ReadVirtual(0x82F8C8, 24);
        var colors = ImmutableArray.CreateBuilder<uint>(6);
        for (int i = 0; i < colors.Capacity; i++)
        {
            colors.Add(BinaryPrimitives.ReadUInt32LittleEndian(table[(i * 4)..]));
        }
        ReadOnlySpan<byte> sky = image.ReadVirtual(0x82F9F2, 12);
        Ff7BattleParticlePoint center = new(checked((short)BinaryPrimitives.ReadInt32LittleEndian(sky)), checked((short)BinaryPrimitives.ReadInt32LittleEndian(sky[4..])), checked((short)BinaryPrimitives.ReadInt32LittleEndian(sky[8..])));
        return new(colors.MoveToImmutable(), Point(0x82FA40), Point(0x82FA48), Point(0x82F960), center);

        Ff7BattleParticlePoint Point(uint address)
        {
            ReadOnlySpan<byte> row = image.ReadVirtual(address, 6);
            return new(BinaryPrimitives.ReadInt16LittleEndian(row), BinaryPrimitives.ReadInt16LittleEndian(row[2..]), BinaryPrimitives.ReadInt16LittleEndian(row[4..]));
        }
    }

    public static Ff7BattleExplosionMesh LoadBattleTypoonRock(Ff7Installation installation, int resource)
    {
        if ((uint)resource >= 3)
        {
            throw new InvalidDataException("Unknown FFVII Typoon rock.");
        }
        var image = GetNativeImage(installation);
        uint pointer = BinaryPrimitives.ReadUInt32LittleEndian(image.ReadVirtual((uint)(0x82F9C0 + 4 * resource), 4));
        var mesh = ReadExplosionMesh(image.ReadVirtual(pointer, 436));
        if (mesh.Vertices.Length != 12 || mesh.Faces.Length != 20)
        {
            throw new InvalidDataException("Invalid FFVII Typoon rock.");
        }
        return mesh;
    }
}
