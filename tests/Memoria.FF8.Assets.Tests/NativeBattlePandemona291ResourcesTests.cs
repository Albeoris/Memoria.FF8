using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattlePandemona291ResourcesTests
{
    [Fact]
    public void SelectedPandemonaBindingIncludesItsCompleteNativeFileDirectoryAndStaticData()
    {
        string directory = TestResources.GameDirectory;
        string loose = Path.Combine(directory, "DEMASTER_EXP");
        using RemasteredGameDataSource? source = Directory.Exists(loose) ? new(directory) : null;
        if (source is not null)
        {
            string[] paths = ["data/lang-en/battle.fl", "data/lang-en/battle.fi", "data/lang-en/battle.fs"];
            Assert.All(paths, path => Assert.True(File.Exists(Path.Combine(loose, path))));
            source.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile(path, path, 1, () => File.OpenRead(Path.Combine(loose, path)))));
            source.SealLooseData();
        }

        using GameAssets game = new(directory, resources: source is null ? null : new ResourceService(source, "en"));
        NativeBattleEffectBinding binding = Assert.Single(game.ReadNativeEffectCatalogForEffects([291]), entry => entry.Effect == 291);
        NativeBattlePandemona291Resources resources = Assert.IsType<NativeBattlePandemona291Resources>(binding.Pandemona291Resources);
        Assert.Same(game.ReadNativePandemona291Resources(), resources);
        resources.Validate();
        Assert.Equal(0x31620, resources.FirstTim.Data.Length);
        Assert.Equal(0x2220, resources.SecondTim.Data.Length);
        Assert.Equal(Enumerable.Range(719, 8).Concat([360, 361, 362]), resources.Files.Select(file => (int)file.FileId));
        Assert.All(resources.Files, file =>
        {
            Assert.NotEmpty(file.Name);
            Assert.NotEmpty(file.Data);
        });
        bool remastered = game.Resources.Source.Edition == GameDataEdition.Remastered;
        Assert.Equal(remastered, resources.UsesRemasteredWorkspace);
        NativeBattleEffectFileAsset model = resources.Files.Single(file => file.FileId == 722);
        Assert.Equal(remastered ? 0x1DD3C : 0x12B48, model.Data.Length);
        int skeleton = NativeBattleDatDirectory.Section(model.Data.AsSpan(), 0);
        int geometry = NativeBattleDatDirectory.Section(model.Data.AsSpan(), 1);
        int animations = NativeBattleDatDirectory.Section(model.Data.AsSpan(), 2);
        NativeBattleRawMesh mesh = Assert.Single(NativeBattleRawGeometryReader.Read(model.Data.AsSpan().Slice(geometry, animations - geometry).ToArray(), model.Data[skeleton]));
        Assert.Equal(remastered ? 2555 : 1236, mesh.Vertices.Length);
    }
}
