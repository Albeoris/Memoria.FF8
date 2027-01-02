using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Memoria.Unity.Formats;

/// <summary>A bounded, lazy view over an object described by a Unity 5.2 type tree.</summary>
public sealed class UnityField
{
    private readonly byte[] data;
    private readonly int offset;
    private readonly int length;

    public UnityTypeNode Node { get; }
    public ReadOnlyMemory<byte> Raw => data.AsMemory(offset, length);

    private UnityField(byte[] data, int offset, int length, UnityTypeNode node)
    {
        this.data = data;
        this.offset = offset;
        this.length = length;
        Node = node;
    }

    public static UnityField Parse(byte[] data, UnityTypeNode node)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(node);
        Validate(UnityModelData.Reader(data), node);
        return new UnityField(data, 0, data.Length, node);
    }

    internal static void Validate(UnityReader reader, UnityTypeNode node)
    {
        Skip(reader, node);
        if (reader.Remaining != 0)
        {
            throw new InvalidDataException($"Unity {node.Type} leaves {reader.Remaining} unread bytes.");
        }
    }

    private static void Skip(UnityReader reader, UnityTypeNode node)
    {
        if (node.IsArray)
        {
            UnityTypeNode element = node.Children[1];
            int count = reader.Count(Math.Max(1, element.Size));
            if (element.Size > 0 && !element.Aligned && (element.MetaFlags & 0x8000) == 0)
            {
                reader.Skip((long)count * element.Size);
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    Skip(reader, element);
                }
            }
        }
        else if (node.Size >= 0 && (node.MetaFlags & 0x8000) == 0)
        {
            reader.Skip(node.Size);
        }
        else
        {
            foreach (UnityTypeNode child in node.Children)
            {
                Skip(reader, child);
            }
        }

        if (node.Aligned)
        {
            reader.Align();
        }
    }

    public UnityField this[string name] => Fields().FirstOrDefault(f => f.Node.Name == name) ?? throw new KeyNotFoundException($"Unity {Node.Type} has no field named '{name}'.");

    private UnityReader Open()
    {
        // Align relative to the object, including when a child begins on a non-word boundary.
        UnityReader reader = new(new MemoryStream(data, writable: false), 0, offset + length);
        reader.Skip(offset);
        return reader;
    }

    private UnityField Child(UnityReader reader, UnityTypeNode node)
    {
        int start = (int)reader.Position;
        Skip(reader, node);
        return new UnityField(data, start, (int)reader.Position - start, node);
    }

    public IEnumerable<UnityField> Fields()
    {
        if (Node.IsArray)
        {
            throw new InvalidOperationException("Use Elements() for a Unity array.");
        }
        UnityReader reader = Open();
        foreach (UnityTypeNode child in Node.Children)
        {
            yield return Child(reader, child);
        }
    }

    private UnityTypeNode ArrayNode()
    {
        if (Node.IsArray)
        {
            return Node;
        }
        if (Node.Children is [{ IsArray: true } child])
        {
            return child;
        }
        throw new InvalidOperationException($"Unity {Node.Type} is not a collection.");
    }

    public IEnumerable<UnityField> Elements()
    {
        UnityReader reader = Open();
        UnityTypeNode element = ArrayNode().Children[1];
        int count = reader.Count(Math.Max(1, element.Size));
        for (int i = 0; i < count; i++)
        {
            yield return Child(reader, element);
        }
    }

    public ReadOnlyMemory<byte> ByteArray()
    {
        if (ArrayNode().Children[1].Size != 1)
        {
            throw new InvalidOperationException($"Unity {Node.Type} is not a byte array.");
        }
        int count = Open().Count(1);
        return data.AsMemory(offset + 4, count);
    }

    public string String()
    {
        return Encoding.UTF8.GetString(ByteArray().Span);
    }

    public byte Byte()
    {
        if (Node.Size != 1)
        {
            throw new InvalidOperationException($"Unity {Node.Type} is not an 8-bit value.");
        }
        return Raw.Span[0];
    }

    public ushort UInt16()
    {
        if (Node.Size != 2)
        {
            throw new InvalidOperationException($"Unity {Node.Type} is not a 16-bit value.");
        }
        return BinaryPrimitives.ReadUInt16LittleEndian(Raw.Span);
    }

    public long Int64()
    {
        if (Node.Size != 8)
        {
            throw new InvalidOperationException($"Unity {Node.Type} is not a 64-bit value.");
        }
        return BinaryPrimitives.ReadInt64LittleEndian(Raw.Span);
    }

    public int Int32()
    {
        if (Node.Size != 4)
        {
            throw new InvalidOperationException($"Unity {Node.Type} is not a 32-bit value.");
        }
        return BinaryPrimitives.ReadInt32LittleEndian(Raw.Span);
    }

    public float Single()
    {
        return BitConverter.Int32BitsToSingle(Int32());
    }

    public Vector2 Point2() => Fixed(8).Point2();
    public Vector3 Point3() => Fixed(12).Point();
    public Vector4 Point4() => Fixed(16).Point4();
    public UnityBounds Bounds() => UnityBounds.Read(Fixed(24));

    private UnityReader Fixed(int size)
    {
        if (length != size)
        {
            throw new InvalidOperationException($"Expected {size} bytes for Unity field '{Node.Name}', found {length}.");
        }
        return Open();
    }

    public UnityReference Reference()
    {
        if (Node.Size != 12 || !Node.Type.StartsWith("PPtr<", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Unity {Node.Type} is not an object reference.");
        }
        return new UnityReference(BinaryPrimitives.ReadInt32LittleEndian(Raw.Span), BinaryPrimitives.ReadInt64LittleEndian(Raw.Span[4..]));
    }
}
