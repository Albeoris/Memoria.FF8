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
        VoiceMessage(id);
    }

    private DialogContext DialogContext => new(_progress, Resources.Assets, null, MessageValues, -1);

    private void BeginPage(DialogState dialog)
    {
        DialogPage page = _pages[dialog.Page];
        dialog.BeginPage(page, DialogContext, ref _signal, ref _choice);
        Message = page.Source[..page.Steps[0].VisibleLength];
    }

    private void TickDialog(DialogState dialog, int pressed)
    {
        DialogPage page = _pages[dialog.Page];
        // The text timeline runs at field rate. A button edge belongs to one UI update.
        bool complete = false;
        for (int step = 0; step < Ff9Session.FieldTicksPerBattleTick && !complete; step++)
        {
            complete = dialog.Advance(page, DialogContext, ref pressed, ref _signal, ref _choice);
            pressed = 0;
        }
        if (!complete)
        {
            Message = page.Source[..page.Steps[dialog.Step.GetValueOrDefault()].VisibleLength];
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
        if ((uint)dialog.Page >= _pages.Length)
        {
            throw new InvalidDataException("Invalid saved battle dialog.");
        }
        DialogPage page = _pages[dialog.Page];
        dialog.Restore(page, DialogContext);
        Dialog = dialog;
        Message = page.Source[..page.Steps[dialog.Step.GetValueOrDefault()].VisibleLength];
    }
}
