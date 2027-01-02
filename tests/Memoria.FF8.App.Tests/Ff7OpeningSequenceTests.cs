using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7OpeningSequenceTests
{
    [Fact]
    public void OnlyColdTitleStartsHaveOpeningCredits()
    {
        LaunchOptions title = new() { Ff7Debug = true };
        Assert.True(Ff7OpeningSequence.ShouldPlay(title));
        Assert.False(Ff7OpeningSequence.ShouldPlay(title with { Ff7StartNewGame = true }));
        Assert.False(Ff7OpeningSequence.ShouldPlay(title with { CrossoverStatePath = "transfer.ffsave" }));
        Assert.False(Ff7OpeningSequence.ShouldPlay(title with { StatePath = "save.ffsave" }));
        Assert.False(Ff7OpeningSequence.ShouldPlay(title with { DebugUiScreen = "debug-room" }));
        Assert.False(Ff7OpeningSequence.ShouldPlay(title with { OpenModManager = true }));
    }

    [Fact]
    public void CancelOnAnyFrameConsumesOnlyOnePressAndGoesStraightToTheMenu()
    {
        foreach (Ff7OpeningStage stage in Enum.GetValues<Ff7OpeningStage>().Where(stage => stage != Ff7OpeningStage.Complete))
        {
            Ff7OpeningSequence opening = new();
            for (int i = 0; i < 5 && opening.Stage != stage; i++)
            {
                opening.Next();
            }
            Assert.Equal(stage, opening.Stage);
            KeyboardInput input = new();
            input.Read(default, true);
            Assert.True(opening.HandleInput(input.Read(new KeyboardState(Keys.Escape), true)));
            Assert.Equal(Ff7OpeningStage.Complete, opening.Stage);
            Assert.False(opening.HandleInput(new InputFrame(0, 0, true, true, false, false)));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmAdvancesEachPublisherFilmAndSkipsTheCreditRollWithoutRepeating(bool controller)
    {
        Ff7OpeningSequence opening = new();
        KeyboardInput input = new();
        Read(false);
        foreach (Ff7OpeningStage next in new[] { Ff7OpeningStage.SquareMovie, Ff7OpeningStage.Credits, Ff7OpeningStage.Complete })
        {
            InputFrame press = Read(true);
            Assert.True(press.Confirm);
            Assert.True(opening.HandleInput(press));
            input.SuppressHeldUiInput();
            Assert.False(Read(true).Confirm);
            Assert.Equal(next, opening.Stage);
            Read(false);
        }

        InputFrame Read(bool held)
        {
            GamePadState pad = controller ? new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, held ? Buttons.A : 0) : default;
            return input.Read(!controller && held ? new KeyboardState(Keys.Enter) : default, pad, true);
        }
    }

    [Fact]
    public void TheSecondCycleBeginsWithSquareAndRestartsEachClock()
    {
        Ff7OpeningSequence opening = new();
        Assert.Equal("eidoslogo", opening.MovieName);
        opening.Next();
        for (int cycle = 0; cycle < 2; cycle++)
        {
            Assert.Equal("sqlogo", opening.MovieName);
            opening.Next();
            opening.Advance(TimeSpan.FromMilliseconds(999.5), 1000);
            Assert.Equal(Ff7OpeningStage.Credits, opening.Stage);
            opening.Advance(TimeSpan.FromMilliseconds(0.5), 1000);
            Assert.Equal("explode", opening.MovieName);
            opening.Next();
            Assert.Equal(Ff7OpeningStage.Logo, opening.Stage);
            Assert.Equal(0, opening.Milliseconds);
            opening.Advance(TimeSpan.FromMilliseconds(2000), 2000);
            Assert.Equal(0, opening.Milliseconds);
        }
    }
}
