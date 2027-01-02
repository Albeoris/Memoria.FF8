using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal static class Ff7CondorHud
{
    internal static string Name(int type) => type switch
    {
        1 => "Fighter",
        2 => "Attacker",
        3 => "Defender",
        4 => "Shooter",
        5 => "Stoner",
        6 => "Tristoner",
        7 => "Catapult",
        8 => "Fire Catapult",
        11 => "Mine",
        12 => "Repairer",
        13 => "Worker",
        16 => "Commander",
        17 => "Wyvern",
        18 => "Beast",
        19 => "Barbarian",
        _ => throw new InvalidDataException($"Unknown Condor unit type {type}.")
    };

    internal static string Role(int type) => type switch
    {
        1 => "All-round infantry",
        2 => "Strong against Beasts",
        3 => "Strong against Barbarians",
        4 => "Strong against Wyverns",
        5 => "Rolls a boulder downhill",
        6 => "Rolls three boulders downhill",
        7 => "Launches stones at a distance",
        8 => "Launches fire at a distance",
        12 => "Repairs damaged allies",
        13 => "Plants mines",
        _ => throw new InvalidDataException($"Unknown Condor recruit type {type}.")
    };

    internal static Ff7CondorUnitState? Unit(Ff7CondorFrame frame, int slot)
    {
        if (slot < 0)
        {
            return null;
        }
        IReadOnlyList<Ff7CondorUnitState> units = slot < 20 ? frame.Allies : frame.Enemies;
        return units.FirstOrDefault(unit => unit.Slot == slot);
    }

    internal static string Action(Ff7CondorFrame frame)
    {
        if (frame.HoverCount > 1)
        {
            return "Select unit";
        }
        if (frame.Menu == Ff7CondorMenu.Target)
        {
            if (!frame.CanTarget)
            {
                return "Invalid target";
            }
            if (frame.HoverSlot == frame.SelectedSlot)
            {
                return "Stop";
            }
            return frame.HoverSlot switch
            {
                >= 20 => "Attack",
                >= 0 when Unit(frame, frame.SelectedSlot)?.Type == 12 => "Repair",
                _ => "Move"
            };
        }
        if (frame.HoverSlot >= 0)
        {
            if (frame.Phase == Ff7CondorPhase.Deployment)
            {
                return "Deployed";
            }
            return frame.HoverSlot < 20 ? "Orders" : "Enemy";
        }
        if (frame.Allies.Count >= 20)
        {
            return "Unit limit";
        }
        return frame.CanPlace ? "Recruit" : frame.CursorY >= frame.DeploymentLine ? "Beyond front line" : "Can't deploy here";
    }

    internal static string Hint(Ff7CondorFrame frame, KeyboardInput input)
    {
        string confirm = input.BindingHint(ControlAction.Confirm);
        string cancel = input.BindingHint(ControlAction.Cancel);
        string pause = input.BindingHint(ControlAction.Pause);
        string map = input.BindingHint(ControlAction.Select);
        string horizontal = $"{input.BindingHint(ControlAction.MoveLeft)}/{input.BindingHint(ControlAction.MoveRight)}";
        string vertical = $"{input.BindingHint(ControlAction.MoveUp)}/{input.BindingHint(ControlAction.MoveDown)}";
        switch (frame.Phase)
        {
            case Ff7CondorPhase.Introduction:
                return "Defend the shed at the top of the hill";
            case Ff7CondorPhase.StartConfirmation:
                return $"{vertical} Choose     {confirm} Confirm     {cancel} Back";
            case Ff7CondorPhase.Starting:
            case Ff7CondorPhase.CombatIntroduction:
                return "Enemy forces are approaching";
            case Ff7CondorPhase.Victory:
            case Ff7CondorPhase.Returning:
            case Ff7CondorPhase.Completed:
                return "Returning to the shed";
            case Ff7CondorPhase.Overrun:
                return frame.CanAcknowledge ? $"{confirm} Continue" : "Fort Condor is under attack";
        }
        switch (frame.Menu)
        {
            case Ff7CondorMenu.Pause:
                return $"Paused     Pan with directions     {pause} Resume";
            case Ff7CondorMenu.Overview:
                return $"{map} Return to the battlefield";
            case Ff7CondorMenu.Recruit:
                return frame.Choices[frame.MenuSelection].Available ? $"{horizontal} Unit     {confirm} Hire     {cancel} Back" : $"{horizontal} Unit     {cancel} Back";
            case Ff7CondorMenu.SelectUnit:
                return frame.Choices[frame.MenuSelection].Available ? $"{horizontal} Unit     {confirm} Select     {cancel} Back" : $"{horizontal} Unit     {cancel} Back";
            case Ff7CondorMenu.Commands:
                return frame.Choices[frame.MenuSelection].Available ? $"{vertical} Order     {confirm} Confirm     {cancel} Back" : $"{vertical} Order     {cancel} Back";
            case Ff7CondorMenu.Rotate:
                return frame.Buying ? $"{horizontal} Aim     {confirm} Set     {cancel} Cancel and refund" : $"{horizontal} Aim     {confirm} Set     {cancel} Back";
            case Ff7CondorMenu.Target:
                string target = frame.CanTarget ? $"{confirm} {Action(frame)}" : Action(frame);
                return $"Choose a destination or unit     {target}     {cancel} Back";
        }
        string action = Action(frame);
        if (frame.CanPlace || frame.HoverCount > 1 || frame.Phase == Ff7CondorPhase.Combat && frame.HoverSlot is >= 0 and < 20)
        {
            action = $"{confirm} {action}";
        }
        if (frame.Phase == Ff7CondorPhase.Deployment)
        {
            return $"{action}     {cancel} Start battle     Hold {input.BindingHint(ControlAction.Card)} Fast cursor";
        }
        return $"{action}     {map} Map     {pause} Pause     {input.BindingHint(ControlAction.CameraLeft)}/{input.BindingHint(ControlAction.CameraRight)} Speed {frame.Speed}";
    }
}
