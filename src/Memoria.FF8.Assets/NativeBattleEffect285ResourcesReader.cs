using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect285Resources;

namespace Memoria.FF8.Assets;

public static class NativeBattleEffect285ResourcesReader
{
    public static string ReadFileName(byte[] executable)
    {
        return ReadFileName(new NativeExecutableMemory(executable));
    }

    internal static string ReadFileName(IGameNativeMemorySource memory)
    {
        uint address = BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(0xB84CCC + 360 * 4, 4));
        byte[] bytes = memory.Read(address, 128);
        int end = bytes.AsSpan().IndexOf((byte)0);
        return end > 0 ? Encoding.ASCII.GetString(bytes.AsSpan(0, end)) : throw new InvalidDataException("Effect285 file input has no original directory name.");
    }

    public static NativeBattleEffect285Resources Read(byte[] executable, NativeBattleEffectInitializerAsset mainTim, NativeBattleEffectFileAsset file360)
    {
        return Read(new NativeExecutableMemory(executable), mainTim, file360);
    }

    internal static NativeBattleEffect285Resources Read(IGameNativeMemorySource memory, NativeBattleEffectInitializerAsset mainTim, NativeBattleEffectFileAsset file360)
    {
        string fileName = ReadFileName(memory);
        if (file360.FileId != 360 || file360.Name != fileName)
        {
            throw new InvalidDataException("Effect285 completion file disagrees with its original directory.");
        }
        Dictionary<uint, ImmutableArray<byte>> fronts = StaticRanges.ToDictionary(range => range.Address, range => Bytes(range.Address, range.Length));
        ImmutableDictionary<uint, NativeBattleGfAnimationSource> programmes = ActAddresses.Select((address, index) => new NativeBattleGfAnimationSource(address, Bytes(address, ActLengths[index]))).ToImmutableDictionary(source => source.Address);
        foreach (NativeBattleGfAnimationSource source in programmes.Values)
        {
            fronts.Add(source.Address, source.Data);
        }
        ImmutableDictionary<uint, NativeBattleStaticMeshResource> geometry = GeometryAddresses.Select((address, index) => new NativeBattleStaticMeshResource(0, address, Bytes(address, GeometryLengths[index]))).ToImmutableDictionary(source => source.Address);
        ImmutableDictionary<uint, NativeBattleModuleResource> sprites = SpriteAddresses.Select((address, index) => new NativeBattleModuleResource(0, address, 0, 0, Bytes(address, SpriteLengths[index]))).ToImmutableDictionary(source => source.Address);
        foreach (NativeBattleModuleResource source in sprites.Values)
        {
            fronts.Add(source.Address, source.Bytes);
        }
        NativeBattleEffect285Resources result = new(mainTim, programmes, geometry, sprites, ImmutableDictionary<int, NativeBattleEffectFileAsset>.Empty.Add(360, file360), fronts.ToImmutableDictionary());
        result.Validate();
        return result;

        ImmutableArray<byte> Bytes(uint address, int length) => memory.Read(address, length).ToImmutableArray();
    }
}

public sealed partial class GameAssets
{
    private NativeBattleEffect285Resources? nativeEffect285Resources;

    public NativeBattleEffect285Resources ReadNativeEffect285Resources()
    {
        if (nativeEffect285Resources is null)
        {
            IGameNativeMemorySource memory = ReadNativeMemory();
            using IFlArchive magic = OpenArchive("magic");
            using IFlArchive battle = OpenArchive("battle");
            string fileName = NativeBattleEffect285ResourcesReader.ReadFileName(memory);
            NativeBattleEffectFileAsset file360 = new(360, fileName, Read(battle, fileName).ToImmutableArray());
            nativeEffect285Resources = NativeBattleEffect285ResourcesReader.Read(memory, new("mag284.tim", Read(magic, "mag284.tim").ToImmutableArray()), file360);
        }
        return nativeEffect285Resources;
    }
}
