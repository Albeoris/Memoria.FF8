using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Battle
{
    private DialogPage[] _pages = [];
    private int _signal;
    private int _choice;

    public DialogState? Dialog { get; private set; }
    public int VisibleCharacters => Dialog?.VisibleCharacters ?? int.MaxValue;

    private DialogPage[] ReadPages(int id)
    {
        if (!Resources.Messages.TryGetValue(id, out string? text))
        {
            throw new InvalidDataException($"Missing battle message {id}.");
        }
        return DialogPage.Parse(text);
    }

    private void OpenDialog(int id, int owner, int flags)
    {
        _pages = ReadPages(id);
        Dialog = new DialogState { TextId = id, Flags = flags, Owner = owner, InitialChoice = (flags & 1) != 0 ? _choice : 0 };
        BeginPage(Dialog);
    }

    private void BeginPage(DialogState dialog)
    {
        DialogPage page = _pages[dialog.Page];
        dialog.Timing = null;
        dialog.SubstitutionLengths = null;
        dialog.Timer = page.Timer;
        dialog.PromptButton = 0;
        dialog.ChoiceCount = 0;
        dialog.CancelChoice = -1;
        dialog.ResolveTiming(page, _progress, Resources.Assets, null, MessageValues);
        dialog.BeginStep(page, 0, -1, ref _signal, ref _choice);
        Message = page.Source[..dialog.Timing![0].VisibleLength];
    }

    private void TickDialog(DialogState dialog, int pressed)
    {
        DialogPage page = _pages[dialog.Page];
        if (!dialog.Advance(page, -1, ref pressed, ref _signal, ref _choice))
        {
            Message = page.Source[..dialog.Timing![dialog.Step.GetValueOrDefault()].VisibleLength];
        }
        else if (++dialog.Page < _pages.Length)
        {
            BeginPage(dialog);
        }
        else
        {
            CloseDialog();
        }
    }

    private void CloseDialog()
    {
        _pages = [];
        Message = null;
        Dialog = null;
        _messageOwner = null;
    }

    private void RestoreDialog(DialogState dialog)
    {
        _pages = ReadPages(dialog.TextId);
        if ((uint)dialog.Page >= _pages.Length || dialog.SignalFrame < 0)
        {
            throw new InvalidDataException("Invalid saved battle dialog.");
        }
        DialogPage page = _pages[dialog.Page];
        int step = dialog.Step ??= page.Steps.Length - 1;
        if ((uint)step >= page.Steps.Length || (uint)dialog.WaitTicks > page.Steps[step].Wait ||
            (dialog.WaitTicks == 0) != (page.Steps[step].Wait == 0) || dialog.ChoiceCount > 0 && !dialog.Available(dialog.Selection))
        {
            throw new InvalidDataException("Invalid saved battle dialog position.");
        }
        Dialog = dialog;
        dialog.ResolveTiming(page, _progress, Resources.Assets, null, MessageValues);
        Message = page.Source[..dialog.Timing![step].VisibleLength];
    }
}
