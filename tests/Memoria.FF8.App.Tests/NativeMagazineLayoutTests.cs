using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class NativeMagazineLayoutTests
{
    [Fact]
    public void InventoryPageMovesTextBaselinesWithoutShrinkingTheGlyphCell()
    {
        NativeMagazineLayout layout = new(0, 0, 320, 240, [new NativeMagazineText(10, 20, "One\nTwo", LineHeight: 12)], [], null);
        MagazinePageElement page = new(layout, null);
        page.Arrange(new UiRect(0, 0, 320, 240));
        UiElement first = Assert.Single(page.Children, child => child.Id == "magazine-text-0-0");
        UiElement second = Assert.Single(page.Children, child => child.Id == "magazine-text-0-1");
        Assert.Equal(12f, second.Bounds.Y - first.Bounds.Y);
        Assert.Equal(16f, first.Bounds.Height);
        Assert.Equal(first.Bounds.Height, second.Bounds.Height);
    }

    [Fact]
    public void SelectedMagazineSpacingComesFromTheCurrentPage()
    {
        using GameAssets original = Assets();
        ResourceKey key = new("menu/mmag.bin");
        byte[] pages = original.ReadResource(key);
        pages[25] = 12;
        pages[68 + 25] = 0;
        using IResourceSource source = GameDataSourceFactory.Open(original.GameDirectory);
        ResourceService resources = new(source);
        resources.Prepare(null, encodedResources: [new EncodedResource(key, "bin", 1, "fixture", pages)]).Commit();
        using GameAssets selectedAssets = new(original.GameDirectory, resources: resources);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(selectedAssets);
        NativeMenuRules rules = new() { UseMagazinePageLineSpacing = true };
        NativeMagazineLayout selected = catalog.MagazinePages(177, rules).Single(page => page.PageId == 0).Layout!;
        NativeMagazineLayout standard = catalog.MagazinePage(177, 0).Layout!;
        Assert.NotEmpty(selected.Texts);
        Assert.All(selected.Texts, text => Assert.Equal(12, text.LineHeight));
        Assert.All(standard.Texts, text => Assert.Equal(16, text.LineHeight));
        Assert.Equal(standard.Texts.Select(text => (text.X, text.Y, text.FontSize)), selected.Texts.Select(text => (text.X, text.Y, text.FontSize)));
        NativeMagazinePage second = Enumerable.Range(177, 22).SelectMany(item => catalog.MagazinePages(item, rules)).Single(page => page.PageId == 1);
        Assert.NotEmpty(second.Layout!.Texts);
        Assert.All(second.Layout.Texts, text => Assert.Equal(16, text.LineHeight));
    }

    [Fact]
    public void EveryInventoryPageRetainsNativePlacementAndArtworkIdentity()
    {
        using GameAssets assets = Assets();
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        NativeMagazinePage[] pages = Enumerable.Range(177, 22).SelectMany(catalog.MagazinePages).ToArray();
        Assert.Equal(43, pages.Length);
        Assert.All(pages, page => Assert.NotNull(page.Layout));
        Assert.Equal(Enumerable.Range(0, 40), pages.SelectMany(page => page.Layout!.Images).Select(image => image.ImageId).Order());
        NativeMagazineLayout weapon = pages[0].Layout!;
        Assert.Equal((24, 8, 336, 184), (weapon.X, weapon.Y, weapon.Width, weapon.Height));
        Assert.Equal((13, 6), (weapon.Texts[0].X, weapon.Texts[0].Y));
        Assert.Equal((25, 84, 0, 128, 104), (weapon.Images[0].X, weapon.Images[0].Y, weapon.Images[0].ImageId, weapon.Images[0].Width, weapon.Images[0].Height));
        Assert.Contains(weapon.Texts, text => text.Text == "Adamantine" && text.X == 183 && text.Y == 102);
        Assert.NotEmpty(weapon.Icons);
        Assert.All(pages.Where(page => page.DuelMove != 255), page =>
        {
            Assert.NotEmpty(page.Layout!.Buttons);
            Assert.Equal(page.Layout.Buttons.Length - 1, page.Layout.Icons.Count(icon => icon.IconId == 55));
        });
        Assert.Equal(184, pages[40].Layout!.Images[0].Width);
        Assert.Equal(new[] { 39 }, pages[41].Layout!.Images.Select(image => image.ImageId));
        Assert.Equal(new[] { 37, 38 }, pages[42].Layout!.Images.Select(image => image.ImageId));
        Assert.All(pages, page => Assert.InRange(page.Layout!.PaperColor.Red, (byte)140, (byte)155));
        NativeMagazinePage copy = catalog.MagazinePage(177, 0);
        copy.Layout!.Texts[0] = new NativeMagazineText(0, 0, "mutated");
        Assert.Equal(13, catalog.MagazinePage(177, 0).Layout!.Texts[0].X);
    }

    private static GameAssets Assets()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "Data", "lang-en", "menu.fs")), "Installed original magazine resources are required.");
        return new GameAssets(directory);
    }
}
