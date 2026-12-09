using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

internal static class TopMessagePopup
{
    public static UiRect Draw(IUiCanvas canvas, UiTheme theme, DialogueDocument document, UiRect viewport, float fontSize, string? fontFamily = null, double seconds = 0)
    {
        fontFamily ??= theme.FontFamily;
        PixelBounds fit = ViewportLayout.Fit(320, 240, (int)viewport.Width, (int)viewport.Height);
        float scale = fit.Width / 320f;
        float padding = DialoguePresentation.Padding * scale;
        float maximumWidth = fit.Width - 4 * padding;
        float size = fontSize * scale;
        float Measure(string value) => canvas.MeasureText(value, size, float.PositiveInfinity, fontFamily).Width;
        float lineHeight = canvas.MeasureText("Mg", size, float.PositiveInfinity, fontFamily).Height;
        DialogueVisualLine[] lines = document.Pages.SelectMany(page => page.Lines).SelectMany(line => DialogueLayout.Wrap(line, maximumWidth, Measure, false, lineHeight)).ToArray();
        float width = Math.Min(maximumWidth, lines.Select(line => line.Width).DefaultIfEmpty(0).Max()) + 2 * padding;
        UiRect panel = new(viewport.X + fit.X + (fit.Width - width) / 2, viewport.Y + fit.Y + padding, width, lineHeight * Math.Max(1, lines.Length) + 2 * padding);
        UiRect content = panel.Inset(padding);
        theme.Panel(UiView.TransformCanvas(canvas, scale, panel.X, panel.Y), new UiRect(0, 0, panel.Width / scale, panel.Height / scale));

        if (canvas is IBattleMessageCanvas rich)
        {
            rich.BattleMessage(document, size, content, seconds, fontFamily);
        }
        else
        {
            float y = content.Y;
            foreach (DialogueVisualLine line in lines)
            {
                string text = string.Concat(line.Runs.Select(run => run.Run.Text));
                float x = content.X + Math.Max(0, (content.Width - line.Width) / 2);
                canvas.Text(text, size, new UiRect(x, y, content.Right - x, lineHeight), theme.Foreground, fontFamily, UiAlignment.Center, UiTextFlow.SingleLine);
                y += lineHeight;
            }
        }
        return panel;
    }
}
