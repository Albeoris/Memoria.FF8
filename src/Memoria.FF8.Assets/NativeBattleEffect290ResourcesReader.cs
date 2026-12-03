using System.Collections.Immutable;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect290Profile;
using static Memoria.FF8.Runtime.NativeBattleEffect290Resources;

namespace Memoria.FF8.Assets;

public static class NativeBattleEffect290ResourcesReader
{
    public static string ReadFileName(byte[] executable)
    {
        return ReadFileName(new NativeExecutableMemory(executable));
    }

    internal static string ReadFileName(IGameNativeMemorySource memory) => NativeBattleEffectFileDirectoryReader.Read(memory, [360])[0].Name;

    public static NativeBattleEffect290Resources Read(byte[] executable, NativeBattleEffectInitializerAsset mainTim, NativeBattleEffectFileAsset file360)
    {
        return Read(new NativeExecutableMemory(executable), mainTim, file360);
    }

    internal static NativeBattleEffect290Resources Read(IGameNativeMemorySource memory, NativeBattleEffectInitializerAsset mainTim, NativeBattleEffectFileAsset file360)
    {
        string fileName = ReadFileName(memory);
        if (file360.FileId != 360 || file360.Name != fileName)
        {
            throw new InvalidDataException("Effect290 completion file disagrees with its original directory.");
        }
        Dictionary<uint, ImmutableArray<byte>> fronts = StaticRanges.ToDictionary(range => range.Address, range => Bytes(range.Address, range.Length));
        fronts.Add(CameraAddress, Bytes(CameraAddress, 192));
        fronts.Add(VibrationAddress, Bytes(VibrationAddress, 296));
        ImmutableDictionary<uint, NativeBattleGfAnimationSource> programmes = ActAddresses.Select((address, index) => new NativeBattleGfAnimationSource(address, Bytes(address, ActLengths[index]))).ToImmutableDictionary(source => source.Address);
        foreach (NativeBattleGfAnimationSource source in programmes.Values)
        {
            fronts.Add(source.Address, source.Data);
        }
        ImmutableDictionary<uint, NativeBattleStaticMeshResource> geometry = GeometryAddresses.Select((address, index) => new NativeBattleStaticMeshResource(0, address, Bytes(address, GeometryLengths[index]))).ToImmutableDictionary(source => source.Address);
        ImmutableDictionary<uint, NativeBattleStaticMeshResource> meshes = MeshAddresses.Select((address, index) => new NativeBattleStaticMeshResource(0, address, Bytes(address, MeshLengths[index]))).ToImmutableDictionary(source => source.Address);
        foreach (NativeBattleStaticMeshResource source in meshes.Values)
        {
            fronts.Add(source.Address, source.Bytes);
        }
        ImmutableDictionary<uint, NativeBattleModuleResource> sprites = SpriteAddresses.Select((address, index) => new NativeBattleModuleResource(0, address, 0, 0, Bytes(address, SpriteLengths[index]))).ToImmutableDictionary(source => source.Address);
        foreach (NativeBattleModuleResource source in sprites.Values)
        {
            fronts.Add(source.Address, source.Bytes);
        }
        NativeBattleModuleResource quads = new(0, SmokeSourceAddress, 0, 0, Bytes(SmokeSourceAddress, 328));
        fronts.Add(quads.Address, quads.Bytes);
        NativeBattleEffect290Resources result = new(mainTim, new("effect290-camera", fronts[CameraAddress]), new("effect290-vibration", fronts[VibrationAddress]), programmes, geometry, meshes, sprites, ImmutableDictionary<uint, NativeBattleModuleResource>.Empty.Add(SmokeSourceAddress, quads), ImmutableDictionary<int, NativeBattleEffectFileAsset>.Empty.Add(360, file360), fronts.ToImmutableDictionary());
        result.Validate();
        return result;

        ImmutableArray<byte> Bytes(uint address, int length) => memory.Read(address, length).ToImmutableArray();
    }
}

public sealed partial class GameAssets
{
    private NativeBattleEffect290Resources? nativeEffect290Resources;

    public NativeBattleEffect290Resources ReadNativeEffect290Resources()
    {
        if (nativeEffect290Resources is null)
        {
            IGameNativeMemorySource memory = ReadNativeMemory();
            using IFlArchive magic = OpenArchive("magic");
            using IFlArchive battle = OpenArchive("battle");
            string fileName = NativeBattleEffect290ResourcesReader.ReadFileName(memory);
            NativeBattleEffectFileAsset file360 = new(360, fileName, Read(battle, fileName).ToImmutableArray());
            nativeEffect290Resources = NativeBattleEffect290ResourcesReader.Read(memory, new("mag289.tim", Read(magic, "mag289.tim").ToImmutableArray()), file360);
        }
        return nativeEffect290Resources;
    }
}
