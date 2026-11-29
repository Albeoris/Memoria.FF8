using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect318Profile;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect318Resources(NativeBattleEffectInitializerAsset MainTim, NativeBattleEffectHeapAllocation Camera, ImmutableDictionary<uint, NativeBattleGfAnimationSource> Programmes, ImmutableDictionary<uint, NativeBattleStaticMeshResource> Geometry, ImmutableDictionary<uint, NativeBattleStaticMeshResource> Meshes, ImmutableDictionary<uint, NativeBattleModuleResource> Sprites, ImmutableDictionary<int, NativeBattleEffectFileAsset> Files, ImmutableDictionary<uint, ImmutableArray<byte>> StaticFronts)
{
    public const uint ProjectedQuadsAddress = 0xFF7B6C;
    public const int ProjectedQuadsLength = 324;
    public static readonly ImmutableArray<uint> ActAddresses = [0xFFD9B8, 0xFF8DB8, 0xFFB4CC];
    public static readonly ImmutableArray<int> ActLengths = [3280, 10004, 9452];
    public static readonly ImmutableArray<int> ActWorkspaceLengths = [0xEC, 0x5E8, 0x348];
    public static readonly ImmutableArray<uint> GeometryAddresses = [0xFFD9C4, 0xFF8DC8, 0xFF93BC, 0xFFB4E4, 0xFFBB88, 0xFFC17C, 0xFFC8F8];
    public static readonly ImmutableArray<int> GeometryLengths = [2604, 1524, 5116, 1700, 1524, 1916, 1884];
    public static readonly ImmutableArray<uint> MeshAddresses = [0xFF7CB0];
    public static readonly ImmutableArray<int> MeshLengths = [4360];
    public static readonly ImmutableArray<uint> SpriteAddresses = [0xFF7A00];
    public static readonly ImmutableArray<int> SpriteLengths = [364];
    public static readonly ImmutableArray<(uint Address, int Length)> StaticRanges = [(0xFF77A8, 4), (0xFFE688, 8), (0xFFE690, 8), (0xFFE698, 8)];
    public NativeBattleGfAnimationSource Act(uint address) => Programmes.TryGetValue(address, out NativeBattleGfAnimationSource? source) ? source : throw new NotSupportedException($"Effect318 ACT 0x{address:X8} is unsupported.");
    public NativeBattleGfAnimationSource ReadProgramme(uint address) => Act(address);
    public NativeBattleGfAnimationSource ReadProgrammeSource(uint address) => Act(address);
    public NativeBattleStaticMeshResource ReadGeometry(uint address) => Geometry.TryGetValue(address, out NativeBattleStaticMeshResource? source) ? source : throw new NotSupportedException($"Effect318 geometry 0x{address:X8} is unsupported.");
    public NativeBattleStaticMeshResource ReadMesh(uint address) => Meshes.TryGetValue(address, out NativeBattleStaticMeshResource? source) ? source : throw new NotSupportedException($"Effect318 mesh 0x{address:X8} is unsupported.");
    public NativeBattleModuleResource Sprite(uint address) => address == SpriteAddresses[0] && Sprites.TryGetValue(address, out NativeBattleModuleResource? source) ? source : throw new NotSupportedException($"Effect318 sprite 0x{address:X8} is unsupported.");
    public NativeBattleModuleResource ReadProjectedQuads(uint address) => address == ProjectedQuadsAddress && Sprites.TryGetValue(address, out NativeBattleModuleResource? source) ? source : throw new NotSupportedException($"Effect318 projected quads 0x{address:X8} are unsupported.");
    public NativeBattleModuleResource ReadSprite(uint address) => Sprite(address);

    public NativeBattleEffectFileAsset ReadFile(int fileId) => Files.TryGetValue(fileId, out NativeBattleEffectFileAsset? source) ? source : throw new NotSupportedException($"Effect318 file {fileId} is unsupported.");

    public int WorkspaceLength(uint address)
    {
        int index = ActAddresses.IndexOf(address);
        return index >= 0 ? ActWorkspaceLengths[index] : throw new NotSupportedException("Effect318 ACT workspace is unsupported.");
    }

    public byte[] ReadStatic(uint address, int length)
    {
        foreach ((uint start, ImmutableArray<byte> bytes) in StaticFronts)
        {
            if (length >= 0 && address >= start && (ulong)address + (uint)length <= (ulong)start + (uint)bytes.Length)
            {
                return bytes.AsSpan(checked((int)(address - start)), length).ToArray();
            }
        }
        throw new NotSupportedException($"Effect318 static range 0x{address:X8}/{length} is unsupported.");
    }

    public void Validate()
    {
        if (MainTim is null || MainTim.Name != "mag317.tim" || MainTim.Data.IsDefault || MainTim.Data.Length != 202784 || Camera is null || Camera.Data.IsDefault || Camera.Data.Length != 596 || Programmes is null || Programmes.Count != 3 || Geometry is null || Geometry.Count != 7 || Meshes is null || Meshes.Count != 1 || Sprites is null || Sprites.Count != 2 || Files is null || Files.Count != 1 || StaticFronts is null)
        {
            throw new InvalidDataException("Effect318 requires its complete resource inputs.");
        }
        NativeBattleEffectResourceValidation.ValidateTim(MainTim.Data, 9, "Effect318");
        NativeBattleEffectFileAsset file = ReadFile(360);
        if (file.FileId != 360 || file.Name != "MA8DEF_0.TIM" || file.Data.IsDefault || file.Data.Length != 33824)
        {
            throw new InvalidDataException("Effect318 requires its original completion file input.");
        }
        NativeBattleEffectResourceValidation.ValidateTim(file.Data, 8, "Effect318");
        for (int index = 0; index < ActAddresses.Length; index++)
        {
            NativeBattleGfAnimationSource source = Act(ActAddresses[index]);
            if (source.Address != ActAddresses[index] || source.Data.Length != ActLengths[index])
            {
                throw new InvalidDataException("Effect318 ACT source extent is invalid.");
            }
            _ = new NativeBattleGfAnimationWorkspace(new byte[ActWorkspaceLengths[index]].ToImmutableArray()).Initialize7016B0(source, ActWorkspaceLengths[index]);
            int count = checked((int)Dword(source.Data, 0));
            for (int geometry = 0; geometry < count; geometry++)
            {
                NativeBattleStaticMeshResource mesh = ReadGeometry(checked(source.Address + Dword(source.Data, 8 + geometry * 4)));
                if (NativeBattleEffectResourceValidation.ValidateGeometry(mesh.Bytes, "Effect318") != mesh.Bytes.Length)
                {
                    throw new InvalidDataException("Effect318 geometry contains trailing bytes.");
                }
            }
        }
        for (int index = 0; index < MeshAddresses.Length; index++)
        {
            NativeBattleStaticMeshResource mesh = ReadMesh(MeshAddresses[index]);
            if (mesh.Address != MeshAddresses[index] || mesh.Bytes.Length != MeshLengths[index] || NativeBattleEffectResourceValidation.ValidateMesh(mesh.Bytes, "Effect318") != mesh.Bytes.Length)
            {
                throw new InvalidDataException("Effect318 mesh extent is invalid.");
            }
        }
        for (int index = 0; index < SpriteAddresses.Length; index++)
        {
            NativeBattleModuleResource sprite = Sprite(SpriteAddresses[index]);
            if (sprite.Address != SpriteAddresses[index] || sprite.Bytes.Length != SpriteLengths[index])
            {
                throw new InvalidDataException("Effect318 sprite extent is invalid.");
            }
            for (int frame = 0; frame < Word(sprite.Bytes, 8); frame++)
            {
                _ = sprite.ProjectedFrame571C80(frame);
            }
        }
        NativeBattleModuleResource quads = ReadProjectedQuads(ProjectedQuadsAddress);
        if (quads.Address != ProjectedQuadsAddress || quads.Bytes.Length != ProjectedQuadsLength || Word(quads.Bytes, 8) != 12)
        {
            throw new InvalidDataException("Effect318 projected quad directory leaves its original resource.");
        }
        for (int frame = 1; frame < 12; frame++)
        {
            int offset = Word(quads.Bytes, 8 + frame * 2);
            int count = checked((int)Dword(quads.Bytes, offset));
            if (offset < 36 || count <= 0 || count > (quads.Bytes.Length - offset - 4) / 20)
            {
                throw new InvalidDataException("Effect318 projected quad rows leave their current source.");
            }
        }
        if (Word(Camera.Data, 0) != 2 || Word(Camera.Data, 2) != 8 || Word(Camera.Data, 4) != 52 || Word(Camera.Data, 6) != 596)
        {
            throw new InvalidDataException("Effect318 camera header is invalid.");
        }
        NativeBattleCameraBank bank = new(Camera.Data.AsSpan().Slice(52).ToArray().ToImmutableArray());
        for (byte selector = 0; selector < 8; selector++)
        {
            _ = bank.TrackOffset(selector);
        }
        foreach ((uint address, int length) in StaticRanges)
        {
            _ = ReadStatic(address, length);
        }
    }

    private static uint Dword(ImmutableArray<byte> bytes, int offset) => offset < 0 || offset > bytes.Length - 4 ? throw new InvalidDataException("Effect318 DWORD read leaves its source.") : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
    private static ushort Word(ImmutableArray<byte> bytes, int offset) => offset < 0 || offset > bytes.Length - 2 ? throw new InvalidDataException("Effect318 WORD read leaves its source.") : BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
}
