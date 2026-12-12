using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleReverse94ResourcesReader
{
    public static NativeBattleRecover93Resources Read(byte[] executable) => NativeBattleRecover93ResourcesReader.Read(executable, NativeBattleAngeloRestorationProfile.Reverse94);

    internal static NativeBattleRecover93Resources Read(IGameNativeMemorySource memory) => NativeBattleRecover93ResourcesReader.Read(memory, NativeBattleAngeloRestorationProfile.Reverse94);
}

public sealed partial class GameAssets
{
    private NativeBattleRecover93Resources? nativeReverse94Resources;
    public NativeBattleRecover93Resources ReadNativeReverse94Resources() => nativeReverse94Resources ??= NativeBattleReverse94ResourcesReader.Read(ReadNativeMemory());
}
