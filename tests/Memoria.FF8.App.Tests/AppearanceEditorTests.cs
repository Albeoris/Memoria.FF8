using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class AppearanceEditorTests
{
    [Fact]
    public void Interface_choices_open_custom_repeatedly_and_keep_edits_across_navigation()
    {
        UiPreferences preferences = new();
        MenuController menu = CreateMenu(() => preferences, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
        menu.Navigate(MenuInput.Right);
        Assert.Equal("appearance-editor", menu.ScreenId);
        Assert.Equal(MenuPresentation.Classic, preferences.MenuPresentation);
        Assert.Equal("Appearance preset", menu.BuildView().FocusedElement?.Id);

        menu.Navigate(MenuInput.Right);
        Assert.Equal("midnight", preferences.SelectedAppearancePresetId);
        menu.SelectEntry(menu.ScreenId, "Appearance window color");
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("appearance-color", menu.ScreenId);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("#213A56", preferences.ActiveAppearanceStyle.WindowColor);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("Appearance window color", menu.BuildView().FocusedElement?.Id);
        menu.SelectEntry(menu.ScreenId, "Appearance focus color");
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Down);
        menu.Navigate(MenuInput.Left);
        Assert.Equal("#7EE2EC", preferences.ActiveAppearanceStyle.FocusColor);
        menu.Navigate(MenuInput.Cancel);

        menu.SelectEntry(menu.ScreenId, "Appearance texture");
        menu.Navigate(MenuInput.Right);
        Assert.Equal("Fine grain", preferences.ActiveAppearanceStyle.Texture);
        menu.SelectEntry(menu.ScreenId, "Appearance border");
        menu.Navigate(MenuInput.Right);
        Assert.Equal(2, preferences.ActiveAppearanceStyle.BorderThickness);
        menu.SelectEntry(menu.ScreenId, "Appearance spacing");
        menu.Navigate(MenuInput.Left);
        Assert.False(preferences.ActiveAppearanceStyle.ComfortableRows);
        menu.SelectEntry(menu.ScreenId, "Appearance navigation");
        Assert.False(PreviewRailIsOnLeft(menu));
        menu.Navigate(MenuInput.Left);
        Assert.True(preferences.ActiveAppearanceStyle.NavigationLeft);
        Assert.True(PreviewRailIsOnLeft(menu));
        UiAppearanceStyle draft = preferences.ActiveAppearanceStyle;
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("UI presentation", menu.BuildView().FocusedElement?.Id);

        UiSettingRow row = Assert.IsAssignableFrom<UiSettingRow>(menu.BuildView().FocusedElement);
        row.Pointer(row.ValueBounds.Right - 1, row.ValueBounds.Y + row.ValueBounds.Height / 2);
        Assert.Equal("appearance-editor", menu.ScreenId);
        Assert.Equal(draft, preferences.AppearanceDraft);
        menu.Navigate(MenuInput.Cancel);
        menu.Navigate(MenuInput.Left);
        Assert.Equal(MenuPresentation.Vector, preferences.MenuPresentation);
        Assert.Equal("config-interface", menu.ScreenId);
        Assert.Equal(draft, preferences.AppearanceDraft);
    }

    [Fact]
    public void Junction_layout_choice_applies_only_to_Custom_and_is_independent_of_presets()
    {
        UiPreferences preferences = new();
        MenuController menu = CreateMenu(() => preferences, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
        menu.Navigate(MenuInput.Right);
        menu.SelectEntry(menu.ScreenId, UiPreferences.JunctionLayoutSetting);
        UiChoiceRow layout = Assert.IsType<UiChoiceRow>(menu.BuildView().FocusedElement);
        Assert.Equal(0, layout.SelectedIndex);
        Assert.False(menu.UsesClassicJunctionLayout);

        menu.Navigate(MenuInput.Right);
        Assert.Equal(JunctionMenuLayout.Classic, preferences.CustomJunctionLayout);
        Assert.True(menu.UsesClassicJunctionLayout);
        Assert.Null(preferences.AppearanceDraft);

        menu.SelectEntry(menu.ScreenId, "Appearance preset");
        menu.Navigate(MenuInput.Right);
        Assert.Equal("midnight", preferences.SelectedAppearancePresetId);
        Assert.True(menu.UsesClassicJunctionLayout);
        menu.Navigate(MenuInput.Cancel);
        menu.Navigate(MenuInput.Left);
        Assert.Equal(MenuPresentation.Vector, preferences.MenuPresentation);
        Assert.False(menu.UsesClassicJunctionLayout);
        Assert.Equal(JunctionMenuLayout.Classic, preferences.CustomJunctionLayout);

        menu.Navigate(MenuInput.Right);
        Assert.True(menu.UsesClassicJunctionLayout);
        menu.SelectEntry(menu.ScreenId, UiPreferences.JunctionLayoutSetting);
        Assert.Equal(1, Assert.IsType<UiChoiceRow>(menu.BuildView().FocusedElement).SelectedIndex);
        menu.Navigate(MenuInput.Left);
        Assert.Equal(JunctionMenuLayout.Dashboard, preferences.CustomJunctionLayout);
        Assert.False(menu.UsesClassicJunctionLayout);
    }

    [Fact]
    public void Save_load_layout_is_independent_and_restores_after_returning_to_Custom()
    {
        UiPreferences preferences = new();
        MenuController menu = CreateMenu(() => preferences, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
        menu.Navigate(MenuInput.Right);
        menu.SelectEntry(menu.ScreenId, UiPreferences.SaveLoadLayoutSetting);
        UiChoiceRow choices = Assert.IsType<UiChoiceRow>(menu.BuildView().FocusedElement);
        Assert.Equal(new[] { "Memoria", "Classic (slots)", "Classic (full)" }, choices.Items);
        Assert.Equal(0, choices.SelectedIndex);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == UiPreferences.AutosaveSlotColorSetting || entry.Id == UiPreferences.QuickSaveSlotColorSetting);
        menu.Navigate(MenuInput.Right);
        Assert.Equal(SaveLoadMenuLayout.ClassicSlots, preferences.SaveLoadLayout);
        Assert.Contains(menu.Entries, entry => entry.Id == UiPreferences.AutosaveSlotColorSetting);
        menu.SelectEntry(menu.ScreenId, UiPreferences.AutosaveSlotColorSetting);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("appearance-color", menu.ScreenId);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("#6F2525", preferences.AutosaveSlotColor);
        Assert.Equal(ClassicSaveSlotColors.DefaultQuickSave, preferences.QuickSaveSlotColor);
        menu.Navigate(MenuInput.Cancel);
        menu.SelectEntry(menu.ScreenId, UiPreferences.SaveLoadLayoutSetting);
        menu.Navigate(MenuInput.Right);
        Assert.Equal(SaveLoadMenuLayout.ClassicFull, preferences.SaveLoadLayout);
        Assert.Contains(menu.Entries, entry => entry.Id == UiPreferences.QuickSaveSlotColorSetting);
        menu.SelectEntry(menu.ScreenId, UiPreferences.QuickSaveSlotColorSetting);
        menu.Navigate(MenuInput.Confirm);
        menu.Navigate(MenuInput.Right);
        Assert.Equal("#2A465F", preferences.QuickSaveSlotColor);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal(JunctionMenuLayout.Dashboard, preferences.CustomJunctionLayout);
        menu.Navigate(MenuInput.Cancel);
        menu.Navigate(MenuInput.Left);
        Assert.Equal(SaveLoadMenuLayout.Memoria, preferences.SaveLoadLayout);
        string path = Path.GetTempFileName();
        try
        {
            preferences.Save(path);
            preferences = UiPreferences.Load(path);
            Assert.Equal(SaveLoadMenuLayout.Memoria, preferences.SaveLoadLayout);
            Assert.Equal(SaveLoadMenuLayout.ClassicFull, preferences.CustomSaveLoadLayout);
            Assert.Equal(new ClassicSaveSlotColors("#6F2525", "#2A465F"), preferences.SaveSlotColors);
        }
        finally
        {
            File.Delete(path);
        }
        menu.Navigate(MenuInput.Right);
        Assert.Equal(SaveLoadMenuLayout.ClassicFull, preferences.SaveLoadLayout);
        menu.SelectEntry(menu.ScreenId, UiPreferences.SaveLoadLayoutSetting);
        Assert.Equal(2, Assert.IsType<UiChoiceRow>(menu.BuildView().FocusedElement).SelectedIndex);
        menu.Navigate(MenuInput.Left);
        menu.Navigate(MenuInput.Left);
        Assert.DoesNotContain(menu.Entries, entry => entry.Id == UiPreferences.AutosaveSlotColorSetting || entry.Id == UiPreferences.QuickSaveSlotColorSetting);
        Assert.Equal(new ClassicSaveSlotColors("#6F2525", "#2A465F"), preferences.SaveSlotColors);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Existing_save_layout_values_keep_their_meaning(int value, bool classic)
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $$"""{"MenuPresentation":1,"CustomSaveLoadLayout":{{value}}}""");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.Equal(classic ? SaveLoadMenuLayout.ClassicFull : SaveLoadMenuLayout.Memoria, preferences.SaveLoadLayout);
            Assert.Equal(ClassicSaveSlotColors.Default, preferences.SaveSlotColors);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static bool PreviewRailIsOnLeft(MenuController menu)
    {
        UiElement root = menu.BuildView().Root;
        UiElement rail = Assert.Single(Find(root, "appearance-preview-commands"));
        UiElement party = Assert.Single(Find(root, "appearance-preview-party"));
        return rail.GridColumn < party.GridColumn;
    }

    private static IEnumerable<UiElement> Find(UiElement element, string id)
    {
        if (element.Id == id)
        {
            yield return element;
        }
        foreach (UiElement child in element.Children.SelectMany(child => Find(child, id)))
        {
            yield return child;
        }
    }

    [Fact]
    public void Save_as_new_preserves_named_and_builtin_presets_and_keeps_failed_name_entries_open()
    {
        UiPreferences preferences = new();
        bool failWrite = false;
        MenuController menu = CreateMenu(() => preferences, action =>
        {
            if (failWrite)
            {
                throw new IOException("Cannot write preferences.");
            }
            preferences = preferences.WithSetting(action.SubjectId, action.Value);
        });
        menu.Navigate(MenuInput.Confirm);
        menu.SelectEntry(menu.ScreenId, "Appearance border");
        menu.Navigate(MenuInput.Right);
        menu.SelectEntry(menu.ScreenId, "appearance-save");
        menu.Navigate(MenuInput.Confirm);
        Assert.True(menu.IsTypingName);
        Assert.False(menu.IsNamePrompt);
        Assert.True(menu.EnterNameCharacter('G'));
        Assert.True(menu.EnterNameText("raphite"));
        menu.Navigate(MenuInput.Confirm);
        Assert.Empty(preferences.SavedAppearancePresets);
        Assert.Equal("appearance-name", menu.ScreenId);
        Assert.Equal("Graphite", menu.NameDraft);
        Assert.NotEmpty(menu.Message);
        string name = new('X', UiPreferences.MaximumAppearanceNameLength);
        menu.SetNameDraft(name);
        failWrite = true;
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("Cannot write preferences.", menu.Message);
        Assert.Equal(name, menu.NameDraft);
        failWrite = false;
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("appearance-editor", menu.ScreenId);
        UiAppearancePreset saved = Assert.Single(preferences.SavedAppearancePresets);
        Assert.Equal(name, saved.Name);
        Assert.Equal(3, saved.Style.BorderThickness);
        Assert.Null(preferences.AppearanceDraft);
        Assert.Equal(saved.Id, preferences.SelectedAppearancePresetId);
        Assert.Equal("appearance-save", menu.BuildView().FocusedElement?.Id);

        menu.SelectEntry(menu.ScreenId, "Appearance border");
        menu.Navigate(MenuInput.Left);
        Assert.Equal(3, saved.Style.BorderThickness);
        menu.SelectEntry(menu.ScreenId, "Appearance preset");
        menu.Navigate(MenuInput.Left);
        Assert.Equal(saved.Id, preferences.SelectedAppearancePresetId);
        Assert.Equal(3, preferences.ActiveAppearanceStyle.BorderThickness);
        Assert.Null(preferences.AppearanceDraft);
    }

    [Fact]
    public void Compact_preview_drawer_returns_to_the_focused_color_without_writing_preferences()
    {
        UiPreferences preferences = new() { TextScale = 150, UiFontSize = 48 };
        MenuController menu = CreateMenu(() => preferences, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
        menu.Navigate(MenuInput.Right);
        menu.SelectEntry(menu.ScreenId, "Appearance focus color");
        UiView view = menu.BuildView();
        UiSettingsWorkspace workspace = Assert.IsType<UiSettingsWorkspace>(Assert.Single(Find(view.Root, "settings-workspace")));
        Assert.True(workspace.CompactInspector);
        UiPreferences before = preferences;
        menu.Navigate(MenuInput.FocusRight);
        Assert.True(workspace.InspectorOpen);
        Assert.False(Assert.Single(Find(view.Root, "appearance-party-preview")).Bounds.IsEmpty);
        menu.Navigate(MenuInput.Cancel);
        Assert.False(workspace.InspectorOpen);
        Assert.Equal("Appearance focus color", view.FocusedElement?.Id);
        Assert.Same(before, preferences);
    }

    [Fact]
    public void Controller_grid_can_name_a_preset_and_cancel_a_second_copy()
    {
        UiPreferences preferences = new();
        MenuController menu = CreateMenu(() => preferences, action => preferences = preferences.WithSetting(action.SubjectId, action.Value));
        menu.NamingControllerConnected = true;
        menu.Navigate(MenuInput.Right);
        menu.SelectEntry(menu.ScreenId, "appearance-save");
        menu.Navigate(MenuInput.Confirm);
        Assert.False(menu.IsTypingName);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("A", menu.NameDraft);
        menu.Navigate(MenuInput.Tab);
        for (int index = 0; index < 5; index++)
        {
            menu.Navigate(MenuInput.Down);
        }
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("A", Assert.Single(preferences.SavedAppearancePresets).Name);
        menu.Navigate(MenuInput.Confirm);
        Assert.Equal("appearance-name", menu.ScreenId);
        menu.Navigate(MenuInput.Cancel);
        Assert.Equal("appearance-editor", menu.ScreenId);
        Assert.Single(preferences.SavedAppearancePresets);
    }

    private static MenuController CreateMenu(Func<UiPreferences> read, Action<MenuAction> write)
    {
        MenuData data = new();
        data.SupportedActions.Add("config");
        MenuController menu = new(() => data);
        menu.ConnectPreferences(read, write);
        menu.Open("config-interface");
        menu.SelectEntry(menu.ScreenId, "UI presentation");
        return menu;
    }
}
