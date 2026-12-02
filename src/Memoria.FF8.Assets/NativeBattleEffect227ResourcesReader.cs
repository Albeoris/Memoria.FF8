using System.Collections.Immutable;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect227Profile;
using static Memoria.FF8.Runtime.NativeBattleEffect227Resources;

namespace Memoria.FF8.Assets;

public static class NativeBattleEffect227ResourcesReader
{
    public static NativeBattleEffect227Resources Read(byte[] executable, NativeBattleEffectInitializerAsset mainTim)
    {
        return Read(new NativeExecutableMemory(executable), mainTim);
    }

    internal static NativeBattleEffect227Resources Read(IGameNativeMemorySource memory, NativeBattleEffectInitializerAsset mainTim)
    {
        Dictionary<uint, ImmutableArray<byte>> fronts = StaticRanges.ToDictionary(range => range.Address, range => Bytes(range.Address, range.Length));
        fronts.Add(CameraAddress, Bytes(CameraAddress, 1504));
        fronts.Add(0x112D1C8, Bytes(0x112D1C8, 278));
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
        NativeBattleEffect227Resources result = new(mainTim, new("effect227-camera", fronts[CameraAddress]), new("effect227-vibration", fronts[0x112D1C8]), programmes, geometry, meshes, sprites, fronts.ToImmutableDictionary());
        result.Validate();
        return result;

        ImmutableArray<byte> Bytes(uint address, int length) => memory.Read(address, length).ToImmutableArray();
    }
}

public sealed partial class GameAssets
{
    private NativeBattleEffect227Resources? nativeEffect227Resources;

    public NativeBattleEffect227Resources ReadNativeEffect227Resources()
    {
        if (nativeEffect227Resources is null)
        {
            using IFlArchive magic = OpenArchive("magic");
            nativeEffect227Resources = NativeBattleEffect227ResourcesReader.Read(ReadNativeMemory(), new("mag226.tim", Read(magic, "mag226.tim").ToImmutableArray()));
        }
        return nativeEffect227Resources;
    }
}
