using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect30Profile;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEffect30ResourcesTests
{
    [Fact]
    public void Counter_Laser_Eye_binds_the_selected_TIM_camera_and_beam_data()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([30])[29];
        Assert.Equal(Entry, binding.Entry);
        Assert.Equal(Initializer, binding.Initializer);
        Assert.Equal(new NativeBattleEffectInitializerResource("mag029.tim", InitializerGlobal), binding.InitializerResource);
        NativeBattleEffectInitializerAsset initializer = Assert.IsType<NativeBattleEffectInitializerAsset>(binding.InitializerAsset);
        Assert.Equal("mag029.tim", initializer.Name);
        Assert.NotEmpty(initializer.Data);
        NativeBattleEffect30Resources resources = Assert.IsType<NativeBattleEffect30Resources>(binding.Effect30Resources);
        Assert.Same(resources, game.ReadNativeEffect30Resources());
        resources.Validate();
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(CameraAddress, CameraLength), resources.Camera.Data.ToArray());
        Assert.Equal(memory.Read(SourceAddress, SourceLength), resources.Executable.Data.ToArray());
        foreach (var (address, mesh) in resources.Meshes)
        {
            Assert.Equal(memory.Read(address, mesh.Length), mesh.ToArray());
        }
    }
}
