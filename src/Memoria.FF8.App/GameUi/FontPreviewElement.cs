using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal sealed class FontPreviewElement(string fontFamily, float size, string sentence) : UiElement
{
    private const string Characters = "0123456789\n! \" # $ % & ' ( ) * + , - . / : ; < = > ? @ [ \\ ] ^ _ ` { | } ~";

    internal string FontFamily { get; } = fontFamily;
    internal float FontSize { get; } = size;
    internal string Sample { get; } = sentence + "\n" + Characters;

    public override UiSize Measure(UiSize available)
    {
        if (available.Width <= 0)
        {
            return new UiSize(0, 0);
        }
        var measured = SystemTextLayout.MeasureWrapped(Sample, FontSize, available.Width, FontFamily);
        return ResolveDesiredSize(measured.X, measured.Y, available);
    }

    protected override void DrawSelf(IUiCanvas canvas, UiTheme theme)
    {
        canvas.SystemFontText(Sample, FontSize, Bounds, theme.Foreground, FontFamily);
    }
}
