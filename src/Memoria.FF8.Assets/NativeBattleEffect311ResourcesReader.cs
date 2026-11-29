using System.Buffers.Binary;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleEffect311ResourcesReader
{
    public static NativeBattleEffect311Resources Read(byte[] executable)
    {
        return Read(new NativeExecutableMemory(executable));
    }

    public static NativeBattleEffect311Resources Read(IGameNativeMemorySource memory)
    {
        var bank = NativeBattleEffectStaticResourcesReader.Read(memory, NativeBattleEffect311Resources.Address, NativeBattleEffect311Resources.Length);
        NativeBattleEffectHeapAllocation animation = new("FF8_EN:1020D20", NativeBattleEffectStaticResourcesReader.Read(memory, 0x1020D20, 0x324));
        uint wrapper = BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(0xC7EFB4, 4));
        uint callback = BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(0xC7EFA0, 4));
        NativeBattleModuleResource sprite = new(0, 0x101AF28, wrapper, callback, NativeBattleEffectStaticResourcesReader.ReadProjectedSprite(memory, 0x101AF28));
        return new(bank, animation, sprite, BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(0x1021044, 4)));
    }
}

public sealed partial class GameAssets
{
    private NativeBattleEffect311Resources? nativeEffect311Resources;
    public NativeBattleEffect311Resources ReadNativeEffect311Resources()
    {
        return nativeEffect311Resources ??= NativeBattleEffect311ResourcesReader.Read(ReadNativeMemory());
    }
}
