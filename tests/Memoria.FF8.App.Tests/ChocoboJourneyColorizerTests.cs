using Memoria.FF8.Resources;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyColorizerTests
{
    private const int Side = ChocoboWorldPresentationResource.FrameSize;
    private const int Period = ChocoboJourneyColorizer.CycleTicks;
    private static readonly ChocoboPaletteSettings Custom = new() { Custom = true };

    [Fact]
    public void The_monochrome_display_preserves_every_original_bit_even_with_a_saved_custom_palette()
    {
        uint[] rows = Enumerable.Range(0, Side).Select(i => 0x80411101u ^ (1u << i)).ToArray();
        var saved = Custom.WithColor(ChocoboPixelRole.Background, 0xF95528) with { Custom = false };
        Color[] scene = new Color[Side * Side];
        ChocoboJourneyColorizer.RenderScene(rows, [], [], saved, Period / 2, scene);
        Color[] chart = new Color[scene.Length];
        ChocoboJourneyColorizer.RenderPanel(rows, saved, chart);
        Assert.Equal(scene, chart);
        for (int i = 0; i < scene.Length; i++)
        {
            Assert.Equal((rows[i / Side] & (1u << (i % Side))) == 0 ? Color.White : Color.Black, scene[i]);
        }
    }

    [Fact]
    public void The_sun_crosses_the_sky_and_noon_is_brightest_with_night_stars_behind_the_actor()
    {
        ChocoboPixelRole[] roles = Enumerable.Repeat(ChocoboPixelRole.Sky, Side * Side).ToArray();
        roles[4 * Side + 2] = ChocoboPixelRole.Chocobo;
        uint[] rows = new uint[Side];
        uint[] sprite = new uint[Side];
        sprite[0] = 1u << 24;
        Color[] At(uint time)
        {
            Color[] pixels = new Color[Side * Side];
            ChocoboJourneyColorizer.RenderScene(rows, roles, sprite, Custom, time, pixels);
            return pixels;
        }

        Color[] morning = At(Period * 7 / 8);
        Color[] noon = At(0);
        Color[] evening = At(Period / 8);
        Color[] sunset = At(Period / 5);
        Color[] night = At(Period / 2);
        Color sun = new((int)(Custom.GetColor(ChocoboPixelRole.Sun) >> 16), (int)(Custom.GetColor(ChocoboPixelRole.Sun) >> 8 & 255), (int)(Custom.GetColor(ChocoboPixelRole.Sun) & 255));
        Assert.Equal(sun, noon[3 * Side + 16]);
        Assert.Equal(morning[10 * Side + 8], evening[10 * Side + 23]);
        Assert.NotEqual(morning[10 * Side + 8], evening[10 * Side + 8]);
        Assert.True(noon[0].G > morning[0].G && morning[0].G > sunset[0].G && sunset[0].G > night[0].G);
        Color horizon = sunset[25 * Side];
        Assert.True(horizon.R > horizon.B);
        Assert.True(night[0].B > night[0].R * 2);
        Assert.True(night[5 * Side + 18].R > night[5 * Side + 17].R + 50);
        Assert.NotEqual(night[4 * Side + 2], night[5 * Side + 18]);
        Assert.Equal(noon, At(Period));
        Assert.Equal(night, At(Period + Period / 2));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_empty_sun_frame_leaves_the_sky_clear(bool dayNight)
    {
        ChocoboPixelRole[] roles = Enumerable.Repeat(ChocoboPixelRole.Sky, Side * Side).ToArray();
        uint[] rows = new uint[Side];
        Color[] pixels = new Color[Side * Side];
        ChocoboJourneyColorizer.RenderScene(rows, roles, rows, Custom with { DayNight = dayNight }, 0, pixels);
        for (int y = 0; y < Side; y++)
        {
            Assert.All(pixels.AsSpan(y * Side, Side).ToArray(), pixel => Assert.Equal(pixels[y * Side], pixel));
        }
    }

    [Fact]
    public void A_full_replacement_sun_keeps_its_shape_and_moves_behind_the_foreground()
    {
        ChocoboPixelRole[] roles = Enumerable.Repeat(ChocoboPixelRole.Sky, Side * Side).ToArray();
        uint[] rows = new uint[Side];
        uint[] sprite = new uint[Side];
        sprite[11] = 3u << 7;
        sprite[12] = 5u << 7;
        Color[] pixels = new Color[Side * Side];
        ChocoboJourneyColorizer.RenderScene(rows, roles, sprite, Custom with { DayNight = false }, 0, pixels);
        Color light = pixels[11 * Side + 7];
        Assert.Equal(light, pixels[12 * Side + 9]);
        Assert.NotEqual(light, pixels[12 * Side + 8]);

        roles[4 * Side + 17] = ChocoboPixelRole.Chocobo;
        ChocoboJourneyColorizer.RenderScene(rows, roles, sprite, Custom, 0, pixels);
        Assert.Equal(light, pixels[3 * Side + 15]);
        Assert.Equal(light, pixels[4 * Side + 15]);
        Assert.NotEqual(light, pixels[4 * Side + 16]);
        Assert.NotEqual(light, pixels[4 * Side + 17]);
    }

    [Fact]
    public void The_custom_static_view_preserves_the_installed_sun_and_role_edits_are_local()
    {
        ChocoboPixelRole[] roles = Enumerable.Repeat(ChocoboPixelRole.Sky, Side * Side).ToArray();
        uint[] rows = new uint[Side];
        uint[] sun = new uint[Side];
        rows[0] = sun[0] = 1u << 24;
        roles[24] = ChocoboPixelRole.Sun;
        for (int i = 0; i < 9; i++)
        {
            roles[20 * Side + i] = (ChocoboPixelRole)i;
        }
        rows[20] = 1u << (int)ChocoboPixelRole.Interface;
        ChocoboPaletteSettings settings = Custom with { DayNight = false };
        Color[] Render(ChocoboPaletteSettings palette, uint tick)
        {
            Color[] pixels = new Color[Side * Side];
            ChocoboJourneyColorizer.RenderScene(rows, roles, sun, palette, tick, pixels);
            return pixels;
        }

        Color[] day = Render(settings, 0);
        Assert.Equal(day, Render(settings, Period / 2));
        Assert.NotEqual(day[24], day[23]);
        Assert.Equal(day[16], day[15]);
        foreach (ChocoboPixelRole role in Enum.GetValues<ChocoboPixelRole>())
        {
            Color[] edited = Render(settings.WithColor(role, 0x35B4A3), 0);
            Assert.NotEqual(day, edited);
            if (role is ChocoboPixelRole.Chocobo or ChocoboPixelRole.Enemy or ChocoboPixelRole.Moomba or ChocoboPixelRole.Cactuar)
            {
                int index = 20 * Side + (int)role;
                Assert.Equal(new Color(0x35, 0xB4, 0xA3), edited[index]);
                edited[index] = day[index];
                Assert.Equal(day, edited);
            }
        }
    }
}
