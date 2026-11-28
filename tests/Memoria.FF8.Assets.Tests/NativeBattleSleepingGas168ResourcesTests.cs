using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleSleepingGas168ResourcesTests
{
    [Fact]
    public void SelectedEditionProvidesSleepingGasBindings()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([168]).Single(candidate => candidate.Effect == 168);
        NativeBattleSleepingGas168Resources resources = Assert.IsType<NativeBattleSleepingGas168Resources>(binding.SleepingGas168Resources);
        Assert.Same(resources, game.ReadNativeSleepingGas168Resources());
        Assert.Equal(0x988, resources.Model.Length);
        Assert.Equal(0x178, NativeBattleStorageSnapshots.Capture(resources.Camera).Data.Length);
        Assert.NotEqual(0u, resources.Sound);
    }
}
