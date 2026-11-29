using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleUltraWaves154ResourcesTests
{
    [Fact]
    public void SelectedEditionProvidesOriginalCaterchipillarUltraWavesBindings()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([154])[153];
        NativeBattleUltraWaves154Resources resources = Assert.IsType<NativeBattleUltraWaves154Resources>(binding.UltraWaves154Resources);

        Assert.Same(resources, game.ReadNativeUltraWaves154Resources());
        Assert.Equal(0xDBAAC8u, resources.Ring.Address);
        Assert.NotEmpty(resources.Ring.Bytes);
        Assert.Equal(0x1B8, resources.Camera.Data.Length);
        Assert.Equal(35, resources.WarpColors.Length);
        Assert.Equal(16, resources.RingColors.Length);
        Assert.Equal(8, resources.EmitterVectors.Length);
        Assert.Equal(8, resources.StageDraw.Length);
        Assert.Equal(48, resources.CapturePackets.Length);
    }
}
