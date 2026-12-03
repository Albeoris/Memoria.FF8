using System.Collections.Immutable;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect287Profile;
using static Memoria.FF8.Runtime.NativeBattleEffect287Resources;

namespace Memoria.FF8.Assets;

public static class NativeBattleEffect287ResourcesReader
{
    public static string ReadFileName(byte[] executable)
    {
        return ReadFileName(new NativeExecutableMemory(executable));
    }

    public static string ReadFileName(IGameNativeMemorySource memory) => NativeBattleEffectFileDirectoryReader.Read(memory, [360])[0].Name;

    public static NativeBattleEffect287Resources Read(byte[] executable, NativeBattleEffectFileAsset file360)
    {
        return Read(new NativeExecutableMemory(executable), file360);
    }

    public static NativeBattleEffect287Resources Read(IGameNativeMemorySource memory, NativeBattleEffectFileAsset file360)
    {
        string fileName = ReadFileName(memory);
        if (file360.FileId != 360 || file360.Name != fileName)
        {
            throw new InvalidDataException("Effect287 completion file disagrees with its original directory.");
        }
        Dictionary<uint, ImmutableArray<byte>> fronts = StaticRanges.ToDictionary(range => range.Address, range => Bytes(range.Address, range.Length));
        fronts.Add(CameraAddress, Bytes(CameraAddress, 668));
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
        NativeBattleEffect287Resources result = new(new("effect287-main", Bytes(FirstTimAddress, 168480)), new("effect287-secondary", Bytes(SecondTimAddress, 16928)), new("effect287-camera", fronts[CameraAddress]), programmes, geometry, meshes, sprites, ImmutableDictionary<int, NativeBattleEffectFileAsset>.Empty.Add(360, file360), fronts.ToImmutableDictionary());
        result.Validate();
        return result;

        ImmutableArray<byte> Bytes(uint address, int length) => memory.Read(address, length).ToImmutableArray();
    }
}

public sealed partial class GameAssets
{
    private NativeBattleEffect287Resources? nativeEffect287Resources;

    public NativeBattleEffect287Resources ReadNativeEffect287Resources()
    {
        if (nativeEffect287Resources is null)
        {
            IGameNativeMemorySource memory = ReadNativeMemory();
            using IFlArchive battle = OpenArchive("battle");
            string fileName = NativeBattleEffect287ResourcesReader.ReadFileName(memory);
            NativeBattleEffectFileAsset file360 = new(360, fileName, Read(battle, fileName).ToImmutableArray());
            nativeEffect287Resources = NativeBattleEffect287ResourcesReader.Read(memory, file360);
        }
        return nativeEffect287Resources;
    }
}
