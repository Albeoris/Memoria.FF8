using System.Runtime.CompilerServices;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private sealed class DialogAnchor
    {
        public Vector2? FixedPosition;
        public DialogSide? Side;
        public int Page;
    }

    private readonly ConditionalWeakTable<DialogState, DialogAnchor> dialogAnchors = new();
    private readonly List<Rectangle> dialoguePanels = [];

    private int DrawDialog(Ff9Session session, DialogState dialog, DialogPage page, IReadOnlyList<MessagePart> message, Rectangle bounds, int edge, int margin, float size)
    {
        bool chat = (dialog.Flags & 128) != 0;
        bool transparent = (dialog.Flags & 16) != 0;
        bool hideTail = (dialog.Flags & 4) != 0;
        int maximumWidth = Math.Max(1, bounds.Width - margin * 4);
        Ff9MessageLayout layout = MeasureMessage(message, dialog, maximumWidth, size, page);
        int width = Math.Min(bounds.Width - margin * 2, (int)MathF.Ceiling(layout.Width) + 2 * margin);
        int height = Math.Min(bounds.Height - margin * 2, (int)MathF.Ceiling(layout.Height) + 2 * margin);
        if (width <= 2 * margin || height <= 2 * margin)
        {
            return edge;
        }

        Point? speaker = null;
        Point? listener = null;
        DialogAnchor? anchor = null;
        if (chat && !page.Position.HasValue && session.World == null)
        {
            anchor = dialogAnchors.GetOrCreateValue(dialog);
            if (anchor.Page != dialog.Page)
            {
                anchor.Page = dialog.Page;
                anchor.Side = null;
                anchor.FixedPosition = null;
            }
            if (anchor.FixedPosition is { } position)
            {
                speaker = new Point(bounds.Left + (int)(position.X * bounds.Width), bounds.Top + (int)(position.Y * bounds.Height));
            }
            else if (field.ActorAnchor(session, dialog.Owner, bounds.Width, bounds.Height, page.Offset) is { } point)
            {
                speaker = new Point(bounds.Left + (int)point.X, bounds.Top + (int)point.Y);
                if ((dialog.Flags & 32) != 0)
                {
                    anchor.FixedPosition = new Vector2(point.X / bounds.Width, point.Y / bounds.Height);
                }
            }
            int control = session.Machine.ControlId;
            if (!anchor.Side.HasValue && dialog.Owner != control && field.ActorAnchor(session, control, bounds.Width, bounds.Height, System.Numerics.Vector3.Zero) is { } other)
            {
                listener = new Point(bounds.Left + (int)other.X, bounds.Top + (int)other.Y);
            }
        }

        DialogPlacement placement = PlaceDialog(bounds, width, height, margin, page, speaker, edge, listener, anchor?.Side, dialoguePanels);
        Rectangle panel = placement.Panel;
        dialoguePanels.Add(panel);
        if (anchor != null)
        {
            anchor.Side = placement.Side;
        }
        if (!transparent)
        {
            DrawDialogFrame(panel, chat || hideTail);
            if (speaker is { } actor && !hideTail && bounds.Contains(actor) && !panel.Contains(actor) && placement.Side is { } side)
            {
                DrawPointer(panel, actor, side, margin);
            }
        }

        Rectangle content = panel;
        content.Inflate(-margin, -margin);
        PaintMessage(layout, content, size, dialog.Selection, session.VisibleCharacters(dialog, page), session.Progress.PlayTicks);
        return speaker == null && !page.Position.HasValue && page.Tail == DialogTail.Auto ? panel.Top - margin : edge;
    }

    private void DrawPointer(Rectangle panel, Point actor, DialogSide side, int margin)
    {
        bool upper = !side.Above;
        bool left = side.Left;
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

    internal readonly record struct DialogSide(bool Above, bool Left);
    internal readonly record struct DialogPlacement(Rectangle Panel, DialogSide? Side);

    internal static DialogPlacement PlaceDialog(Rectangle bounds, int width, int height, int margin, DialogPage page, Point? speaker, int edge, Point? listener = null, DialogSide? previous = null, IReadOnlyList<Rectangle>? occupied = null)
    {
        float scale = Math.Min(bounds.Width / 320f, bounds.Height / 224f);
        int Units(float value) => (int)MathF.Round(value * scale);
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
        DialogSide? side = null;
        if (page.Position is { } position)
        {
            x = bounds.Center.X + Units(position.X - 160);
            y = bounds.Center.Y + Units(position.Y - 112);
        }
        else if (speaker is { } actor)
        {
            // The box opens away from the listener. A moving actor keeps the side
            // chosen when the page first appeared, even after crossing the listener.
            bool above = previous?.Above ?? upper ?? (!listener.HasValue || actor.Y < listener.Value.Y);
            bool onLeft = previous?.Left ?? alignLeft ?? (listener.HasValue && actor.X < listener.Value.X);
            bool flexible = previous == null && !page.ForceTail;
            if (flexible && (onLeft ? actor.X < bounds.Left + Units(40) : actor.X > bounds.Right - Units(40)))
            {
                onLeft = !onLeft;
            }

            // The border leaves a wider fold on the outside of the tail.
            // Center the panel over the interval of valid attachment points.
            int inset = Units(onLeft ? 24 : 8);
            int opposite = Units(onLeft ? 8 : 24);
            int tail = actor.X + Units(onLeft ? -6 : 6);
            int minimum = Math.Clamp(tail + opposite - width, left, right);
            int maximum = Math.Clamp(tail - inset, left, right);
            x = (minimum + maximum) / 2;

            int aboveY = actor.Y - height - Units(19);
            int belowY = actor.Y + Units(21);
            if (flexible)
            {
                bool fitsAbove = aboveY >= top;
                bool fitsBelow = belowY <= bottom;
                if (fitsAbove != fitsBelow)
                {
                    above = fitsAbove;
                }
                else if (fitsAbove && occupied != null)
                {
                    Rectangle candidate = new(x, above ? aboveY : belowY, width, height);
                    for (int i = 0; i < occupied.Count; i++)
                    {
                        if (occupied[i].Intersects(candidate))
                        {
                            above = !above;
                            break;
                        }
                    }
                }
            }
            y = above ? aboveY : belowY;
            side = new DialogSide(above, onLeft);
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
                true => top,
                false => bottom,
                _ when page.Tail == DialogTail.Center => bounds.Center.Y - height / 2,
                _ => edge - height
            };
        }
        return new DialogPlacement(new Rectangle(Math.Clamp(x, left, right), Math.Clamp(y, top, bottom), width, height), side);
    }

    private void DrawDialogFrame(Rectangle panel, bool chat)
    {
        Rectangle background = panel;
        var inset = resources.Windows.DialogInset * interfaceScale;
        background.Inflate(-(int)MathF.Round(inset.X), -(int)MathF.Round(inset.Y));
        windows.DrawTiled(batch, resources.Windows.Body, background, interfaceScale);
        windows.DrawSliced(batch, chat ? "dialog_frame_chat" : "dialog_frame_info", panel, interfaceScale);
    }
}
