using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal static class DialoguePresentation
{
    internal const float Padding = 8;

    public static bool CanDraw(SceneKind scene, bool hasCurrentField, bool presentBattle)
    {
        // A hosted battle retains its source scene and the suspended dialogue windows.
        return !presentBattle && (scene == SceneKind.WorldMap || hasCurrentField && scene is SceneKind.Field or SceneKind.Movie);
    }

    public static IEnumerable<DialogueState> DrawOrder(IEnumerable<DialogueState> dialogues)
    {
        // Native channel submission gives lower channels the nearer depth.
        // The host paints without that depth buffer, so submit foreground channels last.
        return dialogues.OrderByDescending(dialogue => dialogue.Channel);
    }

    public static PixelBounds Bounds(DialogueState dialogue, DialogueWindow? window, PixelBounds viewport, float textWidth, float textHeight)
    {
        float scale = viewport.Width / 320f;
        float width = textWidth / scale + 2 * Padding;
        float height = textHeight / scale + 2 * Padding;
        float x = window?.X ?? dialogue.X;
        float y = window?.Y ?? dialogue.Y;
        if (window is not null)
        {
            // Native WINSIZE (529A20) positions the authored rectangle before MES opens it.
            // Tightening a short presentation page must not move that established origin down.
            (x, y) = Position(window);
        }
        (x, y) = Position(x, y, width, height);
        return new PixelBounds(viewport.X + (int)MathF.Round(x * scale), viewport.Y + (int)MathF.Round(y * scale), Math.Max(1, (int)MathF.Ceiling(width * scale)), Math.Max(1, (int)MathF.Ceiling(height * scale)));
    }

    private static (float X, float Y) Position(DialogueWindow window)
    {
        return Position(unchecked((short)window.X), unchecked((short)window.Y), unchecked((short)window.Width), unchecked((short)window.Height));
    }

    private static (float X, float Y) Position(float x, float y, float width, float height)
    {
        // Shared native WINSIZE/AMES screen limits (529A20/5291E0).
        if (x + width >= 304)
        {
            x = 312 - width;
        }
        if (y + height >= 224)
        {
            y = 224 - height;
        }
        x = Math.Max(8, x);
        y = Math.Max(8, y);
        return (x, y);
    }

    internal static UiRect? FieldArtworkChoicePointer(DialogueState dialogue, DialogueWindow? window, DialogueVisualPage page, int nativeRow, PixelBounds viewport)
    {
        if (!page.HasChoices || page.Lines.Any(line => line.IsChoice && line.Runs.Any(run => run.Run.IsInlineObject || !string.IsNullOrWhiteSpace(run.Run.Text))))
        {
            return null;
        }

        // An empty choice list in a panel-less field message points at labels painted on the field.
        // Use the script's window and absolute row even when a translation reflows the heading.
        (float x, float y) = window is null ? (dialogue.X, dialogue.Y) : Position(window);
        float scale = viewport.Width / 320f;
        float fieldScaleY = viewport.Height / 224f;
        // The field hand starts at the window inset (6,6) plus (4,5 + 16 * row).
        return new UiRect(viewport.X + (x + 10) * scale, viewport.Y + (y + 11 + 16 * nativeRow) * fieldScaleY, 24 * scale, 16 * scale);
    }

    public static PlayerAction? ResolveInput(DialogueState dialogue, InputFrame input, ref int selectedChoice, string enteredName)
    {
        if (!dialogue.CanConfirm)
        {
            return null;
        }
        if (dialogue.FirstChoice is int first && dialogue.LastChoice is int last)
        {
            selectedChoice = ResolveSelection(dialogue, selectedChoice);
            selectedChoice = Math.Clamp(selectedChoice + input.MenuVertical, first, last);
            if (input.Cancel && !input.Confirm && dialogue.CancelChoice is int cancelChoice)
            {
                selectedChoice = cancelChoice;
            }
        }
        if (input.Confirm)
        {
            return dialogue.IsNamePrompt ? new PlayerAction(PlayerActionKind.EnterName, Text: enteredName) : dialogue.FirstChoice.HasValue ? new PlayerAction(PlayerActionKind.Choose, selectedChoice) : new PlayerAction(PlayerActionKind.Confirm);
        }
        if (input.Cancel && !dialogue.IsNamePrompt && dialogue.FirstChoice is null)
        {
            return new PlayerAction(PlayerActionKind.Cancel);
        }
        return null;
    }

    public static void UpdateDraft(DialogueState? dialogue, ref DialogueState? presented, DialogueDraft? draft, ref int selection, ref string name, string defaultName)
    {
        if (dialogue == presented)
        {
            return;
        }
        if (dialogue is null || presented is null || !DialoguePageCache.SameOpening(presented, dialogue, valueIdentity: false))
        {
            (selection, name) = ResolveDraft(dialogue, draft, defaultName);
        }
        presented = dialogue;
    }

    public static (int Selection, string Name) ResolveDraft(DialogueState? dialogue, DialogueDraft? draft, string defaultName)
    {
        if (dialogue is not null && draft is not null && draft.Channel == dialogue.Channel && draft.MessageId == dialogue.MessageId)
        {
            return (ResolveSelection(dialogue, draft.SelectedChoice), draft.EnteredName);
        }
        return (dialogue is null ? 0 : ResolveSelection(dialogue, dialogue.InitialChoice ?? dialogue.FirstChoice ?? 0), defaultName);
    }

    public static int ResolveSelection(DialogueState dialogue, int selection)
    {
        if (dialogue.FirstChoice is not int first || dialogue.LastChoice is not int last)
        {
            return selection;
        }
        return selection >= first && selection <= last ? selection : Math.Clamp(dialogue.InitialChoice ?? first, first, last);
    }
}
