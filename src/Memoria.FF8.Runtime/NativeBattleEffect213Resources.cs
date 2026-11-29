using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using static Memoria.FF8.Runtime.NativeBattleEffect213Profile;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect213Resources(NativeBattleEffectInitializerAsset MainTim, NativeBattleEffectHeapAllocation Camera, ImmutableDictionary<uint, NativeBattleGfAnimationSource> Programmes, ImmutableDictionary<uint, NativeBattleStaticMeshResource> Geometry, ImmutableDictionary<uint, NativeBattleStaticMeshResource> Meshes, ImmutableDictionary<uint, NativeBattleModuleResource> Sprites, ImmutableDictionary<uint, ImmutableArray<byte>> StaticFronts)
{
    public static readonly ImmutableArray<uint> ActAddresses = [0x117EA88, 0x117DD7C];
    public static readonly ImmutableArray<int> ActLengths = [9632, 3340];
    public static readonly ImmutableArray<int> ActWorkspaceLengths = [1184, 320];
    public static readonly ImmutableArray<uint> GeometryAddresses = [0x117EA9C, 0x117F4C8, 0x117F834, 0x117DD88];
    public static readonly ImmutableArray<int> GeometryLengths = [2604, 876, 3244, 2604];
    public static readonly ImmutableArray<uint> MeshAddresses = [0x117ADD8, 0x117D6C8, 0x117D360];
    public static readonly ImmutableArray<int> MeshLengths = [9608, 496, 872];
    public static readonly ImmutableArray<uint> SpriteAddresses = [0x117D8B8, 0x117DC38, 0x117DAF4, 0x117DA18];
    public static readonly ImmutableArray<int> SpriteLengths = [352, 324, 324, 220];
    public static readonly ImmutableArray<(uint Address, int Length)> StaticRanges = [(SoundAddress, 4), (0x118102C, 40), (0x1181054, 12)];
    [JsonIgnore]
    public NativeBattleStaticMeshResource SourceStream => ReadMesh(0x117ADD8);
    [JsonIgnore]
    public ImmutableArray<byte> OriginalMutableVertices => SourceStream.Bytes.AsSpan(8, MutableStreamLength).ToArray().ToImmutableArray();
    [JsonIgnore]
    public ImmutableDictionary<uint, NativeBattleGfAnimationSource> Acts => Programmes;
    public NativeBattleGfAnimationSource Act(uint address) => Programmes.TryGetValue(address, out NativeBattleGfAnimationSource? source) ? source : throw new NotSupportedException($"Effect213 ACT 0x{address:X8} is unsupported.");
    public NativeBattleGfAnimationSource ReadProgramme(uint address) => Act(address);
    public NativeBattleGfAnimationSource ReadProgrammeSource(uint address) => Act(address);
    public NativeBattleStaticMeshResource ReadGeometry(uint address) => Geometry.TryGetValue(address, out NativeBattleStaticMeshResource? source) ? source : throw new NotSupportedException($"Effect213 geometry 0x{address:X8} is unsupported.");
    public NativeBattleStaticMeshResource ReadMesh(uint address) => Meshes.TryGetValue(address, out NativeBattleStaticMeshResource? source) ? source : throw new NotSupportedException($"Effect213 mesh 0x{address:X8} is unsupported.");
    public NativeBattleModuleResource Sprite(uint address) => Sprites.TryGetValue(address, out NativeBattleModuleResource? source) ? source : throw new NotSupportedException($"Effect213 sprite 0x{address:X8} is unsupported.");
    public NativeBattleModuleResource ReadSprite(uint address) => Sprite(address);

    public int WorkspaceLength(uint address)
    {
        int index = ActAddresses.IndexOf(address);
        return index >= 0 ? ActWorkspaceLengths[index] : throw new NotSupportedException("Effect213 ACT workspace is unsupported.");
    }

    public NativeBattleStaticMeshResource ReadCurrentMesh(NativeBattleFileStaging staging, uint address)
    {
        NativeBattleStaticMeshResource source = ReadMesh(address);
        if (address != 0x117ADD8)
        {
            return source;
        }
        byte[] bytes = source.Bytes.ToArray();
        staging.Read(MutableStreamAddress, MutableStreamLength).CopyTo(bytes, 8);
        return source with { Bytes = bytes.ToImmutableArray() };
    }

    public byte[] ReadStatic(uint address, int length)
    {
        if (OverlapsMutable(address, length))
        {
            throw new NotSupportedException($"Effect213 range 0x{address:X8}/{length} requires current staging bytes.");
        }
        return ReadTemplate(address, length);
    }

    public byte[] ReadStatic(NativeBattleFileStaging staging, uint address, int length)
    {
        byte[] bytes = ReadTemplate(address, length);
        if (OverlapsMutable(address, length))
        {
            uint start = Math.Max(address, MutableStreamAddress);
            uint end = checked((uint)Math.Min((ulong)address + (uint)length, (ulong)MutableStreamAddress + MutableStreamLength));
            staging.Read(start, checked((int)(end - start))).CopyTo(bytes, checked((int)(start - address)));
        }
        return bytes;
    }

    private byte[] ReadTemplate(uint address, int length)
    {
        foreach ((uint start, ImmutableArray<byte> bytes) in StaticFronts)
        {
            if (length >= 0 && address >= start && (ulong)address + (uint)length <= (ulong)start + (uint)bytes.Length)
            {
                return bytes.AsSpan(checked((int)(address - start)), length).ToArray();
            }
        }
        throw new NotSupportedException($"Effect213 static range 0x{address:X8}/{length} is unsupported.");
    }

    private static bool OverlapsMutable(uint address, int length) => length > 0 && address < (ulong)MutableStreamAddress + MutableStreamLength && (ulong)address + (uint)length > MutableStreamAddress;

    public void Validate()
    {
        if (MainTim is null || MainTim.Name != "mag212.tim" || MainTim.Data.IsDefault || MainTim.Data.Length != 137248 || Camera is null || Camera.Data.IsDefault || Camera.Data.Length != 392 || Programmes is null || Programmes.Count != 2 || Geometry is null || Geometry.Count != 4 || Meshes is null || Meshes.Count != 3 || Sprites is null || Sprites.Count != 4 || StaticFronts is null)
        {
            throw new InvalidDataException("Effect213 requires its complete resource inputs.");
        }
        NativeBattleEffectResourceValidation.ValidateTim(MainTim.Data, 9, "Effect213");
        for (int index = 0; index < ActAddresses.Length; index++)
        {
            NativeBattleGfAnimationSource source = Act(ActAddresses[index]);
            if (source.Address != ActAddresses[index] || source.Data.Length != ActLengths[index])
            {
                throw new InvalidDataException("Effect213 ACT source extent is invalid.");
            }
            _ = new NativeBattleGfAnimationWorkspace(new byte[ActWorkspaceLengths[index]].ToImmutableArray()).Initialize7016B0(source, ActWorkspaceLengths[index]);
            int count = checked((int)Dword(source.Data, 0));
            for (int geometry = 0; geometry < count; geometry++)
            {
                NativeBattleStaticMeshResource mesh = ReadGeometry(checked(source.Address + Dword(source.Data, 8 + geometry * 4)));
                if (NativeBattleEffectResourceValidation.ValidateGeometry(mesh.Bytes, "Effect213") != mesh.Bytes.Length)
                {
                    throw new InvalidDataException("Effect213 geometry contains trailing bytes.");
                }
            }
        }
        for (int index = 0; index < MeshAddresses.Length; index++)
        {
            NativeBattleStaticMeshResource mesh = ReadMesh(MeshAddresses[index]);
            if (mesh.Address != MeshAddresses[index] || mesh.Bytes.Length != MeshLengths[index] || NativeBattleEffectResourceValidation.ValidateMesh(mesh.Bytes, "Effect213") != mesh.Bytes.Length)
            {
                throw new InvalidDataException("Effect213 mesh extent is invalid.");
            }
        }
        for (int index = 0; index < SpriteAddresses.Length; index++)
        {
            NativeBattleModuleResource sprite = Sprite(SpriteAddresses[index]);
            if (sprite.Address != SpriteAddresses[index] || sprite.Bytes.Length != SpriteLengths[index])
            {
                throw new InvalidDataException("Effect213 sprite extent is invalid.");
            }
            for (int frame = 0; frame < Word(sprite.Bytes, 8); frame++)
            {
                _ = sprite.ProjectedFrame571C80(frame);
            }
        }
        if (Word(Camera.Data, 0) != 2 || Word(Camera.Data, 2) != 8 || Word(Camera.Data, 4) != 32 || Word(Camera.Data, 6) != 392)
        {
            throw new InvalidDataException("Effect213 camera header is invalid.");
        }
        NativeBattleCameraBank bank = new(Camera.Data.AsSpan().Slice(32).ToArray().ToImmutableArray());
        for (byte selector = 0; selector < 8; selector++)
        {
            _ = bank.TrackOffset(selector);
        }
        foreach ((uint address, int length) in StaticRanges)
        {
            _ = ReadStatic(address, length);
        }
    }

    private static uint Dword(ImmutableArray<byte> bytes, int offset) => offset < 0 || offset > bytes.Length - 4 ? throw new InvalidDataException("Effect213 DWORD read leaves its source.") : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
    private static ushort Word(ImmutableArray<byte> bytes, int offset) => offset < 0 || offset > bytes.Length - 2 ? throw new InvalidDataException("Effect213 WORD read leaves its source.") : BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
}
