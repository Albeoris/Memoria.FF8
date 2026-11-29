using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleUltrasonic152ResourcesTests
{
    [Fact]
    public void SelectedEditionProvidesOriginalUltrasonicBindings()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([152])[151];
        NativeBattleUltrasonic152Resources resources = Assert.IsType<NativeBattleUltrasonic152Resources>(binding.Ultrasonic152Resources);

        Assert.Same(resources, game.ReadNativeUltrasonic152Resources());
        Assert.Equal(0x270, resources.Ring.Length);
        Assert.Equal(new uint[] { 0xDBE5CC, 0xDBE420, 0xDBE814, 0xDBE904 }, resources.Sprites.Select(sprite => sprite.Address));
        Assert.Equal(10, resources.Colors.Length);
        Assert.Equal(0xB0, resources.Camera.Data.Length);
    }
}
