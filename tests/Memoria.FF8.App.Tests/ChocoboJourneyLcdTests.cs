using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyLcdTests
{
    [Fact]
    public void Travel_animates_character_with_the_route_position()
    {
        ChocoboJourneyLcd lcd = new();
        uint[] step = lcd.Compose(Travel(), null).ToArray();
        uint[] nextStep = lcd.Compose(Travel(16), null).ToArray();

        Assert.NotEqual(0u, step[26]);
        Assert.Equal(0u, nextStep[26]);
        Assert.Equal(step.Skip(1).Take(26), nextStep.Take(26));
        Assert.Equal(ChocoboWorldLcdArt.Trail[0], step[27]);
        Assert.Equal(System.Numerics.BitOperations.RotateRight(ChocoboWorldLcdArt.Trail[0], 1), nextStep[27]);
    }

    [Fact]
    public void Standalone_color_uses_the_chocobo_palette_inside_the_authored_silhouette()
    {
        ChocoboJourneyLcd lcd = new();
        ChocoboWorldPlayState travel = Travel();
        travel = travel with { World = travel.World.SetItem(15, 2) };
        const int row = 22;
        const int center = 16;
        const int edge = 14;
        const int side = ChocoboJourneyLcd.Side;
        uint[] monochrome = lcd.Compose(travel, null).ToArray();
        Assert.NotEqual(0u, monochrome[row] & (1u << center));

        ChocoboPaletteSettings palette = new() { Custom = true, DayNight = false };
        palette = palette.WithColor(ChocoboPixelRole.Chocobo, 0xFFC040);
        Color[] pixels = new Color[side * side];
        ReadOnlySpan<uint> color = lcd.Compose(travel, null, showColorActors: true);
        ChocoboJourneyColorizer.RenderScene(color, lcd.PixelRoles, lcd.SunRows, palette, 0, pixels);

        Assert.Equal(new Color(255, 192, 64), pixels[row * side + center]);
        Assert.Equal(0u, color[row] & (1u << center));
        Assert.NotEqual(0u, color[row] & (1u << edge));
        Assert.Equal(monochrome, lcd.Compose(travel, null).ToArray());
    }

    [Fact]
    public void The_companion_scene_and_live_route_map_render_independently()
    {
        ChocoboJourneyLcd lcd = new();
        ChocoboWorldPlayState travel = Travel();
        ChocoboWorldPlayState waiting = travel with { World = travel.World.SetItem(47, 2) };
        ChocoboWorldPlayState map = travel with { World = travel.World.SetItem(47, 4) };
        ChocoboWorldPlayState otherStatusPage = map with { World = map.World.SetItem(54, 1) };

        Assert.Equal(0U, lcd.Compose(travel, null)[6]);
        Assert.Equal(0U, lcd.Compose(waiting, null)[6]);
        Assert.Equal(0U, lcd.Compose(otherStatusPage, null)[6]);
        uint[] statusMap = lcd.Compose(map, null).ToArray();
        Assert.Equal(0x03FFFFC0U, statusMap[6]);
        ReadOnlySpan<uint> scene = lcd.Compose(travel, null);
        uint[] expectedScene = scene.ToArray();
        Assert.Equal(statusMap, lcd.ComposeRouteMap(travel).ToArray());
        Assert.True(scene.SequenceEqual(expectedScene));
    }

    [Fact]
    public void Fallback_map_shows_heading_and_blinks_the_player_on_an_event_at_the_boundary()
    {
        ChocoboJourneyLcd lcd = new();
        ChocoboWorldPlayState east = Travel();
        uint[] pointingEast = lcd.ComposeRouteMap(east).ToArray();
        uint[] pointingWest = lcd.ComposeRouteMap(east with { World = east.World.SetItem(15, 2) }).ToArray();
        Assert.NotEqual(pointingEast[14], pointingWest[14]);
        Assert.NotEqual(0u, pointingEast[7] & (1u << 7));
        uint[] hidden = lcd.ComposeRouteMap(east with { World = east.World.SetItem(8, 4) }).ToArray();
        Assert.Equal(0u, hidden[7] & (1u << 7));
    }

    private static ChocoboWorldPlayState Travel(byte position = 0)
    {
        byte[] world = new byte[512];
        world[47] = 1;
        world[16] = position;
        return new() { World = ImmutableArray.CreateRange(world), RandomSeed = 0 };
    }
}
