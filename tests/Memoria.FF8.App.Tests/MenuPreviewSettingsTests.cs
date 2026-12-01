using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class MenuPreviewSettingsTests
{
    [Theory]
    [InlineData("mods-catalog", "Evening Light")]
    [InlineData("mods-downloads", "Menu Typography")]
    [InlineData("language", "English")]
    public void OfflinePreviewConnectionsOpenTheProductionScreens(string screen, string sample)
    {
        MenuController menu = new();
        MenuPreview.ConnectSettingsPreview(menu, "en");
        menu.Open(screen, demo: true);
        menu.PrepareViewport(1280, 720);

        Assert.Equal(screen, menu.ScreenId);
        Assert.Contains(menu.Entries, entry => entry.Label == sample);
        UiView view = menu.BuildView();
        Assert.False(view.Root.Bounds.IsEmpty);
        Assert.NotNull(view.FocusedElement);
    }

    [Theory]
    [InlineData("mods")]
    [InlineData("mods-catalog")]
    [InlineData("mods-downloads")]
    public void RussianToolbarButtonsFitAtOneHundredFiftyPercent(string screen)
    {
        string directory = Path.Combine(Path.GetTempPath(), "ff8-mod-toolbar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            using ModRuntime mods = new(directory, watch: false, debounce: TimeSpan.Zero);
            mods.PreparePending(true);
            mods.CommitPending();
            MenuController menu = new(() => new MenuData());
            menu.ConnectMods(mods);
            MenuPreview.ConnectSettingsPreview(menu, "ru");
            menu.ConnectLocalizationText((key, original) => SystemTextCatalog.TranslateCatalogKey(null, key, original, "ru"), () => "ru");
            menu.ConnectPreferences(() => new UiPreferences { TextScale = 150 });
            menu.Open(screen);
            menu.PrepareViewport(1280, 720);
            UiView view = menu.BuildView();
            using SkiaSharp.SKBitmap bitmap = new(1280, 720);
            using BattlePreviewCanvas canvas = new(bitmap, "");
            UiTheme theme = menu.CreateTheme();
            canvas.BeginFrame(TimeSpan.Zero);
            view.Draw(canvas, theme);

            UiButton[] buttons = VisibleDescendants(view.Root).OfType<UiButton>().Where(button => button.Text.Length > 0).ToArray();
            Assert.NotEmpty(buttons);
            for (int index = 0; index < buttons.Length; index++)
            {
                UiButton button = buttons[index];
                Assert.Equal(button.Bounds, button.Bounds.Intersect(view.Root.Bounds));
                float textWidth = Math.Max(0, button.Bounds.Width - button.TextInset - 8);
                UiSize text = canvas.MeasureText(button.Text, button.FontSize, textWidth, theme.FontFamily);
                Assert.True(button.Bounds.Height + 1 >= text.Height, button.Text);
                foreach (UiButton other in buttons.Skip(index + 1))
                {
                    Assert.True(button.Bounds.Intersect(other.Bounds).IsEmpty, $"{button.Id} overlaps {other.Id}");
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LanguagePreviewKeepsEndonymsAndStartsAtTheActiveOriginalEdition()
    {
        MenuController menu = new();
        MenuPreview.ConnectSettingsPreview(menu, "fr");
        menu.ConnectLocalizationText((_, original) => original, () => "fr");
        menu.Open("language", demo: true);

        Assert.Equal("Français", menu.SelectedEntry?.Label);
        Assert.Contains(menu.Entries, entry => entry.Label == "Deutsch");
        Assert.DoesNotContain(menu.Entries, entry => entry.Label == "German (Deutsch)" || entry.Label == "Русский");
        menu.Navigate(MenuInput.Confirm);
        Assert.Contains(menu.Entries, entry => entry.Label == "Jeu original" && entry.Help == "Choix actuel");
    }

    private static IEnumerable<UiElement> VisibleDescendants(UiElement element)
    {
        if (!element.Visible || element.Bounds.IsEmpty)
        {
            yield break;
        }
        yield return element;
        foreach (UiElement child in element.Children)
        {
            foreach (UiElement descendant in VisibleDescendants(child))
            {
                yield return descendant;
            }
        }
    }
}
