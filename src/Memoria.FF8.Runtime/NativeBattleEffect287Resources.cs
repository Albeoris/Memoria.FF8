using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect287Profile;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect287Resources(NativeBattleEffectInitializerAsset MainTim, NativeBattleEffectInitializerAsset SecondaryTim, NativeBattleEffectHeapAllocation Camera, ImmutableDictionary<uint, NativeBattleGfAnimationSource> Programmes, ImmutableDictionary<uint, NativeBattleStaticMeshResource> Geometry, ImmutableDictionary<uint, NativeBattleStaticMeshResource> Meshes, ImmutableDictionary<uint, NativeBattleModuleResource> Sprites, ImmutableDictionary<int, NativeBattleEffectFileAsset> Files, ImmutableDictionary<uint, ImmutableArray<byte>> StaticFronts)
{
    public static readonly ImmutableArray<uint> ActAddresses = [0x13EF924, 0x13F87E8, 0x13F8F5C];
    public static readonly ImmutableArray<int> ActLengths = [36548, 1908, 7328];
    public static readonly ImmutableArray<int> ActWorkspaceLengths = [2244, 184, 444];
    public static readonly ImmutableArray<uint> GeometryAddresses = [0x13EF954, 0x13F1B00, 0x13F36AC, 0x13F4018, 0x13F477C, 0x13F4C30, 0x13F4F54, 0x13F57A0, 0x13F5F04, 0x13F66E0, 0x13F87F4, 0x13F8F74, 0x13F9A18, 0x13FA17C, 0x13FA370];
    public static readonly ImmutableArray<int> GeometryLengths = [8620, 7084, 2412, 1892, 1204, 804, 2124, 1892, 2012, 500, 1196, 2724, 1892, 500, 572];
    public static readonly ImmutableArray<uint> MeshAddresses = [0x13EF72C];
    public static readonly ImmutableArray<int> MeshLengths = [504];
    public static readonly ImmutableArray<uint> SpriteAddresses = [0x13EF448, 0x13EF5E8];
    public static readonly ImmutableArray<int> SpriteLengths = [416, 324];
    public static readonly ImmutableArray<(uint Address, int Length)> StaticRanges = [(SoundAddress, 4), (SourcePointAddress, 8), (TargetOrderAddress, 3), (TriangleDescriptorsAddress, 312), (DistanceAddress, DistanceLength), (NormalizationAddress, NormalizationLength)];
    public NativeBattleGfAnimationSource Act(uint address) => Programmes.TryGetValue(address, out NativeBattleGfAnimationSource? source) ? source : throw new NotSupportedException($"Effect287 ACT 0x{address:X8} is unsupported.");
    public NativeBattleGfAnimationSource ReadProgramme(uint address) => Act(address);
    public NativeBattleGfAnimationSource ReadProgrammeSource(uint address) => Act(address);
    public NativeBattleStaticMeshResource ReadGeometry(uint address) => Geometry.TryGetValue(address, out NativeBattleStaticMeshResource? source) ? source : throw new NotSupportedException($"Effect287 geometry 0x{address:X8} is unsupported.");
    public NativeBattleStaticMeshResource ReadMesh(uint address) => Meshes.TryGetValue(address, out NativeBattleStaticMeshResource? source) ? source : throw new NotSupportedException($"Effect287 mesh 0x{address:X8} is unsupported.");
    public NativeBattleModuleResource Sprite(uint address) => Sprites.TryGetValue(address, out NativeBattleModuleResource? source) ? source : throw new NotSupportedException($"Effect287 sprite 0x{address:X8} is unsupported.");
    public NativeBattleModuleResource ReadSprite(uint address) => Sprite(address);

    public NativeBattleEffectFileAsset ReadFile(int fileId) => Files.TryGetValue(fileId, out NativeBattleEffectFileAsset? source) ? source : throw new NotSupportedException($"Effect287 file {fileId} is unsupported.");

    public ushort ReadNormalizationWord(int index)
    {
        if (index is < 64 or > 255)
        {
            throw new NotSupportedException("Effect287 normalization index leaves its consumed original domain.");
        }
        return BinaryPrimitives.ReadUInt16LittleEndian(ReadStatic(checked(NormalizationAddress + (uint)((index - 64) * 2)), 2));
    }

    public int WorkspaceLength(uint address)
    {
        int index = ActAddresses.IndexOf(address);
        return index >= 0 ? ActWorkspaceLengths[index] : throw new NotSupportedException("Effect287 ACT workspace is unsupported.");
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
        throw new NotSupportedException($"Effect287 static range 0x{address:X8}/{length} is unsupported.");
    }

    public void Validate()
    {
        if (MainTim is null || MainTim.Data.IsDefault || MainTim.Data.Length != 168480 || SecondaryTim is null || SecondaryTim.Data.IsDefault || SecondaryTim.Data.Length != 16928 || Camera is null || Camera.Data.IsDefault || Camera.Data.Length != 668 || Programmes is null || Programmes.Count != 3 || Geometry is null || Geometry.Count != 15 || Meshes is null || Meshes.Count != 1 || Sprites is null || Sprites.Count != 2 || Files is null || Files.Count != 1 || StaticFronts is null)
        {
            throw new InvalidDataException("Effect287 requires its complete resource inputs.");
        }
        NativeBattleEffectResourceValidation.ValidateTim(MainTim.Data, 9, "Effect287");
        NativeBattleEffectResourceValidation.ValidateTim(SecondaryTim.Data, 9, "Effect287");
        NativeBattleEffectFileAsset file = ReadFile(360);
        if (file.FileId != 360 || file.Name != "MA8DEF_0.TIM" || file.Data.IsDefault || file.Data.Length != 33824)
        {
            throw new InvalidDataException("Effect287 requires its original completion file input.");
        }
        NativeBattleEffectResourceValidation.ValidateTim(file.Data, 8, "Effect287");
        for (int index = 0; index < ActAddresses.Length; index++)
        {
            NativeBattleGfAnimationSource source = Act(ActAddresses[index]);
            if (source.Address != ActAddresses[index] || source.Data.Length != ActLengths[index])
            {
                throw new InvalidDataException("Effect287 ACT source extent is invalid.");
            }
            _ = new NativeBattleGfAnimationWorkspace(new byte[ActWorkspaceLengths[index]].ToImmutableArray()).Initialize7016B0(source, ActWorkspaceLengths[index]);
            int count = checked((int)Dword(source.Data, 0));
            for (int geometry = 0; geometry < count; geometry++)
            {
                NativeBattleStaticMeshResource mesh = ReadGeometry(checked(source.Address + Dword(source.Data, 8 + geometry * 4)));
                if (NativeBattleEffectResourceValidation.ValidateGeometry(mesh.Bytes, "Effect287") != mesh.Bytes.Length)
                {
                    throw new InvalidDataException("Effect287 geometry contains trailing bytes.");
                }
            }
        }
        for (int index = 0; index < MeshAddresses.Length; index++)
        {
            NativeBattleStaticMeshResource mesh = ReadMesh(MeshAddresses[index]);
            if (mesh.Address != MeshAddresses[index] || mesh.Bytes.Length != MeshLengths[index] || NativeBattleEffectResourceValidation.ValidateMesh(mesh.Bytes, "Effect287") != mesh.Bytes.Length)
            {
                throw new InvalidDataException("Effect287 mesh extent is invalid.");
            }
        }
        for (int index = 0; index < SpriteAddresses.Length; index++)
        {
            NativeBattleModuleResource sprite = Sprite(SpriteAddresses[index]);
            if (sprite.Address != SpriteAddresses[index] || sprite.Bytes.Length != SpriteLengths[index])
            {
                throw new InvalidDataException("Effect287 sprite extent is invalid.");
            }
            for (int frame = 0; frame < Word(sprite.Bytes, 8); frame++)
            {
                _ = sprite.ProjectedFrame571C80(frame);
            }
        }
        if (Word(Camera.Data, 0) != 2 || Word(Camera.Data, 2) != 8 || Word(Camera.Data, 4) != 32 || Word(Camera.Data, 6) != 668)
        {
            throw new InvalidDataException("Effect287 camera header is invalid.");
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

    private static uint Dword(ImmutableArray<byte> bytes, int offset) => offset < 0 || offset > bytes.Length - 4 ? throw new InvalidDataException("Effect287 DWORD read leaves its source.") : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
    private static ushort Word(ImmutableArray<byte> bytes, int offset) => offset < 0 || offset > bytes.Length - 2 ? throw new InvalidDataException("Effect287 WORD read leaves its source.") : BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
}
