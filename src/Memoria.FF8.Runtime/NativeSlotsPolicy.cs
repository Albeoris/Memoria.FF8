using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeSlotsBucketThresholds([property: JsonRequired] int First, [property: JsonRequired] int Second, [property: JsonRequired] int Third, [property: JsonRequired] int Fourth)
{
    internal static NativeSlotsBucketThresholds Original { get; } = new(39, 159, 209, 249);

    public void Validate()
    {
        if (First < 0 || First > Second || Second > Third || Third > Fourth || Fourth > 256)
        {
            throw new InvalidDataException("Slots requires four ordered bucket thresholds from 0 to 256.");
        }
    }

    internal int Select(byte roll)
    {
        return roll < First ? 0 : roll < Second ? 1 : roll < Third ? 2 : roll < Fourth ? 3 : 4;
    }
}

public sealed record NativeSlotsWeaponBuckets([property: JsonRequired] int WeaponId, [property: JsonRequired] NativeSlotsBucketThresholds Thresholds);
public sealed record NativeSlotsLevelOverride([property: JsonRequired] int WeaponId, [property: JsonRequired] int BelowLevel, [property: JsonRequired] int LevelIndex);

public sealed record NativeSlotsPolicy
{
    public NativeSlotsBucketThresholds? DefaultThresholds { get; init; }
    public ImmutableArray<NativeSlotsWeaponBuckets> WeaponBuckets { get; init; } = [];
    public ImmutableArray<NativeSlotsLevelOverride> LevelOverrides { get; init; } = [];

    public void Validate()
    {
        DefaultThresholds?.Validate();
        if (WeaponBuckets.IsDefault || LevelOverrides.IsDefault || DefaultThresholds is null && WeaponBuckets.IsEmpty && LevelOverrides.IsEmpty ||
            WeaponBuckets.Any(rule => rule is null || rule.WeaponId is < 0 or > byte.MaxValue || rule.Thresholds is null) ||
            LevelOverrides.Any(rule => rule is null || rule.WeaponId is < 0 or > byte.MaxValue || rule.BelowLevel is < 2 or > 100 || rule.LevelIndex is < 0 or > 10) ||
            WeaponBuckets.Select(rule => rule.WeaponId).Distinct().Count() != WeaponBuckets.Length ||
            LevelOverrides.Select(rule => rule.WeaponId).Distinct().Count() != LevelOverrides.Length)
        {
            throw new InvalidDataException("Slots requires owned and distinct bucket or level-index rules.");
        }
        foreach (NativeSlotsWeaponBuckets weapon in WeaponBuckets)
        {
            weapon.Thresholds.Validate();
        }
    }

    public bool Equals(NativeSlotsPolicy? other)
    {
        return other is not null && DefaultThresholds == other.DefaultThresholds &&
            WeaponBuckets.SequenceEqual(other.WeaponBuckets) && LevelOverrides.SequenceEqual(other.LevelOverrides);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(DefaultThresholds);
        foreach (NativeSlotsWeaponBuckets weapon in WeaponBuckets)
        {
            hash.Add(weapon);
        }
        foreach (NativeSlotsLevelOverride level in LevelOverrides)
        {
            hash.Add(level);
        }
        return hash.ToHashCode();
    }

    internal NativeSlotsBucketThresholds Thresholds(int? weapon)
    {
        return WeaponBuckets.FirstOrDefault(rule => rule.WeaponId == weapon)?.Thresholds ?? DefaultThresholds ?? NativeSlotsBucketThresholds.Original;
    }

    internal int LevelIndex(int level, int? weapon)
    {
        NativeSlotsLevelOverride? rule = LevelOverrides.FirstOrDefault(rule => rule.WeaponId == weapon && level < rule.BelowLevel);
        return rule?.LevelIndex ?? Math.Min(level, GameplayLevelRules.DefaultMaximumLevel) / 10;
    }
}
