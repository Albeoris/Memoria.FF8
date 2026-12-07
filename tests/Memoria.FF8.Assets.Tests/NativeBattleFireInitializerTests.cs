using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleFireInitializerTests
{
    [Fact]
    public void InstalledFireCatalogRetainsItsSelectedSingleTargetParticleSchedule()
    {
        using IResourceSource source = GameDataSourceFactory.Open(TestResources.GameDirectory);
        ResourceService service = new(source);
        byte[] bytes = """{"schemaVersion":1,"operation":"single-target-particle-delay","effect":2,"singleTargetParticleDelay":{"randomRange":3,"indexStep":1}}"""u8.ToArray();
        service.Prepare(null, encodedResources: [new EncodedResource(NativeEffectPresentationPolicies.Validate(bytes), "json", 1, "fixture", bytes)]).Commit();
        using GameAssets assets = new(TestResources.GameDirectory, resources: service);
        Assert.Equal(new NativeBattleParticleDelay(3, 1), assets.ReadNativeEffectCatalog()[1].SingleTargetParticleDelay);
    }

    [Fact]
    public void InstalledFireInitializerLoadsTheOriginalMagicArchiveResourceWithoutInventedIoTiming()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeBattleEffectBinding fire = assets.ReadNativeEffectCatalog()[1];
        Assert.Equal(0x629880u, fire.Initializer);
        Assert.Equal(0x6298A0u, fire.Entry);
        Assert.Equal("mag001.tim", fire.InitializerAsset!.Name);
        Assert.Equal(132640, fire.InitializerAsset.Data.Length);
        NativeBattleOriginalEffectState selected = NativeBattleOriginalEffects.Select(2, assets.ReadNativeEffectCatalog());
        (NativeBattleEffectMemory memory, NativeBattleOriginalEffectState effect) = NativeBattleOriginalEffects.Initialize(assets.ReadColdProcessNativeBattleMemory().EffectMemory!, selected);
        Assert.Equal(fire.InitializerAsset.Data.Length, memory.Cursor);
        Assert.Equal(fire.InitializerAsset.Data.ToArray(), memory.Arena!.Read(0, memory.Cursor));
        Assert.Equal(new NativeBattleEffectResourcePointer(0x24CBD68, 0), Assert.Single(effect.ResourcePointers));
        Assert.Null(effect.ReturnedDescriptor);
    }
}
