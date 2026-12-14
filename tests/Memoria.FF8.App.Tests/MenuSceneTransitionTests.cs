using Memoria.FF8.GameUi;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class MenuSceneTransitionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "GameplayRegression")]
    public void ContinuousStickAcrossOpeningMenuAndClosingOnlyRearmsUiSuppression(bool keyboardMenu)
    {
        KeyboardInput input = new();
        GamePadState held = new(new Vector2(.8f, .3f), new Vector2(.7f, -.3f), 0, 0, Buttons.None);
        var moving = input.Read(default, held, true);
        if (keyboardMenu)
        {
            Assert.Equal(0, input.Read(new KeyboardState(Keys.V), held, true).Horizontal);
            Assert.True(input.GameMenuRequested);
            Assert.Equal(ControlDevice.Keyboard, input.LastInputDevice);
        }
        input.SuppressHeldUiInput();
        for (int tick = 0; tick < 40; tick++)
        {
            Assert.Equal(0, input.Read(default, held, true).Horizontal);
        }
        input.SuppressHeldUiInput(suppressSticks: false);
        var resumed = input.Read(default, held, true);
        Assert.Equal(moving.Horizontal, resumed.Horizontal);
        Assert.Equal(moving.Vertical, resumed.Vertical);
        Assert.Equal(moving.CameraHorizontal, resumed.CameraHorizontal);
        Assert.Equal(moving.SecondaryVertical, resumed.SecondaryVertical);

        input.SuppressHeldUiInput();
        input.Read(default, held, false);
        input.Read(default, held, true);
        input.SuppressHeldUiInput(suppressSticks: false);
        Assert.Equal(0, input.Read(default, held, true).Horizontal);
        Assert.Equal(0, input.Read(default, held, true).CameraHorizontal);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void ClosingFadePreservesFractionalSticksAndDrainsOnlyPhysicalUiButtons()
    {
        KeyboardInput input = new();
        input.Read(default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.None), true);
        GamePadState held = new(new Vector2(.375f, .125f), new Vector2(.7f, -.3f), 0, 0, Buttons.B);
        var before = input.Read(default, held, true);
        Assert.True(before.Horizontal > 0);
        Assert.True(before.CameraHorizontal > 0);
        MenuSceneTransition transition = new(false);
        while (!transition.Complete)
        {
            input.Read(default, held, true);
            input.SuppressHeldUiInput(suppressSticks: transition.Opening);
            transition.Advance(TimeSpan.FromSeconds(1d / 60), () => { });
        }
        var resumed = input.Read(default, held, true);
        Assert.Equal(before.Horizontal, resumed.Horizontal);
        Assert.Equal(before.Vertical, resumed.Vertical);
        Assert.Equal(before.CameraHorizontal, resumed.CameraHorizontal);
        Assert.Equal(before.SecondaryVertical, resumed.SecondaryVertical);
        Assert.False(resumed.Cancel);
        Assert.Equal(0x10, input.HeldFieldButtons & 0x10);
        Assert.False(input.HasHeldUiButtons);
        input.Read(default, new GamePadState(new Vector2(.375f, .125f), Vector2.Zero, 0, 0, Buttons.None), true);
        input.Read(default, held, true);
        Assert.True(input.HasHeldUiButtons);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void ClosingFadeDoesNotRearmSticksDisarmedByFocusLossOrReconnect()
    {
        KeyboardInput input = new();
        GamePadState held = new(new Vector2(.8f, .3f), new Vector2(.7f, -.3f), 0, 0, Buttons.None);
        input.Read(default, held, false);
        input.Read(default, held, true);
        input.SuppressHeldUiInput(suppressSticks: false);
        Assert.Equal(0, input.Read(default, held, true).Horizontal);
        input.Read(default, new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.None), true);
        Assert.NotEqual(0, input.Read(default, held, true).Horizontal);
        input.ControllerGeneration++;
        input.Read(default, held, true);
        input.SuppressHeldUiInput(suppressSticks: false);
        Assert.Equal(0, input.Read(default, held, true).Horizontal);
    }

    [Theory]
    [InlineData(true, 60)]
    [InlineData(false, 60)]
    [InlineData(true, 144)]
    [InlineData(false, 30)]
    [Trait("Category", "GameplayRegression")]
    public void SurfacesSwitchOnceAtBlackAndRevealForAQuarterSecond(bool opening, int fps)
    {
        MenuSceneTransition transition = new(opening);
        int switches = 0;
        Assert.Equal(0, transition.BlackOpacity);
        Assert.Equal(opening, transition.Opening);
        TimeSpan step = TimeSpan.FromSeconds(1d / fps);
        TimeSpan outgoing = TimeSpan.Zero;
        while (!transition.Switched)
        {
            transition.Advance(step, () => switches++);
            outgoing += step;
            Assert.False(transition.Complete);
        }
        Assert.InRange(outgoing.TotalSeconds, .25, .25 + step.TotalSeconds);
        Assert.Equal(1, transition.BlackOpacity);
        Assert.Equal(1, switches);
        transition.Advance(TimeSpan.FromMilliseconds(125), () => switches++);
        Assert.Equal(.5f, transition.BlackOpacity);
        Assert.False(transition.Complete);
        transition.Advance(TimeSpan.FromMilliseconds(125), () => switches++);
        Assert.True(transition.Complete);
        Assert.Equal(0, transition.BlackOpacity);
        transition.Advance(TimeSpan.FromSeconds(20), () => switches++);
        Assert.Equal(1, switches);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void LateUpdatesKeepABlackHandoffAndDoNotReplayTheSwitch()
    {
        MenuSceneTransition transition = new(true);
        int switches = 0;
        transition.Advance(TimeSpan.FromSeconds(-1), () => switches++);
        Assert.Equal(0, transition.BlackOpacity);
        transition.Advance(TimeSpan.FromSeconds(20), () => switches++);
        Assert.Equal(1, switches);
        Assert.Equal(1, transition.BlackOpacity);
        Assert.False(transition.Complete);
        transition.Advance(TimeSpan.FromSeconds(20), () => switches++);
        Assert.Equal(1, switches);
        Assert.True(transition.Complete);
    }

    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    [Trait("Category", "GameplayRegression")]
    public void RootCancellationDefersClosingButPreservesTheCancelCue(MenuPresentation presentation)
    {
        MenuController menu = new(() => new MenuData(), _ => { }) { Presentation = presentation };
        MenuSceneTransition? transition = null;
        menu.DeferRootClose = () =>
        {
            transition = new(false);
            return true;
        };
        menu.Open();
        int version = menu.SessionVersion;
        List<MenuSound> sounds = [];
        menu.SoundRequested += sounds.Add;
        menu.Navigate(MenuInput.Cancel);
        Assert.True(menu.IsOpen);
        Assert.Equal(version, menu.SessionVersion);
        Assert.Equal(MenuSound.Cancel, Assert.Single(sounds));
        Assert.NotNull(transition);
        transition.Advance(MenuSceneTransition.LegDuration, menu.Close);
        Assert.False(menu.IsOpen);
        Assert.NotEqual(version, menu.SessionVersion);
        version = menu.SessionVersion;
        menu.Open("config");
        Assert.NotEqual(version, menu.SessionVersion);
    }
}
