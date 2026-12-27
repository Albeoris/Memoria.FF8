using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private UnitySpriteSheet? tutorialIcons;

    private (UnitySpriteSheet Sheet, string Name) InlineSprite(int id)
    {
        if (resources.Catalog.TutorialIcons.TryGetValue(id, out string? tutorial))
        {
            tutorialIcons ??= new UnitySpriteSheet(device, resources.ReadUiAtlas("TutorialUI Atlas"));
            return (tutorialIcons, tutorial);
        }

        string name = resources.Catalog.Icons[id];
        string? language = resources.Language switch
        {
            "FR" => "French",
            "GR" => "German",
            "IT" => "Italian",
            _ => null
        };
        if (language != null && resources.Catalog.LocalizedIcons.TryGetValue($"{name}#{language}", out string? localized))
        {
            name = localized;
        }
        return (IconSheet(), name);
    }

    private Vector2 InlineSize(int icon, float scale)
    {
        var (sheet, name) = InlineSprite(icon);
        return sheet.Size(name) * (scale * 224f / 1080);
    }

    private static float CaptionSize(int icon, float size)
    {
        return icon is 173 or 174 ? size : size * 0.72f;
    }

    private Ff9MessageLayout MeasureMessage(IReadOnlyList<MessagePart> parts, DialogState? dialog, int maximumWidth, float size, DialogPage? page = null)
    {
        using SystemTextMeasurer measure = SystemTextLayout.CreateMeasurer(size, text.FontFamily);
        float scale = size / 8;
        float lineHeight = page?.Window == null ? measure.LineHeight : Math.Max(measure.LineHeight, 68 * interfaceScale);
        Ff9MessageLayout layout = Ff9MessageLayout.Create(parts, dialog, maximumWidth, scale, lineHeight, value => measure.Measure(value), Width, id => InlineSize(id, scale).Y);
        if (page?.Window is not { } window)
        {
            return layout;
        }

        // The script supplies body width in field units and height in lines. Keep room for longer translations.
        float body = Math.Max(29, window.Width + 3) * interfaceScale * 1080 / 224;
        float content = Math.Min(maximumWidth, body - 32 * interfaceScale);
        return layout with { Width = Math.Max(layout.Width, content), Height = Math.Max(layout.Height, window.Lines * lineHeight) };

        float Width(int id)
        {
            foreach (MessagePart part in parts)
            {
                if (part.Kind == MessagePartKind.Icon && part.Value == id && part.Text.Length != 0)
                {
                    return SystemTextLayout.MeasureAdvance(part.Text, CaptionSize(id, size), text.FontFamily);
                }
            }
            return InlineSize(id, scale).X;
        }
    }

    private void PaintMessage(Ff9MessageLayout layout, Rectangle content, float size, int? selection = null, int remaining = int.MaxValue)
    {
        float lineHeight = layout.LineHeight;
        foreach (Ff9MessageLine entry in layout.Lines)
        {
            if (remaining == 0)
            {
                return;
            }
            DialogueVisualLine line = entry.Line;
            Vector2 start = new Vector2(content.X, content.Y) + entry.Position;
            if (entry.Centered)
            {
                start.X += (content.Width - line.Width) / 2;
            }
            if (line.IsChoice && line.SourceLineIndex == selection)
            {
                general.Draw(batch, "cursor_hand_choice", new Rectangle((int)start.X, (int)start.Y, (int)(lineHeight * 1.5f), (int)lineHeight));
            }

            foreach (DialoguePlacedRun placed in line.Runs)
            {
                if (remaining == 0)
                {
                    return;
                }
                DialogueRun run = placed.Run;
                string visible = remaining == int.MaxValue ? run.Text : ButtonPrompt.VisibleText(run, ref remaining);
                Vector2 origin = start + new Vector2(placed.X, 0);
                if (run.IsButton)
                {
                    ButtonPrompt.Draw(batch, UiPixel, text, run.Text, size, origin, lineHeight, 1, text.FontFamily, content);
                }
                else if (run.Icon is int icon && run.Text.Length == 0)
                {
                    var (sheet, name) = InlineSprite(icon);
                    Vector2 dimensions = InlineSize(icon, size / 8);
                    float offset = Math.Max(0, (lineHeight - dimensions.Y) / 2);
                    sheet.Draw(batch, name, new Rectangle((int)origin.X, (int)(origin.Y + offset), (int)MathF.Ceiling(dimensions.X), (int)MathF.Ceiling(dimensions.Y)));
                }
                else
                {
                    float em = run.Icon is int label ? CaptionSize(label, size) : size;
                    if (run.Icon is 34 or 35 or 39 or 45)
                    {
                        origin.Y += lineHeight * 0.28f;
                    }
                    Color color = run.Icon == 179 ? Accent : run.Color;
                    text.DrawLineClipped(batch, visible, em, origin + new Vector2(Math.Max(1, em / 20)), Color.Black, content);
                    text.DrawLineClipped(batch, visible, em, origin, color, content);
                }
            }
        }
    }
}
