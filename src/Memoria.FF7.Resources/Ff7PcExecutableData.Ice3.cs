using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleIce3Corner(Vector3 Position, Vector3 Color);
public readonly record struct Ff7BattleIce3Face(Ff7BattleIce3Corner A, Ff7BattleIce3Corner B, Ff7BattleIce3Corner C, Vector3 Center, Vector3 Normal, int Delay);
public sealed record Ff7BattleIce3Geometry(ImmutableArray<Ff7BattleIce3Face> Faces, ImmutableArray<short> QuarterSine, ImmutableArray<Vector3> Colors);

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleIce3Tables LoadBattleIce3Tables(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        int faces = Ice3FaceCount(image, out _);
        ReadOnlySpan<byte> table = image.ReadVirtual(0x8AFF28, 92);
        ImmutableArray<BattleRotationWords>.Builder directions = ImmutableArray.CreateBuilder<BattleRotationWords>(6);
        ImmutableArray<Ff7BattleIce3Wave>.Builder waves = ImmutableArray.CreateBuilder<Ff7BattleIce3Wave>(6);
        for (int i = 0; i < 6; i++)
        {
            directions.Add(new(Ice3Word(table, i), Ice3Word(table, i + 8), 0));
            Ff7BattleIce3Wave wave = new(Ice3Word(table, i + 16), Ice3Word(table, i + 24), Ice3Word(table, i + 32), Ice3Word(table, i + 40));
            if (wave.Age is < 0 or > 24 || i > 0 && wave.Age <= waves[i - 1].Age || wave.Approach <= 0)
            {
                throw new InvalidDataException("Invalid FFVII Ice3 spire timing.");
            }
            waves.Add(wave);
        }
        ImmutableArray<Ff7BattleIce3Ribbon>.Builder ribbons = ImmutableArray.CreateBuilder<Ff7BattleIce3Ribbon>(18);
        ReadOnlySpan<byte> rows = image.ReadVirtual(0x8AF4E0, 18 * 32);
        for (int i = 0; i < 18; i++)
        {
            ReadOnlySpan<byte> row = rows.Slice(i * 32, 32);
            Ff7BattleIce3Ribbon ribbon = new(Ice3Word(row, 0), Ice3Word(row, 2), Ice3Word(row, 3), Ice3Word(row, 4), Ice3Word(row, 5), Ice3Word(row, 6), Ice3Word(row, 7), Ice3Word(row, 8), Ice3Word(row, 9), Ice3Word(row, 10), Ice3Word(row, 11), Ice3Word(row, 12), Ice3Word(row, 13), Ice3Word(row, 14), Ice3Word(row, 15));
            if (ribbon.Start is < 0 or > 3 || ribbon.Segments < 2 || ribbon.Limit < ribbon.Segments || ribbon.FadeDuration <= 0 || ribbon.Last < 0 || ribbon.Gradient is < 0 or > 28)
            {
                throw new InvalidDataException("Invalid FFVII Ice3 ribbon parameters.");
            }
            ribbons.Add(ribbon);
        }
        return new(faces, directions.MoveToImmutable(), waves.MoveToImmutable(), ribbons.MoveToImmutable());
    }

    private static short Ice3Word(ReadOnlySpan<byte> table, int index) => BinaryPrimitives.ReadInt16LittleEndian(table[(index * 2)..]);

    private static int Ice3FaceCount(Ff7PcExecutableImage image, out int vertexBytes)
    {
        vertexBytes = BinaryPrimitives.ReadInt32LittleEndian(image.ReadVirtual(0x8ADE10, 4));
        if (vertexBytes is <= 0 or > 0x1618 || (vertexBytes & 7) != 0)
        {
            throw new InvalidDataException("Invalid FFVII Ice3 vertex bank.");
        }
        int count = BinaryPrimitives.ReadInt32LittleEndian(image.ReadVirtual(0x8ADE1C + (uint)vertexBytes, 4));
        if (count < 1 || count > (0x1618 - vertexBytes) / 20)
        {
            throw new InvalidDataException("Invalid FFVII Ice3 face bank.");
        }
        return count;
    }

    public static Ff7BattleIce3Geometry LoadBattleIce3Geometry(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        int count = Ice3FaceCount(image, out int vertexBytes);
        ImmutableArray<Vector3> vertices = ReadEffectPositions(image.ReadVirtual(0x8ADE14, vertexBytes));
        ReadOnlySpan<byte> records = image.ReadVirtual(0x8ADE20 + (uint)vertexBytes, count * 20);
        ImmutableArray<Ff7BattleIce3Face>.Builder faces = ImmutableArray.CreateBuilder<Ff7BattleIce3Face>(count);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> row = records.Slice(i * 20, 20);
            Ff7BattleIce3Corner a = Corner(row, 0);
            Ff7BattleIce3Corner b = Corner(row, 1);
            Ff7BattleIce3Corner c = Corner(row, 2);
            Vector3 center = Truncate((a.Position + b.Position + c.Position) / 3);
            int height = (int)center.Y + 2200;
            Vector3 axis = Truncate(Vector3.Cross(b.Position - c.Position, a.Position - b.Position) / 4096);
            float length = axis.Length();
            Vector3 normal = length == 0 ? Vector3.Zero : Truncate(axis * (4096f / length));
            faces.Add(new(a, b, c, center, i < 128 ? -normal : normal, height * height / 484000));
        }
        ImmutableArray<short>.Builder sine = ImmutableArray.CreateBuilder<short>(1025);
        ReadOnlySpan<byte> values = image.ReadVirtual(0x8AF720, 2050);
        for (int i = 0; i <= 1024; i++)
        {
            sine.Add(Ice3Word(values, i));
        }
        ImmutableArray<Vector3>.Builder colors = ImmutableArray.CreateBuilder<Vector3>(32);
        ReadOnlySpan<byte> palette = image.ReadVirtual(0x8AF460, 128);
        for (int i = 0; i < palette.Length; i += 4)
        {
            colors.Add(new(palette[i], palette[i + 1], palette[i + 2]));
        }
        return new(faces.MoveToImmutable(), sine.MoveToImmutable(), colors.MoveToImmutable());

        Ff7BattleIce3Corner Corner(ReadOnlySpan<byte> row, int corner)
        {
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(row[(corner * 2)..]);
            if (offset >= vertexBytes || (offset & 7) != 0)
            {
                throw new InvalidDataException("Invalid FFVII Ice3 vertex offset.");
            }
            int color = 8 + corner * 4;
            return new(vertices[offset / 8], new(row[color], row[color + 1], row[color + 2]));
        }

        static Vector3 Truncate(Vector3 value) => new((int)value.X, (int)value.Y, (int)value.Z);
    }
}
