using Memoria.FF7.Events;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7FieldHost
{
    private Ff7Dialogue PollDialogue(Ff7Dialogue dialogue, Ff7Window window)
    {
        return AdvanceDialogue?.Invoke(dialogue, window) ?? Ff7DialogueCursor.AdvanceTick(dialogue, field.Scripts.ReadText(dialogue.Text), window);
    }

    private FieldHostReply PollSharedMessage(Ff7Dialogue requester, Ff7Dialogue physical)
    {
        if (requester.FirstChoice is not null || physical.FirstChoice is not null)
        {
            throw new NotSupportedException("Shared FFVII choice and message polling requires their distinct native dispatcher and physical selection ownership.");
        }
        Ff7Window window = Process.Windows.Single(item => item.Id == physical.Window);
        Ff7Dialogue polled = PollDialogue(physical, window);
        if (!polled.Completed)
        {
            UpdateDialogue(polled);
            return new(false);
        }
        ResetDialoguePresentation(physical);
        UpdateDialogue(requester with { Completed = true, AwaitingInput = false, Presentation = new(0, 0, 0) });
        return new(true);
    }

    private Ff7HostReceipt WindowOwner(Ff7Dialogue active)
    {
        if (!receipts.TryGetValue(active.RequestId, out Ff7HostReceipt? owner) || owner.Request.Command is not FieldDialogueCommand dialogue || dialogue.Window != active.Window || owner.Reply.Completed)
        {
            throw new InvalidDataException("FFVII window ownership requires its saved unfinished dialogue request.");
        }
        return owner;
    }

    private void ResetDialoguePresentation(Ff7Dialogue active)
    {
        UpdateDialogue(new(active.RequestId, active.Window, active.Text, active.FirstChoice, active.LastChoice, active.Selected, Presentation: new(0, 0, 0)));
    }

    private bool RequestWindowClose(Ff7Dialogue dialogue, Ff7Window window, out Ff7Dialogue active)
    {
        active = dialogue.Presentation is not null ? dialogue : Ff7DialogueCursor.RestorePresentation(dialogue, field.Scripts.ReadText(dialogue.Text), window);
        Ff7DialoguePresentation presentation = active.Presentation!;
        if (presentation.NativeState == 1)
        {
            return false;
        }
        if (presentation.NativeState is 2 or 4 or 6 or 8 or 11 or 13)
        {
            if (presentation.AnimatedWidth == 0 && presentation.AnimatedHeight == 0)
            {
                presentation = presentation with { AnimatedWidth = window.Width, AnimatedHeight = window.Height };
            }
            active = active with { AwaitingInput = false, Presentation = presentation with { NativeState = 7, ConfirmPending = false } };
            UpdateDialogue(active);
        }
        return true;
    }

    public void RestoreDialoguePresentation()
    {
        bool inferred = false;
        foreach (Ff7Dialogue dialogue in Process.Dialogues.Where(item => !item.Completed).ToArray())
        {
            IReadOnlyList<FieldTextToken> tokens = field.Scripts.ReadText(dialogue.Text);
            Ff7Window window = Process.Windows.Single(item => item.Id == dialogue.Window);
            Ff7Dialogue restored = Ff7DialogueCursor.Rebind(dialogue, tokens, field.Scripts.Translation(dialogue.Text), window);
            if (dialogue != restored)
            {
                UpdateDialogue(restored);
                inferred |= dialogue.Presentation is null;
            }
        }
        if (inferred)
        {
            Console.Error.WriteLine("FFVII compatibility: legacy message animation was inferred from saved text, page and wait progress; script PCs and completed choices were preserved.");
        }
    }

    public void UpdateDialogue(Ff7Dialogue updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        Ff7Dialogue original = Process.Dialogues.Single(item => item.RequestId == updated.RequestId);
        if (original.Completed || original.Window != updated.Window || original.Text != updated.Text || original.FirstChoice != updated.FirstChoice || original.LastChoice != updated.LastChoice)
        {
            throw new InvalidDataException("FFVII dialogue update changed its native request ownership.");
        }
        IReadOnlyList<FieldTextToken> tokens = field.Scripts.ReadText(updated.Text);
        Ff7DialogueCursor.Validate(updated, tokens);
        if (updated.Selected is < 0 or > 255)
        {
            throw new InvalidDataException("FFVII dialogue selection is outside its native byte range.");
        }
        Process = Process with { Dialogues = Process.Dialogues.Select(item => item.RequestId == updated.RequestId ? updated : item).ToArray() };
    }

    public void UpdateDialogue(long requestId, int page, int selected, int tokenPosition, int waitTicks, bool awaitingInput)
    {
        Ff7Dialogue dialogue = Process.Dialogues.Single(item => item.RequestId == requestId);
        IReadOnlyList<FieldTextToken> tokens = field.Scripts.ReadText(dialogue.Text);
        int pages = tokens.Count(token => token.Kind == FieldTextTokenKind.NewPage) + 1;
        if (dialogue.Completed || page < 0 || page >= pages || tokenPosition < 0 || tokenPosition > tokens.Count || waitTicks is < 0 or > 65535 || awaitingInput && waitTicks > 0 || dialogue.FirstChoice is int first && dialogue.LastChoice is int last && (selected < first || selected > last))
        {
            throw new InvalidDataException("FFVII dialogue presentation continuation is invalid.");
        }
        Process = Process with { Dialogues = Process.Dialogues.Select(item => item.RequestId == requestId ? item with { Page = page, Selected = selected, TokenPosition = tokenPosition, WaitTicks = waitTicks, AwaitingInput = awaitingInput } : item).ToArray() };
    }
}
