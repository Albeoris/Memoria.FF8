using System.Globalization;
using Bitmap = SkiaSharp.SKBitmap;

using Memoria.FF8.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class MenuTextScaleAuditTests
{
    [Theory]
    [InlineData(6, 100)]
    [InlineData(24, 150)]
    [InlineData(48, 150)]
    public void QuitChoicesDrawAtSupportedTextScales(int fontSize, int textScale)
    {
        MenuController controller = Create("debug-quit", fontSize, textScale);
        UiView view = controller.BuildView();
        AuditCanvas canvas = new();
        view.Draw(canvas, controller.CreateTheme());
        view.Resize(1280, 720);
        view.Draw(canvas, controller.CreateTheme());
        Assert.Equal(0, canvas.ClipDepth);
        Assert.True(canvas.TextCount > 0);
        Assert.All(Descendants(view.Root), element => Validate(element.Bounds));
    }

    [Theory]
    [InlineData(6, 100)]
    [InlineData(6, 150)]
    [InlineData(20, 125)]
    [InlineData(24, 100)]
    [InlineData(24, 150)]
    [InlineData(48, 100)]
    [InlineData(48, 150)]
    public void RegisteredMenusDrawAtSupportedFontAndTextScaleExtremes(int fontSize, int textScale)
    {
        foreach (string screen in new MenuController().ScreenIds)
        {
            MenuController controller = Create(screen, fontSize, textScale);
            if (screen == "magazine")
            {
                MagazineMenuFixture.AddOwnedPage(controller);
            }
            UiImageSource itemImage = new(UiImageKind.ItemUseImage, 0);
            if (screen == "item-image")
            {
                controller.Data.Items.Insert(0, new MenuItem { Id = "picture", Name = "Picture", Quantity = 1, UseImage = itemImage });
            }
            UiView view = controller.BuildView();
            AuditCanvas canvas = new();
            view.Draw(canvas, controller.CreateTheme());
            view.Resize(1280, 720);
            view.Draw(canvas, controller.CreateTheme());
            Assert.Equal(0, canvas.ClipDepth);
            if (screen == "item-image")
            {
                Assert.Equal(new[] { itemImage, itemImage }, canvas.Images);
            }
            else
            {
                Assert.True(canvas.TextCount > 0, screen);
            }
            Assert.All(Descendants(view.Root), element => Validate(element.Bounds));
        }
    }

    [Theory]
    [InlineData(20, 125)]
    [InlineData(24, 100)]
    [InlineData(24, 150)]
    [InlineData(48, 150)]
    public void RegisteredMenusRenderWithInstalledArtworkAtDefaultAndLargeSizes(int fontSize, int textScale)
    {
        string gameDirectory = LaunchOptions.ConfiguredGameDirectory;
        if (string.IsNullOrEmpty(gameDirectory))
        {
            Assert.Skip("Configure MEMORIA_FF8_GAME_DIR for installed menu rendering.");
        }
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_MENU_UI_OUTPUT");
        using Bitmap bitmap = new(1280, 720);
        using BattlePreviewCanvas canvas = new(bitmap, gameDirectory);
        foreach (string screen in new MenuController().ScreenIds)
        {
            MenuController controller = Create(screen, fontSize, textScale);
            if (screen == "magazine")
            {
                MagazineMenuFixture.AddOwnedPage(controller);
            }
            UiView view = controller.BuildView();
            view.Resize(bitmap.Width, bitmap.Height);
            foreach (int seconds in new[] { 0, 3 })
            {
                canvas.BeginFrame(TimeSpan.FromSeconds(seconds));
                canvas.Fill(new UiRect(0, 0, bitmap.Width, bitmap.Height), new UiColor(0, 0, 0));
                view.Draw(canvas, controller.CreateTheme());
                if (!string.IsNullOrEmpty(output))
                {
                    string directory = Path.Combine(output, $"font{fontSize}-scale{textScale}-time{seconds}");
                    Directory.CreateDirectory(directory);
                    bitmap.SavePng(Path.Combine(directory, screen + ".png"));
                }
            }
        }
    }

    [Fact]
    public void SaveMetadataAndHelpUseWrappedLabelsWithoutSingleLineHeightLimits()
    {
        MenuController controller = Create("save", 48, 150);
        controller.Data.SaveSlots[0].Summary = "First metadata line\nSecond metadata line\nThird metadata line";
        UiView view = controller.BuildView();
        UiLabel metadata = Assert.Single(Descendants(view.Root).OfType<UiLabel>(), label => label.Text == controller.Data.SaveSlots[0].Summary);
        Assert.Equal(UiTextFlow.Wrap, metadata.TextFlow);
        Assert.Null(metadata.Height);
        Assert.All(Descendants(view.Root).OfType<UiPanel>().Where(panel => panel.Caption == "HELP").SelectMany(panel => Descendants(panel).OfType<UiLabel>()), label =>
        {
            Assert.Equal(UiTextFlow.Wrap, label.TextFlow);
            Assert.Null(label.Height);
        });
        view.Draw(new AuditCanvas(), controller.CreateTheme());
    }

    [Theory]
    [InlineData("shop-buy")]
    [InlineData("shop-sell")]
    [InlineData("shop-junk")]
    [InlineData("gf-learn")]
    [InlineData("card")]
    public void QuantityProgressAndPriceColumnsReserveTextWidth(string screen)
    {
        UiView view = Create(screen, 48, 150).BuildView();
        UiList[] columns = Descendants(view.Root).OfType<UiList>().Where(list => list.SecondaryItems.Count > 0).ToArray();
        Assert.NotEmpty(columns);
        Assert.All(columns, list => Assert.True(list.AutoSecondaryWidth, $"{screen}: {list.Id}"));
    }

    [Fact]
    public void LargeKeyboardBindingRowsReserveSpaceForKeyPrompts()
    {
        MenuController controller = Create("config-keyboard", 48, 150);
        UiView view = DrawWorkspace(controller);
        UiScrollPanel content = WorkspaceScroll(view, "content");
        UiActionSettingRow binding = Assert.Single(Descendants(content).OfType<UiActionSettingRow>(), row => row.Id == nameof(ControlAction.MoveUp));
        content.EnsureVisible(binding);
        Assert.Contains(ButtonPromptText.Runs(binding.Value), run => run.IsButton);
        AssertSettingRowTextFits(binding);
        Assert.False(binding.ValueBounds.Intersect(content.Bounds).IsEmpty);
    }

    [Theory]
    [InlineData("config-combat")]
    [InlineData("config-interface")]
    [InlineData("new-game-options")]
    public void LargeConfigTextKeepsValuesSeparateAndShowsFewerRows(string screen)
    {
        UiScrollPanel normalContent = WorkspaceScroll(DrawWorkspace(Create(screen, 24, 100)), "content");
        int normalVisibleRows = Descendants(normalContent).OfType<UiSettingRow>().Count(row => !row.Bounds.Intersect(normalContent.Bounds).IsEmpty);
        MenuController controller = Create(screen, 48, 150);
        UiScrollPanel content = WorkspaceScroll(DrawWorkspace(controller), "content");
        UiSettingRow[] rows = Descendants(content).OfType<UiSettingRow>().ToArray();
        int visibleRows = rows.Count(row => !row.Bounds.Intersect(content.Bounds).IsEmpty);
        Assert.InRange(visibleRows, 1, normalVisibleRows - 1);
        Assert.True(content.MaximumOffset > 0);
        Assert.All(rows.Where(row => row is not UiActionSettingRow { Value.Length: 0 }), AssertSettingRowTextFits);

        int selectedIndex = controller.SelectedIndex;
        controller.Navigate(MenuInput.PageDown);
        Assert.True(controller.SelectedIndex > selectedIndex);
        UiView next = DrawWorkspace(controller);
        UiElement focused = Assert.IsAssignableFrom<UiElement>(next.FocusedElement);
        Assert.Equal(controller.SelectedEntry?.Id, focused.Id);
        Assert.False(focused.Bounds.Intersect(WorkspaceScroll(next, "content").Bounds).IsEmpty);
    }

    [Theory]
    [InlineData("gf-learn")]
    [InlineData("status")]
    [InlineData("card")]
    [InlineData("shop-buy")]
    [InlineData("save")]
    [InlineData("tutorial")]
    public void LargeHelpPanelsReserveSpaceForTextBelowTheirCaptions(string screen)
    {
        MenuController controller = Create(screen, 48, 150);
        UiView view = controller.BuildView();
        if (screen == "status")
        {
            AuditCanvas canvas = new();
            view.Draw(canvas, controller.CreateTheme());
            UiPanel title = Assert.Single(Descendants(view.Root).OfType<UiPanel>(), element => element.Id == "status-title");
            UiLabel help = Assert.Single(Descendants(view.Root).OfType<UiLabel>(), element => element.Id == "status-help");
            Assert.Equal(UiTheme.DefaultCaptionFontSize * controller.TextScale, title.CaptionFontSize);
            Assert.Equal(UiTextFlow.Wrap, help.TextFlow);
            float captionBottom = title.Bounds.Y + title.Padding.Top + title.ContentCaptionHeight;
            Assert.True(captionBottom <= help.Bounds.Y);
            StatusHelpFitTests.MeasuringCanvas measured = new(canvas);
            help.Draw(measured, controller.CreateTheme());
            var drawn = Assert.Single(measured.Texts, draw => draw.Text == help.Text);
            Assert.True(measured.MeasureText(drawn.Text, drawn.Size, drawn.Bounds.Width).Height <= drawn.Bounds.Height + 0.01f);
            Assert.False(Assert.Single(Descendants(view.Root), element => element.Id == "status-context").Focusable);
            return;
        }
        UiPanel[] panels = Descendants(view.Root).OfType<UiPanel>().Where(panel => panel.Caption == "HELP").ToArray();
        Assert.NotEmpty(panels);
        foreach (UiPanel panel in panels)
        {
            var labels = VisibleLabels(panel, panel.Bounds).ToArray();
            Assert.NotEmpty(labels);
            foreach ((UiLabel label, UiRect viewport) in labels)
            {
                float captionBottom = panel.Bounds.Y + panel.Padding.Top + (panel.OverlayCaption ? 0 : panel.CaptionHeight);
                Assert.True(viewport.Y >= captionBottom - 0.01f, screen);
                Assert.True(viewport.Height >= label.FontSize * 0.5f, $"{screen}: HELP viewport {viewport.Height} is too short for font {label.FontSize}.");
            }
        }

        static IEnumerable<(UiLabel Label, UiRect Viewport)> VisibleLabels(UiElement element, UiRect clip)
        {
            UiRect visible = element.Bounds.Intersect(clip);
            if (!element.Visible)
            {
                yield break;
            }
            if (element is UiLabel label)
            {
                yield return (label, visible);
            }
            foreach (UiElement child in element.Children)
            {
                foreach (var nested in VisibleLabels(child, visible))
                {
                    yield return nested;
                }
            }
        }
    }

    [Fact]
    public void LargeDebugRoomInspectorReservesSpaceForHelpBelowItsTitle()
    {
        MenuController controller = Create("debug-room", 48, 150);
        controller.PrepareViewport(1280, 720);
        controller.Navigate(MenuInput.FocusRight);
        UiView view = DrawWorkspace(controller);
        UiScrollPanel inspector = WorkspaceScroll(view, "inspector");
        Assert.Same(inspector, view.FocusedElement);
        MenuEntry selected = Assert.IsType<MenuEntry>(controller.SelectedEntry);
        UiLabel[] labels = Descendants(inspector).OfType<UiLabel>().ToArray();
        UiLabel title = Assert.Single(labels, label => label.Text == selected.Label);
        UiLabel help = Assert.Single(labels, label => label.Text == selected.Help);
        Assert.Equal(UiTextFlow.Wrap, help.TextFlow);
        Assert.True(help.Bounds.Y >= title.Bounds.Bottom);
        Assert.True(help.Bounds.Intersect(inspector.Bounds).Height >= help.FontSize * 0.5f);
    }

    private static UiView DrawWorkspace(MenuController controller)
    {
        controller.PrepareViewport(1280, 720);
        UiView view = controller.BuildView();
        view.Draw(new AuditCanvas(), controller.CreateTheme());
        return view;
    }

    private static UiScrollPanel WorkspaceScroll(UiView view, string pane)
    {
        UiSettingsWorkspace workspace = Assert.Single(Descendants(view.Root).OfType<UiSettingsWorkspace>());
        return Assert.Single(Descendants(workspace).OfType<UiScrollPanel>(), scroll => scroll.Id == "settings-scroll-" + pane);
    }

    private static void AssertSettingRowTextFits(UiSettingRow row)
    {
        Assert.True(row.ContentMeasured, row.Id);
        Assert.False(row.LabelBounds.IsEmpty, row.Id);
        Assert.False(row.ValueBounds.IsEmpty, row.Id);
        Assert.True(row.LabelBounds.Intersect(row.ValueBounds).IsEmpty, row.Id);
    }

    private static MenuController Create(string screen, int fontSize, int textScale)
    {
        UiPreferences preferences = new() { UiFontSize = fontSize, TextScale = textScale };
        MenuController controller = new();
        controller.ConnectPreferences(() => preferences, _ => { });
        controller.Open("config-text", demo: true);
        controller.Execute(new MenuAction("config", "UI font size", Value: fontSize.ToString(CultureInfo.InvariantCulture)));
        controller.Execute(new MenuAction("config", "Text scale", Value: textScale.ToString(CultureInfo.InvariantCulture) + "%"));
        controller.Open(screen, demo: true);
        Assert.Equal(fontSize / 24f * textScale / 100f, controller.TextScale, 5);
        return controller;
    }

    private static IEnumerable<UiElement> Descendants(UiElement root)
    {
        yield return root;
        foreach (UiElement child in root.Children)
        {
            foreach (UiElement descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static void Validate(UiRect bounds)
    {
        Assert.True(float.IsFinite(bounds.X) && float.IsFinite(bounds.Y) && float.IsFinite(bounds.Width) && float.IsFinite(bounds.Height));
        Assert.True(bounds.Width >= 0 && bounds.Height >= 0);
    }

    private sealed class AuditCanvas : IUiCanvas
    {
        public int ClipDepth { get; private set; }
        public int TextCount { get; private set; }
        public List<UiImageSource> Images { get; } = [];

        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            float width = Math.Max(1, maximumWidth);
            string[] lines = text.Split('\n');
            int count = lines.Sum(line => Math.Max(1, (int)MathF.Ceiling(line.Length * fontSize * 0.6f / width)));
            return new UiSize(Math.Min(width, lines.Max(line => line.Length) * fontSize * 0.6f), count * fontSize * 1.5f);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
            Validate(bounds);
            Assert.True(float.IsFinite(fontSize) && fontSize > 0);
            TextCount++;
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
        {
            Text(text, fontSize, bounds, color);
        }

        public void Fill(UiRect bounds, UiColor color)
        {
            Validate(bounds);
        }

        public void Image(UiImageSource source, UiRect bounds)
        {
            Validate(bounds);
            Images.Add(source);
        }

        public void MenuPointer(UiRect bounds)
        {
            Validate(bounds);
        }

        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
            Assert.True(float.IsFinite(x1) && float.IsFinite(y1) && float.IsFinite(x2) && float.IsFinite(y2));
        }

        public void PushClip(UiRect bounds)
        {
            Validate(bounds);
            ClipDepth++;
        }

        public void PopClip()
        {
            ClipDepth--;
            Assert.True(ClipDepth >= 0);
        }
    }
}
