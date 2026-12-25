using Memoria.FF8.Runtime;
using Memoria.FF8.Platform;
using System.Text.Json;

namespace Memoria.FF8.Events;

public sealed partial class EventEngine
{
    public event Action? OperationCompleted;
    public void Restore(JsonElement snapshot)
    {
        RestoreCore(snapshot);
    }

    public void Restore(JsonElement snapshot, PreparedFieldRestore? prepared)
    {
        RestoreCore(snapshot, prepared: prepared);
    }

    /// <summary>Restores a dormant field allocation while the current service retains all shared process owners.</summary>
    public void RestoreFieldState(JsonElement snapshot)
    {
        RestoreCore(snapshot, restoreSharedState: false);
    }

    public void RestoreFieldState(JsonElement snapshot, PreparedFieldRestore? prepared)
    {
        RestoreCore(snapshot, restoreSharedState: false, prepared);
    }

    public void LoadField(int fieldId, byte[] jsm, IReadOnlyList<string> fieldMessages, FieldTransition? arrival = null, int? previousFieldId = null, NativeFieldRuntimeProfile? nativeRuntimeProfile = null, JsonElement? worldEntityAllocationContext = null, ushort? inheritedPlaceId = null, bool restoringCheckpoint = false, byte? fieldLoadReason = null, FieldScriptBindingTable? scriptBindings = null, IReadOnlyList<FieldScriptActorBinding>? scriptActors = null)
    {
        LoadField(fieldId, jsm, fieldMessages, arrival, previousFieldId, nativeRuntimeProfile, worldEntityAllocationContext, inheritedPlaceId, restoringCheckpoint, fieldLoadReason, preparedRestore: null, scriptBindings: scriptBindings, scriptActors: scriptActors);
    }

    public void LoadField(int fieldId, byte[] jsm, IReadOnlyList<string> fieldMessages, FieldTransition? arrival, int? previousFieldId, NativeFieldRuntimeProfile? nativeRuntimeProfile, JsonElement? worldEntityAllocationContext, ushort? inheritedPlaceId, bool restoringCheckpoint, byte? fieldLoadReason, PreparedFieldRestore? preparedRestore, FieldScriptBindingTable? scriptBindings = null, IReadOnlyList<FieldScriptActorBinding>? scriptActors = null)
    {
        if (preparedRestore is not null && (!restoringCheckpoint || worldEntityAllocationContext is not JsonElement source || !preparedRestore.Matches(source)))
        {
            throw new InvalidOperationException("The prepared field checkpoint does not match the allocation source.");
        }
        LoadFieldCore(fieldId, jsm, fieldMessages, arrival, previousFieldId, nativeRuntimeProfile, worldEntityAllocationContext, inheritedPlaceId, restoringCheckpoint, fieldLoadReason, preparedRestore, scriptBindings, scriptActors);
        if (!restoringCheckpoint)
        {
            OperationCompleted?.Invoke();
        }
    }

    public void Step()
    {
        StepCore();
        OperationCompleted?.Invoke();
    }

    public void Update(TimeSpan elapsed)
    {
        UpdateCore(elapsed);
        OperationCompleted?.Invoke();
    }

    public void ConfirmDialogue(int? choice = null, string? name = null)
    {
        ConfirmDialogueCore(choice, name);
        OperationCompleted?.Invoke();
    }

    public PlayerActionResult Apply(PlayerAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (NativeFieldMenuSeals.Blocks(action.Kind, services.InputConfiguration))
        {
            return new PlayerActionResult(false, NextTrigger, 0, NativeFieldMenuSeals.BlockedMessage);
        }
        if (HasAbilityShop || action.Kind is PlayerActionKind.OpenCallShop or PlayerActionKind.OpenJunkShop or PlayerActionKind.CloseAbilityShop)
        {
            bool accepted = ApplyAbilityShop(action, worldMenuAvailable: false);
            return new PlayerActionResult(accepted, NextTrigger, 0, accepted ? null : "The current menu cannot perform this shop action.");
        }
        if (action.Kind == PlayerActionKind.ReadMagazinePage && (action.Value is < 1 or > 198 || action.Quantity is null or < 0 or >= 69 || action.Frames != 1 || action.Horizontal != 0 || action.Vertical != 0 || action.Text is not null))
        {
            throw new ArgumentException("Magazine input requires an owned item and an original absolute page0..68.", nameof(action));
        }
        if (action.Kind == PlayerActionKind.RefineItems)
        {
            NativeRefinementInput.Validate(action);
        }
        if (action.Kind == PlayerActionKind.UseFieldItem && (action.Value is <= 0 or > 255 || action.Quantity is null or < 0 or >= NativeCharacterVitals.ExtendedRecordCount and < 16 or > 31 || action.Text is not null && (!int.TryParse(action.Text, out int forgotten) || forgotten is < 0 or > 127) || action.Frames != 1 || action.Horizontal != 0 || action.Vertical != 0))
        {
            throw new ArgumentException("Field item use requires an item BYTE and a character0..10 or GF16..31 target.", nameof(action));
        }
        if (action.Kind == PlayerActionKind.SwitchPartyMembers)
        {
            NativePartySwitchInput.Validate(action);
        }
        if (action.Kind == PlayerActionKind.ReorderPartySlots)
        {
            NativePartyReorderInput.Validate(action);
        }
        if (NativeJunctionMenuInput.IsMenuAction(action.Kind))
        {
            NativeJunctionMenuInput.Validate(action, services.CharacterVitals?.GuardianForces.Length ?? 16);
        }
        if (action.CameraHorizontal != 0 || action.HasOrbitInput || action.CameraSettings is not null)
        {
            throw new NotSupportedException("Manual camera input belongs to the ordinary world motor; field cameras require their executed script contract.");
        }
        if (action.Kind is PlayerActionKind.BuyShopItem or PlayerActionKind.SellShopItem && (action.Value is < 0 or > byte.MaxValue || action.Quantity is null or < 1 or > byte.MaxValue))
        {
            throw new ArgumentException("Shop transaction requires a BYTE item and an explicit positive BYTE quantity.", nameof(action));
        }
        if (action.Kind == PlayerActionKind.SelectPartySlot && (uint)action.Value >= 3 || action.Kind == PlayerActionKind.SelectPartyMember && (uint)action.Value >= 8 && action.Value != 255)
        {
            throw new ArgumentException("Party menu input requires an explicit slot0..2 or native member0..7/emptyFF.", nameof(action));
        }
        if (action.Kind == PlayerActionKind.SelectWeaponShopCharacter && (uint)action.Value >= 6 || action.Kind == PlayerActionKind.RemodelWeapon && (uint)action.Value >= 28)
        {
            throw new ArgumentException("Weapon shop input requires a physical character0..5 or ordinary recipe0..27.", nameof(action));
        }
        PlayerActionResult result = ApplyCore(action);
        OperationCompleted?.Invoke();
        return result;
    }
}
