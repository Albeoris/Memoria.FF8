using System.Text;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeEffectPresentationPolicyTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void Selected_rules_resolve_from_installed_effect_resources_and_keep_baseline_identities(string directoryVariable)
    {
        string? directory = Environment.GetEnvironmentVariable(directoryVariable);
        Assert.SkipUnless(Directory.Exists(directory), $"Select installed game data with {directoryVariable}.");
        using IResourceSource source = GameDataSourceFactory.Open(directory!);
        ResourceService service = new(source);
        service.Prepare(null, encodedResources:
        [
            Rule("""{"schemaVersion":1,"effect":59,"operation":"recovery-counters","recoveryCounters":{"targetRelease":8,"contact":12}}"""),
            Rule("""{"schemaVersion":1,"effect":58,"operation":"initializer-texture","texture":"mag032.tim"}"""),
            Rule("""{"schemaVersion":1,"effect":273,"operation":"target-pools","targetPools":{"targetCapacity":4,"particleStride":32}}"""),
            Rule("""{"schemaVersion":1,"effect":54,"operation":"camera-resource","camera":"fire"}"""),
            Rule("""{"schemaVersion":1,"effect":25,"operation":"camera-resource","camera":"zombie","element":64}"""),
            Rule("""{"schemaVersion":1,"effect":25,"operation":"initializer-texture","texture":"mag054-071.tim","element":64}"""),
            Rule("""{"schemaVersion":1,"effect":310,"operation":"camera-resource","camera":"white-wind"}"""),
            Rule("""{"schemaVersion":1,"effect":310,"operation":"sprite-radius","spriteRadius":{"statusAttack":251,"radius":1536}}"""),
            Rule("""{"schemaVersion":1,"effect":310,"operation":"status-sound","sound":300018}"""),
            Rule("""{"schemaVersion":1,"effect":310,"operation":"custom-fan-timing","resetCustomFanAge":true}"""),
            Rule("""{"schemaVersion":1,"effect":310,"operation":"custom-animation-keys","suppressCustomAnimationKey":true}"""),
            Rule("""{"schemaVersion":1,"effect":310,"operation":"texture-routes","textureRoutes":[{"battleStatusLow":32,"texture":"mag293.tim"},{"statusAttack":252,"texture":"mag279.tim"},{"command":32,"texture":"mag279.tim"},{"element":128,"texture":"mag308.tim"},{"statusAttack":251,"texture":"mag031.tim"}]}""")
        ]).Commit();
        using GameAssets game = new(directory!, resources: service);
        var catalog = game.ReadNativeEffectCatalogForEffects([25, 51, 54, 58, 59, 273, 310]);
        var cura = catalog.Single(binding => binding.Effect == 25);
        Assert.Equal("mag024-050.tim", cura.InitializerResource!.Name);
        Assert.Equal("mag054-071.tim", cura.PresentationVariant!.Texture!.Name);
        Assert.Equal((byte)64, cura.PresentationVariant.TextureElement);
        Assert.Equal((byte)64, cura.PresentationVariant.CameraElement);
        Assert.Equal("zombie-camera", cura.PresentationVariant.Camera!.Identity);
        Assert.Null(catalog.Single(binding => binding.Effect == 51).PresentationVariant);
        Assert.Equal("fire-camera", catalog.Single(binding => binding.Effect == 54).PresentationVariant!.Camera!.Identity);
        var elixir = catalog.Single(binding => binding.Effect == 58);
        Assert.Equal("mag057-058.tim", elixir.InitializerResource!.Name);
        Assert.Equal("mag032.tim", elixir.PresentationVariant!.Texture!.Name);
        Assert.Equal(new NativeBattleRecoveryCounters(8, 12), catalog.Single(binding => binding.Effect == 59).RecoveryResources!.Counters);
        Assert.Equal(new NativeBattleMadRushTaskLayout(4, 32), catalog.Single(binding => binding.Effect == 273).MadRush273Resources!.TaskLayout);
        var holyWar = catalog.Single(binding => binding.Effect == 310);
        Assert.Equal("white-wind-camera", holyWar.PresentationVariant!.Camera!.Identity);
        Assert.Equal(new[] { "mag293.tim", "mag279.tim", "mag279.tim", "mag308.tim", "mag031.tim" }, holyWar.PresentationVariant.TextureRoutes.Select(route => route.Asset.Name));
        Assert.Equal(new NativeBattleEffectSpriteRadius(251, 1536), holyWar.HeroResources!.SpriteRadius);
        Assert.Equal(300018u, holyWar.HeroResources.StatusSound);
        Assert.True(holyWar.HeroResources.ResetCustomFanAge);
        Assert.False(holyWar.HeroResources.Main.Data.AsSpan().Slice(0x634, 4).SequenceEqual(holyWar.HeroResources.CustomAnimation!.Data.AsSpan().Slice(0x634, 4)));
        Assert.Equal(new byte[4], holyWar.HeroResources.CustomAnimation.Data.AsSpan().Slice(0x6BC, 4).ToArray());
    }

    private static EncodedResource Rule(string json)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        return new(NativeEffectPresentationPolicies.Validate(bytes), "json", 1, "fixture", bytes);
    }
}
