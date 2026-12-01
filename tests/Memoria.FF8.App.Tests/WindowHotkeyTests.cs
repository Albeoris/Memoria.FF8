using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class WindowHotkeyTests
{
    [Theory]
    [InlineData(Keys.LeftAlt)]
    [InlineData(Keys.RightAlt)]
    public void Shortcut_toggles_once_and_consumes_enter_until_released(Keys alt)
    {
        KeyboardHarness input = new();
        KeyboardState chord = new(alt, Keys.Enter);
        Assert.Equal(WindowShortcut.ToggleMode, input.Read(chord));
        Assert.False(input.Frame.Confirm);
        Assert.True(input.Physical.ReadKeyboard().IsKeyUp(Keys.Enter));
        Assert.True(input.Physical.ReadKeyboard().IsKeyDown(alt));
        Assert.Null(input.Read(chord));
        Assert.Null(input.Read(new(Keys.Enter)));
        Assert.False(input.Frame.Confirm);
        input.Read(default);
        Assert.Equal(WindowShortcut.ToggleMode, input.Read(chord));
        input.Read(default);
        Assert.Null(input.Read(new(Keys.Enter)));
        Assert.True(input.Frame.Confirm);
    }

    [Fact]
    public void Disabled_window_mode_toggle_leaves_enter_available()
    {
        KeyboardHarness input = new();
        Assert.Null(input.Read(new(Keys.LeftAlt, Keys.Enter), allowModeToggle: false));
        Assert.True(input.Frame.Confirm);
    }

    [Theory]
    [InlineData(Keys.LeftAlt)]
    [InlineData(Keys.RightAlt)]
    public void Close_shortcut_consumes_f4_until_it_is_released(Keys alt)
    {
        KeyboardHarness input = new();
        KeyboardState chord = new(alt, Keys.F4);
        KeyboardState f4 = new(Keys.F4);
        Assert.Equal(WindowShortcut.Close, input.Read(chord));
        Assert.False(input.Gameplay.BattleDebugRequested);
        Assert.Null(input.Read(chord));
        Assert.Null(input.Read(f4));
        Assert.False(input.Gameplay.BattleDebugRequested);
        input.Read(default);
        Assert.Null(input.Read(f4));
        Assert.True(input.Gameplay.BattleDebugRequested);
    }

    [Fact]
    public void Exact_remapped_chord_with_additional_modifier_reaches_gameplay()
    {
        KeyboardHarness input = new();
        input.Gameplay.Profile = input.Gameplay.Profile.WithBinding(ControlAction.SpeedToggle, ControlDevice.Keyboard, new InputChord([Keys.LeftAlt, Keys.LeftControl, Keys.F4], []));
        Assert.Null(input.Read(new(Keys.LeftAlt, Keys.LeftControl, Keys.F4)));
        Assert.True(input.Gameplay.SpeedToggleRequested);
        Assert.False(input.Gameplay.BattleDebugRequested);
        input.Read(default);
        Assert.Null(input.Read(new(Keys.LeftAlt, Keys.LeftShift, Keys.F4)));
        Assert.True(input.Gameplay.BattleDebugRequested);
        Assert.False(input.Gameplay.SpeedToggleRequested);
    }

    [Fact]
    public void Close_takes_priority_over_window_mode_toggle()
    {
        KeyboardHarness input = new();
        Assert.Equal(WindowShortcut.Close, input.Read(new(Keys.LeftAlt, Keys.RightAlt, Keys.Enter, Keys.F4)));
        Assert.Equal(new KeyboardState(Keys.LeftAlt, Keys.RightAlt), input.Physical.ReadKeyboard());
    }

    [Fact]
    public void Host_routing_prefers_matching_modified_binding_over_bare_binding_for_same_key()
    {
        KeyboardState keys = new(Keys.LeftAlt, Keys.E);
        HostPhysicalInput input = new(true, () => true, () => keys, () => default, () => default);
        KeyboardShortcut<WindowShortcut>[] bindings = [new(WindowShortcut.ToggleMode, Keys.E), new(WindowShortcut.Close, Keys.E, Keys.LeftAlt)];
        input.BeginFrame();
        Assert.Equal(WindowShortcut.Close, input.RouteKeyboardShortcuts(bindings));
        keys = default;
        input.BeginFrame();
        Assert.Null(input.RouteKeyboardShortcuts(bindings));
        keys = new(Keys.LeftAlt, Keys.LeftShift, Keys.E);
        input.BeginFrame();
        Assert.Equal(WindowShortcut.ToggleMode, input.RouteKeyboardShortcuts(bindings));
    }

    [Theory]
    [InlineData(Keys.Enter)]
    [InlineData(Keys.F4)]
    public void Focus_restore_and_adding_alt_to_a_held_key_do_not_activate_window_shortcuts(Keys trigger)
    {
        KeyboardHarness input = new();
        KeyboardState chord = new(Keys.LeftAlt, trigger);
        input.Focused = false;
        input.Physical.LoseFocus();
        Assert.Null(input.Read(chord));
        input.Focused = true;
        Assert.Null(input.Read(chord));
        Assert.True(input.Physical.ReadKeyboard().IsKeyUp(trigger));
        input.Read(default);
        Assert.Null(input.Read(new(trigger)));
        Assert.Null(input.Read(chord));
        Assert.True(input.Physical.ReadKeyboard().IsKeyUp(trigger));
    }

    [Fact]
    public void Focus_loss_does_not_restore_a_consumed_key_while_it_remains_held()
    {
        KeyboardHarness input = new();
        Assert.Equal(WindowShortcut.Close, input.Read(new(Keys.LeftAlt, Keys.F4)));
        input.Focused = false;
        input.Physical.LoseFocus();
        input.Read(default);
        input.Focused = true;
        Assert.Null(input.Read(new(Keys.F4)));
        Assert.True(input.Physical.ReadKeyboard().IsKeyUp(Keys.F4));
        input.Read(default);
        Assert.Null(input.Read(new(Keys.F4)));
        Assert.True(input.Gameplay.BattleDebugRequested);
    }

    private sealed class KeyboardHarness
    {
        private KeyboardState keys;

        public KeyboardHarness()
        {
            Physical = new HostPhysicalInput(true, () => Focused, () => keys, () => default, () => default);
        }

        public bool Focused { get; set; } = true;
        public HostPhysicalInput Physical { get; }
        public KeyboardInput Gameplay { get; } = new();
        public InputFrame Frame { get; private set; }

        public WindowShortcut? Read(KeyboardState state, bool allowModeToggle = true)
        {
            keys = state;
            Physical.BeginFrame();
            WindowShortcut? shortcut = WindowHotkeys.Read(Physical, allowModeToggle);
            Frame = Gameplay.Read(Physical.ReadKeyboard(), Physical.ReadController(), Physical.CanRead);
            return shortcut;
        }
    }
}
