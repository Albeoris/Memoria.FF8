using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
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
        if (icon == FieldMessages.NewIconId)
        {
            var size = resources.NewIcon.Size;
            return new Vector2(size.X, size.Y) * (scale * 224f / 1080);
        }
        var (sheet, name) = InlineSprite(icon);
        return sheet.Size(name) * (scale * 224f / 1080);
    }

    private void DrawNewIcon(Vector2 origin, float scale, long ticks)
    {
        NewIconHud icon = resources.NewIcon;
        Draw(icon.Exclamation, 1);
        Draw(icon.Label, ticks % Ff9Session.FieldTicksPerSecond < Ff9Session.FieldTicksPerSecond / 2 ? 1 : 0.3f);

        void Draw(HudSprite sprite, float opacity)
        {
            HudBox box = sprite.Bounds;
            float left = origin.X + (box.Center.X - box.Size.X / 2) * scale;
            float top = origin.Y - (box.Center.Y + box.Size.Y / 2) * scale;
            Rectangle bounds = new((int)MathF.Round(left), (int)MathF.Round(top), (int)MathF.Round(box.Size.X * scale), (int)MathF.Round(box.Size.Y * scale));
            IconSheet().DrawPadded(batch, sprite.Sprite, bounds, opacity);
        }
    }

    private static float CaptionSize(int icon, float size)
    {
        return icon is 173 or 174 ? size : size * 0.72f;
    }

    internal Ff9MessageLayout MeasureMessage(IReadOnlyList<MessagePart> parts, DialogState? dialog, int maximumWidth, float size, DialogPage? page = null, bool centerChoices = false)
    {
        using SystemTextMeasurer measure = SystemTextLayout.CreateMeasurer(size, text.FontFamily);
        float scale = size / 8;
        float lineHeight = page?.Window == null ? measure.LineHeight : Math.Max(measure.LineHeight, 68 * interfaceScale);
        Ff9MessageLayout layout = Ff9MessageLayout.Create(parts, dialog, maximumWidth, scale, lineHeight, value => measure.Measure(value), Width, id => InlineSize(id, scale).Y, centerChoices);
        return page?.Window is { } window ? layout.WithWindow(window, dialog, maximumWidth, interfaceScale) : layout;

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

    internal void PaintMessage(Ff9MessageLayout layout, Rectangle content, float size, int? selection = null, int remaining = int.MaxValue, long ticks = 0)
    {
        float lineHeight = layout.LineHeight;
        foreach (Ff9MessageLine entry in layout.Lines)
        {
            if (remaining == 0)
            {
                return;
            }
            DialogueVisualLine line = entry.Line;
            Vector2 start = new(content.X + entry.Left(content.Width), content.Y + entry.Position.Y);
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
                if (run.ButtonSprite is { } sprite)
                {
                    int side = Math.Max(1, (int)MathF.Round(lineHeight));
                    IconSheet().DrawPadded(batch, sprite, new Rectangle((int)origin.X, (int)origin.Y, side, side));
                }
                else if (run.IsButton)
                {
                    ButtonPrompt.Draw(batch, UiPixel, text, run.Text, size, origin, lineHeight, 1, text.FontFamily, content);
                }
                else if (run.Icon is int icon && run.Text.Length == 0)
                {
                    Vector2 dimensions = InlineSize(icon, size / 8);
                    float offset = Math.Max(0, (lineHeight - dimensions.Y) / 2);
                    if (icon == FieldMessages.NewIconId)
                    {
                        DrawNewIcon(origin + new Vector2(0, offset), size / 8 * 224f / 1080, ticks);
                    }
                    else
                    {
                        var (sheet, name) = InlineSprite(icon);
                        sheet.Draw(batch, name, new Rectangle((int)origin.X, (int)(origin.Y + offset), (int)MathF.Ceiling(dimensions.X), (int)MathF.Ceiling(dimensions.Y)));
                    }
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
