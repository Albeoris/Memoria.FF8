namespace Memoria.FF9.Runtime;

public enum QuadMistPointerAction
{
    Stock,
    PreviousCopy,
    NextCopy,
    Unselect,
    Grab,
    Drop,
    Aim,
    Cell,
    Prize,
    Confirm,
    Cancel,
    Yes,
    No
}

public readonly record struct QuadMistPointer(QuadMistPointerAction Action, int Index = -1, int Card = -1);

public sealed partial class QuadMistMatch
{
    // A display frame can be shorter than a game step. A drop carries the grabbed
    // slot too, so pressing and releasing between two steps still places one card.
    private QuadMistPointer? pointer;

    public void SamplePointer(QuadMistPointer command)
    {
        if (command.Action != QuadMistPointerAction.Aim || pointer is null or { Action: QuadMistPointerAction.Aim })
        {
            pointer = command;
        }
    }

    private int ApplyPointer(QuadMistPointer command, QuadMistCollection stock, Action<FieldSound>? sound)
    {
        const int confirm = Ff9Session.ConfirmButton;
        int index = command.Index;
        switch (command.Action)
        {
            case QuadMistPointerAction.Confirm:
                return confirm;
            case QuadMistPointerAction.Cancel:
                return Ff9Session.CancelButton;
            case QuadMistPointerAction.Yes:
            case QuadMistPointerAction.No:
                Yes = command.Action == QuadMistPointerAction.Yes;
                return confirm;
        }
        if (Tutorial != 0 || Delay != 0)
        {
            return 0;
        }
        switch (Phase)
        {
            case QuadMistPhase.Select:
            case QuadMistPhase.Discard:
                switch (command.Action)
                {
                    case QuadMistPointerAction.Stock when (uint)index < 100 && Cursor != index:
                        Cursor = index;
                        Offset = 0;
                        Play(sound, Cue.Cursor);
                        break;
                    case QuadMistPointerAction.Unselect when !Discarding && (uint)index < Selection.Count:
                        Unselect(stock, index);
                        Play(sound, Cue.Deselect);
                        break;
                    case QuadMistPointerAction.PreviousCopy:
                        return 0x400;
                    case QuadMistPointerAction.NextCopy:
                        return 0x800;
                }
                break;
            case QuadMistPhase.Hand:
                if (command.Action == QuadMistPointerAction.Grab && Hand(true).Contains(index))
                {
                    if (index != HandSlot)
                    {
                        Play(sound, Cue.Cursor);
                    }
                    HandSlot = index;
                }
                else if (command.Action == QuadMistPointerAction.Drop && Hand(true).Contains(command.Card) && (uint)index < Board.Length && Board[index] == Empty)
                {
                    HandSlot = command.Card;
                    Phase = QuadMistPhase.Place;
                    Cursor = index;
                    return confirm;
                }
                break;
            case QuadMistPhase.Place:
            case QuadMistPhase.Target:
                if (command.Action is QuadMistPointerAction.Cell or QuadMistPointerAction.Aim && (uint)index < Board.Length)
                {
                    Cursor = index;
                    return command.Action == QuadMistPointerAction.Cell ? confirm : 0;
                }
                break;
            case QuadMistPhase.Prize:
                if (command.Action == QuadMistPointerAction.Prize && Prizes().Contains(index))
                {
                    if (Cursor == index)
                    {
                        return confirm;
                    }
                    Cursor = index;
                    Play(sound, Cue.Cursor);
                }
                break;
        }
        return 0;
    }
}
