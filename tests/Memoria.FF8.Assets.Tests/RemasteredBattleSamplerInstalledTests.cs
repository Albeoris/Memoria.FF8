using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class RemasteredBattleSamplerInstalledTests
{
    [Fact]
    public void Stock_bite_bug_uses_the_complete_selected_atlas_with_the_two_original_image_rows()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")) && File.Exists(Path.Combine(directory, "FFVIII_EFIGS.dll")), "Select an installed stock Remastered game.");
        using RemasteredGameDataSource source = new(directory);
        ResourceService resources = new(source);
        using BattleAssets assets = new(directory, resources);
        BattleModel model = assets.LoadEnemy(7);
        NativeBattleModelTextureLoad load = NativeBattleModelTextures.Prepare507400(model.NativeBodyTexturePack!, 63);
        NativeBattleEffectTextureState state = NativeBattleModelTextures.Enqueue507400(NativeBattleEffectTextureState.FromColdProcess(), load).Drain505D20().State;
        IReadOnlyList<NativeBattleTextureReplacement> replacements = NativeBattleTextureReplacements.Bind(model, load.Binding);

        NativeBattleTextureReplacement upper = Assert.Single(replacements, replacement => replacement.NativeBattleSampling is { DescriptorPage: 10, X: 0, Y: 0 });
        NativeBattleTextureReplacement lower = Assert.Single(replacements, replacement => replacement.NativeBattleSampling is { DescriptorPage: 10, X: 0, Y: 384 });
        NativeBattleSamplerTexture selected = Assert.IsType<NativeBattleSamplerTexture>(NativeBattleEffectTextureReader.TrySelectModelBinding(state, upper.Page, upper.Clut, 0, 0, 256, 256, null, replacements, coverage: new(upper.U, upper.V, upper.Width, upper.Height)));

        Assert.Equal(NativeBattleSamplerAllocation.BattleAtlas, selected.Binding.Allocation);
        Assert.Equal(10, selected.Binding.Page);
        Assert.Equal((768, 768), (selected.Image.Width, selected.Image.Height));
        Assert.Equal((1f, 1f, -upper.U / 256f, -upper.V / 256f), (selected.ScaleU, selected.ScaleV, selected.OffsetU, selected.OffsetV));
        Assert.Equal((384, 384), (upper.Image.Width, upper.Image.Height));
        Assert.Equal((384, 384), (lower.Image.Width, lower.Image.Height));
        Assert.Contains(upper.Image.Pixels, pixel => pixel != default);
        Assert.Contains(lower.Image.Pixels, pixel => pixel != default);
        AssertAtlasRow(selected.Image, upper.Image, 0);
        AssertAtlasRow(selected.Image, lower.Image, 384);

        NativeBattleSamplerState sampler = new();
        sampler.Apply(NativeBattleSamplerTransition.OpaqueQueued0);
        Assert.Equal(new(NativeBattleSamplerAllocation.BattleAtlas, false, false), sampler.Resolve(selected.Binding));
    }

    private static void AssertAtlasRow(PixelImage atlas, PixelImage image, int y)
    {
        for (int row = 0; row < image.Height; row++)
        {
            Assert.True(atlas.Pixels.AsSpan((y + row) * atlas.Width, image.Width).SequenceEqual(image.Pixels.AsSpan(row * image.Width, image.Width)));
        }
    }
}
