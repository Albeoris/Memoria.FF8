using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleQuezacotlPathResourcesReader
{
    public static NativeBattleQuezacotlPathResources Read(byte[] executable)
    {
        return Read(new NativeExecutableMemory(executable));
    }

    public static NativeBattleQuezacotlPathResources Read(IGameNativeMemorySource memory)
    {
        NativeBattleQuezacotlPathResources resources = new(0x12AFE58, NativeBattleEffectStaticResourcesReader.Read(memory, 0x12AFE58, 1944));
        resources.Validate();
        return resources;
    }
}
