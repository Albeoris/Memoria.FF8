using Memoria.FF8.GameUi;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

public sealed class SettingsActionsTests
{
    [Fact]
    public void TextureFilteringShowsBothSamplesSideBySideAndTogglesIndependently()
    {
        var draws = new List<(UiRect Bounds, bool Enabled)>();
        MenuController menus = OpenGraphics();
        menus.PrepareViewport(1280, 720);
        menus.DrawSettingsBattleTexture = (_, bounds, enabled) => draws.Add((bounds, enabled));
        menus.IsSettingsBattleTextureAvailable = () => true;
        menus.SelectEntry("config-graphics", "Texture filtering");
        Assert.Equal("Off", menus.Data.Settings["Texture filtering"]);

        UiView view = menus.BuildView();
        view.Draw(new RecordingCanvas(), menus.CreateTheme());
        Assert.Collection(draws, off => Assert.False(off.Enabled), on => Assert.True(on.Enabled));
        Assert.True(draws[0].Bounds.Right <= draws[1].Bounds.X);
        Assert.Equal(draws[0].Bounds.Y, draws[1].Bounds.Y);
        Assert.All(draws, sample => Assert.False(sample.Bounds.IsEmpty));

        menus.Navigate(MenuInput.Right);
        Assert.Equal("On", menus.Data.Settings["Texture filtering"]);
        menus.Navigate(MenuInput.Left);
        Assert.Equal("Off", menus.Data.Settings["Texture filtering"]);
    }

    [Fact]
    public void TextureFilteringRemainsAvailableWithoutInstalledPreviewTexture()
    {
        MenuController menus = OpenGraphics();
        menus.DrawSettingsBattleTexture = (_, _, _) => throw new InvalidOperationException("Missing textures should not be drawn.");
        menus.IsSettingsBattleTextureAvailable = () => false;
        menus.SelectEntry("config-graphics", "Texture filtering");
        UiView view = menus.BuildView();
        var canvas = new RecordingCanvas();
        view.Draw(canvas, menus.CreateTheme());
        Assert.Contains("Battle texture preview unavailable", canvas.Texts);
        menus.Navigate(MenuInput.Right);
        Assert.Equal("On", menus.Data.Settings["Texture filtering"]);
    }

    [Theory]
    [InlineData(1280, 720, MenuPresentation.Classic, false)]
    [InlineData(640, 448, MenuPresentation.Vector, true)]
    public void FpsRowsOfferDetailsWithoutAnActionOrIllustration(int width, int height, MenuPresentation presentation, bool compact)
    {
        MenuController menus = OpenGraphics();
        menus.Presentation = presentation;
        menus.PrepareViewport(width, height);
        if (compact)
        {
            IncreaseTextScale(menus);
        }
        foreach ((string page, string row) in new[] { ("config-graphics", "Show FPS"), ("config-frame-limits", "Field FPS") })
        {
            menus.Open(page, demo: true);
            menus.SelectEntry(page, row);
            UiView view = menus.BuildView();
            Assert.Equal(compact, Assert.IsType<UiSettingsWorkspace>(Find(view, "settings-workspace")).CompactInspector);
            Assert.Null(Find(view, "settings-actions"));
            Assert.DoesNotContain(Descendants(view.Root), element => element.Id?.StartsWith("settings-preview", StringComparison.Ordinal) == true);
            menus.Navigate(MenuInput.Alternate);
            Assert.Same(view, menus.BuildView());
            Assert.Equal(row, view.FocusedElement?.Id);
            menus.Navigate(MenuInput.FocusRight);
            Assert.Equal("settings-scroll-inspector", view.FocusedElement?.Id);
        }
    }

