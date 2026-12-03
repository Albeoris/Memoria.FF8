using System.Text.Json;

namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public NativeFieldBarsState? FieldBars => State.FieldBars;
    public bool CanStoreFieldBars => true;
    public bool CanStoreNativeFieldBarAliasOwners => true;

    public void SetNativeFieldBarAliasOwners(NativeFieldBarsState bars, NativeVibrationProcessState vibration)
    {
        ArgumentNullException.ThrowIfNull(bars);
        ArgumentNullException.ThrowIfNull(vibration);
        bars.Validate();
        vibration.Validate();
        State = State with { FieldBars = bars, VibrationProcess = vibration };
    }

    public void SetFieldBars(NativeFieldBarsState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        State = State with { FieldBars = state };
    }

    internal static JsonElement? ReadCurrentFieldCheckpoint(GameState state)
    {
        JsonElement? current = state.Scene == SceneKind.WorldMap ? state.DepartingFieldState ?? state.EventState : state.EventState;
        if (current is null && state.Scene == SceneKind.Field && state.DepartingFieldState is JsonElement pendingField && pendingField.TryGetProperty("TransitionRequested", out JsonElement requested) && requested.ValueKind == JsonValueKind.True && pendingField.TryGetProperty("Scene", out JsonElement pendingScene) && pendingScene.TryGetProperty("WorldTransitionRequest", out JsonElement worldRequest) && worldRequest.ValueKind == JsonValueKind.Null)
        {
            // A pending ordinary field reload owns current global state even when the field IDs agree.
            return pendingField;
        }
        return current;
    }

    private static void ValidateFieldBarsCheckpoint(GameState state, JsonElement? currentVm)
    {
        state.FieldBars?.Validate();
        if (currentVm is not JsonElement vm)
        {
            return;
        }
        if (!vm.TryGetProperty("FieldBars", out JsonElement value))
        {
            throw new InvalidDataException("Saved VM lacks its explicit global field bar owner; migrate this save explicitly.");
        }
        NativeFieldBarsState? captured = value.ValueKind == JsonValueKind.Null ? null : value.Deserialize<NativeFieldBarsState>(JsonOptions);
        captured?.Validate();
        if (captured != state.FieldBars)
        {
            throw new InvalidDataException("Root and VM global field bar owners disagree.");
        }
    }
}
