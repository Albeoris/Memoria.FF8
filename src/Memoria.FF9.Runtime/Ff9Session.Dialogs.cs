using Memoria.FF9.Formats;
using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public sealed record DialogWait(int Actor, int Level, int Window);
public sealed partial class DialogState
{
    private const int BaseDepth = 68;
    private const int RaiseDistance = 22;
    private const int InterfaceWindow = 9;

    public int RaiseOffset { get; set; }
    public int Owner { get; set; }
    public int Page { get; set; }
    public int? Step { get; set; }
    public int WaitTicks { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? SignalFrame { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int[]? SubstitutionLengths { get; set; }
    internal DialogStep[]? Timing { get; set; }
    public int InitialChoice { get; set; }
    public int TextId { get; set; }
    public int PromptButton { get; set; }
    public int Flags { get; set; }
    public int ChoiceCount { get; set; }
    public int CancelChoice { get; set; } = -1;
    public int Selection { get; set; }
    public int Timer { get; set; }
    public int ChoiceMask { get; set; } = -1;

    internal int DrawDepth(int window)
    {
        return window == InterfaceWindow ? BaseDepth + RaiseDistance + 2 : BaseDepth - window * 2 + RaiseOffset;
    }

    internal void Raise(int window)
    {
        if (DrawDepth(window) < BaseDepth + RaiseDistance)
        {
            RaiseOffset += RaiseDistance;
        }
    }

    public bool Available(int index)
    {
        return (uint)index < ChoiceCount && (ChoiceMask == -1 || (ChoiceMask & (1 << index)) != 0);
    }

    public int NextChoice(int index, int direction)
    {
        for (int i = 0; i < ChoiceCount; i++)
        {
            index = (index + direction + ChoiceCount) % ChoiceCount;
            if (Available(index))
            {
                return index;
            }
        }
        throw new InvalidDataException($"No available choice in message {TextId}.");
    }
}

public sealed partial class FieldState
{
    public IEnumerable<DialogState> DialogsInDrawOrder()
    {
        return Dialogs.OrderBy(pair => pair.Value.DrawDepth(pair.Key)).Select(pair => pair.Value);
    }
}

public sealed partial class Ff9Session
{
    public const int SelectButton = 1;
    public const int ConfirmButton = 0x20000;
    public const int CancelButton = 0x10000;
    public const int MenuButton = 0x1000000;
    public const int SpecialButton = 0x80000;

    public bool DialogBlocksInput
    {
        get
        {
            foreach (DialogWait wait in State.DialogWaits)
            {
                if (State.Dialogs.TryGetValue(wait.Window, out DialogState? dialog) && Field.Page(dialog.TextId, dialog.Page).TakesFocus)
                {
                    return true;
                }
            }
            return false;
        }
    }

    private void OpenDialog(int window, int flags, int textId, int speaker)
    {
        DialogState dialog = new() { Owner = speaker, TextId = textId, Flags = flags };
        dialog.InitialChoice = (flags & 1) != 0 ? State.Choice : State.InitialChoice;
        if ((flags & 1) == 0)
        {
            State.InitialChoice = 0;
        }
        State.Dialogs[window] = dialog;
        BeginPage(dialog);
    }

    private void BeginPage(DialogState dialog)
    {
        DialogPage page = Field.Page(dialog.TextId, dialog.Page);
        dialog.Timing = null;
        dialog.SubstitutionLengths = null;
        dialog.Timer = page.Timer;
        dialog.PromptButton = 0;
        dialog.ChoiceCount = 0;
        dialog.CancelChoice = -1;
        Timing(dialog, page);
        int signal = State.Signal;
        int choice = State.Choice;
        dialog.BeginStep(page, 0, State.ChoiceMask, ref signal, ref choice);
        State.Signal = signal;
        State.Choice = choice;
    }

    public int VisibleCharacters(DialogState dialog, DialogPage page)
    {
        if (dialog.SignalFrame != null)
        {
            Timing(dialog, page);
        }
        return dialog.VisibleCharacters;
    }

    private DialogStep[] Timing(DialogState dialog, DialogPage page)
    {
        return dialog.ResolveTiming(page, Progress, resources, Field, State.MessageValues);
    }

    private void AdvanceDialog(int window, DialogState dialog)
    {
        if (dialog.Page + 1 == Field.PageCount(dialog.TextId))
        {
            State.Dialogs.Remove(window);
            return;
        }
        dialog.Page++;
        BeginPage(dialog);
    }

    internal static int ButtonFor(string? name)
    {
        return name switch
        {
            "SELECT" => SelectButton,
            "UP" => 0x10,
            "RIGHT" => 0x20,
            "DOWN" => 0x40,
            "LEFT" => 0x80,
            "TRIANGLE" => MenuButton,
            "CIRCLE" => ConfirmButton,
            "CROSS" => CancelButton,
            "SQUARE" => SpecialButton,
            _ => 0
        };
    }

    private void WaitForDialog(EventObject actor, int window)
    {
        State.DialogWaits.Add(new DialogWait(actor.Id, actor.Level, window));
    }

    bool IEventHost.IsWaiting(EventObject thread)
    {
        if (State.ReturningFromBattle && thread.Id != 0)
        {
            return true;
        }
        if (State.DialogWaits.Count == 0)
        {
            return false;
        }
        foreach (DialogWait wait in State.DialogWaits)
        {
            if (thread.Id == wait.Actor && thread.Level == wait.Level)
            {
                return true;
            }
        }
        return false;
    }

    private void UpdateDialogs()
    {
        int triggered = input.Buttons & ~State.LastButtons;
        if (State.Dialogs.Count != 0)
        {
            foreach ((int window, DialogState dialog) in State.Dialogs.ToArray())
            {
                DialogPage page = Field.Page(dialog.TextId, dialog.Page);
                if (dialog.SignalFrame != null || dialog.WaitTicks > 0)
                {
                    Timing(dialog, page);
                }
                int signal = State.Signal;
                int choice = State.Choice;
                bool advance = dialog.Advance(page, State.ChoiceMask, ref triggered, ref signal, ref choice);
                State.Signal = signal;
                State.Choice = choice;
                if (advance)
                {
                    AdvanceDialog(window, dialog);
                }
            }
        }
        if (State.DialogWaits.Count != 0)
        {
            State.DialogWaits.RemoveAll(wait => !State.Dialogs.ContainsKey(wait.Window));
        }
    }
}
