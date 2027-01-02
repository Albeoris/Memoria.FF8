using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed partial record BattleResult
{
    /// <summary>What the battle revealed for the Bestiary. It is applied once, with the rest of the result, when the result commits.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BestiaryBattleObservation? Bestiary { get; init; }
}
