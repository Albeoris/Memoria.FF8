using System.Globalization;
using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public sealed record DialogWait(int Actor, int Level, int Window);
public sealed class DialogState
{
    public int Owner { get; set; }
    public int TextId { get; set; }
    public int Flags { get; set; }
    public int ChoiceCount { get; set; }
    public int Selection { get; set; }
    public int Timer { get; set; }
}

public sealed partial class Ff9Session
{
    public const int ConfirmButton = 0x20000;
    public const int CancelButton = 0x10000;

    private void OpenDialog(int window, int flags, int textId, EventObject owner)
    {
        if (!Field.Messages.TryGetValue(textId, out string? text))
        {
            throw new InvalidDataException($"Missing field message {textId} on map {Field.Id}.");
        }
        DialogState dialog = new() { Owner = owner.Id, TextId = textId, Flags = flags };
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
                    dialog.ChoiceCount = Number(tag[1]);
                    dialog.Selection = Math.Clamp(State.Choice, 0, dialog.ChoiceCount - 1);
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

    private void WaitForDialog(EventObject actor, int window)
    {
        State.DialogWaits.Add(new DialogWait(actor.Id, actor.Level, window));
    }

    bool IEventHost.IsWaiting(EventObject thread)
    {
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
                    dialog.Selection = (dialog.Selection + delta + dialog.ChoiceCount) % dialog.ChoiceCount;
                }
                if ((triggered & ConfirmButton) != 0)
                {
                    if (dialog.ChoiceCount > 0)
                    {
                        State.Choice = dialog.Selection;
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
