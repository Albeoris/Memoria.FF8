using System.Collections.Immutable;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleDuel274ResourcesReader
{
    public static ImmutableArray<NativeBattleEffectFileAsset> ReadFileNames(byte[] executable)
    {
        return NativeBattleEffectFileDirectoryReader.Read(executable, [715, 716]);
    }

    public static NativeBattleDuel274Resources Read(byte[] executable)
    {
        return Read(new NativeExecutableMemory(executable));
    }

    public static NativeBattleDuel274Resources Read(IGameNativeMemorySource memory)
    {
        ImmutableArray<NativeBattleSearchSpriteResource> sprites = new uint[] { 0x10E778C, 0x10E7958, 0x10E7A34, 0x10E7ADC, 0x10E7C54, 0x10E7868 }.Select(address => new NativeBattleSearchSpriteResource(address, NativeBattleEffectStaticResourcesReader.ReadProjectedSprite(memory, address))).ToImmutableArray();
        NativeBattleDuel274Resources result = new(memory.Read(NativeBattleDuel274Resources.Address, checked((int)(NativeBattleDuel274Resources.EndAddress - NativeBattleDuel274Resources.Address))).ToImmutableArray(), sprites) { Files = NativeBattleEffectFileDirectoryReader.Read(memory, [715, 716]), Meshes = new uint[] { 0x10E7E18, 0x10E9360, 0x10E9530 }.Select(address => NativeBattleEffectStaticResourcesReader.ReadMesh(memory, address)).ToImmutableArray() };
        result.Validate();
        return result;
    }
}

public sealed partial class GameAssets
{
    private NativeBattleDuel274Resources? nativeDuel274Resources;

    public NativeBattleDuel274Resources ReadNativeDuel274Resources()
    {
        if (nativeDuel274Resources is null)
        {
            using IFlArchive battle = OpenArchive("battle");
            NativeBattleDuel274Resources original = NativeBattleDuel274ResourcesReader.Read(ReadNativeMemory());
            nativeDuel274Resources = original with { Files = original.Files.Select(file => file with { Data = Read(battle, file.Name).ToImmutableArray() }).ToImmutableArray() };
        }
        return nativeDuel274Resources;
    }
}
