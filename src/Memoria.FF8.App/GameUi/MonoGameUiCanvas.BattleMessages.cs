using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.GameUi;

internal interface IBattleMessageCanvas
{
    BattleMessageLayout? PrepareBattleMessage(DialogueDocument document, float size, float maximumWidth, string? fontFamily = null, bool fitToContent = false);
    void BattleMessage(DialogueDocument document, float size, UiRect bounds, double seconds, string? fontFamily = null, BattleMessageLayout? prepared = null);
}

internal sealed partial class MonoGameUiCanvas
{
    private readonly BattleMessageLayoutCache battleMessageLayouts = new();

    public BattleMessageLayout? PrepareBattleMessage(DialogueDocument document, float size, float maximumWidth, string? fontFamily = null, bool fitToContent = false)
    {
        return UseNativeFonts ? null : battleMessageLayouts.Prepare(document, size, maximumWidth, fontFamily ?? text.FontFamily, DialogueIconAdvance, fitToContent);
    }

    public void BattleMessage(DialogueDocument document, float size, UiRect bounds, double seconds, string? fontFamily = null, BattleMessageLayout? prepared = null)
    {
        if (document.Binding is { } binding && InspectText is not null)
        {
            Rectangle visible = Rectangle.Intersect(RectangleFor(bounds), CurrentClip);
            if (visible.Width > 0 && visible.Height > 0)
            {
                InspectText(binding, new UiRect(visible.X, visible.Y, visible.Width, visible.Height));
            }
        }
        if (UseNativeFonts)
        {
            DrawNativeBattleMessage(document, size, bounds, seconds);
            return;
        }
        string family = fontFamily ?? text.FontFamily;
        BattleMessageLayout layout = prepared ?? battleMessageLayouts.Prepare(document, size, bounds.Width, family, DialogueIconAdvance);
        Rectangle clip = Rectangle.Intersect(RectangleFor(bounds), CurrentClip);
        float y = bounds.Y + Math.Max(0, (bounds.Height - layout.Lines.Length * layout.LineHeight) / 2);
        foreach (DialogueVisualLine line in layout.Lines)
        {
            if (y >= bounds.Bottom)
            {
                break;
            }
            foreach (DialoguePlacedRun placed in line.Runs)
            {
                Color color = placed.Run.Color * (placed.Run.Blink ? DialogueBlink.Opacity(seconds) : 1);
                float x = Math.Max(0, (bounds.Width - line.Width) / 2) + placed.X;
                if (placed.Run.Icon is int icon)
                {
                    DrawDialogueIcon(icon, new Vector2(bounds.X + x, y), layout.LineHeight, color, clip);
                }
                else if (placed.Run.IsButton)
                {
                    ButtonPrompt.Draw(batch, pixel, text, placed.Run.Text, size, new Vector2(bounds.X + x, y), layout.LineHeight, color.A / 255f, family, clip, this);
                }
                else
                {
                    text.DrawWrappedClipped(batch, placed.Run.Text, size, new Vector2(bounds.X + x, y), Math.Max(1, bounds.Width - x), color, clip, family);
                }
            }
            y += layout.LineHeight;
        }
    }

    private void DrawNativeBattleMessage(DialogueDocument document, float size, UiRect bounds, double seconds)
    {
        float lineHeight = MeasureNativeText("M", size, bounds.Width, NativeBattleTextContext).Height;
        DialogueVisualLine[] lines = (document.Pages.FirstOrDefault()?.Lines ?? []).SelectMany(line => DialogueLayout.Wrap(line, bounds.Width, value => NativeTextAdvance(value, size, NativeBattleTextContext), false, lineHeight, icon => DialogueIconAdvance(icon, lineHeight))).ToArray();
        float y = bounds.Y + Math.Max(0, (bounds.Height - lines.Length * lineHeight) / 2);
        foreach (DialogueVisualLine line in lines)
        {
            if (y >= bounds.Bottom)
            {
                break;
            }
            float lineX = bounds.X + Math.Max(0, (bounds.Width - line.Width) / 2);
            foreach (DialoguePlacedRun placed in line.Runs)
            {
                DialogueRun run = placed.Run;
                float x = lineX + placed.X;
                Color color = run.Color * (run.Blink ? DialogueBlink.Opacity(seconds) : 1);
                UiRect runBounds = new(x, y, Math.Max(1, bounds.Right - x), Math.Max(1, bounds.Bottom - y));
                if (run.Icon is int icon)
                {
                    DrawDialogueIcon(icon, new Vector2(x, y), lineHeight, color, RectangleFor(bounds));
                }
                else if (run.IsButton)
                {
                    ButtonPrompt.Draw(batch, pixel, text, run.Text, size, new Vector2(x, y), lineHeight, color.A / 255f, text.FontFamily, Rectangle.Intersect(RectangleFor(bounds), CurrentClip), this);
                }
                else
                {
                    DrawNativeText(run.Text, size, runBounds, new UiColor(color.R, color.G, color.B, color.A), UiAlignment.Start, NativeBattleTextContext);
                }
            }
            y += lineHeight;
        }
    }
}
