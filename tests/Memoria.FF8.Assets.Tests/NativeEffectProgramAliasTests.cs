using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeEffectProgramAliasTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(346, 144, "mag143.tim", "mag345.tim")]
    [InlineData(347, 103, "mag102.tim", "mag346.tim")]
    [InlineData(348, 104, "mag103.tim", "mag347.tim")]
    public void ReusesInstalledProgramWithOnlyItsSelectedTimReplaced(ushort effect, ushort sourceEffect, string stockName, string texture)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        byte[] alternate = assets.ReadResource(new ResourceKey($"magic/{stockName}"));
        alternate[^1] ^= 1;
        AssertSelectedAlias(directory, effect, sourceEffect, stockName, texture, alternate);
    }

    [Theory]
    [InlineData(346, 144, "mag143.tim", "mag345.tim")]
    [InlineData(347, 103, "mag102.tim", "mag346.tim")]
    [InlineData(348, 104, "mag103.tim", "mag347.tim")]
    public void ExternalCompanionTimPreservesTheOriginalProgramAndUploadLayout(ushort effect, ushort sourceEffect, string stockName, string texture)
    {
        string fixture = TestResources.FixturePath($"Assets.Tests.NativeEffectProgramAliasTests.{texture}");
        (string sourceHash, string aliasHash) = AssertSelectedAlias(TestResources.GameDirectory, effect, sourceEffect, stockName, texture, File.ReadAllBytes(fixture));
        output.WriteLine($"Effect {sourceEffect} {stockName} SHA256 {sourceHash}");
        output.WriteLine($"Effect {effect} {texture} SHA256 {aliasHash}");
    }

    [Fact]
    public void RejectsOccupiedAliasesAndMalformedOrIncompatibleTimData()
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        ResourceService resources = new(source);
        Assert.Throws<InvalidDataException>(() => NativeEffectProgramAliases.Validate(Rule(346, 0, "mag345.tim")));
        Assert.Throws<InvalidDataException>(() => NativeEffectProgramAliases.ValidateSelected(Rule(346, 347, "mag345.tim"), resources));
        Assert.Throws<InvalidDataException>(() => NativeEffectProgramAliases.Validate(Rule(346, 144, "../mag345.tim")));
        Assert.Throws<InvalidDataException>(() => NativeEffectProgramAliases.ValidateSelected(Rule(2, 144, "mag345.tim"), resources));
        Assert.Throws<InvalidDataException>(() => NativeEffectProgramAliases.ValidateTim(new byte[64]));

        byte[] incompatible = resources.Read(new ResourceKey("magic/mag143.tim"));
        incompatible[12] ^= 1;
        // The modified palette origin is structurally valid but belongs to different VRAM storage.
        NativeEffectProgramAliases.ValidateTim(incompatible);
        ResourceService selected = new(source);
        selected.Prepare(null, encodedResources: [new(new ResourceKey("magic/mag345.tim"), "tim", 1, "fixture", incompatible)]).Commit();
        Assert.Throws<InvalidDataException>(() => NativeEffectProgramAliases.ValidateSelected(Rule(346, 144, "mag345.tim"), selected));
    }

    private static (string SourceHash, string AliasHash) AssertSelectedAlias(string directory, ushort effect, ushort sourceEffect, string stockName, string texture, byte[] alternate)
    {
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        ResourceService resources = new(source);
        byte[] rule = Rule(effect, sourceEffect, texture);
        ResourceKey ruleKey = NativeEffectProgramAliases.Validate(rule);
        resources.Prepare(null, encodedResources: [new(ruleKey, NativeEffectProgramAliases.Contract, 1, "fixture", rule), new(new ResourceKey($"magic/{texture}"), "tim", 1, "fixture", alternate)]).Commit();
        Assert.Equal(ruleKey, NativeEffectProgramAliases.ValidateSelected(rule, resources));

        using GameAssets assets = new(directory, resources: resources);
        var catalog = assets.ReadNativeEffectCatalog();
        NativeBattleOriginalEffectState selected = NativeBattleOriginalEffects.Select(effect, catalog);
        Assert.Equal(effect, selected.RequestedEffect);
        Assert.Equal(effect, selected.Binding.Effect);
        var materialized = assets.ReadNativeEffectCatalogForEffects([sourceEffect, effect]);
        NativeBattleEffectBinding stock = materialized[sourceEffect - 1];
        NativeBattleOriginalEffectState hydrated = NativeBattleEffectResourceResolver.MaterializeSelected(selected, id => materialized[id - 1]);
        NativeBattleEffectBinding alias = hydrated.Binding;
        Assert.Equal(stockName, stock.InitializerAsset!.Name);
        Assert.Equal(texture, alias.InitializerAsset!.Name);
        Assert.Equal(alternate, alias.InitializerAsset.Data.ToArray());
        Assert.Equal(stock, alias with { Effect = sourceEffect, InitializerResource = stock.InitializerResource, InitializerAsset = stock.InitializerAsset });
        string sourceHash = Convert.ToHexString(SHA256.HashData(stock.InitializerAsset.Data.AsSpan()));
        string aliasHash = Convert.ToHexString(SHA256.HashData(alias.InitializerAsset.Data.AsSpan()));
        Assert.NotEqual(sourceHash, aliasHash);
        Assert.Equal(stock.InitializerResource!.GlobalAddress, alias.InitializerResource!.GlobalAddress);
        (NativeBattleEffectMemory memory, NativeBattleOriginalEffectState initialized) = NativeBattleOriginalEffects.Initialize(NativeBattleEffectMemory.FromColdProcess(), hydrated);
        NativeBattleEffectResourcePointer pointer = Assert.Single(initialized.ResourcePointers);
        Assert.Equal(stock.InitializerResource.GlobalAddress, pointer.GlobalAddress);
        Assert.Equal(alternate, memory.Arena!.Read(pointer.ArenaOffset, alternate.Length));
        return (sourceHash, aliasHash);
    }

    private static byte[] Rule(ushort effect, ushort sourceEffect, string texture)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, effect, operation = "native-program-alias", sourceEffect, texture });
    }
}
