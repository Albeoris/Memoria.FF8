using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9BlackjackTests
{
    [Theory]
    [InlineData(14, 10, 10, 9, 1015)]
    [InlineData(14, 10, 10, 14, 1000)]
    [InlineData(9, 10, 10, 14, 990)]
    public void NaturalPaysOnlyOnAnUnsplitWinningHand(int first, int dealer, int second, int hole, int chips)
    {
        BlackjackTable game = Deal(first, dealer, second, hole);
        Assert.True(game.Revealed);
        Assert.Equal(BlackjackPhase.Result, game.Phase);
        Assert.Equal(chips, game.Chips);
        game.Play(BlackjackMove.Double);
        game.AdjustWager(1);
        Tick(game, BlackjackTable.ResultTicks);
        Assert.Equal(BlackjackPhase.Wager, game.Phase);
        Assert.Empty(game.Dealer.Cards);
        Assert.Equal(10, game.Wager);
        Assert.Equal(chips, game.Chips);
    }

    [Fact]
    public void HitConvertsASoftAceAndDealerStandsOnSoftSeventeen()
    {
        BlackjackTable game = Deal(14, 14, 5, 6, 10);
        Assert.False(game.Revealed);
        Assert.Equal(6, game.Player.Minimum);
        Assert.Equal(16, game.Player.Total);
        Assert.True(game.CanDouble);
        game.Play(BlackjackMove.Hit);
        game.Play(BlackjackMove.Stand);
        Assert.Same(game.Player, game.Receiving);
        Tick(game, BlackjackTable.DealTicks);
        Assert.Equal(16, game.Player.Minimum);
        Assert.Equal(16, game.Player.Total);
        Assert.False(game.CanDouble);
        game.Play(BlackjackMove.Double);
        Assert.Equal(BlackjackPhase.Player, game.Phase);
        game.Play(BlackjackMove.Stand);
        Assert.Equal(BlackjackPhase.Result, game.Phase);
        Assert.Equal(990, game.Chips);
        Assert.Equal(2, game.Dealer.Cards.Count);
    }

    [Fact]
    public void DoubleDealsOnceThenTheDealerMustDrawUntilSeventeenOrBust()
    {
        BlackjackTable game = Deal(5, 10, 6, 2, 8, 4, 9);
        game.Play(BlackjackMove.Double);
        Tick(game, BlackjackTable.DealTicks);
        Assert.True(game.Revealed);
        Assert.Same(game.Dealer, game.Receiving);
        Tick(game, 2 * BlackjackTable.DealTicks);
        Assert.Equal(BlackjackPhase.Bust, game.Phase);
        Tick(game, 10);
        Assert.Equal(25, game.Dealer.Total);
        Assert.Equal(19, game.Player.Total);
        Assert.Equal(1020, game.Chips);
    }

    [Fact]
    public void SplitAcesReceiveOneCardEachAndAreSettledInOrder()
    {
        BlackjackTable game = Deal(14, 10, 14, 8, 13, 5);
        Assert.True(game.CanSplit);
        game.Play(BlackjackMove.Split);
        Assert.Single(game.Player.Cards);
        Assert.Single(game.Split!.Cards);
        Tick(game, BlackjackTable.DealTicks);
        Assert.Same(game.Split, game.Receiving);
        Tick(game, BlackjackTable.DealTicks);
        Assert.Equal(BlackjackPhase.Result, game.Phase);
        Assert.Same(game.Player, game.Active);
        Assert.Equal(1010, game.Chips);
        Tick(game, BlackjackTable.ResultTicks);
        Assert.Same(game.Split, game.Active);
        Assert.Equal(1000, game.Chips);
        Tick(game, BlackjackTable.ResultTicks);
        Assert.Null(game.Split);
    }

    [Fact]
    public void PairRequiresEqualRanksAndCannotBeSplitAgain()
    {
        Assert.False(Deal(11, 5, 13, 9).CanSplit);
        BlackjackTable game = Deal(8, 8, 8, 5, 8, 10, 2, 10, 10);
        game.Play(BlackjackMove.Split);
        Tick(game, BlackjackTable.DealTicks);
        Assert.False(game.CanSplit);
        Assert.True(game.CanDouble);
        game.Play(BlackjackMove.Double);
        Tick(game, BlackjackTable.DealTicks + 10);
        Assert.Same(game.Split, game.Receiving);
        Tick(game, BlackjackTable.DealTicks);
        game.Play(BlackjackMove.Hit);
        Tick(game, BlackjackTable.DealTicks);
        game.Play(BlackjackMove.Hit);
        Tick(game, BlackjackTable.DealTicks + 10);
        Assert.Equal(2, game.Dealer.Cards.Count);
        Assert.Equal(980, game.Chips);
        Tick(game, BlackjackTable.ResultTicks);
        Assert.Equal(970, game.Chips);
    }

    [Fact]
    public void TheCutCardEndsTheShoeOnlyAfterTheLastHand()
    {
        BlackjackTable game = new(2000, Enumerable.Repeat(32, 312).ToArray());
        Tick(game, 78);
        for (int step = 0; step < 120; step++)
        {
            game.AdjustWager(1);
        }
        Assert.Equal(1000, game.Wager);
        for (int round = 0; round < 63; round++)
        {
            Assert.Equal(BlackjackPhase.Wager, game.Phase);
            game.Deal();
            Tick(game, 4 * BlackjackTable.DealTicks);
            game.Play(BlackjackMove.Stand);
            Assert.Equal(BlackjackPhase.Result, game.Phase);
            Tick(game, BlackjackTable.ResultTicks);
        }
        Assert.Equal(BlackjackPhase.Leaving, game.Phase);
        Assert.Equal(2000, game.Chips);
    }

    [Fact]
    public void WagerCannotExceedBankrollAndLosingTheLastStakeClosesTheTable()
    {
        BlackjackTable game = new(25, Shoe(8, 10, 8, 9));
        Tick(game, 78);
        game.AdjustWager(-1);
        Assert.Equal(10, game.Wager);
        game.AdjustWager(1);
        game.AdjustWager(1);
        Assert.Equal(25, game.Wager);
        game.Deal();
        Tick(game, 4 * BlackjackTable.DealTicks);
        Assert.False(game.CanSplit);
        Assert.False(game.CanDouble);
        game.Play(BlackjackMove.Split);
        game.Play(BlackjackMove.Double);
        Assert.Null(game.Split);
        Assert.False(game.Player.Doubled);
        game.Play(BlackjackMove.Stand);
        Assert.Equal(BlackjackPhase.Leaving, game.Phase);
        Tick(game, 60);
        Assert.Equal(BlackjackPhase.Finished, game.Phase);
        Assert.Equal(BlackjackTable.InitialChips, game.Chips);
    }

    [Theory]
    [InlineData("US", false)]
    [InlineData("FR", true)]
    public void InstalledTableOpensOnlyAfterTheEndingCodeAndPauseAndReturnsToTheSameSave(string language, bool controller)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path, language);
        string? save = Environment.GetEnvironmentVariable("MEMORIA_FF9_COMPLETED_SAVE");
        Ff9Session session;
        if (language == "US" && !string.IsNullOrEmpty(save))
        {
            session = Ff9Session.Restore(resources, File.ReadAllBytes(save));
        }
        else
        {
            session = Ff9Session.NewGame(resources);
            session.State.Ending = new EndingState { Phase = EndingPhase.Complete, Ticks = EndingState.CompletionTick(resources.EndingHud) };
            session = Ff9Session.Restore(resources, session.Capture());
        }
        Assert.True(session.GameCompleted);
        byte[] before = session.Capture();
        Assert.Equal(16, resources.EndingControls.Count);
        Assert.Equal(54, resources.Blackjack.Pips.Sum(row => row.Length));
        using GpuTestDevice device = new();
        using RenderTarget2D target = device.CreateTarget(960, 660);
        using PcmAudioOutput output = new(new PcmMixer());
        using Ff9Scene scene = new(device.Device, output, resources, "", new UiPreferences(), false);
        KeyboardInput keyboard = new();
        Ff9Blackjack input = scene.Blackjack;
        Press(null);
        long ending = Brightness();
        Assert.False(Press(ControlAction.Confirm));
        Assert.False(Press(ControlAction.Pause));
        Assert.Null(input.Table);
        ControlAction[] actions = resources.EndingControls.Select(Action).ToArray();
        Assert.True(Press(actions[0]));
        Assert.False(Press(ControlAction.Select));
        Assert.False(Press(ControlAction.Pause));
        Assert.Null(input.Table);
        foreach (ControlAction action in actions)
        {
            Assert.True(Press(action), action.ToString());
        }
        Assert.Null(input.Table);
        Assert.True(Press(ControlAction.Pause));
        BlackjackTable game = Assert.IsType<BlackjackTable>(input.Table);
        Assert.Equal(BlackjackPhase.Shuffling, game.Phase);
        Advance(1.4);
        long wager = Brightness();
        Assert.NotEqual(ending, wager);
        Assert.Equal(BlackjackPhase.Wager, game.Phase);
        Press(ControlAction.RotateRight);
        Assert.Equal(20, game.Wager);
        Press(ControlAction.RotateLeft);
        Assert.Equal(10, game.Wager);
        Press(ControlAction.MoveRight);
        Press(ControlAction.Confirm);
        Assert.Equal(20, game.Wager);
        Press(ControlAction.MoveLeft);
        Press(ControlAction.Confirm);
        Advance(1);
        Assert.Equal(BlackjackPhase.Dealing, game.Phase);
        Assert.NotEqual(wager, Brightness());
        Advance(1);
        if (game.Phase == BlackjackPhase.Player)
        {
            Assert.False(game.Revealed);
            Assert.NotEqual(wager, Brightness());
            Press(ControlAction.Confirm);
        }
        for (int i = 0; i < 15 && game.Phase != BlackjackPhase.Result; i++)
        {
            Advance(0.5);
        }
        Assert.Equal(BlackjackPhase.Result, game.Phase);
        Advance(0.5);
        Assert.NotEqual(wager, Brightness());
        Assert.True(Press(ControlAction.Cancel));
        Assert.Null(input.Table);
        Assert.Equal(ending, Brightness());
        Assert.Equal(before, session.Capture());

        void Advance(double seconds)
        {
            input.Update(default, 0, false, TimeSpan.FromSeconds(seconds));
        }

        bool Press(ControlAction? action)
        {
            InputChord chord = action is { } key ? keyboard.Profile.GetBindings(key, controller ? ControlDevice.Controller : ControlDevice.Keyboard).First() : new([], []);
            GamePadState pad = controller ? new GamePadState(Vector2.Zero, Vector2.Zero, chord.Buttons.Contains(Buttons.LeftTrigger) ? 1 : 0, chord.Buttons.Contains(Buttons.RightTrigger) ? 1 : 0, chord.Buttons) : default;
            Runtime.InputFrame frame = keyboard.Read(new KeyboardState(chord.Keys), pad, true);
            bool handled = input.Update(frame, keyboard.HeldControlButtons, keyboard.PauseRequested, TimeSpan.Zero);
            input.Update(keyboard.Read(default, controller ? new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.None) : default, true), keyboard.HeldControlButtons, false, TimeSpan.Zero);
            return handled;
        }

        long Brightness()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(session, keyboard, target.Bounds, false, false, TimeSpan.Zero);
            return GpuTestDevice.Read(target).Sum(color => (long)color.R + color.G + color.B);
        }

        static ControlAction Action(string name) => name switch
        {
            "LeftTrigger" => ControlAction.CameraLeft,
            "RightTrigger" => ControlAction.CameraRight,
            "LeftBumper" => ControlAction.RotateLeft,
            "RightBumper" => ControlAction.RotateRight,
            "Special" => ControlAction.Card,
            "Up" or "Down" or "Left" or "Right" => Enum.Parse<ControlAction>("Move" + name),
            _ => Enum.Parse<ControlAction>(name)
        };
    }

    private static BlackjackTable Deal(params int[] ranks)
    {
        BlackjackTable game = new(BlackjackTable.InitialChips, Shoe(ranks));
        Tick(game, 78);
        game.Deal();
        Tick(game, 4 * BlackjackTable.DealTicks);
        return game;
    }

    private static int[] Shoe(params int[] ranks)
    {
        int[] shoe = new int[312];
        for (int i = 0; i < ranks.Length; i++)
        {
            shoe[i] = (ranks[i] - 2) * 4 + i % 4;
        }
        return shoe;
    }

    private static void Tick(BlackjackTable game, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            game.Tick();
        }
    }
}
