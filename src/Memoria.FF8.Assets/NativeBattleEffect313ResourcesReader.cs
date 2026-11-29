using System.Collections.Immutable;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect313Profile;
using static Memoria.FF8.Runtime.NativeBattleEffect313Resources;

namespace Memoria.FF8.Assets;

public static class NativeBattleEffect313ResourcesReader
{
    public static NativeBattleEffect313Resources Read(byte[] executable, NativeBattleEffectInitializerAsset mainTim)
    {
        return Read(new NativeExecutableMemory(executable), mainTim);
    }

    public static NativeBattleEffect313Resources Read(IGameNativeMemorySource memory, NativeBattleEffectInitializerAsset mainTim)
    {
        Dictionary<uint, ImmutableArray<byte>> fronts = StaticRanges.ToDictionary(range => range.Address, range => Bytes(range.Address, range.Length));
        fronts.Add(CameraAddress, Bytes(CameraAddress, 348));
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
        NativeBattleEffect313Resources result = new(mainTim, new("effect313-camera", fronts[CameraAddress]), meshes, sprites, fronts.ToImmutableDictionary());
        result.Validate();
        return result;

        ImmutableArray<byte> Bytes(uint address, int length) => memory.Read(address, length).ToImmutableArray();
    }
}

public sealed partial class GameAssets
{
    private NativeBattleEffect313Resources? nativeEffect313Resources;

    public NativeBattleEffect313Resources ReadNativeEffect313Resources()
    {
        if (nativeEffect313Resources is null)
        {
            using IFlArchive magic = OpenArchive("magic");
            nativeEffect313Resources = NativeBattleEffect313ResourcesReader.Read(ReadNativeMemory(), new("mag312.tim", Read(magic, "mag312.tim").ToImmutableArray()));
        }
        return nativeEffect313Resources;
    }
}
