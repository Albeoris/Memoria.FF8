using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public void RestoreLegacyLimitProgress(Func<NativeLimitProgress> initialize)
    {
        GameState prior = State;
        if (!prior.RequiresLegacyLimitInitialization)
        {
            return;
        }
        JsonObject saved = new()
        {
            [nameof(GameState.Scene)] = prior.Scene.ToString(),
            [nameof(GameState.LimitProgress)] = prior.LegacyLimitSource is { } limits ? JsonObject.Create(limits) : null,
            [nameof(GameState.EventState)] = prior.EventState is { } field ? JsonObject.Create(field) : null,
            [nameof(GameState.DepartingFieldState)] = prior.DepartingFieldState is { } departure ? JsonObject.Create(departure) : null,
            [nameof(GameState.RequiresLegacyLimitInitialization)] = true
        };
        if (prior.CharacterVitals is { } vitals)
        {
            saved[nameof(GameState.CharacterVitals)] = new JsonObject { [nameof(vitals.InitOutSha256)] = vitals.InitOutSha256 };
        }
        if (SnapshotLimitProgressMigration.Apply(saved, CompactJsonOptions, prior.SnapshotSchemaVersion, initialize))
        {
            throw new InvalidDataException("The selected game resources did not supply the missing Limit progress definitions.");
        }
        Change(prior with { LimitProgress = saved[nameof(GameState.LimitProgress)]?.Deserialize<NativeLimitProgress>(CompactJsonOptions), EventState = saved[nameof(GameState.EventState)]?.Deserialize<JsonElement>(), DepartingFieldState = saved[nameof(GameState.DepartingFieldState)]?.Deserialize<JsonElement>(), RequiresLegacyLimitInitialization = false, LegacyLimitSource = null }, advancePlaytime: false);
    }
}
