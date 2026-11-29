using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;
using static Memoria.FF8.Runtime.NativeBattleEffect210Profile;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleEffect210Resources(NativeBattleEffectHeapAllocation EmbeddedTim, NativeBattleEffectHeapAllocation Camera, ImmutableDictionary<uint, NativeBattleGfAnimationSource> Programmes, ImmutableDictionary<uint, NativeBattleStaticMeshResource> Geometry, ImmutableDictionary<uint, NativeBattleStaticMeshResource> Meshes, ImmutableDictionary<uint, NativeBattleModuleResource> Sprites, ImmutableDictionary<int, NativeBattleEffectFileAsset> Files, ImmutableDictionary<uint, ImmutableArray<byte>> StaticFronts)
{
    [JsonIgnore]
    public NativeBattleEffectHeapAllocation MainTim => EmbeddedTim;
    public NativeBattleGfAnimationSource Act(uint address) => Programmes.TryGetValue(address, out NativeBattleGfAnimationSource? value) ? value : throw new NotSupportedException($"Effect210 ACT 0x{address:X8} is unsupported.");
    public NativeBattleGfAnimationSource ReadProgramme(uint address) => Act(address);
    public NativeBattleGfAnimationSource ReadProgrammeSource(uint address) => Act(address);
    public NativeBattleStaticMeshResource ReadGeometry(uint address) => Geometry.TryGetValue(address, out NativeBattleStaticMeshResource? value) ? value : throw new NotSupportedException($"Effect210 geometry 0x{address:X8} is unsupported.");
    public NativeBattleStaticMeshResource ReadMesh(uint address) => Meshes.TryGetValue(address, out NativeBattleStaticMeshResource? value) ? value : throw new NotSupportedException($"Effect210 mesh 0x{address:X8} is unsupported.");
    public NativeBattleModuleResource Sprite(uint address) => Sprites.TryGetValue(address, out NativeBattleModuleResource? value) ? value : throw new NotSupportedException($"Effect210 sprite 0x{address:X8} is unsupported.");
    public NativeBattleModuleResource ReadSprite(uint address) => Sprite(address);
    public NativeBattleEffectFileAsset ReadFile(int id) => Files.TryGetValue(id, out NativeBattleEffectFileAsset? value) ? value : throw new NotSupportedException($"Effect210 file {id} is unsupported.");

    public int WorkspaceLength(uint address)
    {
        int index = ActAddresses.IndexOf(address);
        return index >= 0 ? ActWorkspaceLengths[index] : throw new NotSupportedException("Effect210 ACT workspace is unsupported.");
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
        throw new NotSupportedException($"Effect210 static range 0x{address:X8}/{length} is unsupported.");
    }

    public void Validate()
    {
        if (EmbeddedTim is null || EmbeddedTim.Data.IsDefault || EmbeddedTim.Data.Length != TimLength || Camera is null || Camera.Data.IsDefault || Camera.Data.Length != CameraLength || Programmes is null || Programmes.Count != 4 || Geometry is null || Geometry.Count != GeometryAddresses.Length || Meshes is null || Meshes.Count != 4 || Sprites is null || Sprites.Count != 4 || Files is null || Files.Count != 4 || StaticFronts is null)
        {
            throw new InvalidDataException("Effect210 requires its complete original resource inputs.");
        }
        NativeBattleEffectResourceValidation.ValidateTim(EmbeddedTim.Data, 9, "Effect210");
        for (int index = 0; index < ActAddresses.Length; index++)
        {
            NativeBattleGfAnimationSource source = Act(ActAddresses[index]);
            if (source.Address != ActAddresses[index] || source.Data.IsDefault || source.Data.Length != ActLengths[index] || Dword(source.Data, 0) != ActGeometryCounts[index])
            {
                throw new InvalidDataException("Effect210 ACT directory leaves its selected source.");
            }
            _ = new NativeBattleGfAnimationWorkspace(new byte[ActWorkspaceLengths[index]].ToImmutableArray()).Initialize7016B0(source, ActWorkspaceLengths[index]);
            for (int geometry = 0; geometry < ActGeometryCounts[index]; geometry++)
            {
                NativeBattleStaticMeshResource mesh = ReadGeometry(checked(source.Address + Dword(source.Data, 8 + geometry * 4)));
                if (NativeBattleEffectResourceValidation.ValidateGeometry(mesh.Bytes, "Effect210") != mesh.Bytes.Length)
                {
                    throw new InvalidDataException("Effect210 ACT geometry has trailing bytes.");
                }
            }
            uint selectors = source.Address == 0x1462010 ? MainSelectorsAddress : SelectorsAddress;
            foreach (byte selector in ReadStatic(selectors, ActGeometryCounts[index]))
            {
                if (selector != (byte)'0' && selector != (byte)'2' && selector != (byte)'3' && selector != (byte)'9')
                {
                    throw new NotSupportedException("Effect210 ACT selector has no selected consumer.");
                }
            }
        }
        for (int index = 0; index < MeshAddresses.Length; index++)
        {
            NativeBattleStaticMeshResource mesh = ReadMesh(MeshAddresses[index]);
            if (mesh.Address != MeshAddresses[index] || mesh.Bytes.IsDefault || mesh.Bytes.Length != MeshLengths[index] || NativeBattleEffectResourceValidation.ValidateMesh(mesh.Bytes, "Effect210") != mesh.Bytes.Length)
            {
                throw new InvalidDataException("Effect210 mesh leaves its selected physical extent.");
            }
        }
        for (int index = 0; index < SpriteAddresses.Length; index++)
        {
            NativeBattleModuleResource sprite = Sprite(SpriteAddresses[index]);
            if (sprite.Address != SpriteAddresses[index] || sprite.Bytes.IsDefault || sprite.Bytes.Length != SpriteLengths[index])
            {
                throw new InvalidDataException("Effect210 sprite leaves its selected frame directory.");
            }
            int frames = Word(sprite.Bytes, 8);
            for (int frame = 0; frame < frames; frame++)
            {
                _ = sprite.ProjectedFrame571C80(frame);
            }
        }
        if (Word(Camera.Data, 0) != 2 || Word(Camera.Data, 2) != 8 || Word(Camera.Data, 4) != CameraModelOffset || Word(Camera.Data, 6) != CameraLength)
        {
            throw new InvalidDataException("Effect210 camera header is invalid.");
        }
        NativeBattleCameraBank bank = new(Camera.Data.AsSpan().Slice(CameraModelOffset).ToArray().ToImmutableArray());
        for (byte selector = 0; selector < 8; selector++)
        {
            _ = bank.TrackOffset(selector);
        }
        foreach (int id in new[] { 704, 360, 361, 362 })
        {
            NativeBattleEffectFileAsset file = ReadFile(id);
            if (file.FileId != id || string.IsNullOrWhiteSpace(file.Name) || file.Data.IsDefaultOrEmpty)
            {
                throw new InvalidDataException("Effect210 requires its original streamed file inputs.");
            }
        }
        foreach ((uint address, int length) in StaticRanges)
        {
            _ = ReadStatic(address, length);
        }
    }

    private static uint Dword(ImmutableArray<byte> bytes, int offset) => offset < 0 || offset > bytes.Length - 4 ? throw new InvalidDataException("Effect210 DWORD read leaves its source.") : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset, 4));
    private static ushort Word(ImmutableArray<byte> bytes, int offset) => offset < 0 || offset > bytes.Length - 2 ? throw new InvalidDataException("Effect210 WORD read leaves its source.") : BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset, 2));
}
