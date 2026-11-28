using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleGastricJuice169ResourcesTests
{
    [Fact]
    public void SelectedEditionProvidesAllGastricJuiceBindings()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([169]).Single(candidate => candidate.Effect == 169);
        NativeBattleGastricJuice169Resources resources = Assert.IsType<NativeBattleGastricJuice169Resources>(binding.GastricJuice169Resources);
        Assert.Same(resources, game.ReadNativeGastricJuice169Resources());
        Assert.Equal(0xA20, resources.Mesh.Length);
        Assert.Equal(73 * 8, resources.SecondShape.Length);
        Assert.Equal(0x6E8, resources.Puddle.Length);
        Assert.Equal(3, resources.Sprites.Length);
        Assert.Equal(0x14C, NativeBattleStorageSnapshots.Capture(resources.Camera).Data.Length);
        Assert.NotEqual(0u, resources.Sound);
        Assert.Equal(12, resources.DripCounts.Length);
    }
}
