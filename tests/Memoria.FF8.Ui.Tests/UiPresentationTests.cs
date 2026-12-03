using Memoria.FF8.Ui;

namespace Memoria.FF8.Ui.Tests;

public sealed class UiPresentationTests
{
    [Fact]
    public void Panel_content_reserves_skin_caption_space_and_restores_it_when_switching()
    {
        UiLabel content = new() { Text = "Choose block to load", FontSize = 20 };
        UiPanel panel = new() { Caption = "HELP", CaptionHeight = 0, Padding = 4 };
        panel.Children.Add(content);
        UiView view = new(panel);
        view.Resize(500, 100);
        RecordingCanvas canvas = new();
        VectorUiTheme vector = new();
        view.Draw(canvas, vector);
        Assert.True(content.Bounds.Y >= vector.CaptionContentHeight(panel.CaptionFontSize));
        Assert.True(content.Bounds.Height > 20);
        Assert.Equal(0, panel.CaptionHeight);
        view.Draw(canvas, new UiTheme());
        Assert.Equal(4, content.Bounds.Y);
        view.Draw(canvas, vector);
        Assert.True(content.Bounds.Y >= vector.CaptionContentHeight(panel.CaptionFontSize));
    }

    [Fact]
    public void Auto_panel_row_includes_caption_and_measured_body_before_arranging_siblings()
    {
        UiLabel content = new() { Text = "Page 1 / 22", FontSize = 20 };
        UiPanel info = new() { Caption = "INFO", CaptionHeight = 0, Padding = 4 };
        info.Children.Add(content);
        UiPanel remaining = new() { GridRow = 1 };
        UiGrid root = new();
        root.RowDefinitions.Add(UiGridLength.Auto);
        root.RowDefinitions.Add(UiGridLength.Star());
        root.Children.Add(info);
        root.Children.Add(remaining);
        UiView view = new(root);
        view.Resize(500, 300);
        view.Draw(new RecordingCanvas(), new VectorUiTheme());
        Assert.True(info.Bounds.Height >= content.Bounds.Height + 8 + new VectorUiTheme().CaptionContentHeight(info.CaptionFontSize));
        Assert.True(remaining.Bounds.Y >= info.Bounds.Bottom);
    }

    [Fact]
    public void Vector_uses_the_original_hand_pointer_alongside_its_selection_accent()
    {
        RecordingCanvas canvas = new();
        VectorUiTheme theme = new();
        theme.Selection(canvas, new UiRect(10, 10, 100, 30));
        theme.Pointer(canvas, 4, 12, 16);
        Assert.Equal(1, canvas.Pointers);
        Assert.Contains(canvas.Fills, fill => fill.Color.R > fill.Color.B);
    }

    [Fact]
    public void Graphite_shows_the_focus_color_and_keeps_the_native_pointer()
    {
        RecordingCanvas canvas = new();
        UiTheme theme = new();
        UiRect bounds = new(0, 0, 100, 20);
        theme.Selection(canvas, bounds);
        theme.RowSeparator(canvas, bounds);
        theme.Progress(canvas, bounds, 0.5f, true);
        theme.Pointer(canvas, 4, 6);

        Assert.Null(theme.FontFamily);
        Assert.True(theme.AlwaysHighlightSelection);
        Assert.Equal(5, canvas.Fills.Count);
        Assert.Equal((bounds, theme.Highlight), canvas.Fills[0]);
        Assert.Equal((new UiRect(0, 0, 2, 20), new UiColor(234, 211, 156)), canvas.Fills[1]);
        Assert.Equal((bounds, theme.BorderDark), canvas.Fills[2]);
        Assert.Equal(new UiRect(1, 1, 49, 18), canvas.Fills[4].Bounds);
        Assert.Equal(1, canvas.Pointers);
        Assert.Empty(canvas.Lines);
    }

