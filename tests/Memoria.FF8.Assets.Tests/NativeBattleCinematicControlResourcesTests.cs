using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleCinematicControlResourcesTests
{
    [Fact]
    public void OchuDanceKeepsTheSelectedInitializerAndActorProgram()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleCinematicProfile profile = NativeBattleCinematicProfile.ForEffect(239);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([239])[238];
        Assert.Equal(0xA15A30u, binding.Entry);
        Assert.Equal(0xA15A00u, binding.Initializer);
        Assert.Equal(new[] { "mag238_b.00", "mag238_b.01" }, NativeBattleEffectInitializerPolicy.Assets(binding).Select(asset => asset.Name));
        Assert.Same(game.ReadNativeCinematicInitializationDirectories(239), binding.ScriptedInitializationDirectories);
        NativeBattleCinematicResources resources = Assert.IsType<NativeBattleCinematicResources>(binding.CinematicResources);
        resources.Validate();
        Assert.Equal(profile.InitializationAddress, resources.StaticAddress);
        Assert.Equal(profile.OwnerDirectoryAddress, resources.TextureProfile.OwnerDirectoryAddress);
        Assert.Equal(6, resources.TextureProfile.Count);
        _ = game.ReadNativeCinematicModelOperands(binding);
    }

    [Fact]
    public void ThunderStormKeepsTheSelectedInitializerAndStreamingOwners()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleCinematicProfile profile = NativeBattleCinematicProfile.ForEffect(18);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([18])[17];
        Assert.Equal(profile.Entry, binding.Entry);
        Assert.Equal(profile.Initializer, binding.Initializer);
        Assert.Equal(new[] { "mag017_b.00", "mag017_b.01" }, NativeBattleEffectInitializerPolicy.Assets(binding).Select(asset => asset.Name));
        Assert.Same(game.ReadNativeCinematicInitializationDirectories(18), binding.ScriptedInitializationDirectories);
        NativeBattleCinematicResources resources = Assert.IsType<NativeBattleCinematicResources>(binding.CinematicResources);
        resources.Validate();
        Assert.Equal(6, resources.TextureProfile.Count);
        Assert.NotNull(resources.Vibration);
        Assert.Equal(Enumerable.Range(profile.SourceBase, profile.LastSource - profile.SourceBase + 1), resources.Files.Where(file => file.FileId >= profile.SourceBase).Select(file => (int)file.FileId));
        _ = game.ReadNativeCinematicModelOperands(binding);
    }

    [Theory]
    [InlineData(18, 6, true)]
    [InlineData(248, 3, false)]
    public void OriginalControlModulesKeepTheirOwnDirectoriesAndVibrationAvailability(int effect, int textureCount, bool vibration)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleCinematicProfile profile = NativeBattleCinematicProfile.ForEffect(effect);
        NativeBattleCinematicResources resources = game.ReadNativeCinematicResources(effect);
        resources.Validate();
        Assert.Equal(textureCount, resources.TextureProfile.Count);
        Assert.Equal(profile.InitializationAddress, resources.StaticAddress);
        Assert.Equal(vibration, resources.Vibration is not null);
        Assert.Equal(profile.OwnerDirectoryAddress, resources.TextureProfile.OwnerDirectoryAddress);
        Assert.Equal(profile.QueueAddress, effect == 18 ? 0x2796EC0u : 0x27966D8u);
    }
}
