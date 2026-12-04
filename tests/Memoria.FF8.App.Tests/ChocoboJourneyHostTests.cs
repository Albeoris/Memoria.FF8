using System.Collections.Immutable;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyHostTests
{
    [Theory]
    [InlineData(10, 100)]
    [InlineData(20, 50)]
    [InlineData(40, 25)]
    [InlineData(100, 10)]
    public void Journey_clock_uses_its_own_twenty_five_ticks_per_second(int milliseconds, int frames)
    {
        ChocoboJourneyClock clock = new();
        List<ChocoboWorldButtons> ticks = [];
        for (int frame = 0; frame < frames; frame++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(milliseconds), ChocoboWorldButtons.None, ticks.Add);
        }
        Assert.Equal(25, ticks.Count);
    }

    [Fact]
    public void Short_manual_press_is_sampled_and_boundary_discards_queued_input()
    {
        ChocoboJourneyClock clock = new();
        List<ChocoboWorldButtons> ticks = [];
        clock.Advance(TimeSpan.FromMilliseconds(10), ChocoboWorldButtons.Left, ticks.Add);
        clock.Advance(TimeSpan.FromMilliseconds(30), ChocoboWorldButtons.None, ticks.Add);
        Assert.Equal(ChocoboWorldButtons.Left, Assert.Single(ticks));
        clock.Advance(TimeSpan.FromMilliseconds(30), ChocoboWorldButtons.Right, ticks.Add);
        clock.Reset();
        clock.Advance(TimeSpan.FromMilliseconds(10), ChocoboWorldButtons.None, ticks.Add);
        Assert.Single(ticks);
        clock.Advance(TimeSpan.FromMilliseconds(30), ChocoboWorldButtons.None, ticks.Add);
        Assert.Equal(new[] { ChocoboWorldButtons.Left, ChocoboWorldButtons.None }, ticks);
    }

    [Fact]
    public void Input_faster_than_simulation_can_catch_up_after_one_transition_tick()
    {
        ChocoboJourneyClock clock = new();
        List<ChocoboWorldButtons> ticks = [];
        for (int frame = 0; frame < 100; frame++)
        {
            ChocoboWorldButtons buttons = frame % 2 == 0 ? ChocoboWorldButtons.Left : ChocoboWorldButtons.Right;
            clock.Advance(TimeSpan.FromMilliseconds(10), buttons, ticks.Add);
        }
        Assert.Equal(25, ticks.Count);
        clock.Advance(TimeSpan.FromMilliseconds(80), ChocoboWorldButtons.Up, ticks.Add);
        Assert.Equal(ChocoboWorldButtons.Up, ticks[^1]);
    }

    [Fact]
    public void Opposing_directions_prefer_right_and_up_while_preserving_both_axes()
    {
        InputFrame input = new(0, -0.75f, false, false, false, false);
        Assert.Equal(ChocoboWorldButtons.Right | ChocoboWorldButtons.Up, ChocoboJourneyClock.ReadButtons(input, 0xE000));
        Assert.Equal(ChocoboWorldButtons.Right | ChocoboWorldButtons.Up, ChocoboJourneyClock.ReadButtons(default, 0xF000));
    }

    [Fact]
    public void Held_confirm_masks_directions_until_released()
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, true);
        InputFrame held = keyboard.Read(new KeyboardState(Keys.X, Keys.Right), true);
        Assert.Equal(ChocoboWorldButtons.Action, ChocoboJourneyClock.ReadButtons(held, keyboard.HeldControlButtons));
        InputFrame released = keyboard.Read(new KeyboardState(Keys.Right), true);
        Assert.Equal(ChocoboWorldButtons.Right, ChocoboJourneyClock.ReadButtons(released, keyboard.HeldControlButtons));
    }

    [Theory]
    [InlineData(Keys.LeftControl)]
    [InlineData(Keys.RightControl)]
    public void Ctrl_is_an_alternate_journey_action_with_the_default_confirm_binding(Keys key)
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, true);
        InputFrame standard = keyboard.Read(new KeyboardState(key), true);
        Assert.Equal(ChocoboWorldButtons.None, ChocoboJourneyClock.ReadButtons(standard, keyboard.HeldControlButtons, keyboard.JourneyControlHeld));
        InputFrame journey = keyboard.Read(new KeyboardState(key), default, true, journeyControls: true);
        Assert.Equal(ChocoboWorldButtons.Action, ChocoboJourneyClock.ReadButtons(journey, keyboard.HeldControlButtons, keyboard.JourneyControlHeld));
        keyboard.SuppressHeldUiInput();
        InputFrame suppressed = keyboard.Read(new KeyboardState(key), default, true, journeyControls: true);
        Assert.Equal(ChocoboWorldButtons.None, ChocoboJourneyClock.ReadButtons(suppressed, keyboard.HeldControlButtons, keyboard.JourneyControlHeld));
    }

    [Fact]
    public void Custom_confirm_binding_controls_the_journey_action()
    {
        KeyboardInput keyboard = new() { Profile = ControlsProfile.CreateDefault().WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new InputChord([Keys.B], [])) };
        keyboard.Read(default, true);
        keyboard.Read(new KeyboardState(Keys.LeftControl), default, true, journeyControls: true);
        Assert.False(keyboard.JourneyControlHeld);
        InputFrame rebound = keyboard.Read(new KeyboardState(Keys.B), default, true, journeyControls: true);
        Assert.Equal(ChocoboWorldButtons.Action, ChocoboJourneyClock.ReadButtons(rebound, keyboard.HeldControlButtons, keyboard.JourneyControlHeld));
    }

    [Fact]
    public void Debug_room_edges_follow_the_playthrough_control_profile()
    {
        ControlsProfile profile = ControlsProfile.CreateDefault().WithoutBinding(ControlAction.DebugRoom, ControlDevice.Keyboard);
        KeyboardInput keyboard = new() { Profile = profile.WithBinding(ControlAction.DebugRoom, ControlDevice.Keyboard, new InputChord([Keys.F8], []), true) };
        keyboard.Read(default, true);
        keyboard.Read(new KeyboardState(Keys.F2), true);
        Assert.False(keyboard.DebugRoomRequested);
        keyboard.Read(new KeyboardState(Keys.F8), true);
        Assert.True(keyboard.DebugRoomRequested);
        keyboard.SuppressHeldUiInput();
        keyboard.Read(new KeyboardState(Keys.F8), true);
        Assert.False(keyboard.DebugRoomRequested);
    }

    [Theory]
    [InlineData(31, 48)]
    [InlineData(320, 240)]
    [InlineData(641, 481)]
    [InlineData(720, 1280)]
    [InlineData(1920, 1080)]
    public void Lcd_fills_the_largest_centered_square_of_whole_pixels(int width, int height)
    {
        Rectangle viewport = new(7, 11, width, height);
        ChocoboJourneyLayout layout = ChocoboJourneyLayout.Measure(viewport);
        int expectedSide = Math.Min(width, height) / 32 * 32;
        Assert.Equal(expectedSide, layout.Display.Width);
        Assert.Equal(expectedSide, layout.Display.Height);
        Assert.Equal(viewport.Center, layout.Display.Center);
        Assert.Equal(Rectangle.Empty, layout.RouteMap);
        Assert.True(viewport.Contains(layout.Display));
        Assert.True(viewport.Contains(layout.Overlay));
        Assert.True(layout.Overlay.Contains(layout.OverlayRow(2)));
        Assert.False(layout.OverlayRow(0).Intersects(layout.OverlayRow(1)));
    }

    [Theory]
    [InlineData(64, 32, 1, 0)]
    [InlineData(65, 32, 1, 1)]
    [InlineData(66, 32, 1, 2)]
    [InlineData(321, 241, 4, 8)]
    [InlineData(721, 1281, 10, 20)]
    [InlineData(1921, 721, 22, 44)]
    public void Route_map_centers_two_squares_at_the_largest_shared_whole_pixel_scale(int width, int height, int scale, int gap)
    {
        Rectangle viewport = new(7, 11, width, height);
        ChocoboJourneyLayout single = ChocoboJourneyLayout.Measure(viewport);
        ChocoboJourneyLayout pair = ChocoboJourneyLayout.Measure(viewport, showRouteMap: true);
        int side = 32 * scale;
        Assert.Equal(new Point(side, side), pair.Display.Size);
        Assert.Equal(pair.Display.Size, pair.RouteMap.Size);
        Assert.Equal(pair.Display.Top, pair.RouteMap.Top);
        Assert.Equal(gap, pair.RouteMap.Left - pair.Display.Right);
        Rectangle bounds = Rectangle.Union(pair.Display, pair.RouteMap);
        Assert.Equal(viewport.Center, bounds.Center);
        Assert.True(viewport.Contains(bounds));
        Assert.Equal(single.Overlay, pair.Overlay);
        Assert.Equal(single.Unit, pair.Unit);
    }

    [Theory]
    [InlineData(63, 64)]
    [InlineData(320, 31)]
    [InlineData(1, 1)]
    public void Route_map_uses_the_single_lcd_layout_when_two_screens_do_not_fit(int width, int height)
    {
        Rectangle viewport = new(7, 11, width, height);
        Assert.Equal(ChocoboJourneyLayout.Measure(viewport), ChocoboJourneyLayout.Measure(viewport, showRouteMap: true));
    }

    [Fact]
    public void Fallback_lcd_composes_pixels_on_both_sides_of_the_battle()
    {
        byte[] world = new byte[512];
        world[47] = 3;
        ChocoboWorldPlayState play = new() { World = ImmutableArray.CreateRange(world), RandomSeed = 17 };
        uint[] rows = new ChocoboJourneyLcd().Compose(play, null).ToArray();
        Assert.Equal(32, rows.Length);
        Assert.Contains(rows.Take(24), row => (row & 0xFFFF) != 0);
        Assert.Contains(rows.Take(24), row => (row >> 16) != 0);
    }

    [Fact]
    public void Battle_lcd_distinguishes_attack_impact_and_victory()
    {
        byte[] world = new byte[512];
        world[47] = 3;
        ChocoboWorldPlayState play = new() { World = ImmutableArray.CreateRange(world), RandomSeed = 17 };
        ChocoboJourneyLcd lcd = new();
        uint[] neutral = lcd.Compose(play, null).ToArray();
        ChocoboWorldPlayState attack = play with { World = play.World.SetItem(52, 4), AnimationTicks = 5 };
        ChocoboWorldPlayState damage = play with { World = play.World.SetItem(52, 5).SetItem(56, 4), AnimationTicks = 3 };
        ChocoboWorldPlayState victory = play with { World = play.World.SetItem(52, 16), AnimationTicks = 9 };
        Assert.False(neutral.AsSpan().SequenceEqual(lcd.Compose(attack, null)));
        Assert.False(neutral.AsSpan().SequenceEqual(lcd.Compose(damage, null)));
        Assert.False(neutral.AsSpan().SequenceEqual(lcd.Compose(victory, null)));
        Assert.DoesNotContain(lcd.Compose(victory, null).ToArray().Skip(12).Take(12), row => (row & 0xFFFF) != 0);
    }

    [Fact]
    public void Weapon_and_medal_lcds_mark_the_live_selection()
    {
        byte[] world = new byte[512];
        world[47] = 2;
        world[48] = 5;
        world[52] = 3;
        ChocoboWorldPlayState play = new() { World = ImmutableArray.CreateRange(world), RandomSeed = 17 };
        ChocoboJourneyLcd lcd = new();
        uint[] current = lcd.Compose(play, null).ToArray();
        uint[] offer = lcd.Compose(play with { World = play.World.SetItem(60, 1) }, null).ToArray();
        Assert.NotEqual(current[7], offer[7]);
        Assert.NotEqual(current[22], offer[22]);

        ImmutableArray<byte> medal = play.World.SetItem(47, 17).SetItem(52, 1).SetItem(53, 2).SetItem(55, 0).SetItem(56, 8);
        uint[] first = lcd.Compose(play with { World = medal }, null).ToArray();
        uint[] last = lcd.Compose(play with { World = medal.SetItem(52, 0x11) }, null).ToArray();
        Assert.False(first.AsSpan().SequenceEqual(last));
    }

    [Fact]
    public void Opponent_id_choice_lcd_marks_the_pending_and_selected_options()
    {
        byte[] world = new byte[512];
        world[47] = 20;
        world[53] = byte.MaxValue;
        ChocoboWorldPlayState play = new() { World = ImmutableArray.CreateRange(world), RandomSeed = 17 };
        ChocoboJourneyLcd lcd = new();
        uint waiting = lcd.Compose(play, null)[5];
        uint take = lcd.Compose(play with { World = play.World.SetItem(53, (byte)ChocoboWorldOpponentChoice.Accept) }, null)[5];
        uint keep = lcd.Compose(play with { World = play.World.SetItem(53, (byte)ChocoboWorldOpponentChoice.Decline) }, null)[5];
        Assert.NotEqual(0u, take);
        Assert.NotEqual(0u, keep);
        Assert.Equal(0u, take & keep);
        Assert.Equal(waiting, take | keep);
    }
}
