using System.Globalization;
using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public sealed record DialogWait(int Actor, int Level, int Window);
public sealed class DialogState
{
    public int Owner { get; set; }
    public int TextId { get; set; }
    public int PromptButton { get; set; }
    public int Flags { get; set; }
    public int ChoiceCount { get; set; }
    public int CancelChoice { get; set; } = -1;
    public int Selection { get; set; }
    public int Timer { get; set; }
    public int ChoiceMask { get; set; } = -1;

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

public sealed partial class Ff9Session
{
    public const int SelectButton = 1;
    public const int ConfirmButton = 0x20000;
    public const int CancelButton = 0x10000;
    public const int MenuButton = 0x1000000;
    public const int SpecialButton = 0x80000;

    private void OpenDialog(int window, int flags, int textId, int speaker)
    {
        if (!Field.Messages.TryGetValue(textId, out string? text))
        {
            throw new InvalidDataException($"Missing field message {textId} on map {Field.Id}.");
        }
        DialogState dialog = new() { Owner = speaker, TextId = textId, Flags = flags, PromptButton = ReadPromptButton(text) };
        int initial = (flags & 1) != 0 ? State.Choice : State.InitialChoice;
        if ((flags & 1) == 0)
        {
            State.InitialChoice = 0;
        }
        foreach (string part in text.Split('[').Skip(1))
        {
            int end = part.IndexOf(']');
            if (end < 0)
            {
                continue;
            }

            string[] tag = part[..end].Split('=', ',');
            switch (tag[0])
            {
                case "TIME":
                    dialog.Timer = Number(tag[1]);
                    break;
                case "PCHC":
                case "PCHM":
                    dialog.ChoiceCount = Number(tag[1]);
                    dialog.ChoiceMask = tag[0] == "PCHM" ? State.ChoiceMask : -1;
                    int cancel = tag.Length > 2 ? Number(tag[2]) : -1;
                    dialog.CancelChoice = dialog.Available(cancel) ? cancel : dialog.NextChoice(0, -1);
                    dialog.Selection = dialog.Available(initial) ? initial : dialog.NextChoice(-1, 1);
                    break;
                case "SIGL":
                    State.Signal = Number(tag[1]);
                    break;
                case "INCS":
                    State.Signal++;
                    break;
            }
        }
        State.Dialogs[window] = dialog;

        static int Number(string value) => int.Parse(value, CultureInfo.InvariantCulture);
    }

    private static int ReadPromptButton(string message)
    {
        const string prefix = "[DBTN=";
        int offset = message.IndexOf(prefix, StringComparison.Ordinal);
        if (offset < 0)
        {
            return 0;
        }
        offset += prefix.Length;
        int end = message.IndexOf(']', offset);
        if (end < 0 || message.IndexOf(prefix, end, StringComparison.Ordinal) >= 0)
        {
            return 0;
        }
        return ButtonFor(message[offset..end]);
    }

    private static int ButtonFor(string name)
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
                if (dialog.Timer > 0 && --dialog.Timer == 0)
                {
                    State.Dialogs.Remove(window);
                    continue;
                }

                if (dialog.Timer != 0)
                {
                    continue;
                }
                if (dialog.ChoiceCount > 0 && (triggered & 0x50) != 0)
                {
                    int delta = (triggered & 0x10) != 0 ? -1 : 1;
                    dialog.Selection = dialog.NextChoice(dialog.Selection, delta);
                }
                bool cancel = (triggered & CancelButton) != 0 && dialog.CancelChoice >= 0;
                if (cancel || (triggered & ConfirmButton) != 0)
                {
                    if (dialog.ChoiceCount > 0)
                    {
                        State.Choice = cancel ? dialog.CancelChoice : dialog.Selection;
                    }
                    State.Dialogs.Remove(window);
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
