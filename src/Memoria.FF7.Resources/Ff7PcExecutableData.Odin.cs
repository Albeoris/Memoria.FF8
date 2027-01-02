using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleOdinCorner(Vector3 Position, Vector3 Color);
public readonly record struct Ff7BattleOdinFace(Ff7BattleOdinCorner A, Ff7BattleOdinCorner B, Ff7BattleOdinCorner C, Ff7BattleOdinCorner? D);

public sealed partial class Ff7PcExecutableData
{
    public static ImmutableArray<Ff7BattleOdinFace> LoadBattleOdinBlade(Ff7Installation installation)
    {
        ReadOnlySpan<byte> table = GetNativeImage(installation).ReadVirtual(0x803EB0, 4 + 216 + 12 + 240 + 4 + 456);
        if (BinaryPrimitives.ReadInt32LittleEndian(table) != 216 || BinaryPrimitives.ReadInt16LittleEndian(table[220..]) != 0 || BinaryPrimitives.ReadInt16LittleEndian(table[224..]) != 0 ||
            BinaryPrimitives.ReadInt16LittleEndian(table[228..]) != 12 || BinaryPrimitives.ReadInt16LittleEndian(table[472..]) != 19)
        {
            throw new InvalidDataException("Invalid Odin blade geometry.");
        }
        ImmutableArray<Vector3> vertices = ReadEffectPositions(table.Slice(4, 216));
        ImmutableArray<Ff7BattleOdinFace>.Builder faces = ImmutableArray.CreateBuilder<Ff7BattleOdinFace>(31);
        for (int i = 0; i < 31; i++)
        {
            ReadOnlySpan<byte> row = i < 12 ? table.Slice(232 + i * 20, 20) : table.Slice(476 + (i - 12) * 24, 24);
            faces.Add(new(Corner(row, 0), Corner(row, 1), Corner(row, 2), i < 12 ? null : Corner(row, 3)));
        }
        return faces.MoveToImmutable();

        Ff7BattleOdinCorner Corner(ReadOnlySpan<byte> row, int corner)
        {
            int index = BinaryPrimitives.ReadInt16LittleEndian(row[(corner * 2)..]);
            if (index is < 0 or >= 216 || (index & 7) != 0)
            {
                throw new InvalidDataException("Invalid Odin blade vertex.");
            }
            int offset = 8 + corner * 4;
            return new(vertices[index / 8], new Vector3(row[offset], row[offset + 1], row[offset + 2]) / 255f);
        }
    }
}