    [Theory]
    [InlineData("Anti-aliasing", false, "MSAA 2x", "MSAA 4x", 4, true)]
    [InlineData("Anti-aliasing", true, "MSAA 2x", "MSAA 4x", 4, true)]
    [InlineData("Native field shadows", false, "On", "Off", 2, false)]
    public void FullScreenModelUsesTheRowSettingThroughBothInputPaths(string option, bool ff7, string initial, string next, int nextSamples, bool nextShadows)
    {
        SettingsModelKind kind = ff7 ? SettingsModelKind.BattleCloud : option == "Anti-aliasing" ? SettingsModelKind.BattleSquall : SettingsModelKind.FieldSquall;
        MenuController menus = OpenGraphics();
        menus.Ff7Settings = ff7;
        menus.Data.Settings["Anti-aliasing"] = "MSAA 2x";
        menus.Data.Settings["Native field shadows"] = "On";
        menus.SelectEntry("config-graphics", option);
        List<(UiRect Bounds, SettingsModelKind Kind, int Samples, bool Shadows, bool CloseUp)> draws = [];
        menus.DrawSettingsModel = (_, bounds, model, samples, shadows, closeUp) => draws.Add((bounds, model, samples, shadows, closeUp));

        UiView settings = menus.BuildView();
        UiScrollPanel scroll = Assert.IsType<UiScrollPanel>(Find(settings, "settings-scroll-content"));
        float offset = scroll.Offset;
        Assert.Contains("Full-screen preview", Assert.IsType<UiButton>(Find(settings, "settings-actions")).Text);
        settings.Draw(new RecordingCanvas(), menus.CreateTheme());
        var thumbnail = Assert.Single(draws);
        Assert.Equal(kind, thumbnail.Kind);
        Assert.Equal(2, thumbnail.Samples);
        Assert.True(thumbnail.Shadows);
        Assert.False(thumbnail.CloseUp);

        menus.Navigate(MenuInput.Alternate);
        Assert.True(menus.IsSettingsModalOpen);
        Assert.Equal("settings-model-fullscreen", menus.BuildView().Root.Id);
        Assert.Equal(initial, menus.Data.Settings[option]);
        menus.Navigate(MenuInput.Down);
        Assert.Equal(option, menus.SelectedEntry?.Id);
        menus.Navigate(MenuInput.Right);
        Assert.Equal(next, menus.Data.Settings[option]);

        draws.Clear();
        UiView modal = menus.BuildView();
        var canvas = new RecordingCanvas();
        modal.Draw(canvas, menus.CreateTheme());
        var full = Assert.Single(draws);
        Assert.Equal(kind, full.Kind);
        Assert.Equal(nextSamples, full.Samples);
        Assert.Equal(nextShadows, full.Shadows);
        Assert.True(full.Bounds.Height > 3 * thumbnail.Bounds.Height);
        Assert.Equal(modal.Root.Bounds.Width, full.Bounds.Width);
        Assert.Equal((modal.Root.Bounds, new UiColor(212, 214, 216)), canvas.Fills[0]);

        Click(modal, "settings-model-previous");
        Assert.Equal(initial, menus.Data.Settings[option]);
        menus.Navigate(MenuInput.Cancel);
        Assert.False(menus.IsSettingsModalOpen);
        Assert.Equal("config-graphics", menus.ScreenId);
        Assert.Equal(option, menus.SelectedEntry?.Id);
        Assert.Equal(offset, Assert.IsType<UiScrollPanel>(Find(menus.BuildView(), "settings-scroll-content")).Offset);
    }

    [Fact]
    public void ClosingModelRestoresManuallyScrolledSettingsThroughTheNextDraw()
    {
        MenuController menus = OpenGraphics();
        IncreaseTextScale(menus);
        menus.DrawSettingsModel = (_, _, _, _, _, _) => { };
        menus.SelectEntry("config-graphics", "Anti-aliasing");
        var canvas = new RecordingCanvas();
        UiView settings = menus.BuildView();
        settings.Draw(canvas, menus.CreateTheme());
        UiScrollPanel scroll = Assert.IsType<UiScrollPanel>(Find(settings, "settings-scroll-content"));
        Assert.True(scroll.MaximumOffset > 0);
        scroll.Offset = scroll.MaximumOffset / 2;
        float offset = scroll.Offset;

        menus.Navigate(MenuInput.Alternate);
        Assert.True(menus.IsSettingsModalOpen);
        menus.Navigate(MenuInput.Right);
        menus.Navigate(MenuInput.Cancel);
        settings = menus.BuildView();
        settings.Draw(canvas, menus.CreateTheme());
        Assert.Equal(offset, Assert.IsType<UiScrollPanel>(Find(settings, "settings-scroll-content")).Offset, precision: 3);
        Assert.Equal("Anti-aliasing", settings.FocusedElement?.Id);
    }

    [Fact]
    public void MissingHostModelHasNoActionAndDoesNotPaintAFakePreview()
    {
        MenuController menus = OpenGraphics();
        menus.DrawSettingsModel = (_, _, _, _, _, _) => throw new InvalidOperationException("Missing resources should not be drawn.");
        menus.IsSettingsModelAvailable = _ => false;
        menus.SelectEntry("config-graphics", "Anti-aliasing");
        UiView view = menus.BuildView();
        Assert.Null(Find(view, "settings-actions"));
        Assert.Null(Find(view, "settings-preview-expand"));
        var canvas = new RecordingCanvas();
        view.Draw(canvas, menus.CreateTheme());
        Assert.Contains("Model preview unavailable", canvas.Texts);
        menus.Navigate(MenuInput.Actions);
        Assert.Same(view, menus.BuildView());
    }

