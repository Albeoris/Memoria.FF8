using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleHudOpeningResourcesTests
{
    [Theory]
    [InlineData(false, 3, 960, 672)]
    [InlineData(true, 3, 2560, 1440)]
    [InlineData(true, 4, 1920, 1080)]
    public void Opening_prepares_only_selected_rows_and_reuses_uploaded_font_textures(bool showHpGauges, int partyCount, int width, int height)
    {
        UiTheme theme = showHpGauges ? new VectorUiTheme() : new UiTheme();
        string family = theme.FontFamily ?? SystemFontCatalog.DefaultFamily;
        BattleHudElement.OpeningPartyMember[] rows = [new(0, "first", "Élin", 189, 901, default), new(2, "third", "彼女", 790, 1111, default)];
        BattleHudElement.StatusBadge[][] badges = [[new("Blind", 273)], []];
        HashSet<(string Text, float Size, float Width, string Family, bool PreserveLineMetrics)> resident = [];
        BattleHudOpeningResources first = BattleHudOpeningResources.Prepare(new(0, 0, width, height), theme, family, 1, showHpGauges, partyCount, rows, badges, resident, CancellationToken.None);
        Assert.Equal([new UiImageSource(UiImageKind.Icon, 273)], first.Images);
        Assert.Contains(first.Textures, texture => texture?.Key.Text == "Élin");
        Assert.Contains(first.Textures, texture => texture?.Key.Text == "彼女");
        Assert.Contains(first.Textures, texture => texture?.Key.Text == "Blind");
        Assert.Equal(first.Textures.Count, resident.Count);
        Assert.All(first.Textures, item =>
        {
            PreparedSystemText texture = Assert.IsType<PreparedSystemText>(item);
            Assert.Equal(family, texture.Key.Family);
            using var raster = SystemTextLayout.Rasterize(texture.Key.Text, texture.Key.Size, texture.Key.Width, family, preserveLineMetrics: true);
            Assert.Equal(raster.Width, texture.Width);
            Assert.Equal(raster.Height, texture.Height);
            Assert.Equal(SystemTextLayout.PremultipliedPixels(raster), texture.Pixels);
        });
        BattleHudOpeningResources repeat = BattleHudOpeningResources.Prepare(new(0, 0, width, height), theme, family, 1, showHpGauges, partyCount, rows, badges, resident, CancellationToken.None);
        Assert.Empty(repeat.Textures);
        Assert.Equal(first.Images, repeat.Images);
        Assert.Equal(first.Measurements, repeat.Measurements);
        Assert.Equal(first.InkBounds, repeat.InkBounds);
    }

    [Fact]
    public void Cancelled_opening_does_not_prepare_pixels_or_touch_resident_keys()
    {
        HashSet<(string Text, float Size, float Width, string Family, bool PreserveLineMetrics)> resident = [];
        Assert.Throws<OperationCanceledException>(() => BattleHudOpeningResources.Prepare(new(0, 0, 960, 672), new UiTheme(), SystemFontCatalog.DefaultFamily, 1, false, 1,
            [new(0, "first", "Élin", 189, 901, default)], [[]], resident, new CancellationToken(canceled: true)));
        Assert.Empty(resident);
    }
}
