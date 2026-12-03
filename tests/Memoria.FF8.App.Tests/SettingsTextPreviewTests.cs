using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class SettingsTextPreviewTests
{
    [Fact]
    public void Live_inventory_preview_reads_the_current_draft_and_reuses_the_resolved_theme()
    {
        MenuData data = MenuDemoData.Create();
        data.SupportedActions.Add("config");
        UiPreferences preferences = new() { MenuPresentation = MenuPresentation.Classic };
        MenuController menus = new(() => data) { Presentation = MenuPresentation.Classic };
        menus.ConnectPreferences(() => preferences);
        menus.PrepareViewport(1280, 720);
        menus.Open("config-interface");
        menus.SelectEntry("config-interface", "Text scale");
        UiView view = menus.BuildView();
        UiSettingsWorkspace workspace = Assert.Single(Descendants(view.Root).OfType<UiSettingsWorkspace>());
        UiElement sample = Assert.Single(Descendants(workspace.Inspector), element => element.Id == "ui-font-preview");
        Assert.False(sample.Bounds.IsEmpty);
        UiTheme original = menus.CreateTheme();
        preferences = preferences with { AppearanceDraft = UiAppearanceStyle.Graphite with { WindowColor = "#FFFFE0", FocusColor = "#075A6B" } };
        UiTheme edited = menus.CreateTheme();
        Assert.NotSame(original, edited);
        Assert.Same(edited, menus.CreateTheme());
        BattleUiTests.TestCanvas canvas = new();
        sample.Draw(canvas, edited);
        Assert.Contains(canvas.Fills, fill => fill.Color == new UiColor(7, 90, 107));
        Assert.Contains(canvas.TextDraws, draw => draw.Text == "Potion" && draw.Color == new UiColor(0, 0, 0));
    }

    [Theory]
    [InlineData(640, 448)]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1080)]
    public void MaximumTextPreviewsHaveRoomForTheActualRequestedLineHeight(int width, int height)
    {
        string family = SystemFontCatalog.Families.OrderByDescending(family => family.Length).First();
        foreach (MenuPresentation presentation in Enum.GetValues<MenuPresentation>())
        {
            UiPreferences preferences = new() { MenuPresentation = presentation, TextScale = 150, UiFontSize = 32, ClassicUiFontFamily = family, VectorUiFontFamily = family, DialogueFontFamily = family, DialogueFontSize = 16 };
            MenuData data = MenuDemoData.Create();
            data.SupportedActions.Add("config");
            MenuController menus = new(() => data);
            menus.ConnectPreferences(() => preferences, _ => throw new InvalidOperationException("Preview must not write preferences."));
            menus.Presentation = presentation;
            data.Settings["Text scale"] = "150%";
            menus.PrepareViewport(width, height);
            foreach ((string page, string row, string previewId, int fontSize) in new[]
            {
                ("config-interface", "Text scale", "ui-font-preview", 48),
                ("config-text", "Dialogue font size", "dialogue-font-preview", 32)
            })
            {
                menus.Open(page);
                menus.SelectEntry(page, row);
                UiView view = menus.BuildView();
                UiSettingsWorkspace workspace = Assert.Single(Descendants(view.Root).OfType<UiSettingsWorkspace>());
                if (workspace.CompactInspector)
                {
                    menus.Navigate(MenuInput.FocusRight);
                    Assert.True(workspace.InspectorOpen);
                }
                UiElement preview = Assert.Single(Descendants(workspace.Inspector), element => element.Id == previewId);
                float lineHeight = SystemTextLayout.LineHeight(fontSize, family);
                Assert.True(preview.Bounds.Height >= lineHeight, $"{presentation} {width}x{height}: {preview.Id} has {preview.Bounds.Height}px; actual font needs {lineHeight}px.");
            }
        }
    }

    private static IEnumerable<UiElement> Descendants(UiElement parent)
    {
        yield return parent;
        foreach (UiElement child in parent.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }
}
