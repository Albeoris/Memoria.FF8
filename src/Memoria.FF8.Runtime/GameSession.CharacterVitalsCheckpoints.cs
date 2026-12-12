using System.Text.Json;

namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    private static (JsonElement? EventState, JsonElement? DepartingFieldState) UpdateCharacterVitalsCheckpoints(GameState state, NativeCharacterVitals vitals)
    {
        JsonElement? replacement = null;
        JsonElement? Update(JsonElement? checkpoint)
        {
            if (checkpoint is not { ValueKind: JsonValueKind.Object } element || !element.TryGetProperty(nameof(GameState.CharacterVitals), out JsonElement previous))
            {
                return checkpoint;
            }
            replacement ??= JsonSerializer.SerializeToElement(vitals);
            if (JsonElement.DeepEquals(previous, replacement.Value))
            {
                return checkpoint;
            }
            Dictionary<string, JsonElement> properties = new(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            {
                properties.Add(property.Name, property.NameEquals(nameof(GameState.CharacterVitals)) ? replacement.Value : property.Value);
            }
            return JsonSerializer.SerializeToElement(properties);
        }
        return (Update(state.EventState), Update(state.DepartingFieldState));
    }
}
