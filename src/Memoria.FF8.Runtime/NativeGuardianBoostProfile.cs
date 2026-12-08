using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeGuardianBoostTier([property: JsonRequired] byte Threshold, [property: JsonRequired] ushort SafePercent, [property: JsonRequired] ushort RedPercent);

public sealed record NativeGuardianBoostProfile(
    [property: JsonRequired] byte Start,
    [property: JsonRequired] byte Reset,
    [property: JsonRequired] byte Maximum,
    [property: JsonRequired] byte Unused,
    [property: JsonRequired] bool ShowBase,
    [property: JsonRequired] short MinimumSafe,
    [property: JsonRequired] short MinimumRed,
    [property: JsonRequired] ImmutableArray<NativeGuardianBoostTier> Tiers)
{
    public void Validate()
    {
        if (Start == 0 || Reset == 0 || Maximum == 0 || Unused == 0 || Start > Maximum || Reset > Maximum ||
            MinimumSafe is < 1 or > byte.MaxValue || MinimumRed is < 1 or > byte.MaxValue || Tiers.IsDefault || Tiers.Length > byte.MaxValue ||
            Tiers.Any(tier => tier is null || tier.Threshold == 0 || tier.SafePercent is < 1 or > 1000 || tier.RedPercent is < 1 or > 1000) ||
            !Tiers.Select(tier => tier.Threshold).SequenceEqual(Tiers.Select(tier => tier.Threshold).Distinct().Order()))
        {
            throw new InvalidDataException("GF Boost requires bounded percentages, phase lengths and distinct ascending tiers.");
        }
    }

    internal bool Matches(NativeGuardianBoostProfile? other)
    {
        return ReferenceEquals(this, other) || other is not null && (this with { Tiers = default }) == (other with { Tiers = default }) && Tiers.SequenceEqual(other.Tiers);
    }

    internal short WindowLength(short stock, bool safe, ushort percent)
    {
        int effective = percent == 0 ? Start : percent;
        NativeGuardianBoostTier? tier = Tiers.LastOrDefault(candidate => effective >= candidate.Threshold);
        if (tier is null)
        {
            return stock;
        }
        int length = stock * (safe ? tier.SafePercent : tier.RedPercent) / 100;
        return (short)Math.Clamp(length, safe ? MinimumSafe : MinimumRed, short.MaxValue);
    }
}
