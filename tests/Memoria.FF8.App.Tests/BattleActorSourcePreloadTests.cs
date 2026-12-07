using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class BattleActorSourcePreloadTests
{
    [Fact]
    public void FilteredActorPreloadUsesTheAuthoredCropIdentityWithoutOpeningTheAtlas()
    {
        PixelImage plane = new(768, 576);
        PixelImage atlas = new(1, 1);
        TextureValue source = AuthoredPlane(plane, new(() => atlas));

        Assert.Same(plane, BattleScenePresentation.EntryActorSourcePlane(source));
        Assert.False(source.NativeBattleSampling!.Image.IsValueCreated);
    }

    [Fact]
    public void StockInexactAnimatedAndNonBodyPlanesKeepTheirExistingPreloadPath()
    {
        PixelImage plane = new(768, 576);
        TextureValue source = AuthoredPlane(plane, new(() => new(1, 1)));

        Assert.Null(BattleScenePresentation.EntryActorSourcePlane(source with { IsModReplacement = false }));
        Assert.Null(BattleScenePresentation.EntryActorSourcePlane(source with { LogicalHeight = 97 }));
        Assert.Null(BattleScenePresentation.EntryActorSourcePlane(source with { LogicalWidth = 256, LogicalHeight = 256 }));
        Assert.Null(BattleScenePresentation.EntryActorSourcePlane(source with { Animation = new([plane], 100) }));
        Assert.Null(BattleScenePresentation.EntryActorSourcePlane(source with { NativeBattleSampling = source.NativeBattleSampling! with { Allocation = TextureNativeBattleAllocation.MonsterAtlas } }));
    }

    private static TextureValue AuthoredPlane(PixelImage plane, Lazy<PixelImage> atlas)
    {
        return new(plane, 128, 96, "authored-model")
        {
            IsReplacement = true,
            IsModReplacement = true,
            NativeBattleSampling = new(TextureNativeBattleAllocation.CharacterAtlas, atlas, 0, 0, plane.Width, plane.Height)
        };
    }
}
