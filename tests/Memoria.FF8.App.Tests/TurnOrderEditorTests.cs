using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class TurnOrderEditorTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Card_action_opens_enabled_setting_and_apply_persists_preset_and_position(bool activeGame)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            UiPreferences preferences = new() { BattleTurnOrder = BattleTurnOrderMode.Names };
            MenuData data = new();
            MenuController menu = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame);
                preferences.Save(path);
            });
            menu.ConnectPreferences(() => preferences);
            menu.PopulateHostSettingValues(data, ["Turn order", "Turn order position"]);
            menu.Open("config-interface");
            UiView settings = menu.BuildView();
            settings.Focus(Descendants(settings.Root).Single(element => element.Id == "Turn order"));
            menu.BuildView();
            menu.Navigate(MenuInput.Alternate);
            Assert.Equal(MenuController.TurnOrderEditorScreen, menu.ScreenId);
            UiView editor = menu.BuildView();
            editor.Resize(1280, 720);
            Assert.Equal("turn-order-move", editor.FocusedElement?.Id);
            menu.Navigate(MenuInput.Alternate);
            menu.UpdateTurnOrderEditorInput(1, 1, TimeSpan.Zero);
            menu.UpdateTurnOrderEditorInput(1, 1, TimeSpan.FromSeconds(.1));
            menu.Navigate(MenuInput.Confirm);
            editor.Focus(Descendants(editor.Root).Single(element => element.Id == "turn-order-apply"));
            menu.Navigate(MenuInput.Confirm);
            UiPreferences restored = UiPreferences.Load(path);
            Assert.Equal(BattleTurnOrderMode.Names, restored.BattleTurnOrder);
            Assert.Equal(BattleTurnOrderPreset.Compact, restored.BattleTurnOrderPreset);
            Assert.InRange(restored.BattleTurnOrderX!.Value, 0, 1);
            Assert.InRange(restored.BattleTurnOrderY!.Value, 0, 1);
            preferences = restored;
            menu.OpenTurnOrderEditor();
            menu.BuildView().Resize(1280, 720);
            UiRect reopened = menu.TurnOrderEditorPanelBounds;
            menu.Navigate(MenuInput.Alternate);
            menu.Navigate(MenuInput.Cancel);
            UiPreferences afterCancel = UiPreferences.Load(path);
            Assert.Equal(restored.BattleTurnOrderPreset, afterCancel.BattleTurnOrderPreset);
            Assert.Equal(restored.BattleTurnOrderX, afterCancel.BattleTurnOrderX);
            Assert.Equal(restored.BattleTurnOrderY, afterCancel.BattleTurnOrderY);
            menu.OpenTurnOrderEditor();
            menu.BuildView().Resize(1280, 720);
            Assert.Equal(reopened, menu.TurnOrderEditorPanelBounds);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(BattleTurnOrderPosition.TopLeft)]
    [InlineData(BattleTurnOrderPosition.TopRight)]
    [InlineData(BattleTurnOrderPosition.BottomLeft)]
    [InlineData(BattleTurnOrderPosition.BottomRight)]
    public void Custom_placement_is_displayed_truthfully_and_each_corner_resets_it(BattleTurnOrderPosition corner)
    {
        UiPreferences preferences = new() { BattleTurnOrder = BattleTurnOrderMode.Names, BattleTurnOrderX = .9, BattleTurnOrderY = .8 };
        MenuData data = new();
        MenuController menu = new(() => data, action =>
        {
            preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame: true);
            data.Settings[action.SubjectId] = action.Value;
        });
        menu.ConnectPreferences(() => preferences);
        menu.PopulateHostSettingValues(data, ["Turn order", "Turn order position"]);
        menu.Open("config-interface");
        UiChoiceRow row = Descendants(menu.BuildView().Root).OfType<UiChoiceRow>().Single(element => element.Id == "Turn order position");
        Assert.Equal("Custom placement", row.Items[row.SelectedIndex]);
        Assert.Equal(5, row.Items.Count);
        Assert.Contains("Custom placement is active.", menu.Entries.Single(entry => entry.Id == "Turn order position").Help);
        row.SelectionChanged!.Invoke((int)corner + 1);
        Assert.Equal(corner, preferences.BattleTurnOrderPosition);
        Assert.Null(preferences.BattleTurnOrderX);
        Assert.Null(preferences.BattleTurnOrderY);
        row = Descendants(menu.BuildView().Root).OfType<UiChoiceRow>().Single(element => element.Id == "Turn order position");
        Assert.Equal(4, row.Items.Count);
        Assert.Equal((int)corner, row.SelectedIndex);
    }

    [Theory]
    [InlineData(640, 480)]
    [InlineData(1280, 720)]
    [InlineData(2560, 1080)]
    public void Drag_clamps_both_edges_and_leaves_controls_outside_sample(int width, int height)
    {
        var menu = CreateEditor(width, height);
        UiView view = menu.BuildView();
        UiRect panel = menu.TurnOrderEditorPanelBounds;
        Pointer(panel.X + 3, panel.Y + 3, true);
        Pointer(-1000, -1000, true);
        UiRect area = menu.TurnOrderEditorSampleBounds;
        Assert.Equal(area.X, menu.TurnOrderEditorPanelBounds.X);
        Assert.Equal(area.Y, menu.TurnOrderEditorPanelBounds.Y);
        Pointer(10000, 10000, true);
        Assert.Equal(area.Right, menu.TurnOrderEditorPanelBounds.Right, 2);
        Assert.Equal(area.Bottom, menu.TurnOrderEditorPanelBounds.Bottom, 2);
        Pointer(10000, 10000, false);
        Assert.All(Descendants(view.Root).OfType<UiButton>(), button => Assert.True(button.Bounds.Y >= area.Bottom));

        void Pointer(float x, float y, bool held)
        {
            var origin = view.ToDesignPoint(0, 0);
            var unit = view.ToDesignPoint(1, 1);
            menu.TurnOrderEditorPointer((x - origin.X) / (unit.X - origin.X), (y - origin.Y) / (unit.Y - origin.Y), held);
        }
    }

    [Fact]
    public void Direction_taps_move_once_and_release_does_not_repeat_the_step()
    {
        MenuController menu = CreateEditor(1280, 720);
        UiRect start = menu.TurnOrderEditorPanelBounds;
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.Zero);
        Assert.Equal(start.X + 2, menu.TurnOrderEditorPanelBounds.X, 2);
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.Zero);
        Assert.Equal(start.X + 2, menu.TurnOrderEditorPanelBounds.X, 2);
        menu.UpdateTurnOrderEditorInput(0, 0, TimeSpan.FromSeconds(.01));
        Assert.Equal(start.X + 2, menu.TurnOrderEditorPanelBounds.X, 2);
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.FromSeconds(.02));
        Assert.Equal(start.X + 4, menu.TurnOrderEditorPanelBounds.X, 2);
        menu.UpdateTurnOrderEditorInput(0, 1, TimeSpan.FromSeconds(.03));
        Assert.Equal(start.X + 4, menu.TurnOrderEditorPanelBounds.X, 2);
        Assert.Equal(start.Y + 2, menu.TurnOrderEditorPanelBounds.Y, 2);
    }

    [Fact]
    public void Only_directional_navigation_is_forwarded_to_editor_controls()
    {
        MenuController menu = CreateEditor(1280, 720);
        UiView view = menu.BuildView();
        var probe = new EditorInputProbe { Focusable = true };
        view.Root.Children.Add(probe);
        probe.Arrange(view.Root.Bounds);
        view.Focus(probe);
        foreach (MenuInput input in new[] { MenuInput.PageLeft, MenuInput.PageRight, MenuInput.PageUp, MenuInput.PageDown, MenuInput.FocusLeft, MenuInput.FocusRight, MenuInput.Actions, MenuInput.SwitchColumn })
        {
            menu.Navigate(input);
            Assert.Same(probe, view.FocusedElement);
            Assert.Empty(probe.Keys);
        }
        menu.Navigate(MenuInput.Right);
        Assert.Equal(new[] { UiKey.Right }, probe.Keys);
    }

    private sealed class EditorInputProbe : UiElement
    {
        internal List<UiKey> Keys { get; } = [];

        public override bool Key(UiKey key)
        {
            Keys.Add(key);
            return true;
        }
    }

    [Fact]
    public void Held_direction_accelerates_and_release_resets_speed()
    {
        MenuController menu = CreateEditor(1280, 720);
        float start = menu.TurnOrderEditorPanelBounds.X;
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.Zero);
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.FromSeconds(.1));
        float slow = menu.TurnOrderEditorPanelBounds.X - start;
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.FromSeconds(1));
        float before = menu.TurnOrderEditorPanelBounds.X;
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.FromSeconds(1.1));
        float fast = menu.TurnOrderEditorPanelBounds.X - before;
        Assert.True(fast > slow);
        menu.UpdateTurnOrderEditorInput(0, 0, TimeSpan.FromSeconds(1.2));
        before = menu.TurnOrderEditorPanelBounds.X;
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.FromSeconds(1.3));
        menu.UpdateTurnOrderEditorInput(1, 0, TimeSpan.FromSeconds(1.4));
        Assert.Equal(slow, menu.TurnOrderEditorPanelBounds.X - before, 2);
    }

    [Theory]
    [InlineData(BattleTurnOrderMode.Names, false, 0)]
    [InlineData(BattleTurnOrderMode.Names, true, 3)]
    [InlineData(BattleTurnOrderMode.Portraits, false, 3)]
    [InlineData(BattleTurnOrderMode.Portraits, true, 3)]
    public void Sample_enemies_use_undecorated_Bite_Bug_art_only_when_portraits_are_visible(BattleTurnOrderMode mode, bool compact, int expectedPortraits)
    {
        MenuController menu = CreateEditor(1280, 720, mode);
        if (compact)
        {
            menu.Navigate(MenuInput.Alternate);
        }
        BattleUiTests.TestCanvas canvas = new();
        menu.BuildView().Draw(canvas, new UiTheme());
        Assert.Equal(expectedPortraits, canvas.Images.Count(image => image.Source.Kind == UiImageKind.Card && image.Source.Id == 2));
        Assert.DoesNotContain(canvas.Images, image => image.Source.Kind == UiImageKind.CardFace);
    }

    [Fact]
    public void Bundled_preview_decodes_without_installed_resources()
    {
        var image = MenuArtworkProvider.ReadTurnOrderPreview();
        Assert.True(image.Width > 0);
        Assert.True(image.Height > 0);
        Assert.True(image[0, 0].A > 0);
    }

    [Fact]
    public void Large_font_Russian_toolbar_keeps_full_labels_and_scene_aspect()
    {
        UiPreferences preferences = new() { BattleTurnOrder = BattleTurnOrderMode.Portraits, TextScale = 150, UiFontSize = 48 };
        MenuController menu = new(() => new MenuData());
        menu.ConnectPreferences(() => preferences);
        menu.ConnectLocalizationText((_, original) => original, () => "ru");
        menu.Open("config-interface");
        menu.PrepareViewport(960, 672);
        menu.OpenTurnOrderEditor();
        menu.Navigate(MenuInput.Alternate);
        UiView view = menu.BuildView();
        view.Resize(960, 672);
        BattleUiTests.TestCanvas canvas = new() { WrapMeasuredText = true };
        view.Draw(canvas, new UiTheme());
        UiButton[] buttons = Descendants(view.Root).OfType<UiButton>().ToArray();
        Assert.Equal(5, buttons.Length);
        Assert.Contains("Компактный", buttons.Single(button => button.Id == "turn-order-preset").Text);
        foreach (UiButton button in buttons)
        {
            UiSize text = canvas.MeasureText(button.Text, button.FontSize, button.Bounds.Width - button.TextInset - 8);
            Assert.True(text.Height + 12 <= button.Bounds.Height, button.Text);
            Assert.True(button.Bounds.Y >= menu.TurnOrderEditorSampleBounds.Bottom);
        }
        UiRect sample = menu.TurnOrderEditorSampleBounds;
        Assert.Equal(960f / 672, sample.Width / sample.Height, 3);
        Assert.Equal("turn-order-move", view.FocusedElement?.Id);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("turn-order-preset", view.FocusedElement?.Id);
    }

    [Fact]
    public void Layout_validation_rejects_nonfinite_and_out_of_range_coordinates()
    {
        UiPreferences preferences = new();
        Assert.Throws<InvalidDataException>(() => preferences.WithSetting("Turn order layout", "Classic|NaN|0"));
        Assert.Throws<InvalidDataException>(() => preferences.WithSetting("Turn order layout", "Compact|-0.1|1"));
        Assert.Throws<InvalidDataException>(() => preferences.WithSetting("Turn order layout", "Compact||1"));
        Assert.Equal(BattleTurnOrderPreset.Classic, preferences.BattleTurnOrderPreset);
        Assert.Null(preferences.BattleTurnOrderX);
    }

    private static MenuController CreateEditor(int width, int height, BattleTurnOrderMode mode = BattleTurnOrderMode.Portraits)
    {
        UiPreferences preferences = new() { BattleTurnOrder = mode };
        MenuController menu = new(() => new MenuData());
        menu.ConnectPreferences(() => preferences);
        menu.Open("config-interface");
        menu.PrepareViewport(width, height);
        menu.OpenTurnOrderEditor();
        menu.BuildView().Resize(width, height);
        return menu;
    }

    private static IEnumerable<UiElement> Descendants(UiElement element)
    {
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
