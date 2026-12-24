using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeDevourChanceRule([property: JsonRequired] double MaximumTargetHpPercent, [property: JsonRequired] double BaseChance, [property: JsonRequired] double LowHpBonus, [property: JsonRequired] double CrisisBonus, [property: JsonRequired] double MinimumChance, [property: JsonRequired] double MaximumChance)
{
    public void Validate()
    {
        double[] percentages = [MaximumTargetHpPercent, BaseChance, CrisisBonus, MinimumChance, MaximumChance];
        if (percentages.Any(percent => !double.IsFinite(percent) || percent is < 0 or > 100) || !double.IsFinite(LowHpBonus) || LowHpBonus < 0 || MinimumChance > MaximumChance)
        {
            throw new InvalidDataException("A Devour chance rule requires finite percentages and an ordered chance range.");
        }
    }

    public bool Roll(uint targetHp, uint targetMaximum, byte crisisLevel, ushort factor, Func<byte> nextRandomByte)
    {
        double hpPercent = targetMaximum == 0 ? 100 : targetHp * 100.0 / targetMaximum;
        if (hpPercent > MaximumTargetHpPercent || factor == 0)
        {
            return false;
        }
        double depth = MaximumTargetHpPercent == 0 ? 1 : Math.Clamp(1 - hpPercent / MaximumTargetHpPercent, 0, 1);
        double chance = (BaseChance + LowHpBonus * depth + CrisisBonus * Math.Max(0, crisisLevel - 1)) * factor / 100;
        chance = Math.Clamp(chance, MinimumChance, MaximumChance);
        return chance > 0 && nextRandomByte() < (int)(chance * 256 / 100 + 0.5);
    }
}

public sealed record NativeDevourEnemyRule([property: JsonRequired] byte RewardItem, [property: JsonRequired] byte RewardQuantity, [property: JsonRequired] ushort ChanceFactor);

public sealed record NativeDevourRules([property: JsonRequired] NativeDevourChanceRule? Chance, [property: JsonRequired] ImmutableSortedDictionary<int, NativeDevourEnemyRule> Enemies, [property: JsonRequired] ImmutableSortedDictionary<int, byte> BlueMagicLearningCosts, [property: JsonRequired] LocalizedResultTemplate? InsufficientLearningStock)
{
    // Schema 1 assigned the command pair implicitly. Keep this default for saved battle definitions.
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public NativeLimitMenu? LimitMenu { get; init; } = new(3, [new(7), new(15, "learned")]);
    public NativeLimitLevels? Levels { get; init; }
    public string? DisabledLearningText { get; init; }
    public NativeDevourTeaching? Teaching { get; init; }

    public void Validate()
    {
        LimitMenu?.Validate();
        Levels?.Validate();
        Teaching?.Validate();
        Chance?.Validate();
        if (Enemies is null || Enemies.Any(row => row.Key is < 0 or > 239 || row.Value is null || row.Value.ChanceFactor == ushort.MaxValue || row.Value.RewardItem != 0 && row.Value.RewardQuantity == 0) ||
            BlueMagicLearningCosts is null || BlueMagicLearningCosts.Any(row => row.Key is < 1 or > 255 || row.Value == 0 && string.IsNullOrWhiteSpace(DisabledLearningText)))
        {
            throw new InvalidDataException("Devour requires native enemy model IDs, bounded rewards, and nonzero Blue Magic learning quantities.");
        }
        InsufficientLearningStock?.Validate("n", "have", "item");
    }
}

public sealed record NativeDevourTeaching([property: JsonRequired] byte ActorModel, [property: JsonRequired] ImmutableSortedDictionary<int, byte> Spells, string? Message, ImmutableArray<byte> ScanLabel)
{
    internal void Validate()
    {
        if (ActorModel > 10 || Spells is null || Spells.Count == 0 || Spells.Any(row => row.Key is < 0 or > 239 || row.Value >= 16) ||
            Message is { Length: > 512 } || ScanLabel.IsDefault || ScanLabel.Length > 21 || !ScanLabel.IsEmpty && (ScanLabel[^1] != 0 || ScanLabel.AsSpan()[..^1].Contains((byte)0)))
        {
            throw new InvalidDataException("A Devour teaching rule requires an actor, enemy models, Blue Magic spell IDs and a bounded Scan label.");
        }
    }
}
