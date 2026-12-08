using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record BattleEnemyVariantWeights(int First, int Second, int Third, int Fourth)
{
    public void Validate()
    {
        if (First is < 0 or > 65535 || Second is < 0 or > 65535 || Third is < 0 or > 65535 || Fourth is < 0 or > 65535 ||
            First + Second + Third + Fourth == 0)
        {
            throw new InvalidDataException("Enemy variant rewards require four nonnegative weights with a positive total.");
        }
    }

    public sbyte Select(byte sample)
    {
        int value = sample * (First + Second + Third + Fourth) / 256;
        if (value < First)
        {
            return 0;
        }
        if (value < First + Second)
        {
            return 1;
        }
        return value < First + Second + Third ? (sbyte)2 : (sbyte)3;
    }
}

public sealed record BattleEnemyVariantRewards(ushort ExperiencePercent, ushort AbilityPointsPercent, ushort DropRatePercent, ushort MugRatePercent, BattleEnemyVariantWeights? DropWeights, BattleEnemyVariantWeights? MugWeights)
{
    public void Validate()
    {
        DropWeights?.Validate();
        MugWeights?.Validate();
    }

    public BattleEnemyRewardDefinition Apply(BattleEnemyRewardDefinition rewards)
    {
        return rewards with
        {
            KillExperience = Experience(rewards.KillExperience),
            SharedExperience = Experience(rewards.SharedExperience),
            DropRate = (byte)Scale(rewards.DropRate, DropRatePercent, byte.MaxValue)
        };
    }

    public ushort Experience(ushort value) => (ushort)Scale(value, ExperiencePercent, ushort.MaxValue);

    public int AbilityPoints(int value) => Scale(value, AbilityPointsPercent, byte.MaxValue);

    public NativeBattleMugDefinition Apply(NativeBattleMugDefinition mug)
    {
        return mug with { Rate = (byte)Scale(mug.Rate, MugRatePercent, byte.MaxValue) };
    }

    private static int Scale(int value, ushort percentage, int maximum) => (int)Math.Min((long)value * percentage / 100, maximum);
}

public sealed record BattleEnemyVariantRules(double BaseChance, double ChancePerLuck, double MaximumChance, ImmutableSortedSet<int> EligibleModels, ImmutableSortedSet<int> ExcludedFormations, BattleEnemyVariantRewards Rewards, bool ForceEligible)
{
    public void Validate()
    {
        if (!IsPercentage(BaseChance) || !IsPercentage(ChancePerLuck) || !IsPercentage(MaximumChance) ||
            EligibleModels is null || EligibleModels.Count == 0 || EligibleModels.Any(id => id is < 0 or > 239) ||
            ExcludedFormations is null || ExcludedFormations.Any(id => id is < 0 or >= 1024) || Rewards is null)
        {
            throw new InvalidDataException("Enemy variants require bounded probabilities, model IDs, formation IDs and reward rules.");
        }
        Rewards.Validate();
    }

    public double Chance(double averagePartyLuck) => Math.Clamp(BaseChance + ChancePerLuck * averagePartyLuck, 0, MaximumChance);

    private static bool IsPercentage(double value) => double.IsFinite(value) && value is >= 0 and <= 100;
}
