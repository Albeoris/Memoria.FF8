using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using InputFrame = Memoria.FF8.Runtime.InputFrame;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9MovieSkipTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfirmShowsTheHintAndOnlyHoldingCancelSkips(bool controller)
    {
        Ff9MovieSkip skip = new();
        KeyboardInput keyboard = new() { RecoveryNavigationEnabled = true };
        MovieState movie = new();
        Assert.False(Sample(Keys.None, Buttons.None, 16));
        Assert.False(skip.Gesture.Visible);
        Assert.False(Sample(Keys.Enter, Buttons.A, 16));
        Assert.True(skip.Gesture.Visible);
        Assert.Equal(0f, skip.Gesture.Progress);
        Assert.False(Sample(Keys.Enter, Buttons.A, 1200));
        Assert.False(Sample(Keys.None, Buttons.None, 16));
        Assert.False(Sample(Keys.C, Buttons.B, 750));
        Assert.Equal(0.75f, skip.Gesture.Progress);
        Assert.False(Sample(Keys.None, Buttons.None, 16));
        Assert.Equal(0f, skip.Gesture.Progress);
        Assert.False(Sample(Keys.C, Buttons.B, 999));
        movie = new MovieState();
        Assert.False(Sample(Keys.C, Buttons.B, 1));
        Assert.False(skip.Update(movie, false, keyboard, default, TimeSpan.FromSeconds(2)));
        Assert.False(skip.Gesture.Visible);
        Assert.False(Sample(Keys.C, Buttons.B, 999));
        Assert.True(Sample(Keys.C, Buttons.B, 1));
        Assert.False(Sample(Keys.C, Buttons.B, 1000));

        bool Sample(Keys key, Buttons button, int milliseconds)
        {
            KeyboardState keys = controller || key == Keys.None ? default : new KeyboardState(key);
            GamePadState pad = controller ? new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, button) : default;
            InputFrame input = keyboard.Read(keys, pad, true);
            return skip.Update(movie, true, keyboard, input, TimeSpan.FromMilliseconds(milliseconds));
        }
    }
}
