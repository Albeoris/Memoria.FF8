using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleBeamLaser134ResourcesTests
{
    [Fact]
    public void Native_binding_uses_the_selected_camera_and_ACT_payloads()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([134])[133];
        NativeBattleBeamLaser134Resources resources = Assert.IsType<NativeBattleBeamLaser134Resources>(binding.BeamLaser134Resources);
        Assert.Same(resources, game.ReadNativeBeamLaser134Resources());
        NativeBattleEffectInitializerAsset initializer = Assert.IsType<NativeBattleEffectInitializerAsset>(binding.InitializerAsset);
        Assert.Equal("mag133.tim", initializer.Name);
        Assert.NotEmpty(initializer.Data);
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(0x1207680, 0x128), resources.Camera.Data.ToArray());
        Assert.Equal(5, resources.Acts.Length);
        foreach (NativeBattleGfAnimationSource act in resources.Acts)
        {
            Assert.Equal(memory.Read(act.Address, act.Data.Length), act.Data.ToArray());
        }
    }
}
