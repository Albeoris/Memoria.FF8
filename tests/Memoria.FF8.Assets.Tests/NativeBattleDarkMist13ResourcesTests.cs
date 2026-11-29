using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleDarkMist13ResourcesTests
{
    [Fact]
    public void SelectedEditionProvidesTheOriginalDarkMistGeometryAndSources()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([13])[12];
        NativeBattleDarkMist13Resources resources = Assert.IsType<NativeBattleDarkMist13Resources>(binding.DarkMist13Resources);

        Assert.Same(resources, game.ReadNativeDarkMist13Resources());
        Assert.Equal(0x16A8, resources.Swirl.Length);
        Assert.Equal(8 + 144 * 8, resources.Ring.Length);
        Assert.Equal(0xE28, resources.Cloud.Length);
        Assert.Equal(4, resources.Sprites.Length);
        Assert.Equal(10, resources.StreamVectors.Length);
        Assert.Equal(0xD0, resources.Camera.Data.Length);
    }
}
