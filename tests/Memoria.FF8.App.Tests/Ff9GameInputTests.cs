using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9GameInputTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PauseShortcutsRequireANewPressAndCancelDoesNotReachTheField(bool controller)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources);
        KeyboardInput keyboard = new() { RecoveryNavigationEnabled = true };
        Ff9GameInput controls = new();
        bool paused = false;
        Sample();
        Sample(Keys.H, Buttons.LeftShoulder);
        Assert.False(session.Configuration.BattleAssistance);
        Sample();
        Sample(Keys.A, Buttons.Start);
        Assert.True(paused);
        Sample();
        Sample(Keys.H, Buttons.LeftShoulder);
        Sample(Keys.H, Buttons.LeftShoulder);
        Assert.True(session.Configuration.BattleAssistance);
        Sample();
        Sample(Keys.D, Buttons.LeftTrigger);
        Assert.True(session.Configuration.Attack9999);
        Sample();
        Sample(Keys.F, Buttons.RightTrigger);
        Assert.True(session.Configuration.NoRandomEncounters);
        Sample();
        Assert.True(Sample(Keys.G, Buttons.RightShoulder));
        Assert.False(Sample(Keys.G, Buttons.RightShoulder));
        Sample();
        Sample(Keys.Escape, Buttons.B);
        Assert.False(paused);
        Sample(Keys.Escape, Buttons.B);
        Assert.Equal(0, controls.Take().Buttons);

        bool Sample(Keys key = Keys.None, Buttons button = Buttons.None)
        {
            KeyboardState keys = controller || key == Keys.None ? default : new KeyboardState(key);
            GamePadState pad = controller ? new GamePadState(Vector2.Zero, Vector2.Zero, button == Buttons.LeftTrigger ? 1 : 0, button == Buttons.RightTrigger ? 1 : 0, button) : default;
            Runtime.InputFrame input = keyboard.Read(keys, pad, true);
            bool toggled = controls.TogglePause(keyboard, input, ref paused);
            if (!toggled && !paused)
            {
                controls.Sample(input, keyboard.HeldControlButtons);
            }
            return controls.UpdatePauseBoosters(session, keyboard.HeldControlButtons, !toggled && paused);
        }
    }

    [Fact]
    public void BattleMenuKeepsShortDirectionAndConfirmEdgesUntilTheNextTick()
    {
        Ff9GameInput input = new();
        input.Sample(new Runtime.InputFrame { MenuVertical = 1 }, 0);
        input.Sample(default, 0);
        Assert.Equal(new FieldInput(0x40) { BattleMenu = true, MenuDirections = 0x40 }, input.TakeBattle());
        Assert.Equal(new FieldInput(0) { BattleMenu = true }, input.TakeBattle());
        input.Sample(new Runtime.InputFrame { Confirm = true }, 0);
        input.Sample(default, 0);
        Assert.Equal(new FieldInput(Ff9Session.ConfirmButton) { BattleMenu = true }, input.TakeBattle());
        Assert.Equal(default, input.Take());
    }

    [Theory]
    [InlineData(0, 25, 1024)]
    [InlineData(63, 1024, 0)]
    [InlineData(127, 0, -1024)]
    [InlineData(168, -865, -548)]
    [InlineData(191, -1024, 0)]
    [InlineData(255, 0, 1024)]
    public void Field_movement_uses_the_desktop_twist_but_button_polls_see_the_original_direction(int twist, int x, int z)
    {
        FieldState field = new() { Twist = 182, AnalogTwist = twist };
        Ff9GameInput input = new();
        input.Sample(new Runtime.InputFrame(0, -1, false, false, false, false), 0);
        FieldInput expected = new(0x10, x, z);
        Assert.Equal(expected, input.Take(field));
        Assert.Equal(expected, input.Take(field));
        Assert.Equal(new FieldInput(0x10, 0, 1024), input.Take());
    }

    [Fact]
    public void Diagonal_tap_keeps_its_direction_bits_and_is_rotated_once_at_consumption()
    {
        FieldState field = new() { AnalogTwist = 63 };
        Ff9GameInput input = new();
        input.Sample(new Runtime.InputFrame(0.5f, -0.75f, false, false, false, false), 0);
        input.Sample(default, 0);
        Assert.Equal(new FieldInput(0x30, 768, -512), input.Take(field));
        Assert.Equal(default, input.Take(field));
    }

    [Theory]
    [InlineData(0x01, 0x100)]
    [InlineData(0x02, 0x200)]
    [InlineData(0x04, 0x400)]
    [InlineData(0x08, 0x800)]
    [InlineData(0x100, Ff9Session.SelectButton)]
    [InlineData(0x4B, 0xB00 | Ff9Session.ConfirmButton)]
    public void Camera_and_select_input_preserve_short_taps_and_held_chords(int mask, int expected)
    {
        Ff9GameInput input = new();
        input.Sample(default, (ushort)mask);
        input.Sample(default, 0);
        Assert.Equal(expected, input.Take().Buttons);
        Assert.Equal(0, input.Take().Buttons);

        input.Sample(default, (ushort)mask);
        Assert.Equal(expected, input.Take().Buttons);
        Assert.Equal(expected, input.Take().Buttons);
        input.Clear();
        Assert.Equal(0, input.Take().Buttons);
    }
}
