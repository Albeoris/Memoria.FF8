using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class DuelExclusiveInputTests
{
    [Fact]
    public void Duel_routes_native_keyboard_buttons_without_host_shortcuts_or_menu_edges()
    {
        KeyboardInput input = new() { NativeButtonsOwnInput = true, RecoveryNavigationEnabled = true };
        KeyboardState keys = new(Keys.X, Keys.C, Keys.V, Keys.S, Keys.H, Keys.G, Keys.D, Keys.F, Keys.J, Keys.A, Keys.Up, Keys.F1, Keys.F2, Keys.F3, Keys.F4, Keys.F5, Keys.F6, Keys.F7, Keys.F9, Keys.F10, Keys.Enter, Keys.Escape);
        Assert.Equal(default(InputFrame), input.Read(keys, true));
        Assert.Equal((ushort)0x19FF, input.HeldFieldButtons);
        Assert.Equal(input.HeldFieldButtons, input.HeldControlButtons);
        AssertNoHostActions(input);

        input.NativeButtonsOwnInput = false;
        InputFrame held = input.Read(keys, true);
        Assert.Equal(default(InputFrame), held);
        AssertNoHostActions(input);
        input.Read(new KeyboardState(), true);
        input.Read(new KeyboardState(Keys.V, Keys.F1), true);
        Assert.True(input.GameMenuRequested);
        Assert.True(input.SpeedToggleRequested);
    }

    [Fact]
    public void Duel_routes_controller_buttons_and_consumes_edges_until_release()
    {
        KeyboardInput input = new();
        input.Read(new KeyboardState(), new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.None), true);
        input.NativeButtonsOwnInput = true;
        GamePadState pad = new(Vector2.UnitX, Vector2.UnitY, 0, 0, [Buttons.A, Buttons.B, Buttons.Y, Buttons.Start, Buttons.LeftShoulder, Buttons.RightShoulder]);
        Assert.Equal(default(InputFrame), input.Read(new KeyboardState(), pad, true));
        Assert.NotEqual((ushort)0, input.HeldFieldButtons);
        AssertNoHostActions(input);
        input.NativeButtonsOwnInput = false;
        InputFrame held = input.Read(new KeyboardState(), pad, true);
        Assert.Equal(default(InputFrame), held);
        Assert.False(input.GameMenuRequested);
        Assert.False(input.PauseRequested);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void DuelBindingsRoundTripAndFollowTheMappedActionsOnBothDevices()
    {
        var profile = ControlsProfile.CreateDefault().WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.L], []));
        KeyboardInput input = new() { Profile = profile, NativeButtonsOwnInput = true };
        input.Read(new KeyboardState(), true);
        input.Read(new KeyboardState(Keys.L), true);
        Assert.Equal((ushort)0x40, input.HeldDuelButtons);
        Assert.Equal(input.NativeButtonBindingPrompt(0x40), input.DuelButtonBindingPrompt(0x40));

        profile = profile.SwapDuelButtons(ControlDevice.Keyboard, ControlAction.Confirm, ControlAction.Menu)
            .SwapDuelButtons(ControlDevice.Controller, ControlAction.Confirm, ControlAction.Card)
            .WithControllerSettings(0.2f, 0.2f, 0.5f)
            .WithBinding(ControlAction.Confirm, ControlDevice.Keyboard, new([Keys.P], []));
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json");
        try
        {
            profile.Save(path);
            input.Profile = ControlsProfile.Load(path);
        }
        finally
        {
            File.Delete(path);
        }

        input.Read(new KeyboardState(), true);
        input.Read(new KeyboardState(Keys.P, Keys.Up, Keys.J), true);
        Assert.Equal((ushort)0x1140, input.HeldControlButtons);
        Assert.Equal((ushort)0x1020, input.HeldDuelButtons);
        Assert.Equal(input.NativeButtonBindingPrompt(0x40), input.DuelButtonBindingPrompt(0x20));
        AssertNoHostActions(input);

        input.Read(new KeyboardState(), new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.None), true);
        input.Read(new KeyboardState(), new GamePadState(Vector2.Zero, Vector2.Zero, 0, 0, Buttons.A), true);
        Assert.Equal((ushort)0x40, input.HeldControlButtons);
        Assert.Equal((ushort)0x80, input.HeldDuelButtons);
        Assert.Equal(input.NativeButtonBindingPrompt(0x40), input.DuelButtonBindingPrompt(0x80));
        AssertNoHostActions(input);
    }

    [Fact]
    public void CrossGameBoostUsesTheSameClockAndWarningState()
    {
        NativeGuardianBoostProfile profile = new(45, 40, 250, 100, true, 15, 14, [new(40, 60, 85, 12)], 30, 10, true);
        CrossoverGuestGuardianBoost boost = new(1, 2, true, new(42), NativeBattleUiServices.Initialize()) { Profile = profile };
        boost = boost.Register(64);
        Assert.Equal((short)30, boost.Widget!.WindowRemaining);
        for (int index = 0; index < 15; index++)
        {
            boost = boost.Advance(1).Advance().Advance().Advance();
        }
        Assert.Equal((byte)4, boost.Widget!.Phase);
        Assert.Equal((byte)12, boost.Widget.WarningSteps);
        Assert.Equal((ushort)45, boost.Widget.DisplayPercent);
    }

    private static void AssertNoHostActions(KeyboardInput input)
    {
        Assert.False(input.GameMenuRequested);
        Assert.False(input.PauseRequested);
        Assert.False(input.SpeedToggleRequested);
        Assert.False(input.DebugRoomRequested);
        Assert.False(input.BattleDebugRequested);
        Assert.False(input.BattleInstantVictoryRequested);
        Assert.False(input.BattleAdvanceTurnRequested);
        Assert.False(input.GunbladeTriggerRequested);
        Assert.False(input.GuardianBoostRequested);
        Assert.False(input.GuardianFormSkipRequested);
        Assert.False(input.UiConfirmRequested);
        Assert.False(input.UiCancelRequested);
        Assert.False(input.UiDetailRequested);
        Assert.False(input.CancelHeld);
        Assert.False(input.UiTabRequested);
        Assert.False(input.UiReverseTabRequested);
        Assert.False(input.UiSwitchColumnRequested);
        Assert.Equal(0, input.UiPaneFocus);
        Assert.Equal(0, input.UiCharacterPage);
    }
}
