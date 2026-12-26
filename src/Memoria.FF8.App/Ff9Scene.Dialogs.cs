using System.Runtime.CompilerServices;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private sealed record FixedAnchor(float X, float Y);
    private readonly ConditionalWeakTable<DialogState, FixedAnchor> fixedAnchors = new();

    private int DrawDialog(Ff9Session session, DialogState dialog, DialogPage page, IReadOnlyList<MessagePart> message, Rectangle bounds, int edge, int margin, float size)
    {
        bool chat = (dialog.Flags & 128) != 0;
        bool transparent = (dialog.Flags & 16) != 0;
        bool hideTail = (dialog.Flags & 4) != 0;
        int maximumWidth = Math.Max(1, bounds.Width - margin * 4);
        Ff9MessageLayout layout = MeasureMessage(message, dialog, maximumWidth, size);
        int width = Math.Min(bounds.Width - margin * 2, (int)MathF.Ceiling(layout.Width) + 2 * margin);
        int height = Math.Min(bounds.Height - margin * 2, (int)MathF.Ceiling(layout.Height) + 2 * margin);
        if (width <= 2 * margin || height <= 2 * margin)
        {
            return edge;
        }

        Point? speaker = null;
        if (chat && !page.Position.HasValue && session.World == null)
        {
            if (fixedAnchors.TryGetValue(dialog, out FixedAnchor? anchor))
            {
                speaker = new Point(bounds.Left + (int)(anchor.X * bounds.Width), bounds.Top + (int)(anchor.Y * bounds.Height));
            }
            else if (field.ActorAnchor(session, dialog.Owner, bounds.Width, bounds.Height, page.Offset) is { } point)
            {
                speaker = new Point(bounds.Left + (int)point.X, bounds.Top + (int)point.Y);
                if ((dialog.Flags & 32) != 0)
                {
                    fixedAnchors.Add(dialog, new FixedAnchor(point.X / bounds.Width, point.Y / bounds.Height));
                }
            }
        }

        Rectangle panel = PlaceDialog(bounds, width, height, margin, page, speaker, edge);
        if (!transparent)
        {
            DrawDialogFrame(panel, margin, chat || hideTail);
            if (speaker is { } actor && !hideTail && bounds.Contains(actor) && !panel.Contains(actor))
            {
                DrawPointer(panel, actor, margin);
            }
        }

        Rectangle content = panel;
        content.Inflate(-margin, -margin);
        PaintMessage(layout, content, size, dialog.Selection, session.VisibleCharacters(dialog, page));
        return speaker == null && !page.Position.HasValue && page.Tail == DialogTail.Auto ? panel.Top - margin : edge;
    }

    private void DrawPointer(Rectangle panel, Point actor, int margin)
    {
        bool upper = actor.Y < panel.Top;
        bool left = actor.X <= panel.Center.X;
        string pointer = (upper, left) switch
        {
            (true, true) => "dialog_pointer_topleft",
            (true, false) => "dialog_pointer_topright",
            (false, true) => "dialog_pointer_downleft",
            _ => "dialog_pointer_downright"
        };
        int height = margin * 2;
        int width = Math.Min(panel.Width - margin, windows.WidthForHeight(pointer, height));
        int x = Math.Clamp(actor.X - (left ? 0 : width), panel.Left + margin / 2, panel.Right - width - margin / 2);
        int y = upper ? panel.Top - height + margin / 2 : panel.Bottom - margin / 2;
        windows.Draw(batch, pointer, new Rectangle(x, y, width, height));
    }

    internal static Rectangle PlaceDialog(Rectangle bounds, int width, int height, int margin, DialogPage page, Point? speaker, int edge)
    {
        int left = bounds.Left + margin;
        int top = bounds.Top + margin;
        int right = bounds.Right - margin - width;
        int bottom = bounds.Bottom - margin - height;
        bool? upper = page.Tail switch
        {
            DialogTail.UpperLeft or DialogTail.UpperRight or DialogTail.UpperCenter => true,
            DialogTail.LowerLeft or DialogTail.LowerRight or DialogTail.LowerCenter => false,
            _ => null
        };
        bool? alignLeft = page.Tail switch
        {
            DialogTail.UpperLeft or DialogTail.LowerLeft => true,
            DialogTail.UpperRight or DialogTail.LowerRight => false,
            _ => null
        };
        int x;
        int y;
        if (page.Position is { } position)
        {
            float scale = Math.Min(bounds.Width / 320f, bounds.Height / 224f);
            x = bounds.Center.X + (int)((position.X - 160) * scale);
            y = bounds.Center.Y + (int)((position.Y - 112) * scale);
        }
        else if (speaker is { } actor)
        {
            bool below = upper ?? actor.Y < bounds.Center.Y;
            bool onLeft = alignLeft ?? actor.X < bounds.Center.X;
            int inset = Math.Min(width / 2, margin * 3);
            int aboveY = actor.Y - height - 2 * margin;
            int belowY = actor.Y + 2 * margin;
            if (!page.ForceTail && (below ? belowY > bottom : aboveY < top))
            {
                below = !below;
            }
            x = actor.X - (onLeft ? inset : width - inset);
            y = below ? belowY : aboveY;
        }
        else
        {
            x = alignLeft switch
            {
                true => left,
                false => right,
                _ => bounds.Center.X - width / 2
            };
            y = upper switch
            {
                true => bottom,
                false => top,
                _ => edge - height
            };
        }
        return new Rectangle(Math.Clamp(x, left, right), Math.Clamp(y, top, bottom), width, height);
    }

    private void DrawDialogFrame(Rectangle panel, int margin, bool chat)
    {
        Rectangle background = panel;
        background.Inflate(-margin / 3, -margin / 3);
        windows.Draw(batch, "dialog_bg", background);
        windows.DrawSliced(batch, chat ? "dialog_frame_chat" : "dialog_frame_info", panel, margin / 32f);
    }
}
