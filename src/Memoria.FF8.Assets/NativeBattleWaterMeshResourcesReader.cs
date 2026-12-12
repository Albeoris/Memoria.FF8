using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleWaterMeshResourcesReader
{
    public static NativeBattleEffectHeapAllocation ReadResourceMap(byte[] executable)
    {
        return ReadResourceMap(new NativeExecutableMemory(executable));
    }

    internal static NativeBattleEffectHeapAllocation ReadResourceMap(IGameNativeImageSource memory)
    {
        NativeBattleWater222ResourcesReader.Binding(memory);
        return new("FF8_EN:186C8CC", NativeBattleEffectStaticResourcesReader.Read(memory, 0x186C8CC, 0x10));
    }
}

public sealed partial class GameAssets
{
    private NativeBattleEffectHeapAllocation? nativeWaterMeshResourceMap;

    public NativeBattleEffectHeapAllocation ReadNativeWaterMeshResourceMap()
    {
        if (nativeWaterMeshResourceMap is null)
        {
            IGameNativeImageSource memory = ReadNativeWaterImage();
            nativeWaterMeshResourceMap = NativeBattleWaterMeshResourcesReader.ReadResourceMap(memory);
        }
        return nativeWaterMeshResourceMap;
    }
}
