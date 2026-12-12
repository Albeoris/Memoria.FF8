using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets.Tests;

public sealed class BattleStageResidencyInstalledTests
{
    [Fact]
    public void InstalledArenaCyclingReleasesRetiredTexturesAndKeepsOverlappingConsumersLive()
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        ResourceService resources = new(source);
        using BattleAssets assets = new(directory, resources);
        int[] encounters = [514, 87, 89, 91, 92, 83, 27, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42];
        int firstId = assets.LoadEncounter(encounters[0]).StageId;
        using BattleResourceLease<BattleStage> first = assets.AcquireStage(firstId);
        using BattleResourceLease<BattleStage> overlapping = assets.AcquireStage(firstId);
        BattleStage original = first.Value;
        AssetHandle<TextureValue> page = original.NativePages.Values.First();
        for (int cycle = 0; cycle < 2; cycle++)
        {
            foreach (int encounter in encounters)
            {
                using BattleResourceLease<BattleStage> current = assets.AcquireStage(assets.LoadEncounter(encounter).StageId);
                Assert.NotEmpty(current.Value.NativePages);
            }
            string[] residentStages = resources.CaptureTextureContextsForPreparation().Where(context => context.Key.Owner.Path.StartsWith("battle/a0stg", StringComparison.Ordinal)).Select(context => context.Key.Owner.Path).Distinct().ToArray();
            Assert.InRange(residentStages.Length, 1, 3);
            Assert.Same(original, overlapping.Value);
        }
        ReplacePage replacement = new(page.TextureKey!.Value);
        resources.Prepare(replacement).Commit();
        Assert.Same(replacement.Image, page.Value.Image);
        Assert.Same(page, overlapping.Value.NativePages.Values.First());
        TestContext.Current.TestOutputHelper!.WriteLine($"Arena residency after two cycles: {resources.ResidentTextureCount} texture bindings; managed bytes after collection: {GC.GetTotalMemory(true)}.");
    }

    private sealed class ReplacePage(TextureKey selected) : ITextureReplacementResolver
    {
        internal PixelImage Image { get; } = new(256, 256);
        public TextureReplacement? Resolve(TextureBuildContext context) => context.Key == selected ? new(Image, "test:arena", context.LogicalWidth, context.LogicalHeight) : null;
    }

    [Fact]
    public void EnemyConsumersAndUnscopedPartyOrPreviewMaterialsSurviveRetiredEnemyChurn()
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        ResourceService resources = new(source);
        using BattleAssets assets = new(directory, resources);
        int[] encounters = [514, 87, 89, 91, 83, 27, 29, 31, 34, 36, 38, 41];
        int[] models = encounters.SelectMany(id => assets.LoadEncounter(id).Enemies).Where(enemy => enemy.IsEnemyModel).Select(enemy => enemy.ModelId).Distinct().ToArray();
        using BattleResourceLease<BattleModel> first = assets.AcquireEnemy(models[0]);
        using BattleResourceLease<BattleModel> overlap = assets.AcquireEnemy(models[0]);
        BattleModel active = first.Value;
        BattleModel preview = assets.LoadEnemy(models[1]);
        BattleModel party = assets.LoadPlayer(0);
        PixelImage partyTexture = party.Textures[0];
        ResourceTextureList activeTextures = Assert.IsType<ResourceTextureList>(active.Textures);
        TextureKey activeKey = activeTextures.TextureKeys[0];
        foreach (int modelId in models)
        {
            using BattleResourceLease<BattleModel> current = assets.AcquireEnemy(modelId);
        }
        int residentEnemies = resources.CaptureTextureContextsForPreparation().Where(context => context.Key.Owner.Path.StartsWith("battle/c0m", StringComparison.Ordinal)).Select(context => context.Key.Owner.Path).Distinct().Count();
        Assert.InRange(residentEnemies, 1, 6);
        ReplacePage replacement = new(activeKey);
        resources.Prepare(replacement).Commit();
        Assert.Same(replacement.Image, activeTextures[0]);
        Assert.Same(active, overlap.Value);
        Assert.Same(preview, assets.LoadEnemy(models[1]));
        Assert.NotSame(partyTexture, party.Textures[0]);
        Assert.Equal(partyTexture.Pixels, party.Textures[0].Pixels);
    }
}
