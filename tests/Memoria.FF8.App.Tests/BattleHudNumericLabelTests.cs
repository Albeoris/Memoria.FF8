using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Memoria.FF8.Runtime;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BattleHudNumericLabelTests
{
    [Theory]
    [InlineData("Arial", 1f, 960, 672)]
    [InlineData("Times New Roman", 3f, 640, 448)]
    [InlineData("Consolas", 7f, 1920, 1080)]
    [InlineData("Arial", 1000f, 960, 672)]
    public void Hp_and_mp_fit_and_never_scroll_at_any_requested_scale(string family, float textScale, int width, int height)
    {
        using SKBitmap bitmap = new(width, height);
        using BattlePreviewCanvas raster = new(bitmap, "");
        IUiCanvas canvas = new FontCanvas(raster, family);
        BattleHudLayout layout = new(new UiRect(0, 0, width, height));
        int[] Draw(double seconds)
        {
            raster.BeginFrame(TimeSpan.FromSeconds(seconds));
            canvas.Fill(new UiRect(0, 0, width, height), new UiColor(0, 0, 0));
            layout.DrawVitals(canvas, "Zell", 999999999, 999999999, 528, textScale, new UiColor(255, 255, 255), new UiColor(255, 255, 255), int.MaxValue, int.MaxValue);
            return bitmap.Pixels.Select(color => color.ToArgb()).ToArray();
        }
        int[] first = Draw(0);
        Assert.Equal(first, Draw(4));
        Assert.Equal(first, Draw(25));
        Assert.Contains(first, color => color != SKColors.Black.ToArgb());
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(7, false)]
    [InlineData(11, false)]
    [InlineData(7, true)]
    public void Expanded_party_keeps_complete_numeric_groups_inside_their_rows(int partyCount, bool gauges)
    {
        BattleSession session = new(new BattleDefinition
        {
            Combatants = [.. Enumerable.Range(0, partyCount).Select(index => new BattleCombatantDefinition { Id = $"party-{index}", Name = $"Ally {index}", IsPlayer = true, CurrentHp = 999999, MaximumHp = 999999 }), new() { Id = "enemy", Name = "Enemy" }]
        }, BattleAtbMode.Normal);
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible) { TextScale = 8 };
        hud.ConfigureHpGauges(gauges, false);
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        using SKBitmap bitmap = new(960, 672);
        using BattlePreviewCanvas raster = new(bitmap, "");
        FontCanvas canvas = new(raster, "Arial Black");
        UiTheme theme = gauges ? new VectorUiTheme() : new UiTheme();
        view.Draw(canvas, theme);
        var numbers = canvas.NumericBounds.Where(item => item.Text == "999999").ToArray();
        Assert.NotEmpty(numbers);
        BattleHudLayout layout = new(new UiRect(0, 0, 960, 672));
        BattleHudPartyContent[] content = Enumerable.Range(0, partyCount).Select(index => new BattleHudPartyContent($"Ally {index}", "999999", "999999", 0)).ToArray();
        BattleHudPartyList party = BattleHudPartyList.Measure(canvas, layout, content, 8, 0, 0, gauges);
        foreach (var number in numbers)
        {
            if (partyCount > 4)
            {
                Assert.Contains(party.VisibleIndices(), index => number.Bounds.X >= party.Row(index).X && number.Bounds.Right <= party.Row(index).Right);
            }
            else
            {
                Assert.True(number.Bounds.X >= 640 && number.Bounds.Right <= 830);
            }
        }
        canvas.NumericBounds.Clear();
        raster.BeginFrame(TimeSpan.FromSeconds(4));
        view.Draw(canvas, theme);
        Assert.Equal(numbers, canvas.NumericBounds.Where(item => item.Text == "999999").ToArray());
    }

    private sealed class FontCanvas(IUiCanvas canvas, string family) : IUiCanvas
    {
        public List<(string Text, UiRect Bounds)> NumericBounds { get; } = [];
        public void Fill(UiRect bounds, UiColor color) => canvas.Fill(bounds, color);
        public UiSize MeasureText(string text, float fontSize, float maximumWidth) => canvas.MeasureText(text, fontSize, maximumWidth, family);
        public void Text(string text, float fontSize, UiRect bounds, UiColor color) => Text(text, fontSize, bounds, color, UiAlignment.Start);
        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment alignment) => Text(text, fontSize, bounds, color, alignment, UiTextFlow.Auto);
        public void Text(string text, float fontSize, UiRect bounds, UiColor color, string? fontFamily, UiAlignment alignment, UiTextFlow flow) => Text(text, fontSize, bounds, color, alignment, flow);
        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment alignment, UiTextFlow flow)
        {
            if (text == "Zell")
            {
                return;
            }
            if (long.TryParse(text, out _) || text == "/" || text.StartsWith("MP ", StringComparison.Ordinal))
            {
                UiSize measured = MeasureText(text, fontSize, float.PositiveInfinity);
                Assert.True(measured.Width <= bounds.Width + 0.01f, $"{text}: width {measured.Width} > {bounds.Width}");
                Assert.True(measured.Height <= bounds.Height + 0.01f, $"{text}: height {measured.Height} > {bounds.Height}");
                Assert.Equal(UiTextFlow.SingleLine, flow);
                NumericBounds.Add((text, bounds));
            }
            canvas.Text(text, fontSize, bounds, color, family, alignment, flow);
        }
        public void Image(UiImageSource source, UiRect bounds) => canvas.Image(source, bounds);
        public void MenuPointer(UiRect bounds) => canvas.MenuPointer(bounds);
        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness) => canvas.Line(x1, y1, x2, y2, color, thickness);
        public void PushClip(UiRect bounds) => canvas.PushClip(bounds);
        public void PopClip() => canvas.PopClip();
    }
}
