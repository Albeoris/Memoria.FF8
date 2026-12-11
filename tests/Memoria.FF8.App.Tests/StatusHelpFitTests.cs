using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class StatusHelpFitTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, 1024, 768, 100)]
    [InlineData(MenuPresentation.Vector, 1600, 900, 125)]
    [InlineData(MenuPresentation.Classic, 1024, 768, 150)]
    [InlineData(MenuPresentation.Vector, 800, 600, 150)]
    public void CompleteSelectedDescriptionFitsItsWindowWithoutASeparateFocusedScroller(MenuPresentation presentation, int width, int height, int scale)
    {
        string description = string.Join(" \r\n ", Enumerable.Repeat("A translated description explains the entire technique and its conditions.", 8));
        MenuData data = new();
        data.Settings["Text scale"] = scale + "%";
        MenuCharacter owner = new() { Id = "owner", Name = "Recorded owner", NativeLimitCommand = 15, LimitBreak = "Blue Magic", InParty = true };
        owner.LimitMoves.Add(new() { Id = "known", Name = "Selected technique", Description = description, Learned = true });
        data.Characters.Add(owner);
        MenuController menu = new(() => data) { Presentation = presentation };
        menu.Open("status-blue-magic");
        AssertFit(description);

        owner.LimitMoves[0].Description = "A provider override supplies a different full description. " + description;
        menu.InvalidateLiveData();
        AssertFit(owner.LimitMoves[0].Description);

        void AssertFit(string original)
        {
            UiView view = menu.BuildView();
            view.Resize(width, height);
            MeasuringCanvas canvas = new();
            view.Draw(canvas, menu.CreateTheme());
            string normalized = string.Join(' ', original.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            var draw = Assert.Single(canvas.Texts, draw => draw.Text == normalized);
            UiSize measured = canvas.MeasureText(draw.Text, draw.Size, draw.Bounds.Width);
            Assert.True(measured.Height <= draw.Bounds.Height + 0.01f);
            Assert.True(draw.Size > 0);
            Assert.Equal(UiTextFlow.Wrap, draw.Flow);
            Assert.DoesNotContain(Descendants(view.Root).OfType<UiScrollPanel>(), scroll => scroll.Focusable && scroll.Id is "status-context-scroll" or "status-help-scroll");
            Assert.Equal("known", view.FocusedElement?.Id);
            Assert.Contains(canvas.Texts, draw => draw.Text == "Selected technique");
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void ShortStatusDescriptionUsesTheSameTypographyAsScanAndRescan()
    {
        const string description = "Restores HP to all party members.";
        TargetScanData scan = new("Scan", "Target", description, 1, 100, 100, 1, 2, 3, 4, 5, 6, [], []);
        MeasuringCanvas scanCanvas = new();
        TargetScanScreen.Draw(scanCanvas, new VectorUiTheme(), new(new UiRect(0, 0, 960, 672)), 1, scan, null);
        var scanned = Assert.Single(scanCanvas.Texts, draw => draw.Text == description);

        MenuData data = new();
        MenuCharacter owner = new() { Id = "owner", NativeLimitCommand = 15, LimitBreak = "Blue Magic", InParty = true };
        owner.LimitMoves.Add(new() { Id = "known", Name = "White Wind", Description = description, Learned = true });
        data.Characters.Add(owner);
        MenuController menu = new(() => data);
        menu.Open("status-blue-magic");
        UiView view = menu.BuildView();
        view.Resize(view.DesignWidth, view.DesignHeight);
        MeasuringCanvas statusCanvas = new();
        view.Draw(statusCanvas, menu.CreateTheme());
        var status = Assert.Single(statusCanvas.Texts, draw => draw.Text == description);
        Assert.Equal(scanned.Size, status.Size);
        Assert.Equal(scanned.Flow, status.Flow);
    }

    [Trait("Category", "GameplayRegression")]
    [Fact]
    public void SingleUnbrokenTokenFollowsTheActualScanRendererMeasurements()
    {
        string token = new('W', 600);
        using SKBitmap bitmap = new(960, 672);
        using BattlePreviewCanvas renderer = new(bitmap, gameDirectory: string.Empty);
        MeasuringCanvas scanCanvas = new(renderer);
        TargetScanData scan = new("Scan", "Target", token, 1, 100, 100, 1, 2, 3, 4, 5, 6, [], []);
        TargetScanScreen.Draw(scanCanvas, new VectorUiTheme(), new(new UiRect(0, 0, 960, 672)), 1, scan, null);
        var scanned = Assert.Single(scanCanvas.Texts, draw => draw.Text == token);
        MenuData data = new();
        MenuCharacter owner = new() { Id = "owner", NativeLimitCommand = 15, LimitBreak = "Blue Magic", InParty = true };
        owner.LimitMoves.Add(new() { Id = "known", Name = "Known move", Description = token, Learned = true });
        data.Characters.Add(owner);
        MenuController menu = new(() => data);
        menu.Open("status-blue-magic");
        UiLabel help = Descendants(menu.BuildView().Root).OfType<UiLabel>().Single(label => label.Id == "status-help");
        help.Arrange(scanned.Bounds);
        MeasuringCanvas statusCanvas = new(renderer);
        help.Draw(statusCanvas, menu.CreateTheme());
        var status = Assert.Single(statusCanvas.Texts, draw => draw.Text == token);
        Assert.Equal(scanned.Size, status.Size);
        Assert.Equal(scanned.Flow, status.Flow);
        Assert.Equal(renderer.MeasureText(token, scanned.Size, scanned.Bounds.Width), renderer.MeasureText(token, status.Size, status.Bounds.Width));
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

    internal sealed class MeasuringCanvas(IUiCanvas? measurements = null) : IUiCanvas
    {
        public List<(string Text, float Size, UiRect Bounds, UiTextFlow Flow, UiColor Color)> Texts { get; } = [];
        public List<(float X1, float Y1, float X2, float Y2, UiColor Color, float Thickness)> Lines { get; } = [];

        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            if (measurements is not null)
            {
                return measurements.MeasureText(text, fontSize, maximumWidth);
            }
            float width = text.Length * fontSize / 2;
            float lines = Math.Max(1, MathF.Ceiling(width / Math.Max(1, maximumWidth)));
            return new(Math.Min(width, maximumWidth), lines * fontSize);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment, UiTextFlow flow)
        {
            Texts.Add((text, fontSize, bounds, flow, color));
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, string? fontFamily, UiAlignment verticalAlignment, UiTextFlow flow)
        {
            Text(text, fontSize, bounds, color, verticalAlignment, flow);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
            Text(text, fontSize, bounds, color, UiAlignment.Start, UiTextFlow.Auto);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
        {
            Text(text, fontSize, bounds, color, verticalAlignment, UiTextFlow.Auto);
        }

        public void Fill(UiRect bounds, UiColor color)
        {
        }

        public void Image(UiImageSource source, UiRect bounds)
        {
        }

        public void MenuPointer(UiRect bounds)
        {
        }

        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
            Lines.Add((x1, y1, x2, y2, color, thickness));
        }

        public void PushClip(UiRect bounds)
        {
        }

        public void PopClip()
        {
        }
    }
}
