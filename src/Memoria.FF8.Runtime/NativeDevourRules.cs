using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeDevourChanceRule([property: JsonRequired] double MaximumTargetHpPercent, [property: JsonRequired] double BaseChance, [property: JsonRequired] double LowHpBonus, [property: JsonRequired] double CrisisBonus, [property: JsonRequired] double MinimumChance, [property: JsonRequired] double MaximumChance)
{
    public void Validate()
    {
        double[] percentages = [MaximumTargetHpPercent, BaseChance, LowHpBonus, CrisisBonus, MinimumChance, MaximumChance];
        if (percentages.Any(percent => !double.IsFinite(percent) || percent is < 0 or > 100) || MinimumChance > MaximumChance)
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
    public void Validate()
    {
        Chance?.Validate();
        if (Enemies is null || Enemies.Any(row => row.Key is < 0 or > 239 || row.Value is null || row.Value.ChanceFactor == ushort.MaxValue || row.Value.RewardItem != 0 && row.Value.RewardQuantity == 0) ||
            BlueMagicLearningCosts is null || BlueMagicLearningCosts.Any(row => row.Key is < 1 or > 255 || row.Value == 0))
        {
            throw new InvalidDataException("Devour requires native enemy model IDs, bounded rewards, and nonzero Blue Magic learning quantities.");
        }
        InsufficientLearningStock?.Validate("n", "have", "item");
    }
}
