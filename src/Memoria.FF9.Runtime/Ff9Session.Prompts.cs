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

    private void UpdateChocoboHuntHud()
    {
        // NG-204. The treasure hunt HUD changes after the field scripts have run.
        if (State.Map is 2950 or 2951 or 2952)
        {
            if (Progress.TimerRunning && Progress.TimerTicks > 0)
            {
                State.ChocoboHuntHud = true;
            }
            else if (Progress.TimerVisible)
            {
                State.ChocoboHuntHud = false;
            }
        }
    }

    private void SetHereIcon(int mode)
    {
        if (mode <= 0 || State.ChocoboHuntHud == true)
        {
            State.HereIcon = 0;
            return;
        }
        if (mode <= 2)
        {
            if (!State.UserControl || Configuration.Settings.HideHereIcon)
            {
                return;
            }
            if (mode == 1 && State.HereIconAnimations == 0 && State.HereIconMessages < 3)
            {
                return;
            }
        }
        State.HereIcon = HereDuration;
    }

    private void UpdateHereIcon()
    {
        if (State.UserControl && (input.Buttons & ~State.LastButtons & SelectButton) != 0)
        {
            // Select is an explicit request, independent of automatic field markers.
            State.HereIcon = HereDuration;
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
        if (DialogBlocksInput || !State.Actors.TryGetValue(Machine.ControlId, out FieldActor? player))
        {
            return null;
        }
        InteractionPrompt? marker = World == null && State.HereIcon is > 0 and < HereDuration - 2 ? InteractionPrompt.Here : null;
        if (!State.UserControl)
        {
            return marker;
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
        return marker;
    }
}
