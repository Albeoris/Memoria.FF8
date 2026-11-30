using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEffect314ResourcesTests
{
    [Fact]
    public void Selected_resources_bind_the_native_particle_programmes_and_completion_files()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffect314Resources resources = game.ReadNativeEffect314Resources();
        resources.Validate();
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([314])[313];
        Assert.Equal(NativeBattleEffect314Profile.Entry, binding.Entry);
        Assert.Equal(NativeBattleEffect314Profile.Initializer, binding.Initializer);
        Assert.Same(resources, binding.Effect314Resources);
        Assert.Equal(new short[] { 0x168, 0x169 }, resources.CompletionFiles.Select(file => file.FileId));
        Assert.All(resources.CompletionFiles, file => Assert.NotEmpty(file.Data));
    }
}
