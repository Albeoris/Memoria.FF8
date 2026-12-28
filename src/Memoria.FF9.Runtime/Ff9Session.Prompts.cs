namespace Memoria.FF9.Runtime;

public enum InteractionPrompt
{
    Question,
    Exclamation,
    Cards,
    Beach,
    BeachAction,
    Here
}

public sealed partial class Ff9Session
{
    private const int HereDuration = 60;

    public bool ActiveTimeEventVisible => State.ActiveTimeEventIcon > 0 && (State.UserControl || (State.ActiveTimeEventIcon & 4) != 0);

    private void SetHereIcon(int mode)
    {
        if (mode == 0)
        {
            State.HereIcon = 0;
        }
        else if (State.UserControl || mode > 2)
        {
            State.HereIcon = HereDuration;
        }
    }

    private void UpdatePromptTimers()
    {
        // A script polls its icon on each active tick. Code zero is a question mark.
        State.Bubble = null;
        if (State.UserControl && (input.Buttons & ~State.LastButtons & SelectButton) != 0)
        {
            SetHereIcon(2);
        }
        if (State.HereIcon > 0)
        {
            State.HereIcon--;
        }
    }

    public InteractionPrompt? CurrentPrompt()
    {
        if (State.Bubble is int code)
        {
            return code switch
            {
                0 => InteractionPrompt.Question,
                2 => InteractionPrompt.Cards,
                3 => InteractionPrompt.Beach,
                4 => InteractionPrompt.BeachAction,
                _ => InteractionPrompt.Exclamation
            };
        }
        if (!State.UserControl || DialogBlocksInput || !State.Actors.TryGetValue(Machine.ControlId, out FieldActor? player))
        {
            return null;
        }
        if (World != null)
        {
            return WorldPosition is { EventTag: > 0 } ? InteractionPrompt.Exclamation : null;
        }
        if (FindContact(player, player.Position, 3, out int id) is { } actor && Machine.Find(id) is { Level: > 1 } target)
        {
            if (Math.Abs(TalkAngle(player, actor)) < 1024)
            {
                return target.HasTag(8) ? InteractionPrompt.Cards : InteractionPrompt.Exclamation;
            }
        }
        if (TalkRegion(player) is { Level: > 1 } region && region.HasTag(8))
        {
            return InteractionPrompt.Cards;
        }
        return State.HereIcon is > 0 and < HereDuration - 2 ? InteractionPrompt.Here : null;
    }
}
