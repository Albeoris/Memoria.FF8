using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

internal static class SnapshotFieldBarsMigration
{
    internal static GameState Complete(GameState state, bool savedFieldBars, JsonSerializerOptions options)
    {
        const string property = nameof(GameState.FieldBars);
        NativeFieldBarsState? bars = state.FieldBars;
        if (!savedFieldBars && GameSession.ReadCurrentFieldCheckpoint(state) is { } current && current.TryGetProperty(property, out JsonElement retained))
        {
            bars = retained.ValueKind == JsonValueKind.Null ? null : retained.Deserialize<NativeFieldBarsState>(options);
        }

        JsonElement? FillMissing(JsonElement? checkpoint)
        {
            if (checkpoint is not { ValueKind: JsonValueKind.Object } vm || vm.TryGetProperty(property, out _))
            {
                return checkpoint;
            }

            // With neither owner recorded, root completion supplies the cold hidden bars.
            JsonObject updated = JsonObject.Create(vm)!;
            updated.Add(property, JsonSerializer.SerializeToNode(bars, options));
            return JsonSerializer.SerializeToElement(updated, options);
        }

        return state with { FieldBars = bars, EventState = FillMissing(state.EventState), DepartingFieldState = FillMissing(state.DepartingFieldState) };
    }
}
