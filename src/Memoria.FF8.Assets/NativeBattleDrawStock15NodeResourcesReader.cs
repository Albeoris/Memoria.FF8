using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleDrawStock15NodeResourcesReader
{
    public static NativeBattleCuragaExecutableSource Read(byte[] executable)
    {
        return Read(new NativeExecutableMemory(executable));
    }

    public static NativeBattleCuragaExecutableSource Read(IGameNativeMemorySource memory)
    {
        return NativeBattleCuragaResourcesReader.ReadExecutableSource(memory, 15);
    }
}
