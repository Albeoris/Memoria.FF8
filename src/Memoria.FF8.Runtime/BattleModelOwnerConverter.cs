using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Retains the concrete model identity for presentation records spanning multiple callbacks.</summary>
public sealed class BattleModelOwnerConverter : JsonConverter<BattleModelOwner>
{
    private sealed record SavedOwner([property: JsonRequired] BattleSide Side, BattleForeignPresentationKey? Presentation,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ActorId = null);

    public bool RebindMissingIdentity { get; init; }

    public override BattleModelOwner? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        SavedOwner saved = JsonSerializer.Deserialize<SavedOwner>(ref reader, options) ?? throw new JsonException("Missing model owner.");
        return (saved.Side, saved.Presentation, saved.ActorId) switch
        {
            (BattleSide.Allies, { } key, null) => new BattleForeignPartyModel(key),
            (BattleSide.Enemies, { } key, null) => new BattleForeignEnemyModel(key),
            (BattleSide.Allies, null, string id) when !string.IsNullOrWhiteSpace(id) => new BattlePartyActorModel(new(id)),
            (BattleSide.Enemies, null, string id) when !string.IsNullOrWhiteSpace(id) => new BattleEnemyActorModel(new(id)),
            // A mixed cast can rebind earlier, side-only records by its saved participant slots.
            (BattleSide.Allies or BattleSide.Enemies, null, null) when RebindMissingIdentity => null,
            _ => throw new JsonException("Invalid or ambiguous battle model identity.")
        };
    }

    public override void Write(Utf8JsonWriter writer, BattleModelOwner value, JsonSerializerOptions options)
    {
        SavedOwner saved = value switch
        {
            BattlePartyActorModel party => new(value.Side, null, party.Actor.ActorId),
            BattleEnemyActorModel enemy => new(value.Side, null, enemy.Actor.ActorId),
            BattleForeignPartyModel party => new(value.Side, party.Presentation),
            BattleForeignEnemyModel enemy => new(value.Side, enemy.Presentation),
            _ => throw new JsonException("Unknown battle model owner.")
        };
        JsonSerializer.Serialize(writer, saved, options);
    }
}
