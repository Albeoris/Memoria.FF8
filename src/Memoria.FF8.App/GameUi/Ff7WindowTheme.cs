using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed class Ff7WindowTheme : UiTheme
{
    internal static UiAppearanceStyle DefaultStyle { get; } = new() { WindowColor = "#080864", FocusColor = "#65E4EC", Texture = "Smooth" };

    internal Ff7WindowTheme() : base(DefaultStyle)
    {
        BorderLight = new(238, 238, 246);
        BorderDark = new(91, 91, 112);
        Muted = new(151, 151, 172);
    }

    public override bool AlwaysHighlightSelection => false;

    public override void Panel(IUiCanvas canvas, UiRect bounds, string? caption = null, float captionFontSize = 0)
    {
        if (bounds.IsEmpty)
        {
            return;
        }
        float edge = Math.Min(1.5f, Math.Min(bounds.Width, bounds.Height) / 6);
        canvas.Fill(bounds, BorderDark);
        canvas.Fill(bounds.Inset(edge), BorderLight);
        canvas.Fill(bounds.Inset(edge * 2), new(146, 146, 172));
        UiRect area = bounds.Inset(edge * 3);
        const int bands = 64;
        for (int i = 0; i < bands; i++)
        {
            float top = area.Y + area.Height * i / bands;
            float bottom = area.Y + area.Height * (i + 1) / bands;
            byte blue = (byte)(168 - 127 * i / (bands - 1));
            canvas.Fill(new(area.X, top, area.Width, bottom - top), new(0, 0, blue, PanelBackgroundAlpha));
        }
        Caption(canvas, bounds, caption, captionFontSize);
    }
}
