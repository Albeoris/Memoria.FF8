using Memoria.FF9.Formats;
using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public sealed record DialogWait(int Actor, int Level, int Window);
public sealed class DialogState
{
    private const int BaseDepth = 68;
    private const int RaiseDistance = 22;
    private const int InterfaceWindow = 9;

    public int RaiseOffset { get; set; }
    public int Owner { get; set; }
    public int Page { get; set; }
    public int? Step { get; set; }
    public int WaitTicks { get; set; }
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
        dialog.Timer = page.Timer;
        dialog.PromptButton = 0;
        dialog.ChoiceCount = 0;
        dialog.CancelChoice = -1;
        BeginStep(dialog, page, 0);
    }

    private void BeginStep(DialogState dialog, DialogPage page, int index)
    {
        DialogStep step = page.Steps[index];
        dialog.Step = index;
        dialog.WaitTicks = step.Wait;
        State.Signal = (step.Signal ?? State.Signal) + step.Increments;
        if (step.Wait > 0)
        {
            return;
        }
        dialog.PromptButton = ButtonFor(page.Button);
        dialog.ChoiceCount = page.Choices;
        if (page.Choices > 0)
        {
            dialog.ChoiceMask = page.Masked ? State.ChoiceMask : -1;
            dialog.CancelChoice = dialog.Available(page.Cancel) ? page.Cancel : dialog.NextChoice(0, -1);
            dialog.Selection = dialog.Available(dialog.InitialChoice) ? dialog.InitialChoice : dialog.NextChoice(-1, 1);
            State.Choice = dialog.Selection;
        }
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

    private static int ButtonFor(string? name)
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
                if (dialog.WaitTicks > 0)
                {
                    if (--dialog.WaitTicks == 0)
                    {
                        BeginStep(dialog, Field.Page(dialog.TextId, dialog.Page), dialog.Step.GetValueOrDefault() + 1);
                    }
                    continue;
                }
                if (dialog.Timer > 0 && --dialog.Timer == 0)
                {
                    AdvanceDialog(window, dialog);
                    continue;
                }

                // A question can remain open until the script polls the
                // buttons and closes the window. It still owns a live cursor.
                if (dialog.ChoiceCount > 0 && (triggered & 0x50) != 0)
                {
                    int delta = (triggered & 0x10) != 0 ? -1 : 1;
                    dialog.Selection = dialog.NextChoice(dialog.Selection, delta);
                    State.Choice = dialog.Selection;
                }
                if (dialog.Timer != 0)
                {
                    continue;
                }
                bool cancel = (triggered & CancelButton) != 0 && dialog.CancelChoice >= 0;
                if (cancel || (triggered & ConfirmButton) != 0)
                {
                    if (dialog.ChoiceCount > 0)
                    {
                        State.Choice = cancel ? dialog.CancelChoice : dialog.Selection;
                    }
                    AdvanceDialog(window, dialog);
                    triggered = 0;
                }
            }
        }
        if (State.DialogWaits.Count != 0)
        {
            State.DialogWaits.RemoveAll(wait => !State.Dialogs.ContainsKey(wait.Window));
        }
    }
}
