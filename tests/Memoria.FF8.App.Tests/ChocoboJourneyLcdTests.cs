using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyLcdTests
{
    [Fact]
    public void Travel_animates_character_with_the_route_position()
    {
        ChocoboJourneyLcd lcd = new();
        uint[] step = lcd.Compose(Travel(), null).ToArray();
        uint[] nextStep = lcd.Compose(Travel(16), null).ToArray();

        Assert.Contains(step, row => row != 0);
        Assert.Equal(step.Skip(1), nextStep.Take(31));
        Assert.Equal(0U, nextStep[31]);
    }

    [Fact]
    public void The_route_map_is_visible_only_on_its_status_page()
    {
        ChocoboJourneyLcd lcd = new();
        ChocoboWorldPlayState travel = Travel();
        ChocoboWorldPlayState waiting = travel with { World = travel.World.SetItem(47, 2) };
        ChocoboWorldPlayState map = travel with { World = travel.World.SetItem(47, 4) };
        ChocoboWorldPlayState otherStatusPage = map with { World = map.World.SetItem(54, 1) };

        Assert.Equal(0U, lcd.Compose(travel, null)[6]);
        Assert.Equal(0U, lcd.Compose(waiting, null)[6]);
        Assert.Equal(0U, lcd.Compose(otherStatusPage, null)[6]);
        Assert.Equal(0x03FFFFC0U, lcd.Compose(map, null)[6]);
    }

    private static ChocoboWorldPlayState Travel(byte position = 0)
    {
        byte[] world = new byte[512];
        world[47] = 1;
        world[16] = position;
        return new() { World = ImmutableArray.CreateRange(world), RandomSeed = 0 };
    }
}
