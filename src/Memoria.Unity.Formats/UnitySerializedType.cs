using System.Buffers.Binary;
using System.Text;

namespace Memoria.Unity.Formats;

/// <summary>A field from a Unity 5.2 type tree. A negative size denotes a variable-length record.</summary>
public sealed record UnityTypeNode(string Type, string Name, int Size, int Index, ushort Version, int MetaFlags, bool IsArray, IReadOnlyList<UnityTypeNode> Children)
{
    internal bool Aligned => (MetaFlags & 0x4000) != 0;
}

/// <summary>Negative IDs are local to the file. The two hashes distinguish script identity from field layout.</summary>
public sealed record UnitySerializedType(int TypeId, string Hash, string? ScriptHash, UnityTypeNode? Root)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static UnitySerializedType Read(UnityReader reader, bool hasTree)
    {
        int typeId = reader.Int32();
        string? scriptHash = typeId < 0 ? Convert.ToHexString(reader.Bytes(16)) : null;
        string hash = Convert.ToHexString(reader.Bytes(16));
        return new UnitySerializedType(typeId, hash, scriptHash, hasTree ? ReadTree(reader) : null);
    }

    private static UnityTypeNode ReadTree(UnityReader reader)
    {
        int count = reader.Count(24);
        int stringBytes = reader.Int32();
        if (count < 1 || count > Array.MaxLength / 24)
        {
            throw new InvalidDataException("Invalid Unity type tree node count.");
        }
        byte[] nodes = reader.Bytes(count * 24);
        byte[] strings = reader.Bytes(stringBytes);
        int next = 0;
        UnityTypeNode root = ReadNode(0);
        if (next != count)
        {
            throw new InvalidDataException("Multiple roots in Unity type tree.");
        }
        return root;

        UnityTypeNode ReadNode(int depth)
        {
            ReadOnlySpan<byte> node = nodes.AsSpan(next++ * 24, 24);
            if (node[2] != depth || node[3] > 1)
            {
                throw new InvalidDataException("Invalid Unity type tree depth or array flag.");
            }
            ushort version = BinaryPrimitives.ReadUInt16LittleEndian(node);
            bool array = node[3] != 0;
            string type = Name(BinaryPrimitives.ReadUInt32LittleEndian(node[4..]));
            string name = Name(BinaryPrimitives.ReadUInt32LittleEndian(node[8..]));
            int size = BinaryPrimitives.ReadInt32LittleEndian(node[12..]);
            int index = BinaryPrimitives.ReadInt32LittleEndian(node[16..]);
            int flags = BinaryPrimitives.ReadInt32LittleEndian(node[20..]);
            List<UnityTypeNode> children = [];
            while (next < count && nodes[next * 24 + 2] > depth)
            {
                children.Add(ReadNode(depth + 1));
            }
            if ((size < 0 && children.Count == 0) || (array && (children.Count != 2 || children[0].Size != 4)))
            {
                throw new InvalidDataException($"Invalid layout for Unity field '{name}'.");
            }
            return new UnityTypeNode(type, name, size, index, version, flags, array, children.AsReadOnly());
        }

        string Name(uint offset)
        {
            if ((offset & 0x80000000) != 0)
            {
                return CommonName(offset & 0x7FFFFFFF);
            }
            int start = (int)offset;
            int end = start < strings.Length ? Array.IndexOf(strings, (byte)0, start) : -1;
            if (end < 0)
            {
                throw new InvalidDataException("Unity type name outside the local string buffer.");
            }
            return Utf8.GetString(strings, start, end - start);
        }
    }

    // High-bit references are byte offsets in the shared Unity 5.2 dictionary.
    private static string CommonName(uint offset)
    {
        return offset switch
        {
            0 => "AABB",
            5 => "AnimationClip",
            19 => "AnimationCurve",
            49 => "Array",
            55 => "Base",
            60 => "BitField",
            76 => "bool",
            81 => "char",
            86 => "ColorRGBA",
            106 => "data",
            138 => "FastPropertyName",
            155 => "first",
            161 => "float",
            172 => "GameObject",
            222 => "int",
            241 => "map",
            245 => "Matrix4x4f",
            263 => "MonoBehaviour",
            277 => "MonoScript",
            299 => "m_Curve",
            349 => "m_Enabled",
            374 => "m_GameObject",
            387 => "m_Index",
            427 => "m_Name",
            490 => "m_Script",
            519 => "m_Type",
            543 => "pair",
            548 => "PPtr<Component>",
            564 => "PPtr<GameObject>",
            581 => "PPtr<Material>",
            616 => "PPtr<MonoScript>",
            633 => "PPtr<Object>",
            688 => "PPtr<Texture>",
            718 => "PPtr<Transform>",
            741 => "Quaternionf",
            753 => "Rectf",
            778 => "second",
            795 => "size",
            800 => "SInt16",
            814 => "SInt64",
            827 => "staticvector",
            840 => "string",
            847 => "TextAsset",
            874 => "Texture2D",
            884 => "Transform",
            894 => "TypelessData",
            907 => "UInt16",
            928 => "UInt8",
            934 => "unsigned int",
            981 => "vector",
            988 => "Vector2f",
            997 => "Vector3f",
            1006 => "Vector4f",
            _ => $"#{offset}"
        };
    }
}
