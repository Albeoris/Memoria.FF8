namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private static bool IsJunctionMutation(MenuAction action) => action.Kind is "junction-edit" or "junction-gf" or "junction-gf-reassign" or "junction-magic" or "junction-magic-reassign" or "junction-command" or "junction-ability" or "junction-auto" or "junction-off" or "junction-magic-off-all";

    private bool ApplyLiveMenuAction(MenuAction action, string? expectedJunctionFingerprint = null)
    {
        actionRejected = false;
        _liveAction!(action);
        _liveData = null;
        if (actionRejected || expectedJunctionFingerprint is not null && Data.JunctionPlanner?.SourceFingerprint != expectedJunctionFingerprint)
        {
            SetActionSound(MenuSound.Error);
            return false;
        }
        if (IsJunctionMutation(action))
        {
            actionSound ??= MenuSound.Junction;
        }
        if (action.Kind is "native-refine" or "card-mod")
        {
            actionSound ??= MenuSound.RefinementComplete;
        }
        if (action.Kind == "weapon-remodel")
        {
            actionSound ??= MenuSound.WeaponRemodelComplete;
        }
        return true;
    }
}
