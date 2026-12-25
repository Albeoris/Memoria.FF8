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
        ImmutableArray<Ff7BattleIce3Flare>.Builder flares = ImmutableArray.CreateBuilder<Ff7BattleIce3Flare>(10);
        ReadOnlySpan<byte> samples = image.ReadVirtual(0x7FFA90, 120);
        for (int i = 0; i < samples.Length; i += 12)
        {
            int frame = BinaryPrimitives.ReadInt32LittleEndian(samples[i..]);
            if ((uint)frame >= 8)
            {
                throw new InvalidDataException("Invalid FFVII Ice3 flare frame.");
            }
            flares.Add(new(frame, BinaryPrimitives.ReadInt32LittleEndian(samples[(i + 4)..]), BinaryPrimitives.ReadInt32LittleEndian(samples[(i + 8)..])));
        }
        Ff7BattleIce3Pattern normal = ReadIce3Pattern(image, 0x8AFF28, 0x8AF4E0);
        Ff7BattleIce3Pattern area = ReadIce3Pattern(image, 0x7FFB50, 0x7FF7B0);
        return new(faces, normal, area, flares.MoveToImmutable(), Ice3BurstCount(Ice3BurstTable(image, false)), Ice3BurstCount(Ice3BurstTable(image, true)));
    }

    public static Ff7BattleExplosionMesh LoadBattleIce3Burst(Ff7Installation installation, bool ground) => ReadExplosionMesh(Ice3BurstTable(GetNativeImage(installation), ground));

    private static ReadOnlySpan<byte> Ice3BurstTable(Ff7PcExecutableImage image, bool ground)
    {
        return ground ? image.ReadVirtual(0x7FE2B0, 0x13DC) : image.ReadVirtual(0x7FCE88, 0x1424);
    }

    private static int Ice3BurstCount(ReadOnlySpan<byte> table)
    {
        int size = BinaryPrimitives.ReadInt32LittleEndian(table);
        if (size <= 0 || size > table.Length - 20 || (size & 7) != 0)
        {
            throw new InvalidDataException("Invalid FFVII Ice3 burst vertex bank.");
        }
        int cursor = size + 4;
        int count = 0;
        ReadOnlySpan<int> strides = [16, 20, 20, 24];
        foreach (int stride in strides)
        {
            if (cursor > table.Length - 4)
            {
                throw new InvalidDataException("Truncated FFVII Ice3 burst group.");
            }
            int faces = BinaryPrimitives.ReadUInt16LittleEndian(table[cursor..]);
            cursor += 4 + faces * stride;
            count += faces;
        }
        if (cursor != table.Length)
        {
            throw new InvalidDataException("Invalid FFVII Ice3 burst length.");
        }
        return count;
    }

    public static IReadOnlyList<IReadOnlyList<BattleBillboardQuad>> LoadBattleIce3Lens(Ff7Installation installation)
    {
        ReadOnlySpan<byte> table = GetNativeImage(installation).ReadVirtual(0x7FF9F0, 160);
        BattleBillboardQuad[][] frames = new BattleBillboardQuad[8][];
        for (int i = 0; i < frames.Length; i++)
        {
            ReadOnlySpan<byte> row = table.Slice(i * 20, 20);
            frames[i] = [new(0, 0, Ice3Word(row, 0), Ice3Word(row, 1), row[4], row[5], (ushort)Ice3Word(row, 6), (ushort)Ice3Word(row, 7), row[6], row[7])];
        }
        return frames;
    }

    private static Ff7BattleIce3Pattern ReadIce3Pattern(Ff7PcExecutableImage image, uint spires, uint clouds)
    {
        ReadOnlySpan<byte> table = image.ReadVirtual(spires, 92);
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
        ReadOnlySpan<byte> rows = image.ReadVirtual(clouds, 18 * 32);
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
        return new(directions.MoveToImmutable(), waves.MoveToImmutable(), ribbons.MoveToImmutable());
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
