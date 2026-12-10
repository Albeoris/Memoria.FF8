using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class MenuSceneTransitionTests
{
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
