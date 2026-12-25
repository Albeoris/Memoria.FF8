using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleQuakeVertex(Vector3 Position, Vector3 Raised, Vector2 Uv);
public readonly record struct Ff7BattleQuakeFace(Ff7BattleQuakeVertex A, Ff7BattleQuakeVertex B, Ff7BattleQuakeVertex C, Ff7BattleQuakeVertex D, bool Quad, Vector3 Center, int Delay);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleQuakeEmissionTables LoadBattleQuakeEmissions(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        ImmutableArray<Ff7BattleQuakeEmission> single = ReadQuakeLightTable(image.ReadVirtual(0x8B1DD0, 48), 8);
        ImmutableArray<Ff7BattleQuakeEmission> multiple = ReadQuakeLightTable(image.ReadVirtual(0x8B1D58, 72), 12);
        ReadOnlySpan<byte> table = image.ReadVirtual(0x8B1DA0, 48);
        ImmutableArray<Ff7BattleQuakeFlash>.Builder flashes = ImmutableArray.CreateBuilder<Ff7BattleQuakeFlash>(7);
        for (int index = 0; index < 7; index++)
        {
            short age = QuakeWord(table, index);
            if (age < 0 || index > 0 && age <= flashes[index - 1].Age)
            {
                throw new InvalidDataException("Invalid FFVII Quake3 flash timing.");
            }
            flashes.Add(new(age, QuakeWord(table, 8 + index), QuakeWord(table, 16 + index)));
        }
        return new(single, multiple, flashes.MoveToImmutable());
    }

    private static ImmutableArray<Ff7BattleQuakeEmission> ReadQuakeLightTable(ReadOnlySpan<byte> table, int length)
    {
        ImmutableArray<Ff7BattleQuakeEmission>.Builder emissions = ImmutableArray.CreateBuilder<Ff7BattleQuakeEmission>(length);
        for (int index = 0; index < length; index++)
        {
            short age = QuakeWord(table, index);
            if (age < 0 || index > 0 && age <= emissions[index - 1].Age)
            {
                throw new InvalidDataException("Invalid FFVII Quake3 light timing.");
            }
            emissions.Add(new(age, QuakeWord(table, length + index), QuakeWord(table, length * 2 + index)));
        }
        return emissions.MoveToImmutable();
    }

    private static short QuakeWord(ReadOnlySpan<byte> table, int index) => BinaryPrimitives.ReadInt16LittleEndian(table[(index * 2)..]);

    public static ImmutableArray<Ff7BattleQuakeFace> LoadBattleQuakeTerrain(Ff7Installation installation, bool third)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        const int vertexBytes = 97 * 8;
        int triangles = third ? 8 : 16;
        int quads = Ff7BattlePrimaryEffects.QuakeFragmentCount - triangles;
        int quadHeader = 8 + vertexBytes + triangles * 16;
        ReadOnlySpan<byte> mesh = image.ReadVirtual(third ? 0x8B0388u : 0x8B1EA0u, quadHeader + 4 + quads * 20);
        if (BinaryPrimitives.ReadInt32LittleEndian(mesh) != vertexBytes || QuakeWord(mesh, (vertexBytes + 4) / 2) != triangles || QuakeWord(mesh, quadHeader / 2) != quads)
        {
            throw new InvalidDataException("Invalid FFVII Quake terrain face or vertex count.");
        }
        ReadOnlySpan<byte> initial = third ? image.ReadVirtual(0x8B0E08, vertexBytes) : mesh.Slice(4, vertexBytes);
        ReadOnlySpan<byte> raised = third ? image.ReadVirtual(0x8B1110, vertexBytes) : initial;
        ImmutableArray<Ff7BattleQuakeFace>.Builder faces = ImmutableArray.CreateBuilder<Ff7BattleQuakeFace>(triangles + quads);
        for (int index = 0; index < triangles + quads; index++)
        {
            bool quad = index >= triangles;
            ReadOnlySpan<byte> row = quad ? mesh.Slice(quadHeader + 4 + (index - triangles) * 20, 20) : mesh.Slice(vertexBytes + 8 + index * 16, 16);
            Ff7BattleQuakeVertex a = QuakeVertex(row, 0, initial, raised);
            Ff7BattleQuakeVertex b = QuakeVertex(row, 1, initial, raised);
            Ff7BattleQuakeVertex c = QuakeVertex(row, 2, initial, raised);
            Ff7BattleQuakeVertex d = quad ? QuakeVertex(row, 3, initial, raised) : default;
            Vector3 center = Truncate((a.Raised + b.Raised + c.Raised + d.Raised) / (quad ? 4 : 3));
            int x = (int)center.X;
            int y = (int)center.Y;
            int z = (int)center.Z;
            int delay = third ? y * y / ((quad ? 3250 * 3250 : 7000 * 7000) / 11) : (x * x + z * z) / 150416;
            faces.Add(new(a, b, c, d, quad, center, delay));
        }
        return faces.MoveToImmutable();
    }

    private static Ff7BattleQuakeVertex QuakeVertex(ReadOnlySpan<byte> row, int index, ReadOnlySpan<byte> initial, ReadOnlySpan<byte> raised)
    {
        int offset = QuakeWord(row, index);
        if ((offset & 7) != 0 || (uint)offset >= initial.Length)
        {
            throw new InvalidDataException("Invalid FFVII Quake terrain vertex offset.");
        }
        int uv = index == 0 ? 8 : 10 + index * 2;
        return new(QuakePosition(initial[offset..]), QuakePosition(raised[offset..]), new(row[uv], row[uv + 1]));
    }

    private static Vector3 QuakePosition(ReadOnlySpan<byte> vertex) => new(QuakeWord(vertex, 0), QuakeWord(vertex, 1), QuakeWord(vertex, 2));
}
