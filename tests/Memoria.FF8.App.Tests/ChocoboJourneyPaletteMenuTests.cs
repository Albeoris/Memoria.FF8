using Memoria.FF8.Resources.Localization;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyPaletteMenuTests
{
    [Theory]
    [InlineData(3840, 2160)]
    [InlineData(640, 480)]
    [InlineData(360, 640)]
    [InlineData(320, 240)]
    public void Palette_panels_preserve_the_same_unobstructed_scene_and_route_map(int width, int height)
    {
        Rectangle viewport = new(50, 20, width, height);
        ChocoboJourneyPaletteLayout editor = ChocoboJourneyPaletteLayout.Measure(viewport, 12);
        ChocoboJourneyPaletteLayout mode = ChocoboJourneyPaletteLayout.Measure(viewport, 3);
        ChocoboJourneyPaletteLayout presets = ChocoboJourneyPaletteLayout.Measure(viewport, 4);
        ChocoboJourneyPaletteLayout rgb = ChocoboJourneyPaletteLayout.Measure(viewport, 5, footer: true);

        Assert.Equal(editor.Preview, mode.Preview);
        Assert.Equal(editor.Preview, presets.Preview);
        Assert.Equal(editor.Preview, rgb.Preview);
        Assert.True(viewport.Contains(editor.Panel));
        Assert.True(editor.Panel.Contains(editor.Row(11)));
        Assert.True(rgb.Panel.Contains(rgb.Row(5)));
        Assert.False(editor.Panel.Intersects(editor.Preview));

        ChocoboJourneyLayout lcd = ChocoboJourneyLayout.Measure(editor.Preview, showRouteMap: true);
        Assert.True(editor.Preview.Contains(lcd.Display));
        Assert.True(editor.Preview.Contains(lcd.RouteMap));
        Assert.False(lcd.Display.Intersects(lcd.RouteMap));

        var (decrease, track, increase, value) = rgb.RgbControls(2);
        Assert.True(decrease.Width > 0);
        Assert.True(track.Width > 0);
        Assert.True(increase.Width > 0);
        Assert.True(value.Width > 0);
        Assert.Equal(decrease.Right, track.Left);
        Assert.Equal(track.Right, increase.Left);
        Assert.Equal(increase.Right, value.Left);
        Assert.True(rgb.Row(2).Contains(value));
    }

    [Theory]
    [InlineData("en", "Black & White", "Realistic")]
    [InlineData("fr", "Noir et blanc", "Réaliste")]
    [InlineData("de", "Schwarzweiß", "Realistisch")]
    [InlineData("it", "Bianco e nero", "Realistica")]
    [InlineData("es", "Blanco y negro", "Realista")]
    [InlineData("ja", "白黒", "リアル")]
    [InlineData("ru", "Чёрно-белый", "Реалистичная")]
    public void Palette_mode_and_presets_use_the_active_locale(string language, string monochrome, string realistic)
    {
        const string prefix = "chocobo.journey.palette.";
        Assert.Equal(monochrome, SystemTextCatalog.Translate(null, prefix + "monochrome", "Black & White", language));
        Assert.Equal(realistic, SystemTextCatalog.Translate(null, prefix + "realistic", "Realistic", language));
    }
}
