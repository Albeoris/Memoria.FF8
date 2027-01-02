using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeGuardianBoostTier([property: JsonRequired] byte Threshold, [property: JsonRequired] ushort SafePercent, [property: JsonRequired] ushort RedPercent, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] byte? WarningSteps = null);

public sealed record NativeGuardianBoostProfile(
    [property: JsonRequired] byte Start,
    [property: JsonRequired] byte Reset,
    [property: JsonRequired] byte Maximum,
    [property: JsonRequired] byte Unused,
    [property: JsonRequired] bool ShowBase,
    [property: JsonRequired] short MinimumSafe,
    [property: JsonRequired] short MinimumRed,
    [property: JsonRequired] ImmutableArray<NativeGuardianBoostTier> Tiers,
    int StepsPerSecond = 15,
    byte WarningSteps = 0,
    bool FadeWarning = false)
{
    public void Validate()
    {
        if (StepsPerSecond is not (15 or 30) || Start == 0 || Reset == 0 || Maximum == 0 || Unused == 0 || Start > Maximum || Reset > Maximum ||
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

    internal (short Length, byte? Warning) Window(short stock, bool safe, ushort percent)
    {
        int effective = percent == 0 ? Start : percent;
        NativeGuardianBoostTier? tier = Tiers.LastOrDefault(candidate => effective >= candidate.Threshold);
        // Null preserves the original PRESS / STOP display. An explicit zero skips the early X only.
        byte? warning = null;
        if (safe && (StepsPerSecond == 30 || WarningSteps != 0 || FadeWarning || tier?.WarningSteps is not null))
        {
            warning = tier?.WarningSteps ?? WarningSteps;
        }
        if (tier is null)
        {
            return (stock, warning);
        }
        int length = stock * (safe ? tier.SafePercent : tier.RedPercent) / 100;
        return ((short)Math.Clamp(length, safe ? MinimumSafe : MinimumRed, short.MaxValue), warning);
    }
}
