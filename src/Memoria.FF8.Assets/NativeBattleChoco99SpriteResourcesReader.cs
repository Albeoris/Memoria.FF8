using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeBattleChoco99SpriteResourcesReader
{
    public static NativeBattleChoco97SpriteResources Read(byte[] executable) => Read(new NativeExecutableMemory(executable));

    internal static NativeBattleChoco97SpriteResources Read(IGameNativeMemorySource memory) => NativeBattleChoco97SpriteResourcesReader.Read(memory, 0x1529FB4);
}

public sealed partial class GameAssets
{
    private NativeBattleChoco97SpriteResources? nativeChoco99Sprite;

    public NativeBattleChoco97SpriteResources ReadNativeChoco99SpriteResources() => nativeChoco99Sprite ??= NativeBattleChoco99SpriteResourcesReader.Read(ReadNativeMemory());
}
