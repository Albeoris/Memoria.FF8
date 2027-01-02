namespace Memoria.Unity.Formats;

/// <summary>Position of a v15 serialized object. Offset is absolute, including any enclosing bundle.</summary>
public sealed record UnityObject(long PathId, int ClassId, long Offset, int Size)
{
    public int TypeId { get; init; }
    public short ScriptIndex { get; init; } = -1;
    public bool IsStripped { get; init; }

    public const int Texture2D = 28;
    public const int TextAsset = 49;
    public const int AssetBundle = 142;
    public const int ResourceManager = 147;
}

public readonly record struct UnityReference(int FileId, long PathId)
{
    public bool IsNull => PathId == 0;
}

public sealed record UnityExternalFile(string Path, string Guid, int Type, string AssetPath);

public sealed record UnityBundleInfo(string PlayerVersion, string EngineVersion, string FileName)
{
    public uint MinimumStreamedBytes { get; init; }
    public uint LevelsRequired { get; init; }
    public uint HeaderSize { get; init; }
    public uint DirectorySize { get; init; }
    public uint StoredBytes { get; init; }
    public uint FileOffset { get; init; }
    public uint FileSize { get; init; }
}

internal sealed record UnitySerializedFile(string UnityVersion, int TargetPlatform, UnityBundleInfo? Bundle, bool HasTypeTrees, Dictionary<int, UnitySerializedType> Types, Dictionary<long, UnityObject> Objects, List<UnityReference> Scripts, List<UnityExternalFile> Externals, string UserInformation)
{
    public static UnitySerializedFile Read(Stream stream)
    {
        UnityReader file = new(stream, 0, stream.Length);
        (long offset, long size, UnityBundleInfo? bundle) = file.Bytes(9).AsSpan().SequenceEqual("UnityRaw\0"u8) ? ReadBundleDirectory(file, stream) : (0L, stream.Length, null);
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
        int platform = metadata.Int32();
        bool hasTypeTree = metadata.Byte() != 0;
        Dictionary<int, UnitySerializedType> types = [];
        int typeCount = metadata.Count(20);
        for (int i = 0; i < typeCount; i++)
        {
            UnitySerializedType type = UnitySerializedType.Read(metadata, hasTypeTree);
            if (!types.TryAdd(type.TypeId, type))
            {
                throw new InvalidDataException($"Duplicate Unity type ID {type.TypeId}.");
            }
        }
        int objectCount = metadata.Count(25);
        Dictionary<long, UnityObject> objects = [];
        for (int i = 0; i < objectCount; i++)
        {
            metadata.Align();
            long pathId = metadata.Int64();
            long relative = (uint)metadata.Int32();
            int length = metadata.Int32();
            int typeId = metadata.Int32();
            int classId = metadata.UInt16();
            short scriptIndex = unchecked((short)metadata.UInt16());
            bool stripped = metadata.Byte() != 0;
            if (!types.ContainsKey(typeId) || classId != (typeId < 0 ? 114 : typeId))
            {
                throw new InvalidDataException($"Invalid Unity type {typeId} for class {classId}.");
            }
            if (length < 0 || relative + length > size - dataOffset || pathId == 0)
            {
                throw new InvalidDataException($"Invalid Unity object {pathId} at offset {relative} with size {length}.");
            }
            UnityObject entry = new(pathId, classId, offset + dataOffset + relative, length)
            {
                TypeId = typeId,
                ScriptIndex = scriptIndex,
                IsStripped = stripped
            };
            if (!objects.TryAdd(pathId, entry))
            {
                throw new InvalidDataException($"Duplicate Unity object ID {pathId}.");
            }
        }

        List<UnityReference> scripts = [];
        int scriptCount = metadata.Count(12);
        for (int i = 0; i < scriptCount; i++)
        {
            int fileId = metadata.Int32();
            metadata.Align();
            scripts.Add(new UnityReference(fileId, metadata.Int64()));
        }
        int externalCount = metadata.Count(22);
        List<UnityExternalFile> externals = [];
        for (int i = 0; i < externalCount; i++)
        {
            string assetPath = metadata.CString();
            string guid = Convert.ToHexString(metadata.Bytes(16));
            int type = metadata.Int32();
            externals.Add(new UnityExternalFile(metadata.CString(), guid, type, assetPath));
        }
        string userInformation = metadata.CString();
        metadata.Finish();
        return new UnitySerializedFile(unityVersion, platform, bundle, hasTypeTree, types, objects, scripts, externals, userInformation);
    }

    private static (long Offset, long Size, UnityBundleInfo Bundle) ReadBundleDirectory(UnityReader file, Stream stream)
    {
        uint version = file.BigEndian32();
        if (version != 3)
        {
            throw new NotSupportedException($"Unsupported UnityRaw bundle version {version}.");
        }
        string player = file.CString();
        string engine = file.CString();
        uint minimum = file.BigEndian32();
        uint headerSize = file.BigEndian32();
        uint levelsRequired = file.BigEndian32();
        if (file.BigEndian32() != 1)
        {
            throw new NotSupportedException("Only single-level UnityRaw bundles are supported.");
        }
        uint stored = file.BigEndian32();
        uint uncompressed = file.BigEndian32();
        uint total = file.BigEndian32();
        uint directorySize = file.BigEndian32();
        if (file.Byte() != 0 || minimum > total || levelsRequired > 1 || stored != uncompressed || total != stream.Length ||
            headerSize + (long)stored != stream.Length || directorySize > stored || headerSize < file.Position)
        {
            throw new InvalidDataException("Inconsistent UnityRaw storage sizes.");
        }
        UnityReader directory = new(stream, headerSize, directorySize);
        if (directory.BigEndian32() != 1)
        {
            throw new NotSupportedException("Expected a single serialized file in the UnityRaw bundle.");
        }
        string name = directory.CString();
        uint offset = directory.BigEndian32();
        uint size = directory.BigEndian32();
        if (offset < directorySize || offset + (long)size > stored)
        {
            throw new InvalidDataException("UnityRaw directory entry is outside the data section.");
        }
        UnityBundleInfo bundle = new(player, engine, name)
        {
            MinimumStreamedBytes = minimum,
            LevelsRequired = levelsRequired,
            HeaderSize = headerSize,
            DirectorySize = directorySize,
            StoredBytes = stored,
            FileOffset = offset,
            FileSize = size
        };
        return (headerSize + (long)offset, size, bundle);
    }
}
