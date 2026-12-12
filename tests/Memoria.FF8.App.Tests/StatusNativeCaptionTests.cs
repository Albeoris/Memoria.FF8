using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class StatusNativeCaptionTests
{
    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic, 100)]
    [InlineData(MenuPresentation.Vector, 100)]
    [InlineData(MenuPresentation.Classic, 125)]
    [InlineData(MenuPresentation.Vector, 125)]
    [InlineData(MenuPresentation.Classic, 150)]
    [InlineData(MenuPresentation.Vector, 150)]
    public void EveryStatusPageUsesTheOriginalThemedHelpCaptionAndOneDivider(MenuPresentation presentation, int scale)
    {
        MenuController menu = Create(presentation, scale);
        List<(string Screen, BattleLimitFamily? Family)> pages = [("status", null), ("status-stats", null), ("status-info", null), ("status-limit", null)];
        foreach (BattleLimitFamily family in MenuLimitFamilies.All)
        {
            pages.Add((MenuLimitFamilies.Screen(family), family));
        }
        foreach ((string screen, BattleLimitFamily? family) in pages)
        {
            if (family.HasValue)
            {
                MenuCharacter owner = menu.Data.Characters[0];
                owner.LimitFamily = family;
                owner.LimitBreak = MenuLimitFamilies.Key(family.Value);
                owner.LimitAvailability["Angel Wing"] = true;
                owner.LimitDescriptions["Angel Wing"] = "Use Angel Wing.";
            }
            menu.Open(screen);
            UiView view = menu.BuildView();
            view.Resize(view.DesignWidth, view.DesignHeight);
            UiTheme theme = menu.CreateTheme();
            StatusHelpFitTests.MeasuringCanvas actual = new();
            view.Draw(actual, theme);
            UiPanel caption = Assert.IsType<UiPanel>(Find(view.Root, "status-title"));
            Assert.False(caption.DrawBackground);
            Assert.Equal(UiTheme.DefaultCaptionFontSize * menu.TextScale, caption.CaptionFontSize);
            Assert.NotEqual("HELP", caption.Caption);
            StatusHelpFitTests.MeasuringCanvas native = new();
            theme.Caption(native, caption.Bounds, caption.Caption, caption.CaptionFontSize);
            Assert.NotEmpty(native.Texts);
            Assert.All(native.Texts, draw => Assert.Contains(draw, actual.Texts));
            float ruleY;
            if (native.Lines.Count > 0)
            {
                var rule = Assert.Single(native.Lines);
                Assert.Single(actual.Lines, line => line == rule);
                ruleY = rule.Y1;
            }
            else
            {
                UiRect text = native.Texts[^1].Bounds;
                var rule = Assert.Single(actual.Lines, line => line.X1 == text.X && line.X2 == text.Right && line.Y1 == line.Y2 && line.Y1 >= text.Bottom && line.Y1 <= text.Bottom + 2 && line.Color == theme.BorderLight);
                ruleY = rule.Y1;
            }
            UiElement context = Find(view.Root, "status-context");
            Assert.True(context.Bounds.Y >= ruleY);
            UiLabel? selected = Descendants(context).OfType<UiLabel>().FirstOrDefault(label => label.Id == "status-selected-title");
            if (selected is not null)
            {
                Assert.True(selected.Bounds.Y > ruleY);
                Assert.Contains(actual.Texts, draw => draw.Text == selected.Text && draw.Bounds.Y > ruleY);
            }
            Assert.DoesNotContain("HELP", actual.Texts.Select(draw => draw.Text));
        }
    }

    [Trait("Category", "GameplayRegression")]
    [Theory]
    [InlineData(MenuPresentation.Classic)]
    [InlineData(MenuPresentation.Vector)]
    public void LongNativeCaptionFitsTheCaptionAreaAtMaximumTextSettings(MenuPresentation presentation)
    {
        MenuController menu = Create(presentation, 150);
        string title = string.Join(' ', Enumerable.Repeat("Длинное локализованное название", 8));
        menu.Data.Characters[0].LimitBreak = title;
        menu.ConnectPreferences(() => new UiPreferences { TextScale = 150, UiFontSize = 48 }, _ => { });
        menu.Open("status-blue-magic");
        UiView view = menu.BuildView();
        view.Resize(view.DesignWidth, view.DesignHeight);
        StatusHelpFitTests.MeasuringCanvas canvas = new();
        view.Draw(canvas, menu.CreateTheme());
        UiPanel caption = Assert.IsType<UiPanel>(Find(view.Root, "status-title"));
        UiElement shell = Find(view.Root, "status-composition");
        var foreground = canvas.Texts.Last(draw => draw.Text == title);
        UiSize measured = canvas.MeasureText(title, foreground.Size, float.PositiveInfinity);
        Assert.True(measured.Width <= foreground.Bounds.Width + 0.01f);
        Assert.True(foreground.Size <= UiTheme.DefaultCaptionFontSize * menu.TextScale);
        Assert.True(foreground.Bounds.Y >= shell.Bounds.Y);
        Assert.True(foreground.Bounds.Right <= shell.Bounds.Right);
    }

    private static MenuController Create(MenuPresentation presentation, int scale)
    {
        MenuData data = new();
        data.Settings["Text scale"] = scale + "%";
        MenuCharacter owner = new() { Id = "owner", Name = "Owner", InParty = true, NativeLimitCommand = 15, LimitBreak = "Blue Magic" };
        owner.LimitMoves.Add(new() { Id = "known", Name = "White Wind", Description = "Restores HP to all party members.", Learned = true });
        data.Characters.Add(owner);
        return new(() => data) { Presentation = presentation };
    }

    private static UiElement Find(UiElement root, string id)
    {
        return Descendants(root).Single(element => element.Id == id);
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
