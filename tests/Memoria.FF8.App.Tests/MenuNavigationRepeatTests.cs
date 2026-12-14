using Memoria.FF8.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class MenuNavigationRepeatTests
{
    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void NavigationSourcesShareImmediateDelayAndBoundedRepeat(int source)
    {
        KeyboardInput keyboard = new() { RecoveryNavigationEnabled = source == 3 };
        if (source is 3 or 4)
        {
            keyboard.Profile = keyboard.Profile.WithBinding(ControlAction.MoveDown, ControlDevice.Keyboard, new InputChord([Keys.K], []), replaceConflicts: true);
        }
        Read(0, false);
        Assert.Equal(1, Read(10, true).MenuVertical);
        Assert.Equal(0, Read(359, true).MenuVertical);
        Assert.Equal(1, Read(360, true).MenuVertical);
        Assert.Equal(0, Read(459, true).MenuVertical);
        Assert.Equal(1, Read(460, true).MenuVertical);
        Assert.Equal(1, Read(2000, true).MenuVertical);
        Assert.Equal(0, Read(2000, true).MenuVertical);
        Assert.Equal(0, Read(2001, false).MenuVertical);
        Assert.Equal(1, Read(2002, true).MenuVertical);

        InputFrame Read(int time, bool held)
        {
            KeyboardState keys = held && source is 0 or 3 or 4 ? new KeyboardState(source == 4 ? Keys.K : Keys.Down) : default;
            GamePadState pad = new(source == 2 && held ? new Vector2(0, -1) : Vector2.Zero, Vector2.Zero, 0, 0, source == 1 && held ? Buttons.DPadDown : Buttons.None);
            return keyboard.Read(keys, pad, true, TimeSpan.FromMilliseconds(time));
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void OppositionIsNeutralAndReversalIsImmediateWithoutChangingPhysicalAxes()
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, Pad(), true, TimeSpan.Zero);
        Assert.Equal(1, Read(10, Keys.Down).MenuVertical);
        InputFrame opposed = Read(400, Keys.Up, Keys.Down);
        Assert.Equal(0, opposed.MenuVertical);
        Assert.Equal(0, opposed.Vertical);
        InputFrame reversed = Read(401, Keys.Up);
        Assert.Equal(-1, reversed.MenuVertical);
        Assert.Equal(-1, reversed.Vertical);
        Assert.Equal((ushort)0x1000, keyboard.HeldControlButtons);
        Assert.Equal(0, Read(402, Keys.Up).MenuVertical);

        InputFrame Read(int time, params Keys[] keys)
        {
            return keyboard.Read(new KeyboardState(keys), Pad(), true, TimeSpan.FromMilliseconds(time));
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void MixedSourcesProduceOnePulseAndSuppressionDrainsHeldNavigation()
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, Pad(), true, TimeSpan.Zero);
        InputFrame Read(int time)
        {
            return keyboard.Read(new KeyboardState(Keys.Down), Pad(Buttons.DPadDown), true, TimeSpan.FromMilliseconds(time));
        }
        Assert.Equal(1, Read(10).MenuVertical);
        Assert.Equal(1, Read(360).MenuVertical);
        keyboard.SuppressHeldUiInput();
        Assert.Equal(0, Read(1000).MenuVertical);
        keyboard.Read(default, Pad(), true, TimeSpan.FromMilliseconds(1001));
        Assert.Equal(1, Read(1002).MenuVertical);
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(false)]
    [InlineData(true)]
    public void FocusReentryDisarmsHeldDirectionButAllowsANewOppositeDirection(bool useController)
    {
        KeyboardInput keyboard = new();
        Sample(0, 0, true);
        Assert.Equal(1, Sample(10, 1, true).MenuVertical);
        Assert.Equal(0, Sample(360, 1, false).MenuVertical);
        Assert.Equal(0, Sample(500, 1, true).MenuVertical);
        Assert.Equal(0, Sample(1000, 1, true).MenuVertical);
        Assert.Equal(-1, Sample(1001, -1, true).MenuVertical);
        Assert.Equal(0, Sample(1100, -1, true).MenuVertical);
        Assert.Equal(-1, Sample(1351, -1, true).MenuVertical);

        InputFrame Sample(int time, int direction, bool active)
        {
            KeyboardState keys = !useController && direction != 0 ? new KeyboardState(direction > 0 ? Keys.Down : Keys.Up) : default;
            GamePadState pad = useController && direction != 0 ? Pad(direction > 0 ? Buttons.DPadDown : Buttons.DPadUp) : Pad();
            return keyboard.Read(keys, pad, active, TimeSpan.FromMilliseconds(time));
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void ControllerGenerationChangesAndNativeOwnershipDrainDirectionUntilRelease()
    {
        KeyboardInput keyboard = new();
        Sample(0, false);
        Assert.Equal(1, Sample(10, true).MenuVertical);
        keyboard.ControllerGeneration++;
        Assert.Equal(0, Sample(400, true).MenuVertical);
        Assert.Equal(0, Sample(1000, true).MenuVertical);
        Sample(1001, false);
        Assert.Equal(1, Sample(1002, true).MenuVertical);
        keyboard.NativeButtonsOwnInput = true;
        Assert.Equal(default(InputFrame), Sample(1500, true));
        keyboard.NativeButtonsOwnInput = false;
        Assert.Equal(0, Sample(2000, true).MenuVertical);
        Sample(2001, false);
        Assert.Equal(1, Sample(2002, true).MenuVertical);

        InputFrame Sample(int time, bool held)
        {
            return keyboard.Read(default, held ? Pad(Buttons.DPadDown) : Pad(), true, TimeSpan.FromMilliseconds(time));
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void RepeatDoesNotRepeatActionsOrChangeNativeMasksAndMovement()
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, Pad(), true, TimeSpan.Zero);
        KeyboardState keys = new(Keys.Right, Keys.X, Keys.C, Keys.V);
        InputFrame initial = keyboard.Read(keys, Pad(), true, TimeSpan.FromMilliseconds(10));
        Assert.True(initial.Confirm);
        Assert.True(initial.Cancel);
        Assert.True(keyboard.GameMenuRequested);
        ushort held = keyboard.HeldControlButtons;
        InputFrame repeated = keyboard.Read(keys, Pad(), true, TimeSpan.FromMilliseconds(360));
        Assert.Equal(1, repeated.MenuHorizontal);
        Assert.Equal(1, repeated.Horizontal);
        Assert.Equal(0, keyboard.MenuHorizontalPressed);
        Assert.Equal(held, keyboard.HeldControlButtons);
        Assert.False(repeated.Confirm);
        Assert.False(repeated.Cancel);
        Assert.False(keyboard.GameMenuRequested);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void FieldAndWorldGameMenuListsReceiveRepeatedNavigation()
    {
        MenuController menu = new();
        menu.Open("main", demo: true);
        string? initial = menu.SelectedEntry?.Id;
        KeyboardInput keyboard = new();
        Sample(0, false);
        Sample(10, true);
        string? afterPress = menu.SelectedEntry?.Id;
        Assert.NotEqual(initial, afterPress);
        Sample(359, true);
        Assert.Equal(afterPress, menu.SelectedEntry?.Id);
        Sample(360, true);
        Assert.NotEqual(afterPress, menu.SelectedEntry?.Id);

        void Sample(int time, bool held)
        {
            InputFrame input = keyboard.Read(default, held ? Pad(Buttons.DPadDown) : Pad(), true, TimeSpan.FromMilliseconds(time));
            if (input.MenuVertical != 0)
            {
                menu.Navigate(input.MenuVertical < 0 ? MenuInput.Up : MenuInput.Down);
            }
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void SaveSlotListReceivesRepeatedNavigationWithoutConfirming()
    {
        string directory = Path.Combine(Path.GetTempPath(), "memoria-navigation-" + Guid.NewGuid().ToString("N"));
        try
        {
            PlayerSaveStore store = new(Path.Combine(directory, "state.json"), Path.Combine(directory, "saves"));
            PlayerSaveMenu menu = new(store);
            menu.Open(PlayerSaveMenuMode.Save);
            KeyboardInput keyboard = new();
            Sample(0, false);
            Sample(10, true);
            int afterPress = menu.Selection;
            Assert.Equal(1, afterPress);
            Sample(359, true);
            Assert.Equal(afterPress, menu.Selection);
            Sample(360, true);
            Assert.Equal(afterPress + 1, menu.Selection);
            Assert.True(menu.IsOpen);

            void Sample(int time, bool held)
            {
                InputFrame input = keyboard.Read(default, held ? Pad(Buttons.DPadDown) : Pad(), true, TimeSpan.FromMilliseconds(time));
                menu.Update(input, _ => Assert.Fail("Unexpected save."), _ => Assert.Fail("Unexpected load."));
            }
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void CardSelectionViewReceivesRepeatedNavigationWithoutSelectingCards()
    {
        TripleTriadCard[] cards = Enumerable.Range(0, 110).Select(id => new TripleTriadCard(id, 5, 5, 5, 5, TripleTriadElement.None)).ToArray();
        TripleTriadController controller = new(cards, Enumerable.Range(0, 20).ToDictionary(id => id, _ => 1), [20, 21, 22, 23, 24], id => id.ToString());
        UiView view = controller.BuildView();
        view.Resize(960, 672);
        KeyboardInput keyboard = new();
        Sample(0, false);
        Sample(10, true);
        int afterPress = controller.Selection;
        Assert.Equal(1, afterPress);
        Sample(359, true);
        Assert.Equal(afterPress, controller.Selection);
        Sample(360, true);
        Assert.Equal(afterPress + 1, controller.Selection);
        Assert.Empty(controller.Deck);

        void Sample(int time, bool held)
        {
            InputFrame input = keyboard.Read(default, held ? Pad(Buttons.DPadDown) : Pad(), true, TimeSpan.FromMilliseconds(time));
            if (input.MenuVertical != 0)
            {
                view.Key(input.MenuVertical < 0 ? UiKey.Up : UiKey.Down);
            }
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void OpposingStickAndDigitalDirectionsAreNeutralOnlyForMenuNavigation()
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, Pad(), true, TimeSpan.Zero);
        GamePadState pad = new(new Vector2(0, -1), Vector2.Zero, 0, 0, Buttons.None);
        InputFrame opposed = keyboard.Read(new KeyboardState(Keys.Up), pad, true, TimeSpan.FromMilliseconds(10));
        Assert.Equal(0, opposed.MenuVertical);
        Assert.Equal(-1, opposed.Vertical);
        Assert.Equal((ushort)0x1000, keyboard.HeldControlButtons);
        InputFrame released = keyboard.Read(default, pad, true, TimeSpan.FromMilliseconds(11));
        Assert.Equal(1, released.MenuVertical);
        Assert.Equal(1, released.Vertical);
        Assert.Equal(0, keyboard.Read(default, pad, true, TimeSpan.FromMilliseconds(360)).MenuVertical);
        Assert.Equal(1, keyboard.Read(default, pad, true, TimeSpan.FromMilliseconds(361)).MenuVertical);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void ScreenOwnershipChangeDisarmsHeldNavigationWithoutDisarmingPhysicalGameplay()
    {
        KeyboardInput keyboard = new();
        keyboard.Read(default, Pad(), true, TimeSpan.Zero);
        Read(10, Keys.Right);
        MethodInfo disarm = typeof(KeyboardInput).GetMethod("SuppressHeldMenuNavigation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        disarm.Invoke(keyboard, null);
        disarm.Invoke(keyboard, null);
        InputFrame held = Read(1000, Keys.Right);
        Assert.Equal(0, held.MenuHorizontal);
        Assert.Equal(1, held.Horizontal);
        Assert.Equal((ushort)0x2000, keyboard.HeldControlButtons);
        Assert.Equal(0, keyboard.MenuHorizontalPressed);
        InputFrame opposite = Read(1001, Keys.Left);
        Assert.Equal(-1, opposite.MenuHorizontal);
        Assert.Equal(-1, keyboard.MenuHorizontalPressed);
        Assert.Equal(0, Read(1350, Keys.Left).MenuHorizontal);
        Assert.Equal(-1, Read(1351, Keys.Left).MenuHorizontal);

        InputFrame Read(int time, params Keys[] keys)
        {
            return keyboard.Read(new KeyboardState(keys), Pad(), true, TimeSpan.FromMilliseconds(time));
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void BattleHostRoutesRepeatedDirectionWithoutRepeatingConfirmOrCancel()
    {
        KeyboardInput keyboard = new();
        RecreateGame host = (RecreateGame)RuntimeHelpers.GetUninitializedObject(typeof(RecreateGame));
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(RecreateGame).GetField("keyboard", flags)!.SetValue(host, keyboard);
        MethodInfo route = typeof(RecreateGame).GetMethod("NavigateBattleView", flags)!;
        List<MenuInput> actions = [];
        keyboard.Read(default, Pad(), true, TimeSpan.Zero);
        Sample(10);
        Assert.Equal(new[] { MenuInput.Down, MenuInput.Confirm }, actions);
        actions.Clear();
        Sample(359);
        Assert.Empty(actions);
        Sample(360);
        Assert.Equal(new[] { MenuInput.Down }, actions);

        void Sample(int time)
        {
            InputFrame input = keyboard.Read(new KeyboardState(Keys.Down, Keys.X), Pad(), true, TimeSpan.FromMilliseconds(time));
            route.Invoke(host, [(Action<MenuInput>)actions.Add, input, false]);
        }
    }

    private static GamePadState Pad(params Buttons[] buttons)
    {
        return new(Vector2.Zero, Vector2.Zero, 0, 0, buttons);
    }
}
