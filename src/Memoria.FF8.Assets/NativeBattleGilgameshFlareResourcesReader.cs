using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleGilgameshFlareResourcesReader
{
    public static NativeBattleGilgameshFlareResources Read(byte[] executable) => Read(new NativeExecutableMemory(executable));

    public static NativeBattleGilgameshFlareResources Read(IGameNativeMemorySource memory)
    {
        NativeBattleGilgameshFlareResources resources = new(NativeBattleEffectStaticResourcesReader.ReadMesh(memory, 0xCCE5DCu), NativeBattleEffectStaticResourcesReader.ReadMesh(memory, 0xCCEC5Cu));
        resources.Validate();
        return resources;
    }
}

public sealed partial class GameAssets
{
    private NativeBattleGilgameshFlareResources? nativeGilgameshFlareResources;

    public NativeBattleGilgameshFlareResources ReadNativeGilgameshFlareResources() => nativeGilgameshFlareResources ??= NativeBattleGilgameshFlareResourcesReader.Read(ReadNativeMemory());
}
