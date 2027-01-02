using System.Text.Json.Serialization;

namespace Memoria.FF7.Resources;

public sealed partial record Ff7BattleSummonModelDraw
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HideEyeGroups { get; init; }
}
