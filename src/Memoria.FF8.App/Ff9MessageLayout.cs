using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal readonly record struct Ff9MessageLine(DialogueVisualLine Line, Vector2 Position, bool Centered);

internal sealed record Ff9MessageLayout(IReadOnlyList<Ff9MessageLine> Lines, float Width, float Height, float LineHeight)
{
    public static Ff9MessageLayout Create(IReadOnlyList<MessagePart> parts, DialogState? dialog, float maximumWidth, float scale, float lineHeight, Func<string, float> measure, Func<int, float> iconWidth, Func<int, float>? iconHeight = null)
    {
        List<Ff9MessageLine> lines = [];
        List<DialogueRun> pending = [];
        Color color = Color.White;
        bool centered = false;
        int choice = -1;
        float width = 0;
        float height = 0;
        float x = 0;
        float y = 0;
        float offset = 0;
        bool lineStarted = false;
        foreach (MessagePart part in parts)
        {
            switch (part.Kind)
            {
                case MessagePartKind.Text:
                    string[] rows = part.Text.ReplaceLineEndings("\n").Split('\n');
                    for (int i = 0; i < rows.Length; i++)
                    {
                        if (i > 0)
                        {
                            NewLine();
                        }
                        if (rows[i].Length > 0)
                        {
                            pending.Add(new DialogueRun(rows[i], color));
                        }
                    }
                    break;
                case MessagePartKind.Button:
                    pending.Add(new DialogueRun(part.Text, color, IsButton: true));
                    break;
                case MessagePartKind.Icon:
                    pending.Add(new DialogueRun(part.Text, color, Icon: part.Value));
                    break;
                case MessagePartKind.Color:
                    color = new Color(part.Value >> 16, (part.Value >> 8) & 255, part.Value & 255);
                    break;
                case MessagePartKind.Choice:
                    if (pending.Count != 0 || lineStarted)
                    {
                        NewLine();
                    }
                    choice = 0;
                    break;
                case MessagePartKind.Center:
                    centered = true;
                    break;
                case MessagePartKind.Vertical:
                case MessagePartKind.Tab:
                case MessagePartKind.Feed:
                    Flush();
                    float distance = part.Value * scale;
                    if (part.Kind == MessagePartKind.Vertical)
                    {
                        offset += distance;
                    }
                    else
                    {
                        x = part.Kind == MessagePartKind.Tab ? distance : x + distance;
                    }
                    break;
            }
        }
        Flush();
        return new Ff9MessageLayout(lines, width, height, lineHeight);

        bool Hidden() => choice >= 0 && dialog is { ChoiceCount: > 0 } && !dialog.Available(choice);

        void NewLine()
        {
            Flush();
            if (!Hidden())
            {
                y += lineHeight;
            }
            if (choice >= 0)
            {
                choice++;
            }
            centered = false;
            lineStarted = false;
            x = 0;
            offset = 0;
        }

        void Flush()
        {
            if (pending.Count == 0)
            {
                return;
            }
            if (!Hidden())
            {
                bool indent = choice >= 0 && !lineStarted;
                DialogueLine paragraph = new(pending, choice);
                bool continuation = false;
                foreach (DialogueVisualLine line in DialogueLayout.Wrap(paragraph, Math.Max(1, maximumWidth - x), measure, indent, lineHeight, iconWidth))
                {
                    if (continuation || lineStarted && x + line.Width > maximumWidth)
                    {
                        x = 0;
                        y += lineHeight;
                        offset = 0;
                    }
                    lines.Add(new Ff9MessageLine(line, new Vector2(x, y + offset), centered));
                    x += line.Width;
                    width = Math.Max(width, x);
                    height = Math.Max(height, y + offset + lineHeight);
                    if (iconHeight != null)
                    {
                        foreach (DialoguePlacedRun placed in line.Runs)
                        {
                            if (placed.Run is { Icon: int icon, Text.Length: 0 })
                            {
                                height = Math.Max(height, y + offset + iconHeight(icon));
                            }
                        }
                    }
                    lineStarted = true;
                    continuation = true;
                }
            }
            pending.Clear();
        }
    }
}
