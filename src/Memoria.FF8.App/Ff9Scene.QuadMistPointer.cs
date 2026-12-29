using Memoria.FF8.GameUi;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene
{
    private readonly QuadMistInput cardInput = new();

    internal void SampleQuadMist(QuadMistMatch? match, HostMenuInput frame, Rectangle bounds)
    {
        cardInput.Sample(match, frame, bounds);
    }

    // Hit regions use the same scaled rectangles and drawing order as the card sprites.
    private sealed class QuadMistInput
    {
        private readonly List<(Rectangle Area, QuadMistPointer Command)> regions = [];
        private QuadMistMatch? drawn;
        private QuadMistPhase phase;
        private int tutorial;
        private Rectangle viewport;
        private MouseState previous;
        private long lastFrame;
        private bool pressed;
        public int Dragged { get; private set; } = -1;
        public int Destination { get; private set; } = -1;
        public Point Position => previous.Position;

        private bool Current(QuadMistMatch? match, Rectangle bounds)
        {
            return match != null && match == drawn && match.Phase == phase && match.Tutorial == tutorial && bounds == viewport;
        }

        public void Begin(QuadMistMatch? match, Rectangle bounds)
        {
            regions.Clear();
            if (!Current(match, bounds))
            {
                Cancel();
            }
            drawn = match;
            viewport = bounds;
            phase = match?.Phase ?? default;
            tutorial = match?.Tutorial ?? 0;
        }

        private void Cancel()
        {
            pressed = false;
            Dragged = -1;
            Destination = -1;
        }

        public void Add(Rectangle area, QuadMistPointerAction action, int index = -1)
        {
            regions.Add((area, new QuadMistPointer(action, index)));
        }

        public void Modal()
        {
            regions.Clear();
        }

        private QuadMistPointer? Hit(Point point)
        {
            for (int i = regions.Count - 1; i >= 0; i--)
            {
                if (regions[i].Area.Contains(point))
                {
                    return regions[i].Command;
                }
            }
            return null;
        }

        public void Sample(QuadMistMatch? match, HostMenuInput frame, Rectangle bounds)
        {
            MouseState mouse = frame.Mouse;
            MouseState old = previous;
            previous = mouse;
            bool continuous = lastFrame + 1 == frame.Frame;
            lastFrame = frame.Frame;
            if (!frame.Active || !continuous || match == null || !Current(match, bounds))
            {
                Cancel();
                return;
            }
            if (mouse.RightButton == ButtonState.Pressed && old.RightButton == ButtonState.Released)
            {
                Cancel();
                match.SamplePointer(new QuadMistPointer(QuadMistPointerAction.Cancel));
                return;
            }
            QuadMistPointer? hit = Hit(mouse.Position);
            if (mouse.LeftButton == ButtonState.Pressed && old.LeftButton == ButtonState.Released)
            {
                pressed = true;
                if (hit is { Action: QuadMistPointerAction.Grab } hand)
                {
                    Dragged = hand.Index;
                }
            }
            if (Dragged >= 0)
            {
                Destination = hit is { Action: QuadMistPointerAction.Cell } cell && match.Board[cell.Index] == QuadMistMatch.Empty ? cell.Index : -1;
                if (mouse.LeftButton == ButtonState.Released)
                {
                    match.SamplePointer(new QuadMistPointer(QuadMistPointerAction.Drop, Destination, Dragged));
                    Cancel();
                }
                else
                {
                    match.SamplePointer(new QuadMistPointer(QuadMistPointerAction.Grab, Dragged));
                }
            }
            else if (pressed && mouse.LeftButton == ButtonState.Released)
            {
                Cancel();
                if (hit is { } command)
                {
                    match.SamplePointer(command);
                }
            }
            else if (mouse.Position != old.Position && hit is { Action: QuadMistPointerAction.Cell } hover && phase is QuadMistPhase.Target or QuadMistPhase.Place)
            {
                match.SamplePointer(new QuadMistPointer(QuadMistPointerAction.Aim, hover.Index));
            }
            else if (frame.WheelDelta != 0 && phase is QuadMistPhase.Select or QuadMistPhase.Discard)
            {
                match.SamplePointer(new QuadMistPointer(frame.WheelDelta < 0 ? QuadMistPointerAction.NextCopy : QuadMistPointerAction.PreviousCopy));
            }
        }
    }
}
