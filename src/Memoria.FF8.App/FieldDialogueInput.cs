using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class FieldDialogueInput
{
    private ushort consumedButtons;

    public (PlayerAction? Action, ushort HeldButtons, bool Handled) Route(DialogueState? focused, bool hasAutomaticDialogue, InputFrame input, ushort heldButtons, Func<bool, bool> advancePages, ref int selectedChoice, string enteredName)
    {
        bool hasFocusedDialogue = focused is { CanConfirm: true, IsNamePrompt: false };
        PlayerAction? action = hasFocusedDialogue ? DialoguePresentation.ResolveInput(focused!, input, ref selectedChoice, enteredName) : null;
        bool includeChoices = action is not null;
        if (action is null && hasAutomaticDialogue)
        {
            if (input.Confirm)
            {
                action = new PlayerAction(PlayerActionKind.Confirm);
            }
            else if (input.CardChallenge)
            {
                action = new PlayerAction(PlayerActionKind.CardChallenge);
            }
        }

        consumedButtons &= heldButtons;
        if (action is null)
        {
            return (null, (ushort)(heldButtons & ~consumedButtons), hasFocusedDialogue);
        }
        if (advancePages(includeChoices))
        {
            // The field sampler derives edges from held state. Keep a consumed press
            // out of that sampler until release so a later callback cannot see a new edge.
            consumedButtons |= (ushort)(heldButtons & (input.Cancel ? 0xD0 : 0xC0));
            action = null;
        }
        else if (action.Kind is PlayerActionKind.Confirm or PlayerActionKind.Cancel or PlayerActionKind.CardChallenge)
        {
            action = action with { DialogueTextPresented = true };
        }
        return (action, (ushort)(heldButtons & ~consumedButtons), true);
    }
}