    [Fact]
    public void RemappedCardAndPointerUseTheSameActionAndCloseUpKeepsTheSelectedValue()
    {
        MenuData data = MenuDemoData.Create();
        data.SupportedActions.Add("config");
        var menus = new MenuController(() => data);
        menus.Open("config-graphics");
        var input = new KeyboardInput { Profile = ControlsProfile.CreateDefault().WithBinding(ControlAction.Card, ControlDevice.Keyboard, new([Keys.K], []), replaceConflicts: true) };
        menus.ConnectControls(() => input.Profile, _ => { }, inputDevice: () => input.LastInputDevice);
        menus.Data.Settings["Anti-aliasing"] = "MSAA 8x";
        menus.SelectEntry("config-graphics", "Anti-aliasing");
        menus.ReadEffectiveMsaaSamples = requested => Math.Min(requested, 4);
        var views = new List<bool>();
        menus.DrawSettingsModel = (_, _, _, _, _, closeUp) => views.Add(closeUp);
        UiView settings = menus.BuildView();
        var action = Assert.IsType<UiButton>(Find(settings, "settings-actions"));
        Assert.Contains(ButtonPromptText.Runs(action.Text), run => run.IsButton && run.Text == "K");
        input.Read(new KeyboardState(Keys.S), true);
        Assert.False(input.UiDetailRequested);
        input.Read(new KeyboardState(Keys.K), true);
        Assert.True(input.UiDetailRequested);
        menus.Navigate(MenuInput.Alternate);
        Assert.True(menus.IsSettingsModalOpen);
        UiView modal = menus.BuildView();
        var canvas = new RecordingCanvas();
        modal.Draw(canvas, menus.CreateTheme());
        Assert.Contains(canvas.Texts, text => text.Contains("4") && text.Contains("active", StringComparison.Ordinal));
        Assert.False(Assert.Single(views));
        Click(modal, "settings-model-zoom");
        modal = menus.BuildView();
        modal.Draw(canvas, menus.CreateTheme());
        Assert.True(views.Last());
        Assert.Equal("MSAA 8x", menus.Data.Settings["Anti-aliasing"]);
        Click(modal, "settings-modal-back");
        Assert.False(menus.IsSettingsModalOpen);
        Click(menus.BuildView(), "settings-actions");
        Assert.True(menus.IsSettingsModalOpen);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("de")]
    [InlineData("it")]
    [InlineData("es")]
    [InlineData("ja")]
    [InlineData("ru")]
    public void LocalizedFullScreenControlsFitBothSkinsAtOneHundredFiftyPercent(string language)
    {
        const float boundsTolerance = 0.001f;
        MenuController menus = OpenGraphics();
        menus.ConnectLocalizationText((key, original) => SystemTextCatalog.TranslateCatalogKey(null, key, original, language), () => language);
        menus.PrepareViewport(1280, 720);
        menus.Execute(new MenuAction("config", "Text scale", Value: "150%"));
        menus.Data.Settings["Anti-aliasing"] = "MSAA 8x";
        menus.ReadEffectiveMsaaSamples = requested => Math.Min(requested, 4);
        menus.DrawSettingsModel = (_, _, _, _, _, _) => { };
        menus.SelectEntry("config-graphics", "Anti-aliasing");
        string expand = SystemTextCatalog.Translate(null, "settings.preview.expand-model", "Full-screen preview", language);
        string heading = SystemTextCatalog.Translate(null, "setting.msaa", "Anti-aliasing", language);
        string zoom = SystemTextCatalog.Translate(null, "settings.preview.zoom-close", "Close-up", language);
        string limited = SystemTextCatalog.Translate(null, "settings.preview.msaa-limited", "{0} ({1} active)", language);
        string value = SystemTextCatalog.Format(limited, "{0} ({1} active)", "MSAA 8x", "MSAA 4\u00d7");

        foreach (MenuPresentation skin in Enum.GetValues<MenuPresentation>())
        {
            menus.Presentation = skin;
            UiButton hint = Assert.IsType<UiButton>(Find(menus.BuildView(), "settings-actions"));
            Assert.Contains(expand, hint.Text);
            menus.Navigate(MenuInput.Alternate);
            UiView modal = menus.BuildView();
            UiTheme theme = menus.CreateTheme();
            using var bitmap = new SkiaSharp.SKBitmap(1280, 720);
            using var canvas = new BattlePreviewCanvas(bitmap, "");
            canvas.BeginFrame(TimeSpan.Zero);
            modal.Draw(canvas, theme);
            UiLabel option = Assert.Single(Descendants(modal.Root).OfType<UiLabel>(), label => label.Text == heading);
            UiLabel activeValue = Assert.Single(Descendants(modal.Root).OfType<UiLabel>(), label => label.Text == value);
            UiButton previous = Assert.IsType<UiButton>(Find(modal, "settings-model-previous"));
            UiButton next = Assert.IsType<UiButton>(Find(modal, "settings-model-next"));
            UiButton zoomButton = Assert.IsType<UiButton>(Find(modal, "settings-model-zoom"));
            UiButton back = Assert.IsType<UiButton>(Find(modal, "settings-modal-back"));
            Assert.Equal(zoom, zoomButton.Text);
            UiRect viewport = modal.Root.Bounds;
            UiElement[] controls = [option, previous, activeValue, next, zoomButton, back];
            foreach (UiElement control in controls)
            {
                UiRect bounds = control.Bounds;
                Assert.False(bounds.IsEmpty);
                Assert.True(bounds.X >= viewport.X - boundsTolerance && bounds.Y >= viewport.Y - boundsTolerance &&
                    bounds.Right <= viewport.Right + boundsTolerance && bounds.Bottom <= viewport.Bottom + boundsTolerance,
                    $"{language} {skin}: {control.Id ?? control.GetType().Name} extends outside the viewport");
            }
            for (int index = 1; index < controls.Length; index++)
            {
                Assert.True(controls[index - 1].Bounds.Right <= controls[index].Bounds.X + boundsTolerance,
                    $"{language} {skin}: header controls overlap at position {index}");
            }
            foreach (UiButton button in new[] { previous, next, zoomButton, back })
            {
                float width = button.Bounds.Width - button.TextInset - 8;
                Assert.True(width > 0);
                UiSize text = canvas.MeasureText(button.Text, button.FontSize, width, theme.FontFamily);
                Assert.True(button.Bounds.Height + 1 >= text.Height, $"{language} {skin}: {button.Id} clips its text");
            }
            menus.Navigate(MenuInput.Cancel);
        }
    }

