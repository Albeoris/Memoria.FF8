namespace Memoria.Unity.Formats;

/// <summary>Position of a v15 serialized object. Offset is absolute, including any enclosing bundle.</summary>
public sealed record UnityObject(long PathId, int ClassId, long Offset, int Size)
{
    public const int Texture2D = 28;
    public const int TextAsset = 49;
    public const int AssetBundle = 142;
    public const int ResourceManager = 147;
}

internal sealed record UnitySerializedFile(string UnityVersion, Dictionary<long, UnityObject> Objects, List<string> Externals)
{
    public static UnitySerializedFile Read(Stream stream)
    {
        UnityReader file = new(stream, 0, stream.Length);
        (long offset, long size) = file.Bytes(9).AsSpan().SequenceEqual("UnityRaw\0"u8) ? ReadBundleDirectory(file, stream) : (0L, stream.Length);
        UnityReader header = new(stream, offset, size);
        uint metadataSize = header.BigEndian32();
        uint serializedSize = header.BigEndian32();
        uint version = header.BigEndian32();
        uint dataOffset = header.BigEndian32();
        byte endian = header.Byte();
        header.Skip(3);
        if (version != 15 || endian != 0)
        {
            throw new NotSupportedException($"Expected a little-endian Unity v15 serialized file, got version {version} with byte order {endian}.");
        }
        if (serializedSize != size || dataOffset > size || metadataSize + header.Position > dataOffset)
        {
            throw new InvalidDataException("Unity metadata or data range exceeds the serialized file.");
        }

        UnityReader metadata = new(stream, offset + header.Position, metadataSize);
        string unityVersion = metadata.CString();
        metadata.Skip(4); // Target platform
        SkipTypes(metadata);
        int objectCount = metadata.Count(25);
        Dictionary<long, UnityObject> objects = [];
        for (int i = 0; i < objectCount; i++)
        {
            metadata.Align();
            long pathId = metadata.Int64();
            long relative = (uint)metadata.Int32();
            int length = metadata.Int32();
            metadata.Skip(4); // Type ID, distinct from the class ID for scripts
            int classId = metadata.UInt16();
            metadata.Skip(3); // Script type index and stripped flag
            if (length < 0 || relative + length > size - dataOffset || pathId == 0)
            {
                throw new InvalidDataException($"Invalid Unity object {pathId} at offset {relative} with size {length}.");
            }
            if (!objects.TryAdd(pathId, new UnityObject(pathId, classId, offset + dataOffset + relative, length)))
            {
                throw new InvalidDataException($"Duplicate Unity object ID {pathId}.");
            }
        }

        int scriptCount = metadata.Count(12);
        for (int i = 0; i < scriptCount; i++)
        {
            metadata.Skip(4);
            metadata.Align();
            metadata.Skip(8);
        }
        int externalCount = metadata.Count(22);
        List<string> externals = [];
        for (int i = 0; i < externalCount; i++)
        {
            metadata.SkipCString();
            metadata.Skip(20); // GUID and type
            externals.Add(metadata.CString());
        }
        metadata.SkipCString(); // User information
        return new UnitySerializedFile(unityVersion, objects, externals);
    }

    private static (long Offset, long Size) ReadBundleDirectory(UnityReader file, Stream stream)
    {
        uint version = file.BigEndian32();
        if (version != 3)
        {
            throw new NotSupportedException($"Unsupported UnityRaw bundle version {version}.");
        }
        file.SkipCString(); // Player version
        file.SkipCString(); // Engine revision
        file.Skip(4); // Minimum streamed bytes
        uint headerSize = file.BigEndian32();
        file.Skip(4); // Levels required for streaming
        if (file.BigEndian32() != 1)
        {
            throw new NotSupportedException("Only single-level UnityRaw bundles are supported.");
        }
        uint stored = file.BigEndian32();
        uint uncompressed = file.BigEndian32();
        uint total = file.BigEndian32();
        uint directorySize = file.BigEndian32();
        file.Skip(1);
        if (stored != uncompressed || total != stream.Length || headerSize + (long)stored != stream.Length || directorySize > stored || headerSize < file.Position)
        {
            throw new InvalidDataException("Inconsistent UnityRaw storage sizes.");
        }
        UnityReader directory = new(stream, headerSize, directorySize);
        if (directory.BigEndian32() != 1)
        {
            throw new NotSupportedException("Expected a single serialized file in the UnityRaw bundle.");
        }
        directory.SkipCString(); // Serialized file name
        uint offset = directory.BigEndian32();
        uint size = directory.BigEndian32();
        if (offset < directorySize || offset + (long)size > stored)
        {
            throw new InvalidDataException("UnityRaw directory entry is outside the data section.");
        }
        return (headerSize + (long)offset, size);
    }

    private static void SkipTypes(UnityReader metadata)
    {
        bool hasTypeTree = metadata.Byte() != 0;
        int typeCount = metadata.Count(20);
        for (int i = 0; i < typeCount; i++)
        {
            int typeId = metadata.Int32();
            metadata.Skip(typeId < 0 ? 32 : 16); // Script hash for negative type IDs, then type hash
            if (hasTypeTree)
            {
                int nodes = metadata.Count(24);
                int stringBytes = metadata.Int32();
                metadata.Skip(nodes * 24L);
                metadata.Skip(stringBytes);
            }
        }
    }
}
