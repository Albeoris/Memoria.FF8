using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class WindowHotkeyTests
{
    [Theory]
    [InlineData(Keys.LeftAlt)]
    [InlineData(Keys.RightAlt)]
    public void Shortcut_toggles_once_and_consumes_enter_until_released(Keys alt)
    {
        WindowHotkeys hotkeys = new();
        KeyboardState chord = new(alt, Keys.Enter);
        Assert.True(hotkeys.Read(chord, true).ToggleMode);
        Assert.False(hotkeys.Read(chord, true).ToggleMode);
        Assert.True(hotkeys.Filter(chord).IsKeyUp(Keys.Enter));
        Assert.True(hotkeys.Filter(chord).IsKeyDown(alt));
        Assert.False(hotkeys.Read(new(Keys.Enter), true).ToggleMode);
        Assert.True(hotkeys.Filter(new(Keys.Enter)).IsKeyUp(Keys.Enter));
        hotkeys.Read(default, true);
        Assert.True(hotkeys.Read(chord, true).ToggleMode);
        hotkeys.Read(default, true);
        Assert.False(hotkeys.Read(new(Keys.Enter), true).ToggleMode);
        Assert.True(hotkeys.Filter(new(Keys.Enter)).IsKeyDown(Keys.Enter));
    }

    [Fact]
    public void Focus_restore_and_adding_alt_to_held_enter_do_not_toggle()
    {
        WindowHotkeys hotkeys = new();
        KeyboardState chord = new(Keys.LeftAlt, Keys.Enter);
        Assert.False(hotkeys.Read(chord, false).ToggleMode);
        Assert.False(hotkeys.Read(chord, true).ToggleMode);
        hotkeys.Read(default, true);
        Assert.False(hotkeys.Read(new(Keys.Enter), true).ToggleMode);
        Assert.False(hotkeys.Read(chord, true).ToggleMode);
        hotkeys.Read(default, true);
        Assert.True(hotkeys.Read(chord, true).ToggleMode);
    }

    [Theory]
    [InlineData(Keys.LeftAlt)]
    [InlineData(Keys.RightAlt)]
    public void Close_shortcut_consumes_f4_until_it_is_released(Keys alt)
    {
        WindowHotkeys hotkeys = new();
        KeyboardInput input = new();
        KeyboardState chord = new(alt, Keys.F4);
        KeyboardState f4 = new(Keys.F4);

        Assert.True(hotkeys.Read(chord, true).Close);
        input.Read(hotkeys.Filter(chord), true);
        Assert.False(input.BattleDebugRequested);
        Assert.False(hotkeys.Read(chord, true).Close);

        Assert.False(hotkeys.Read(f4, true).Close);
        input.Read(hotkeys.Filter(f4), true);
        Assert.False(input.BattleDebugRequested);

        hotkeys.Read(default, true);
        Assert.False(hotkeys.Read(f4, true).Close);
        input.Read(hotkeys.Filter(f4), true);
        Assert.True(input.BattleDebugRequested);
    }

    [Fact]
    public void Close_takes_priority_over_window_mode_toggle()
    {
        WindowHotkeys hotkeys = new();
        KeyboardState keys = new(Keys.LeftAlt, Keys.Enter, Keys.F4);
        Assert.Equal((true, false), hotkeys.Read(keys, true));
        Assert.Equal(new KeyboardState(Keys.LeftAlt), hotkeys.Filter(keys));
    }

    [Fact]
    public void Focus_restore_and_adding_alt_to_held_f4_do_not_close()
    {
        WindowHotkeys hotkeys = new();
        KeyboardState chord = new(Keys.LeftAlt, Keys.F4);
        Assert.False(hotkeys.Read(default, false).Close);
        Assert.False(hotkeys.Read(chord, true).Close);
        Assert.True(hotkeys.Filter(chord).IsKeyUp(Keys.F4));
        hotkeys.Read(default, true);
        Assert.False(hotkeys.Read(new(Keys.F4), true).Close);
        Assert.False(hotkeys.Read(chord, true).Close);
    }
}