    [Theory]
    [InlineData("Smooth", 0)]
    [InlineData("Fine grain", 8)]
    [InlineData("Brushed", 17)]
    public void Custom_material_tiles_inside_the_border_and_uses_readable_text(string texture, int strokes)
    {
        UiTheme theme = new(UiAppearanceStyle.Graphite with { WindowColor = "#FFFFD0", FocusColor = "#073456", Texture = texture, BorderThickness = 3, ComfortableRows = true });
        RecordingCanvas canvas = new();
        theme.Panel(canvas, new UiRect(0, 0, 100, 30));
        Assert.Equal(strokes, canvas.Lines.Count);
        Assert.Equal((new UiRect(0, 0, 100, 3), theme.BorderLight), canvas.Fills[^4]);
        Assert.Equal(new UiColor(0, 0, 0), theme.Foreground);
        Assert.True(theme.ReadableAccent(new UiColor(255, 215, 0)) is { R: < 160, G: > 0, B: 0 });
        Assert.Equal(6, theme.RowSpacing);
        theme.Selection(canvas, new UiRect(10, 4, 80, 20));
        Assert.Equal(new UiColor(7, 52, 86), canvas.Fills[^1].Color);
        Assert.Equal(0, new VectorUiTheme().RowSpacing);
    }

    [Fact]
    public void Vector_panels_are_translucent_with_finite_caption_divider_and_shared_band_edges()
    {
        RecordingCanvas canvas = new();
        new VectorUiTheme().Panel(canvas, new UiRect(0, 0, 300, 140), "JUNCTION");

        Assert.Equal(32, canvas.Fills.Count);
        Assert.All(canvas.Fills, fill => Assert.InRange((int)fill.Color.A, 180, 205));
        for (int index = 1; index < canvas.Fills.Count; index++)
        {
            Assert.Equal(canvas.Fills[index - 1].Bounds.Bottom, canvas.Fills[index].Bounds.Y);
        }
        Assert.Equal(5, canvas.Lines.Count);
        Assert.Contains(canvas.Texts, text => text.Value == "JUNCTION");
    }

    [Theory]
    [InlineData(3440, 1334)]
    [InlineData(1420, 1104)]
    [InlineData(1280, 960)]
    [InlineData(1920, 1080)]
    [InlineData(1366, 768)]
    public void Scaled_translucent_panel_bands_cover_each_pixel_once(int width, int height)
    {
        for (int y = 1; y < 60; y++)
        {
            UiAnchorPanel root = new();
            root.Children.Add(new UiPanel { Anchors = new UiAnchors(14f / 320, y / 240f, 134f / 320, (y + 46.75f) / 240), Padding = 0, CaptionHeight = 0 });
            UiView view = new(root) { DesignWidth = 320, DesignHeight = 240 };
            view.Resize(width, height);
            RecordingCanvas canvas = new();
            view.Draw(canvas, new VectorUiTheme());
            Assert.Equal(32, canvas.Fills.Count);
            for (int index = 1; index < canvas.Fills.Count; index++)
            {
                UiRect previous = canvas.Fills[index - 1].Bounds;
                UiRect current = canvas.Fills[index].Bounds;
                Assert.Equal(MathF.Round(previous.Bottom), MathF.Round(current.Y));
            }
        }
    }

    [Theory]
    [InlineData((byte)0)]
    [InlineData((byte)128)]
    [InlineData((byte)255)]
    public void Vector_panel_respects_script_background_opacity(byte opacity)
    {
        RecordingCanvas canvas = new();
        new VectorUiTheme { PanelBackgroundAlpha = opacity }.Panel(canvas, new UiRect(0, 0, 100, 50));
        Assert.All(canvas.Fills, fill => Assert.InRange((int)fill.Color.A, 0, 202 * opacity / 255));
    }

    [Fact]
    public void Tall_vector_panel_ornament_has_finite_endpoints()
    {
        RecordingCanvas canvas = new();
        new VectorUiTheme().Panel(canvas, new UiRect(0, 0, 200, 400));
        Assert.NotEmpty(canvas.Lines);
    }

