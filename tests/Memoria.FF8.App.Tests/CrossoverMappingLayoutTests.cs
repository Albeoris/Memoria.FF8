using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.Tests;

public sealed class CrossoverMappingLayoutTests
{
    [Fact]
    public void Undiscovered_coverage_localizes_the_summary_and_preserves_raw_failures()
    {
        const string fallback = "No named native field descriptor was discovered; coverage is unknown, represented as 0%.";
        CharacterAnimationGap unknown = new("Cloud", fallback) { UndiscoveredStoryCharacter = 0 };
        CharacterAnimationGap failure = new("aaaa/bcde.a", "Original failure with position {0}.");
        static string Translate(string id, string source) => SystemTextCatalog.Translate(null, id, source, "ja");

        string summary = CrossoverMappingMenu.DescribeCoverageGap(unknown, Translate);
        Assert.StartsWith("クラウド\n名前付きの元フィールド記述子", summary);
        Assert.EndsWith("0%と表示します。", summary);
        Assert.Equal("aaaa/bcde.a\nOriginal failure with position {0}.", CrossoverMappingMenu.DescribeCoverageGap(failure, Translate));
    }

    [Theory]
    [InlineData(1280, 720, 1.5f, "ru")]
    [InlineData(1920, 810, 3f, "ja")]
    public void Scaled_mapping_tile_keeps_portraits_inside_its_pointer_target(int width, int height, float scale, string language)
    {
        int selected = 0;
        var artwork = new UiImageSource(UiImageKind.HostArtwork, -1);
        string title = SystemTextCatalog.Translate(null, "world-map-ui.story.0", "Cloud", language);
        string help = SystemTextCatalog.Translate(null, "world-map-ui.coverage-help", "Coverage counts readable field body clips that can execute. Accessories keep their local pose.", language);
        Assert.NotEqual("Cloud", title);
        Assert.StartsWith(language == "ru" ? "Покрытие" : "対応率", help);
        UiElement tile = CrossoverMappingMenu.CreateTile(title, help, artwork, artwork, true, scale, () => selected++, 0, 0);
        UiGrid grid = new();
        grid.RowDefinitions.Add(UiGridLength.Auto);
        grid.ColumnDefinitions.Add(UiGridLength.Star());
        grid.Children.Add(tile);
        UiScrollPanel body = new() { MeasureContent = true };
        body.Children.Add(grid);
        UiSettingsWorkspace workspace = new()
        {
            Header = new UiLabel { Text = title, FontSize = 23 * scale },
            Navigation = new UiElement { Visible = false },
            Content = body,
            Inspector = new UiLabel { Text = help, FontSize = 17 * scale, TextFlow = UiTextFlow.Wrap },
            Footer = new UiLabel { Text = title, FontSize = 16 * scale },
            TextScale = scale
        };
        UiView view = new(workspace) { DesignWidth = 1280, DesignHeight = 720, ViewportMode = UiViewportMode.Expand };
        view.Resize(width, height);
        Assert.False(tile.Bounds.IsEmpty);
        Assert.True(tile.Bounds.Height >= 48 * Math.Min(scale, 1.65f));
        Assert.True(body.Bounds.Contains(tile.Bounds.X + 1, tile.Bounds.Y + 1));
        UiElement portraits = tile.Children[0].Children[0];
        foreach (UiImage portrait in portraits.Children.OfType<UiImage>())
        {
            Assert.False(portrait.Bounds.IsEmpty);
            Assert.True(tile.Bounds.Contains(portrait.Bounds.X + portrait.Bounds.Width / 2, portrait.Bounds.Y + portrait.Bounds.Height / 2));
        }
        Assert.Equal(2, portraits.Children.Count);
        var topPortrait = portraits.Children[1].Bounds;
        float designScale = Math.Min(width / 1280f, height / 720f);
        view.Pointer((topPortrait.X + topPortrait.Width / 2) * designScale, (topPortrait.Y + topPortrait.Height / 2) * designScale, true);
        Assert.Equal(1, selected);
    }
}
