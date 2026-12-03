using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Reward factors supplied by a learned Guardian Force ability.</summary>
public sealed record GuardianForceGrowthRule([property: JsonRequired] int AbilityId, int SharedExperienceMultiplier = 2, int AbilityPointMultiplier = 2, int? AbilityPointNoticeShift = null, bool RespectSavedExperienceSetting = false)
{
    public void Validate()
    {
        if (AbilityId is < 1 or > 115 || SharedExperienceMultiplier is < 1 or > 16 || AbilityPointMultiplier is < 1 or > 16 ||
            AbilityPointNoticeShift is int shift && (shift is < 0 or > 4 || (1 << shift) != AbilityPointMultiplier))
        {
            throw new InvalidDataException("A GF growth rule requires a supported learned ability ID, reward factors from 1 to 16, and a native display shift matching the AP factor when specified.");
        }
    }

    public bool AppliesTo(NativeGuardianForceVital guardian) => guardian.HasLearnedAbility(AbilityId);

    public bool SuppressesSharedExperience(uint? savedOptions)
    {
        return RespectSavedExperienceSetting && unchecked((byte)((savedOptions ?? throw new InvalidDataException("GF growth requires the captured saved experience setting.")) >> 8)) == 1;
    }

    internal int ScaleSharedExperience(int amount, bool nativeWidth)
    {
        int scaled = checked(amount * SharedExperienceMultiplier);
        return nativeWidth ? unchecked((ushort)scaled) : scaled;
    }

    public long ScaleSharedExperience(long amount)
    {
        return checked(amount * SharedExperienceMultiplier);
    }

    public ushort ScaleAbilityPoints(ushort amount, bool nativeWidth)
    {
        int scaled = amount * AbilityPointMultiplier;
        return nativeWidth ? unchecked((ushort)scaled) : (ushort)Math.Min(ushort.MaxValue, scaled);
    }

    internal byte DisplayNativeAbilityPoints(ushort baselinePoints, ushort awardedPoints)
    {
        return AbilityPointNoticeShift is { } shift ? unchecked((byte)(unchecked((sbyte)awardedPoints) >> shift)) : unchecked((byte)baselinePoints);
    }
}
