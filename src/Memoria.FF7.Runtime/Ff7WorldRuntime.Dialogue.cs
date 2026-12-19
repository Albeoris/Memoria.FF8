using Memoria.FF7.Events;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7WorldRuntime
{
    private Ff7Window? window;
    private Ff7Dialogue? dialogue;
    private short lastSelection;

    public byte NativeMessageSpeed { get; set; } = 128;
    public bool HeldConfirm { get; set; }
    public Func<FieldTextToken, string>? ExpandDialogueToken { get; set; }

    private static Ff7Window CreateNativeWindow() => new(0, 8, 149, 304, 73);

    private readonly IFf7TextLocalizer? localizer;

    private string? Translation(int index) => localizer?.Find(Ff7TextKeys.World(index));

    public IReadOnlyList<FieldTextToken> ReadText(int index) => Ff7DialogueText.Resolve(Texts[index].Span, japaneseText, Translation(index));

    private WorldHostReply? ExecuteDialogue(WorldHostRequest request)
    {
        int[] values = request.Command.Arguments;
        switch (request.Command.Operation)
        {
            case WorldOperation.Window:
                int width = unchecked((short)values[2]);
                int height = unchecked((short)values[3]);
                int x = Math.Max(8, (int)unchecked((short)values[0]));
                int y = Math.Max(8, (int)unchecked((short)values[1]));
                if (x + width > 312)
                {
                    x = 312 - width;
                }
                if (y + height > 224)
                {
                    y = 224 - height;
                }
                window = (window ?? CreateNativeWindow()) with { X = x, Y = y, Width = width, Height = height };
                return new(true);
            case WorldOperation.WindowAttributes:
                window = (window ?? CreateNativeWindow()) with { Style = unchecked((sbyte)values[0]), Flags = unchecked((short)values[1]) };
                return new(true);
            case WorldOperation.Text:
            case WorldOperation.Choice:
                if (dialogue is not { Completed: false })
                {
                    int text = unchecked((byte)values[0]);
                    if ((uint)text >= Texts.Count)
                    {
                        throw new InvalidDataException("FFVII world dialogue requires a valid text index.");
                    }
                    window ??= CreateNativeWindow();
                    int? first = values.Length == 3 ? unchecked((byte)values[1]) : null;
                    int? last = values.Length == 3 ? unchecked((byte)values[2]) : null;
                    dialogue = new(request.Id, 0, text, first, last, lastSelection, Presentation: new(0, 0, 0)) { TranslationRevision = Ff7DialogueCursor.Revision(Translation(text)) };
                    AdvanceWorldDialogue();
                }
                return new(true);
            case WorldOperation.CloseWindow:
                if (dialogue is { Completed: false, Presentation: { NativeState: 2 or 4 or 6 or 8 or 11 or 13 } presentation })
                {
                    dialogue = dialogue with { AwaitingInput = false, Presentation = presentation with { NativeState = 7, ConfirmPending = false } };
                }
                return new(dialogue is not { Completed: false });
            case WorldOperation.WaitWindow:
                return new(dialogue is not { Completed: false });
            default:
                return null;
        }
    }

    private void AdvanceWorldDialogue()
    {
        if (dialogue is not { Completed: false })
        {
            return;
        }
        dialogue = Ff7DialogueCursor.AdvanceTick(dialogue, ReadText(dialogue.Text), window, NativeMessageSpeed, HeldConfirm, expandToken: ExpandDialogueToken);
        if (dialogue.Completed)
        {
            lastSelection = unchecked((short)dialogue.Selected);
        }
    }

    public bool CanConfirmDialogue(long requestId)
    {
        return dialogue is { Completed: false } && dialogue.RequestId == requestId && (dialogue.Presentation?.NativeState is 4 or 13 or 14 || (window!.Flags & 1) == 0);
    }

    public void UpdateDialogue(Ff7Dialogue updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        EnsureHealthy();
        if (dialogue is null || dialogue.Completed || dialogue.RequestId != updated.RequestId || dialogue.Window != updated.Window || dialogue.Text != updated.Text || dialogue.FirstChoice != updated.FirstChoice || dialogue.LastChoice != updated.LastChoice)
        {
            throw new InvalidDataException("FFVII world dialogue update changed its native request ownership.");
        }
        Ff7DialogueCursor.Validate(updated, ReadText(updated.Text));
        if (updated.Selected is < 0 or > 255 || (updated.Completed || updated.Presentation?.NativeState == 7) && updated.FirstChoice is int first && updated.LastChoice is int last && (updated.Selected < first || updated.Selected > last))
        {
            throw new InvalidDataException("FFVII world dialogue selection is outside its native question bounds.");
        }
        dialogue = updated;
        if (updated.Completed)
        {
            lastSelection = unchecked((short)updated.Selected);
        }
    }

    public void CompleteDialogue(long requestId, int selected)
    {
        if (!CanConfirmDialogue(requestId) || !dialogue!.AwaitingInput)
        {
            return;
        }
        Ff7Dialogue updated = dialogue;
        if (updated.FirstChoice is int)
        {
            updated = Ff7DialogueCursor.Select(updated, selected);
        }
        UpdateDialogue(Ff7DialogueCursor.Confirm(updated, ReadText(updated.Text)));
    }

    private void RestoreDialogue(Ff7WorldProcess state)
    {
        window = state.Window;
        dialogue = state.Dialogue is Ff7Dialogue saved ? Ff7DialogueCursor.Rebind(saved, ReadText(saved.Text), Translation(saved.Text), state.Window!) : null;
        lastSelection = state.LastSelection;
    }

    private void ValidateDialogue(Ff7WorldProcess state)
    {
        if (state.Dialogue is Ff7Dialogue saved)
        {
            if (state.Window is null || (uint)saved.Text >= Texts.Count || saved.Window != 0 || saved.RequestId <= 0 || saved.RequestId >= state.Vm.NextRequestId)
            {
                throw new InvalidDataException("FFVII world dialogue snapshot has an invalid window, text or request owner.");
            }
            _ = Ff7DialogueCursor.Rebind(saved, ReadText(saved.Text), Translation(saved.Text), state.Window);
        }
    }
}
