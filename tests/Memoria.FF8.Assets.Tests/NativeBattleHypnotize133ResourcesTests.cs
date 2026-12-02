using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleHypnotize133ResourcesTests
{
    [Fact]
    public void Native_binding_uses_the_selected_camera_and_ACT_payloads()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([133])[132];
        NativeBattleHypnotize133Resources resources = Assert.IsType<NativeBattleHypnotize133Resources>(binding.Hypnotize133Resources);
        Assert.Same(game.ReadNativeHypnotize133Resources(), resources);
        NativeBattleEffectInitializerAsset initializer = Assert.IsType<NativeBattleEffectInitializerAsset>(binding.InitializerAsset);
        Assert.Equal("mag132.tim", initializer.Name);
        Assert.Equal(165920, initializer.Data.Length);

        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(0x1212A30, 0xAC), resources.Camera.Data.ToArray());
        Assert.Equal(8, resources.AnchoredActs.Length);
        Assert.Equal(8, resources.FadingActs.Length);
        foreach (NativeBattleGfAnimationSource act in resources.AnchoredActs.Concat(resources.FadingActs).Append(resources.MainAct))
        {
            Assert.Equal(memory.Read(act.Address, act.Data.Length), act.Data.ToArray());
        }
    }
}
