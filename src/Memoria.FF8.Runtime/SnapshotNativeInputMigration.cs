using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

internal static class SnapshotNativeInputMigration
{
    private const string InputProperty = nameof(GameState.InputConfiguration);
    private static readonly string[] OptionalSettings = [nameof(NativeInputConfiguration.BattleMessageSpeed), nameof(NativeInputConfiguration.NativeBattleSpeedByte), nameof(NativeInputConfiguration.FieldMessageSpeedByte), nameof(NativeInputConfiguration.SoundVolume)];

    internal static GameState Complete(GameState state, JsonObject saved, JsonSerializerOptions options)
    {
        if (state.InputConfiguration is null || saved[InputProperty] is not JsonObject savedRoot ||
            GameSession.ReadCurrentFieldCheckpoint(state) is not { } current ||
            !current.TryGetProperty(InputProperty, out JsonElement savedInput) || savedInput.ValueKind != JsonValueKind.Object)
        {
            return state;
        }

        JsonObject mirror = JsonObject.Create(savedInput)!;
        if (!JsonNode.DeepEquals(savedRoot[nameof(NativeInputConfiguration.InitOutSha256)], mirror[nameof(NativeInputConfiguration.InitOutSha256)]) ||
            !JsonNode.DeepEquals(savedRoot[nameof(NativeInputConfiguration.Options)], mirror[nameof(NativeInputConfiguration.Options)]) ||
            !JsonNode.DeepEquals(savedRoot[nameof(NativeInputConfiguration.ButtonMap)], mirror[nameof(NativeInputConfiguration.ButtonMap)]))
        {
            return state;
        }

        foreach (string key in OptionalSettings)
        {
            if (savedRoot.TryGetPropertyValue(key, out JsonNode? rootValue))
            {
                mirror.TryAdd(key, rootValue?.DeepClone());
            }
            else if (mirror[key] is { } mirrorValue)
            {
                savedRoot[key] = mirrorValue.DeepClone();
            }
        }
        NativeInputConfiguration root = savedRoot.Deserialize<NativeInputConfiguration>(options)!;
        JsonObject canonical = JsonObject.Create(GameSession.SerializeFieldInputConfiguration(mirror.Deserialize<NativeInputConfiguration>(options)))!;
        foreach ((string key, JsonNode? value) in mirror)
        {
            if (!canonical.ContainsKey(key) && !OptionalSettings.Contains(key))
            {
                canonical.Add(key, value?.DeepClone());
            }
        }

        if (JsonElement.DeepEquals(savedInput, JsonSerializer.SerializeToElement(canonical, options)))
        {
            return state with { InputConfiguration = root };
        }
        JsonObject field = JsonObject.Create(current)!;
        field[InputProperty] = canonical;
        JsonElement updated = JsonSerializer.SerializeToElement(field, options);
        return state.DepartingFieldState is { } departure && current.Equals(departure)
            ? state with { InputConfiguration = root, DepartingFieldState = updated }
            : state with { InputConfiguration = root, EventState = updated };
    }
}
