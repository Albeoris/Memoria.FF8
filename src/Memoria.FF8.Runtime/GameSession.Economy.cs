using System.Text.Json;

namespace Memoria.FF8.Runtime;

public sealed partial class GameSession
{
    public NativeEconomy? Economy => State.Economy;
    public bool CountFieldItemTransfers => State.Scene == SceneKind.Field && State.GameplayPreferences.Tuning.CountFieldItemTransfers;
    public bool CanStoreEconomy => true;

    public void InitializeNewGameEconomy(NativeEconomy economy)
    {
        if (State.Economy is not null || State.Scene != SceneKind.Field || State.FieldId != 74 || State.EventState is not null || State.SavedWorld?.Origin.Kind != NativeSavedWorldOriginKind.NativeNewGame)
        {
            throw new NotSupportedException("Economy initialization requires the untouched authentic New Game before its first engine transaction.");
        }
        SetEconomy(economy);
    }

    public void SetEconomy(NativeEconomy economy)
    {
        ArgumentNullException.ThrowIfNull(economy);
        NativeEconomy next = economy.DeepCopy();
        ValidateLiveEventMemoryOwners(State with { Economy = next }, State.EventMemory);
        if (State.CharacterVitals is not null && next.InitOutSha256 != State.CharacterVitals.InitOutSha256)
        {
            throw new InvalidDataException("Economy and character records have different executed New Game templates.");
        }
        State = State with { Economy = next };
    }

    private static void ValidateEconomyAliases(NativeEventMemory memory)
    {
        if (memory.Cells.Any(pair => pair.Key < 80 && (long)pair.Key + pair.Value.Width > 72))
        {
            throw new InvalidDataException("Canonical native gil bank words overlap a separately stored VM memory alias.");
        }
    }

    private static void ValidateEconomyCheckpoint(GameState state, JsonElement? currentVm)
    {
        if (state.Economy is not null)
        {
            state.Economy.Validate();
            ValidateEconomyAliases(state.EventMemory);
        }
        if (currentVm is not JsonElement vm)
        {
            return;
        }
        if (!vm.TryGetProperty("Economy", out JsonElement json))
        {
            throw new InvalidDataException("Saved VM lacks its current native economy shape; migrate this save explicitly.");
        }
        NativeEconomy? saved = json.ValueKind == JsonValueKind.Null ? null : json.Deserialize<NativeEconomy>(JsonOptions) ?? throw new InvalidDataException("Empty event economy.");
        saved?.Validate();
        if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(state.Economy), JsonSerializer.SerializeToElement(saved)))
        {
            throw new InvalidDataException("Root and event economy checkpoints disagree.");
        }
    }
}
