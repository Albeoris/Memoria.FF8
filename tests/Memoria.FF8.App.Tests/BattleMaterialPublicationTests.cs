using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleMaterialPublicationTests
{
    [Fact]
    public void StageMaterialPublicationSurvivesUnrelatedTextureRevisionsAndRefreshesWhenTheMaterialChanges()
    {
        const int stageId = 101;
        using IResourceSource source = GameDataSourceFactory.Open(TestResources.GameDirectory);
        ResourceService resources = new(source);
        using BattleAssets assets = new(TestResources.GameDirectory, resources);
        BattleStage stage = assets.LoadStage(stageId);
        var entry = stage.NativePages.First();
        TextureKey page = entry.Value.TextureKey!.Value;
        TextureKey unrelated = new(new ResourceKey("probe/unrelated-texture"), "image");
        PixelImage first = new(256, 256);
        PixelImage animated = new(256, 256);
        TextureAnimation animation = new([first, animated], 100);
        resources.Prepare(new StageMaterial(page, new(first, "authored-test-page", 256, 256) { Animation = animation })).Commit();
        resources.GetTexture(new(unrelated, resources.Source, 0, "test", 1, 1, () => new PixelImage(1, 1)));
        BattleScenePresentation scene = new(assets, new() { StageId = stageId });
        NativeBattlePreparedPresentation native = new(0, 0, 0, false, new(NativeBattleResolvedCommandList.Empty, []), null, null, null, null, [], stageId, 0, [], null);
        IReadOnlyList<NativeBattleTextureReplacement> initial = scene.NativeModelReplacements(native);
        Assert.Contains(initial, row => row.Page == entry.Key.Page && ReferenceEquals(row.Image, first));

        long originalGeneration = resources.Generation;
        long catalogGeneration = resources.CatalogGeneration;
        resources.GetTexture(new(unrelated, resources.Source, 1, "test", 1, 1, () => new PixelImage(1, 1)));
        Assert.Equal(originalGeneration + 1, resources.Generation);
        Assert.Equal(catalogGeneration, resources.CatalogGeneration);
        Assert.Same(initial, scene.NativeModelReplacements(native));

        int later = Enumerable.Range(1, 100).First(callback => ReferenceEquals(animation.At(BattlePresentationTiming.ElapsedForCallbacks(callback)), animated));
        IReadOnlyList<NativeBattleTextureReplacement> advanced = scene.NativeModelReplacements(native with { Callback = later });
        Assert.NotSame(initial, advanced);
        Assert.Contains(advanced, row => row.Page == entry.Key.Page && ReferenceEquals(row.Image, animated));

        PixelImage changed = new(256, 256);
        resources.Prepare(new StageMaterial(page, new(changed, "updated-test-page", 256, 256))).Commit();
        IReadOnlyList<NativeBattleTextureReplacement> updated = scene.NativeModelReplacements(native with { Callback = later });
        Assert.NotSame(advanced, updated);
        Assert.Contains(updated, row => row.Page == entry.Key.Page && ReferenceEquals(row.Image, changed));
    }

    private sealed class StageMaterial(TextureKey key, TextureReplacement replacement) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context) => context.Key == key ? replacement : null;
    }
}
