using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public static class NativePartyReorderInput
{
    public const int SlotCount = 3;

    public static void Validate(PlayerAction action)
    {
        if (action.Kind != PlayerActionKind.ReorderPartySlots || (uint)action.Value >= SlotCount || action.Quantity is not int target || (uint)target >= SlotCount || action.Text is not null || action.Frames != 1 || action.Horizontal != 0 || action.Vertical != 0 || action.CameraHorizontal != 0 || action.WorldButtons != 0 || action.WaitWhilePlayable)
        {
            throw new ArgumentException("Party reorder requires two physical combat slots and one ordinary menu action.", nameof(action));
        }
    }

    public static NativeCharacterVitals Apply(NativeCharacterVitals vitals, PlayerAction action)
    {
        Validate(action);
        byte[] party = vitals.CombatParty.ToArray();
        int target = action.Quantity!.Value;
        (party[action.Value], party[target]) = (party[target], party[action.Value]);
        // 4C0CF0 state 17 writes the combat slots and calls 495EF0 without requesting a field party refresh.
        return (vitals with { CombatParty = party }).RebuildParty();
    }
}

public sealed partial class EventEngine
{
    private bool ApplyPartyReorder(PlayerAction action)
    {
        NativePartyMenuState? menu = partyMenu;
        bool activeMenu = menu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
        if (!activeMenu && (menu is not null || !CanAcceptFieldMovement || CurrentDialogue is not null || !Scene.MenuEnabled))
        {
            return false;
        }
        if (NativeRuntimeProfile is not { IsVerified: true } || !services.CanStoreNativeEventOwners || services.CharacterVitals is not { } vitals)
        {
            throw new NotSupportedException("Party reorder requires the verified native character owner.");
        }

        NativeCharacterVitals next = NativePartyReorderInput.Apply(vitals, action);
        if (activeMenu)
        {
            PublishPartyMenuCallback(next, services.Economy!, services.ShotAvailability!, services.SalaryPresentation!.Advance(1), advanceVibration: true);
            partyMenu = menu! with { TemporaryCombatParty = next.CombatParty.ToArray(), Callbacks = checked(menu!.Callbacks + 1) };
        }
        else
        {
            services.SetCharacterVitals(next);
        }
        return true;
    }
}
