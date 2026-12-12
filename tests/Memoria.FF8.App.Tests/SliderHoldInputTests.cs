using System.Globalization;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class SliderHoldInputTests
{
    [Theory]
    [InlineData(ControlDevice.Keyboard, false, -1)]
    [InlineData(ControlDevice.Keyboard, false, 1)]
    [InlineData(ControlDevice.Controller, false, -1)]
    [InlineData(ControlDevice.Controller, false, 1)]
    [InlineData(ControlDevice.Controller, true, -1)]
    [InlineData(ControlDevice.Controller, true, 1)]
    public void Volume_repeats_after_half_a_second_and_accelerates_while_held(ControlDevice device, bool useStick, int direction)
    {
        MenuController menu = new();
        menu.Open("config-audio", demo: true);
        menu.Data.Settings["Music volume"] = "50%";
        menu.SelectEntry("config-audio", "Music volume");
        KeyboardInput input = new();

        SampleHorizontal(menu, input, 0, device, useStick, 0);
        SampleHorizontal(menu, input, 10, device, useStick, direction);
        Assert.Equal(50 + direction, Volume(menu, "Music volume"));
        SampleHorizontal(menu, input, 509, device, useStick, direction);
        Assert.Equal(50 + direction, Volume(menu, "Music volume"));
        SampleHorizontal(menu, input, 510, device, useStick, direction);
        Assert.Equal(50 + 2 * direction, Volume(menu, "Music volume"));

        for (int time = 520; time <= 660; time += 10)
        {
            SampleHorizontal(menu, input, time, device, useStick, direction);
        }
        int earlySteps = Math.Abs(Volume(menu, "Music volume") - (50 + 2 * direction));
        Assert.True(earlySteps > 0);

        for (int time = 670; time <= 1060; time += 10)
        {
            SampleHorizontal(menu, input, time, device, useStick, direction);
        }
        int beforeFastInterval = Volume(menu, "Music volume");
        for (int time = 1070; time <= 1210; time += 10)
        {
            SampleHorizontal(menu, input, time, device, useStick, direction);
        }
        int afterHold = Volume(menu, "Music volume");
        Assert.True(Math.Abs(afterHold - beforeFastInterval) > earlySteps);
        Assert.InRange(afterHold, 1, 99);

        SampleHorizontal(menu, input, 1220, device, useStick, 0);
        SampleHorizontal(menu, input, 1230, device, useStick, -direction);
        Assert.Equal(afterHold - direction, Volume(menu, "Music volume"));
        SampleHorizontal(menu, input, 1729, device, useStick, -direction);
        Assert.Equal(afterHold - direction, Volume(menu, "Music volume"));
        SampleHorizontal(menu, input, 1730, device, useStick, -direction);
        Assert.Equal(afterHold - 2 * direction, Volume(menu, "Music volume"));
    }

    [Fact]
    public void Color_channel_repeats_until_focus_changes_and_resumes_after_a_fresh_press()
    {
        MenuData data = new();
        data.SupportedActions.Add("config");
        UiPreferences preferences = new();
        MenuController menu = new(() => data);
        menu.ConnectPreferences(() => preferences, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
        menu.Open("config-interface");
        menu.SelectEntry(menu.ScreenId, "UI presentation");
        menu.Navigate(MenuInput.Right);
        menu.Navigate(MenuInput.Right);
        menu.SelectEntry(menu.ScreenId, "Appearance window color");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("#203A56", preferences.ActiveAppearanceStyle.WindowColor);
        KeyboardInput input = new();

        SampleHorizontal(menu, input, 0, ControlDevice.Keyboard, false, 1);
        Assert.Equal("#213A56", preferences.ActiveAppearanceStyle.WindowColor);
        SampleHorizontal(menu, input, 500, ControlDevice.Keyboard, false, 1);
        Assert.Equal("#223A56", preferences.ActiveAppearanceStyle.WindowColor);
        menu.Navigate(MenuInput.Down);
        Assert.Equal("green", menu.BuildView().FocusedElement?.Id);
        SampleHorizontal(menu, input, 550, ControlDevice.Keyboard, false, 1);
        SampleHorizontal(menu, input, 1100, ControlDevice.Keyboard, false, 1);
        Assert.Equal("#223A56", preferences.ActiveAppearanceStyle.WindowColor);

        SampleHorizontal(menu, input, 1110, ControlDevice.Keyboard, false, 0);
        SampleHorizontal(menu, input, 1120, ControlDevice.Keyboard, false, 1);
        Assert.Equal("#223B56", preferences.ActiveAppearanceStyle.WindowColor);
        SampleHorizontal(menu, input, 1619, ControlDevice.Keyboard, false, 1);
        Assert.Equal("#223B56", preferences.ActiveAppearanceStyle.WindowColor);
        SampleHorizontal(menu, input, 1620, ControlDevice.Keyboard, false, 1);
        Assert.Equal("#223C56", preferences.ActiveAppearanceStyle.WindowColor);
    }

    [Theory]
    [InlineData(ControlDevice.Keyboard, false)]
    [InlineData(ControlDevice.Controller, false)]
    [InlineData(ControlDevice.Controller, true)]
    public void Controller_setting_updates_preserve_the_held_direction(ControlDevice device, bool useStick)
    {
        KeyboardInput input = new();
        MenuController menu = new();
        menu.ConnectControls(() => input.Profile, profile => input.Profile = profile);
        menu.Open("config-controller-settings");
        menu.SelectEntry(menu.ScreenId, "left-deadzone");
        Assert.Equal(0.2f, input.Profile.LeftStickDeadZone);

        SampleHorizontal(menu, input, 0, device, useStick, 0);
        SampleHorizontal(menu, input, 10, device, useStick, 1);
        Assert.Equal(0.25f, input.Profile.LeftStickDeadZone);
        SampleHorizontal(menu, input, 509, device, useStick, 1);
        Assert.Equal(0.25f, input.Profile.LeftStickDeadZone);
        SampleHorizontal(menu, input, 510, device, useStick, 1);
        Assert.Equal(0.3f, input.Profile.LeftStickDeadZone);
    }

    [Theory]
    [InlineData(false, "exp")]
    [InlineData(true, "commands")]
    public void New_game_plus_repeats_the_selected_value_across_view_rebuilds(bool openDetails, string focusId)
    {
        GameState source = CompletedSaveFixture.State();
        GameState native = CompletedSaveFixture.State() with { Ff8Completion = null };
        NewGamePlusDraft draft = new(source, native, new());
        MenuController menu = new();
        menu.OpenNewGamePlus(draft, _ => { }, () => { });
        menu.Navigate(MenuInput.Down);
        if (openDetails)
        {
            menu.Navigate(MenuInput.Alternate);
            Assert.Equal("new-game-plus-config", menu.ScreenId);
        }
        Assert.Equal("exp", menu.SelectedEntry!.Id);
        UiView view = menu.BuildView();
        Assert.Equal(focusId, view.FocusedElement?.Id);
        KeyboardInput input = new();

        SampleHorizontal(menu, input, 0, ControlDevice.Keyboard, false, 1);
        Assert.Equal(11, draft.ExperienceMultiplierTenths);
        UiView rebuiltView = menu.BuildView();
        Assert.NotSame(view, rebuiltView);
        Assert.Equal(focusId, rebuiltView.FocusedElement?.Id);
        SampleHorizontal(menu, input, 499, ControlDevice.Keyboard, false, 1);
        Assert.Equal(11, draft.ExperienceMultiplierTenths);
        SampleHorizontal(menu, input, 500, ControlDevice.Keyboard, false, 1);
        Assert.Equal(12, draft.ExperienceMultiplierTenths);
    }

    [Theory]
    [InlineData(-1, "60%", "50%")]
    [InlineData(1, "290%", "300%")]
    public void Speed_clamps_to_its_bounds_and_reversing_starts_with_one_step(int direction, string initial, string bound)
    {
        const string key = "World movement speed";
        MenuController menu = new();
        menu.Open("config-speed", demo: true);
        menu.Data.Settings[key] = initial;
        menu.SelectEntry("config-speed", key);
        KeyboardInput input = new();

        SampleHorizontal(menu, input, 0, ControlDevice.Keyboard, false, direction);
        Assert.Equal(bound, menu.Data.Settings[key]);
        SampleHorizontal(menu, input, 2000, ControlDevice.Keyboard, false, direction);
        Assert.Equal(bound, menu.Data.Settings[key]);
        SampleHorizontal(menu, input, 2010, ControlDevice.Keyboard, false, -direction);
        Assert.Equal(initial, menu.Data.Settings[key]);
        SampleHorizontal(menu, input, 2509, ControlDevice.Keyboard, false, -direction);
        Assert.Equal(initial, menu.Data.Settings[key]);
        SampleHorizontal(menu, input, 2510, ControlDevice.Keyboard, false, -direction);
        Assert.Equal(direction < 0 ? "70%" : "280%", menu.Data.Settings[key]);
    }

    [Theory]
    [InlineData(ControlDevice.Keyboard)]
    [InlineData(ControlDevice.Controller)]
    [Trait("Category", "GameplayRegression")]
    public void Digital_hold_keeps_discrete_settings_at_one_action_per_press(ControlDevice device)
    {
        const string key = "Battle ATB mode";
        MenuData data = new();
        data.Settings[key] = "Classic";
        data.SupportedActions.Add("config:" + key);
        List<MenuAction> actions = [];
        MenuController menu = new(() => data, actions.Add);
        menu.Open("new-game-options");
        KeyboardInput input = new();

        SampleHorizontal(menu, input, 0, device, false, 0);
        Assert.Empty(actions);
        SampleHorizontal(menu, input, 10, device, false, 1);
        Assert.Equal("Turn Based", Assert.Single(actions).Value);
        for (int time = 20; time <= 2000; time += 10)
        {
            SampleHorizontal(menu, input, time, device, false, 1);
        }
        Assert.Single(actions);
        SampleHorizontal(menu, input, 2010, device, false, 0);
        SampleHorizontal(menu, input, 2020, device, false, 1);
        Assert.Equal(2, actions.Count);
    }

    [Fact]
    public void Stick_keeps_its_normal_repeat_timing_on_discrete_settings()
    {
        const string key = "Battle ATB mode";
        MenuData data = new();
        data.Settings[key] = "Classic";
        data.SupportedActions.Add("config:" + key);
        List<MenuAction> actions = [];
        MenuController menu = new(() => data, actions.Add);
        menu.Open("new-game-options");
        KeyboardInput input = new();

        SampleHorizontal(menu, input, 0, ControlDevice.Controller, true, 0);
        SampleHorizontal(menu, input, 10, ControlDevice.Controller, true, 1);
        Assert.Single(actions);
        SampleHorizontal(menu, input, 359, ControlDevice.Controller, true, 1);
        Assert.Single(actions);
        SampleHorizontal(menu, input, 360, ControlDevice.Controller, true, 1);
        Assert.Equal(2, actions.Count);
        SampleHorizontal(menu, input, 459, ControlDevice.Controller, true, 1);
        Assert.Equal(2, actions.Count);
        SampleHorizontal(menu, input, 460, ControlDevice.Controller, true, 1);
        Assert.Equal(3, actions.Count);
    }

    [Theory]
    [InlineData(ControlDevice.Keyboard)]
    [InlineData(ControlDevice.Controller)]
    [Trait("Category", "GameplayRegression")]
    public void PhysicalMenuRouteKeepsChoiceActionsAtOneChangePerPress(ControlDevice device)
    {
        List<int> changes = [];
        MenuController menu = new();
        menu.Register(new MenuScreenDefinition
        {
            Id = "choice-action",
            Title = "Choice",
            Help = "Choose a value.",
            Entries = _ => [new("choice", "Choice", "Choose a value.")],
            BuildContent = (_, root) => root.Children.Add(new UiChoiceRow { Id = "choice", Items = ["First", "Second", "Third"], SelectionChanged = changes.Add })
        });
        menu.Open("choice-action");
        KeyboardInput keyboard = new();
        SampleHorizontal(menu, keyboard, 0, device, false, 0);
        SampleHorizontal(menu, keyboard, 10, device, false, 1);
        Assert.Equal(new[] { 1 }, changes);
        SampleHorizontal(menu, keyboard, 360, device, false, 1);
        SampleHorizontal(menu, keyboard, 460, device, false, 1);
        Assert.Equal(new[] { 1 }, changes);
        SampleHorizontal(menu, keyboard, 461, device, false, -1);
        Assert.Equal(new[] { 1, 0 }, changes);
    }

    private static int Volume(MenuController menu, string key) => int.Parse(menu.Data.Settings[key].TrimEnd('%'), CultureInfo.InvariantCulture);

    private static void SampleHorizontal(MenuController menu, KeyboardInput input, int milliseconds, ControlDevice device, bool useStick, int direction)
    {
        KeyboardState keys = default;
        GamePadState pad = default;
        if (device == ControlDevice.Keyboard && direction != 0)
        {
            keys = new KeyboardState(direction < 0 ? Keys.Left : Keys.Right);
        }
        else if (device == ControlDevice.Controller)
        {
            Vector2 stick = useStick ? new Vector2(direction, 0) : Vector2.Zero;
            Buttons buttons = useStick || direction == 0 ? Buttons.None : direction < 0 ? Buttons.DPadLeft : Buttons.DPadRight;
            pad = new GamePadState(stick, Vector2.Zero, 0, 0, buttons);
        }
        InputFrame frame = input.Read(keys, pad, true, TimeSpan.FromMilliseconds(milliseconds));
        menu.NavigateHorizontal(frame, input);
    }
}
