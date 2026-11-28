using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleDrawStock15ResourcesReader
{
    public static NativeBattleDrawStock15Resources Read(byte[] executable)
    {
        return Read(new NativeExecutableMemory(executable));
    }

    public static NativeBattleDrawStock15Resources Read(IGameNativeMemorySource memory)
    {
        NativeBattleEffectHeapAllocation animation = new("FF8_EN:162AD54", NativeBattleEffectStaticResourcesReader.Read(memory, NativeBattleDrawStock15Profile.CameraAddress, 0x7CC));
        NativeBattleDrawStock15Resources result = new(animation, NativeBattleDrawStock15NodeResourcesReader.Read(memory), NativeBattleDrawStock15ParticleResourcesReader.Read(memory));
        result.Validate();
        return result;
    }
}

public sealed partial class GameAssets
{
    private NativeBattleDrawStock15Resources? nativeDrawStock15Resources;

    public NativeBattleDrawStock15Resources ReadNativeDrawStock15Resources()
    {
        return nativeDrawStock15Resources ??= NativeBattleDrawStock15ResourcesReader.Read(ReadNativeMemory());
    }
}
