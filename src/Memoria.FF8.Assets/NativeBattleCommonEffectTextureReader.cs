using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private const string NativeCommonEffectTextureFile = "a8def.tim";
    private NativeBattleEffectInitializerAsset? nativeCommonEffectTexture;

    public NativeBattleEffectInitializerAsset ReadNativeCommonEffectTexture()
    {
        return nativeCommonEffectTexture ??= overrides is null
            ? ReadNativeCommonEffectTexture(resources)
            : new(NativeCommonEffectTextureFile, Read("battle", NativeCommonEffectTextureFile).ToImmutableArray());
    }

    public static NativeBattleEffectInitializerAsset ReadNativeCommonEffectTexture(ResourceService resources)
    {
        return new(NativeCommonEffectTextureFile, resources.Read(new ResourceKey("battle/" + NativeCommonEffectTextureFile)).ToImmutableArray());
    }
}
