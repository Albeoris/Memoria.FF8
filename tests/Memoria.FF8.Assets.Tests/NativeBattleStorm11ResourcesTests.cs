using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleStorm11ResourcesTests
{
    [Fact]
    public void SelectedEditionProvidesOriginalStormBreathSources()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([11])[10];
        NativeBattleStorm11Resources resources = Assert.IsType<NativeBattleStorm11Resources>(binding.Storm11Resources);

        Assert.Same(resources, game.ReadNativeStorm11Resources());
        Assert.Equal(0x2588, resources.Stream.Length);
        Assert.Equal(0x13693D0u, resources.Mouth.Address);
        Assert.Equal(0x13686C4u, resources.Cone.Address);
        Assert.Equal(10, resources.MouthFlags.Length);
        Assert.Equal(3, resources.ConeFlags.Length);
        Assert.Equal(4, resources.Sprites.Length);
        Assert.Equal(0x188, resources.Camera.Data.Length);
    }
}
