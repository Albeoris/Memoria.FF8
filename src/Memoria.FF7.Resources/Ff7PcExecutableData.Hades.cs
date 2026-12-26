using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleHadesField LoadBattleHadesField(Ff7Installation installation)
    {
        var image = GetNativeImage(installation);
        ReadOnlySpan<byte> table = image.ReadVirtual(0x82B690, 320);
        var points = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(20);
        var velocities = ImmutableArray.CreateBuilder<Ff7BattleParticlePoint>(20);
        while (!table.IsEmpty)
        {
            points.Add(ReadPoint(table));
            velocities.Add(ReadPoint(table[8..]));
            table = table[16..];
        }
        var trail = Colors(0x82BA98, 4);
        return new(points.MoveToImmutable(), velocities.MoveToImmutable(), Colors(0x82B650, 16), Colors(0x82B7D0, 4), Colors(0x82B9A8, 1)[0], trail[2], trail[3], trail[0], trail[1]);

        static Ff7BattleParticlePoint ReadPoint(ReadOnlySpan<byte> row)
        {
            return new(BinaryPrimitives.ReadInt16LittleEndian(row), BinaryPrimitives.ReadInt16LittleEndian(row[2..]), BinaryPrimitives.ReadInt16LittleEndian(row[4..]));
        }

        ImmutableArray<uint> Colors(uint address, int count)
        {
            ReadOnlySpan<byte> bytes = image.ReadVirtual(address, 4 * count);
            var colors = ImmutableArray.CreateBuilder<uint>(count);
            for (int i = 0; i < count; i++)
            {
                colors.Add(BinaryPrimitives.ReadUInt32LittleEndian(bytes[(4 * i)..]) & 0xFFFFFF);
            }
            return colors.MoveToImmutable();
        }
    }

    public static Ff7BattleExplosionMesh LoadBattleHadesMesh(Ff7Installation installation, int resource)
    {
        var image = GetNativeImage(installation);
        return resource switch
        {
            0 => ReadExplosionMesh(image.ReadVirtual(0x829E48, 1900)),
            2 => ReadExplosionMesh(image.ReadVirtual(0x82A5B8, 1564), alternateClut: 0x7848),
            12 => ReadExplosionMesh(image.ReadVirtual(0x82ABD8, 2436), expectsTextures: false),
            _ => throw new InvalidDataException("Unknown FFVII Hades surface.")
        };
    }
}
