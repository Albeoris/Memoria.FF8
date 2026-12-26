using System.Buffers.Binary;
using System.Numerics;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleSuperNovaFace(Vector3 A, Vector3 B, Vector3 C, Vector3 Center, Vector2 UvA, Vector2 UvB, Vector2 UvC, byte Shade);

public sealed class Ff7BattleSuperNovaStage
{
    private readonly Ff7BattleSuperNovaFace[][] sections;

    private Ff7BattleSuperNovaStage(Ff7BattleSuperNovaFace[][] sections)
    {
        this.sections = sections;
    }

    public Ff7BattleSuperNovaFace[] this[int section] => sections[section - 6];

    public static Ff7BattleSuperNovaStage Load(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        string directory = Path.GetDirectoryName(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path)!;
        return Read(File.ReadAllBytes(Path.Combine(directory, "stage57.dat")));
    }

    public static Ff7BattleSuperNovaStage Read(ReadOnlySpan<byte> data)
    {
        if (data.Length < 44 || BinaryPrimitives.ReadInt32LittleEndian(data) != 10)
        {
            throw new InvalidDataException("Invalid FFVII Super Nova stage header.");
        }
        Ff7BattleSuperNovaFace[][] sections = new Ff7BattleSuperNovaFace[3][];
        for (int section = 6; section <= 8; section++)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(data[(4 + section * 4)..]) & int.MaxValue;
            int end = BinaryPrimitives.ReadInt32LittleEndian(data[(8 + section * 4)..]) & int.MaxValue;
            if (offset < 44 || end > data.Length || end - offset < 8)
            {
                throw new InvalidDataException("Invalid FFVII Super Nova stage section.");
            }
            Ff7BattleSuperNovaFace[] faces = ReadFaces(data[offset..end]);
            if (faces.Length != 176)
            {
                throw new InvalidDataException("Invalid FFVII Super Nova stage face count.");
            }
            sections[section - 6] = faces;
        }
        return new(sections);
    }

    public int[] Order(int section, Vector3 origin)
    {
        return Order(this[section], origin);
    }

    public static int[] Order(ReadOnlySpan<Ff7BattleSuperNovaFace> faces, Vector3 origin, Vector3 scratch = default)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(faces.Length, 512);
        int[] order = new int[faces.Length];
        // A tie retains the lower face index from the forward scan.
        Span<ulong> keys = stackalloc ulong[faces.Length];
        for (int i = 0; i < faces.Length; i++)
        {
            // The sort reads the first vertex and two scratch vectors. Rendering uses the actual face center.
            Vector3 sum = faces[i].A + scratch;
            Vector3 position = new((int)sum.X / 3, (int)sum.Y / 3, (int)sum.Z / 3);
            Vector3 delta = position - origin;
            int x = (int)delta.X;
            int y = (int)delta.Y;
            int z = (int)delta.Z;
            uint distance = unchecked((uint)(x * x + y * y + z * z));
            keys[i] = ((ulong)distance << 32) | (uint)i;
            order[i] = i;
        }
        keys.Sort(order);
        return order;
    }

    public static Ff7BattleSuperNovaFace[] ReadFaces(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8)
        {
            throw new InvalidDataException("Truncated FFVII Super Nova face header.");
        }
        int length = BinaryPrimitives.ReadInt32LittleEndian(data);
        if (length < 24 || length > data.Length - 8 || length % 8 != 0)
        {
            throw new InvalidDataException("Invalid FFVII Super Nova vertex block.");
        }
        ReadOnlySpan<byte> points = data.Slice(4, length);
        ReadOnlySpan<byte> records = data[(length + 4)..];
        int count = BinaryPrimitives.ReadUInt16LittleEndian(records);
        if (count is 0 or > 512 || count * 16 > records.Length - 4)
        {
            throw new InvalidDataException("Invalid FFVII Super Nova face block.");
        }
        Ff7BattleSuperNovaFace[] faces = new Ff7BattleSuperNovaFace[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> record = records.Slice(4 + i * 16, 16);
            Vector3 a = Point(points, BinaryPrimitives.ReadUInt16LittleEndian(record));
            Vector3 b = Point(points, BinaryPrimitives.ReadUInt16LittleEndian(record[2..]));
            Vector3 c = Point(points, BinaryPrimitives.ReadUInt16LittleEndian(record[4..]));
            Vector3 sum = a + b + c;
            Vector3 center = new((int)sum.X / 3, (int)sum.Y / 3, (int)sum.Z / 3);
            faces[i] = new(a, b, c, center, new(record[8], record[9]), new(record[12], record[13]), new(record[14], record[15]), record[6]);
        }
        return faces;
    }

    private static Vector3 Point(ReadOnlySpan<byte> points, int offset)
    {
        if (offset > points.Length - 8 || offset % 8 != 0)
        {
            throw new InvalidDataException("FFVII Super Nova face references an invalid vertex.");
        }
        ReadOnlySpan<byte> point = points[offset..];
        return new(BinaryPrimitives.ReadInt16LittleEndian(point), BinaryPrimitives.ReadInt16LittleEndian(point[2..]), BinaryPrimitives.ReadInt16LittleEndian(point[4..]));
    }
}
