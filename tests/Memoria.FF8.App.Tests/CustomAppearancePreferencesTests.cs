using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class CustomAppearancePreferencesTests
{
    [Fact]
    public void Existing_classic_installation_opens_with_graphite_and_its_own_font()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"MenuPresentation":1,"ClassicUiFontFamily":"Courier New","MusicVolume":37}""");
            UiPreferences loaded = UiPreferences.Load(path);
            Assert.Equal(MenuPresentation.Classic, loaded.MenuPresentation);
            Assert.Equal("graphite", loaded.SelectedAppearancePresetId);
            Assert.Equal(UiAppearanceStyle.Graphite, loaded.ActiveAppearanceStyle);
            Assert.Equal("Courier New", loaded.UiFontFamily);
            Assert.Equal(37, loaded.MusicVolume);
            Assert.Empty(loaded.SavedAppearancePresets);
            Assert.Equal(MenuPresentation.Vector, new UiPreferences().MenuPresentation);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Working_changes_survive_restart_and_named_copies_remain_independent()
    {
        string path = Path.GetTempFileName();
        try
        {
            UiPreferences edited = new UiPreferences().WithSetting("UI presentation", "Custom")
                .WithSetting("Appearance window color", "#302e38")
                .WithSetting("Appearance navigation", "Left");
            edited.Save(path);
            UiPreferences restored = UiPreferences.Load(path);
            Assert.Equal(UiAppearanceStyle.Graphite with { WindowColor = "#302E38", NavigationLeft = true }, restored.ActiveAppearanceStyle);
            UiPreferences first = restored.WithSetting("Appearance save as", " Night ");
            UiAppearancePreset original = Assert.Single(first.SavedAppearancePresets);
            Assert.Equal("Night", original.Name);
            Assert.Null(first.AppearanceDraft);
            UiPreferences second = first.WithSetting("Appearance border", "3").WithSetting("Appearance save as", "Night II");
            Assert.Equal(2, second.SavedAppearancePresets.Length);
            Assert.NotEqual(original.Id, second.SelectedAppearancePresetId);
            Assert.Throws<ArgumentException>(() => second.WithSetting("Appearance save as", "nIGHT"));
            Assert.Throws<ArgumentException>(() => second.WithSetting("Appearance save as", "  "));
            second.Save(path);
            UiPreferences saved = UiPreferences.Load(path);
            Assert.Equal(second, saved);
            Assert.Equal(3, saved.ActiveAppearanceStyle.BorderThickness);
            Assert.Equal(2, saved.WithSetting("Appearance preset", original.Id).ActiveAppearanceStyle.BorderThickness);
            Assert.Equal(UiAppearanceStyle.Graphite, saved.WithSetting("Appearance preset", "graphite").ActiveAppearanceStyle);
            Assert.Equal(saved.ActiveAppearanceStyle, saved.WithSetting("UI presentation", "Vector").WithSetting("UI presentation", "Custom").ActiveAppearanceStyle);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Junction_layout_defaults_to_Dashboard_and_survives_reload_in_Vector()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, """{"MenuPresentation":1}""");
            UiPreferences legacy = UiPreferences.Load(path);
            Assert.Equal(MenuPresentation.Classic, legacy.MenuPresentation);
            Assert.Equal(JunctionMenuLayout.Dashboard, legacy.CustomJunctionLayout);

            legacy.WithSetting(UiPreferences.JunctionLayoutSetting, "Classic").WithSetting("UI presentation", "Vector").Save(path);
            UiPreferences restored = UiPreferences.Load(path);
            Assert.Equal(MenuPresentation.Vector, restored.MenuPresentation);
            Assert.Equal(JunctionMenuLayout.Classic, restored.CustomJunctionLayout);
            Assert.Equal(JunctionMenuLayout.Classic, restored.WithSetting("UI presentation", "Custom").CustomJunctionLayout);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Slate_blue_is_a_selectable_persistent_custom_preset()
    {
        string path = Path.GetTempFileName();
        try
        {
            UiPreferences selected = new UiPreferences().WithSetting("Appearance preset", "slate-blue");
            selected.Save(path);
            UiPreferences restored = UiPreferences.Load(path);
            Assert.Equal(MenuPresentation.Classic, restored.MenuPresentation);
            Assert.Equal("slate-blue", restored.SelectedAppearancePresetId);
            Assert.Equal("#1A2738", restored.ActiveAppearanceStyle.WindowColor);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Missing_package_recovers_when_reenabled_and_its_saved_copy_is_standalone()
    {
        UiAppearancePreset authored = new("theme/sample", "Sample", UiAppearanceStyle.Graphite with { FocusColor = "#FFE099" });
        UiPreferences selected = (new UiPreferences { PackageAppearancePresets = [authored] }).WithSetting("Appearance preset", authored.Id);
        UiPreferences missing = selected with { PackageAppearancePresets = [] };
        Assert.Equal(UiAppearanceStyle.Graphite, missing.ActiveAppearanceStyle);
        Assert.Equal(authored.Style, (missing with { PackageAppearancePresets = [authored] }).ActiveAppearanceStyle);
        UiPreferences independent = selected.WithSetting("Appearance save as", "My sample") with { PackageAppearancePresets = [] };
        Assert.Equal(authored.Style, independent.ActiveAppearanceStyle);
    }
}
