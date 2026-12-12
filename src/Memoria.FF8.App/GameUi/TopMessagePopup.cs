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
        BattleMessageLayout? prepared = (canvas as IBattleMessageCanvas)?.PrepareBattleMessage(document, size, maximumWidth, fontFamily, fitToContent: true);
        float lineHeight = prepared?.LineHeight ?? canvas.MeasureText("Mg", size, float.PositiveInfinity, fontFamily).Height;
        DialogueVisualLine[] lines = prepared?.Lines ?? document.Pages.SelectMany(page => page.Lines).SelectMany(line => DialogueLayout.Wrap(line, maximumWidth, Measure, false, lineHeight)).ToArray();
        float width = (prepared?.PopupWidth ?? Math.Min(maximumWidth, lines.Select(line => line.Width).DefaultIfEmpty(0).Max())) + 2 * padding;
        UiRect panel = new(viewport.X + fit.X + (fit.Width - width) / 2, viewport.Y + fit.Y + padding, width, lineHeight * Math.Max(1, prepared?.PopupLineCount ?? lines.Length) + 2 * padding);
        UiRect content = panel.Inset(padding);
        theme.Panel(UiView.TransformCanvas(canvas, scale, panel.X, panel.Y), new UiRect(0, 0, panel.Width / scale, panel.Height / scale));

        if (canvas is IBattleMessageCanvas rich)
        {
            rich.BattleMessage(document, size, content, seconds, fontFamily, prepared);
        }
        else
        {
            float y = content.Y;
            foreach (DialogueVisualLine line in lines)
            {
                float x = content.X + Math.Max(0, (content.Width - line.Width) / 2);
                foreach (DialoguePlacedRun placed in line.Runs)
                {
                    DialogueRun run = placed.Run;
                    UiRect bounds = new(x + placed.X, y, Math.Max(1, DialogueLayout.MeasureRun(run, Measure, lineHeight)), lineHeight);
                    Microsoft.Xna.Framework.Color source = run.Color;
                    byte alpha = (byte)(source.A * (run.Blink ? DialogueBlink.Opacity(seconds) : 1));
                    if (run.Icon is int icon)
                    {
                        canvas.Image(new UiImageSource(UiImageKind.Icon, icon), bounds);
                    }
                    else
                    {
                        string value = run.IsButton ? ButtonPromptText.Mark(run.Text) : run.Text;
                        canvas.Text(value, size, bounds, new UiColor(source.R, source.G, source.B, alpha), fontFamily, UiAlignment.Center, UiTextFlow.SingleLine);
                    }
                }
                y += lineHeight;
            }
        }
        return panel;
    }
}
