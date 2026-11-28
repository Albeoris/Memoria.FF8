using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleSleep145ResourcesTests
{
    [Fact]
    public void SelectedEditionProvidesSleepBindings()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([145]).Single(candidate => candidate.Effect == 145);
        NativeBattleSleep145Resources resources = Assert.IsType<NativeBattleSleep145Resources>(binding.Sleep145Resources);
        Assert.Same(resources, game.ReadNativeSleep145Resources());
        Assert.Equal(0x498, resources.Bubble.Length);
        Assert.Equal(0x83C, NativeBattleStorageSnapshots.Capture(resources.Camera).Data.Length);
        Assert.NotEqual(0u, resources.Sound);
    }
}