    [Fact]
    public void MultipleActionsWaitForAnExplicitChoiceAndCancelRestoresSelection()
    {
        MenuController menus = OpenGraphics();
        menus.SelectEntry("config-graphics", "Show FPS");
        List<string> invoked = [];
        MenuController.SettingsAction[] actions = [new("First action", () => invoked.Add("first")), new("Second action", () => invoked.Add("second"))];
        menus.InvokeSettingsActions(actions);
        Assert.Equal("settings-action-chooser", menus.BuildView().Root.Id);
        Assert.Empty(invoked);
        menus.Navigate(MenuInput.Cancel);
        Assert.False(menus.IsSettingsModalOpen);
        Assert.Empty(invoked);
        Assert.Equal("Show FPS", menus.BuildView().FocusedElement?.Id);
        menus.InvokeSettingsActions(actions);
        menus.Navigate(MenuInput.Down);
        menus.Navigate(MenuInput.Confirm);
        Assert.Equal("second", Assert.Single(invoked));
        Assert.False(menus.IsSettingsModalOpen);
    }

    private static void IncreaseTextScale(MenuController menus)
    {
        menus.Execute(new MenuAction("config", "UI font size", Value: "32"));
        menus.Execute(new MenuAction("config", "Text scale", Value: "150%"));
    }

    private static MenuController OpenGraphics()
    {
        var menus = new MenuController();
        menus.Open("config-graphics", demo: true);
        return menus;
    }

    private static UiElement? Find(UiView view, string id) => Descendants(view.Root).SingleOrDefault(element => element.Id == id);

    private static void Click(UiView view, string id)
    {
        UiElement element = Find(view, id) ?? throw new InvalidOperationException($"Missing control {id}.");
        Assert.False(element.Bounds.IsEmpty);
        float x = element.Bounds.X + element.Bounds.Width / 2;
        float y = element.Bounds.Y + element.Bounds.Height / 2;
        view.Pointer(x, y, false);
        view.Pointer(x, y, true);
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

    private sealed class RecordingCanvas : IUiCanvas
    {
        public List<string> Texts { get; } = [];
        public List<(UiRect, UiColor)> Fills { get; } = [];
        public void Text(string text, float fontSize, UiRect bounds, UiColor color) => Texts.Add(text);
        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment) => Texts.Add(text);
        public void Fill(UiRect bounds, UiColor color) => Fills.Add((bounds, color));
        public void MenuPointer(UiRect bounds)
        {
        }
        public void Image(UiImageSource source, UiRect bounds)
        {
        }
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
        }
        public void PushClip(UiRect bounds)
        {
        }
        public void PopClip()
        {
        }
    }
}