    [Fact]
    public void Vector_horizontal_selection_uses_only_a_red_bottom_underline()
    {
        RecordingCanvas canvas = new();
        new VectorUiTheme().Selection(canvas, new UiRect(10, 20, 100, 30), underline: true);

        var fill = Assert.Single(canvas.Fills);
        Assert.Equal(new UiRect(10, 47, 100, 3), fill.Bounds);
        Assert.True(fill.Color.R > fill.Color.B);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    [InlineData(float.NaN)]
    public void Vector_progress_clamps_invalid_ratios_to_the_track(float ratio)
    {
        RecordingCanvas canvas = new();
        UiRect bounds = new(10, 20, 100, 10);
        new VectorUiTheme().Progress(canvas, bounds, ratio, true);

        Assert.All(canvas.Fills, fill =>
        {
            Assert.True(fill.Bounds.X >= bounds.X);
            Assert.True(fill.Bounds.Right <= bounds.Right);
            Assert.True(fill.Bounds.Y >= bounds.Y);
            Assert.True(fill.Bounds.Bottom <= bounds.Bottom);
        });
        Assert.Equal(ratio > 1 ? 35 : 2, canvas.Fills.Count);
    }

    [Fact]
    public void Theme_selection_precedes_text_in_both_presentations()
    {
        RecordingCanvas canvas = new();
        UiList list = new() { Items = ["Junction"], HighlightSelection = false, RowHeight = 30 };
        list.Arrange(new UiRect(0, 0, 150, 30));
        list.Draw(canvas, new VectorUiTheme());

        Assert.True(canvas.Calls.IndexOf("fill") < canvas.Calls.IndexOf("text"));
        Assert.True(canvas.Fills.Count > 0);
        canvas = new RecordingCanvas();
        list.Draw(canvas, new UiTheme());
        Assert.NotEmpty(canvas.Fills);
        Assert.True(canvas.Calls.IndexOf("fill") < canvas.Calls.IndexOf("text"));
    }

    [Fact]
    public void Presentation_font_and_explicit_font_flow_through_scaled_drawing_and_measurement()
    {
        RecordingCanvas canvas = new();
        UiView view = new(new FontProbe()) { DesignWidth = 100, DesignHeight = 50 };
        view.Resize(200, 100);
        view.Draw(canvas, new VectorUiTheme());

        Assert.Contains(canvas.Texts, text => text.Value == "Default" && text.Family == "Georgia" && text.Size == 20 && text.Flow == UiTextFlow.SingleLine);
        Assert.Contains(canvas.Texts, text => text.Value == "Explicit" && text.Family == "Arial" && text.Size == 20);
        Assert.Contains("Georgia", canvas.MeasuredFamilies);
        Assert.Contains("Arial", canvas.MeasuredFamilies);
    }

    private sealed class FontProbe : UiElement
    {
        protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
        {
            canvas.MeasureText("Default", 10, 100);
            canvas.MeasureText("Explicit", 10, 100, "Arial");
            canvas.Text("Default", 10, Bounds, theme.Foreground, UiAlignment.Center, UiTextFlow.SingleLine);
            canvas.Text("Explicit", 10, Bounds, theme.Foreground, "Arial");
        }
    }

    private sealed class RecordingCanvas : IUiCanvas
    {
        public List<(UiRect Bounds, UiColor Color)> Fills { get; } = [];
        public List<UiColor> Lines { get; } = [];
        public List<string> Calls { get; } = [];
        public List<(string Value, string? Family, float Size, UiTextFlow Flow)> Texts { get; } = [];
        public List<string?> MeasuredFamilies { get; } = [];
        public int Pointers { get; private set; }

        public void Fill(UiRect bounds, UiColor color)
        {
            Calls.Add("fill");
            Fills.Add((bounds, color));
        }

        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            return MeasureText(text, fontSize, maximumWidth, null);
        }

        public UiSize MeasureText(string text, float fontSize, float maximumWidth, string? fontFamily)
        {
            MeasuredFamilies.Add(fontFamily);
            return new UiSize(Math.Min(maximumWidth, text.Length * fontSize * 0.6f), fontSize * 1.5f);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
            Text(text, fontSize, bounds, color, null, UiAlignment.Start, UiTextFlow.Auto);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, string? fontFamily)
        {
            Text(text, fontSize, bounds, color, fontFamily, UiAlignment.Start, UiTextFlow.Auto);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
        {
            Text(text, fontSize, bounds, color, null, verticalAlignment, UiTextFlow.Auto);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment, UiTextFlow flow)
        {
            Text(text, fontSize, bounds, color, null, verticalAlignment, flow);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, string? fontFamily, UiAlignment verticalAlignment, UiTextFlow flow)
        {
            Calls.Add("text");
            Texts.Add((text, fontFamily, fontSize, flow));
        }

        public void MenuPointer(UiRect bounds)
        {
            Pointers++;
        }

        public void Image(UiImageSource source, UiRect bounds)
        {
        }

        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
            Assert.True(float.IsFinite(x1) && float.IsFinite(y1) && float.IsFinite(x2) && float.IsFinite(y2));
            Lines.Add(color);
        }

        public void PushClip(UiRect bounds)
        {
        }

        public void PopClip()
        {
        }
    }
}
