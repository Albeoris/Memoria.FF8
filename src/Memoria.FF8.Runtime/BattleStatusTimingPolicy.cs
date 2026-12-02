using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record BattleFatigueExemption([property: JsonRequired] byte Command, ushort? ActionId = null, bool? Physical = null);

public sealed record BattleFatigueRule(
    [property: JsonRequired] ImmutableArray<byte> Commands,
    [property: JsonRequired] int DurationScale,
    int? AssignedGuardianForce = null,
    int? AssignedGuardianForceDurationScale = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<BattleFatigueExemption> Exemptions = default)
{
    public void Validate()
    {
        if (Commands.IsDefaultOrEmpty || Commands.Length > 64 || Commands.Distinct().Count() != Commands.Length
            || DurationScale is < 1 or > 50 || AssignedGuardianForce is < 0 or > 15 || AssignedGuardianForceDurationScale is < 1 or > 50
            || (AssignedGuardianForce is null) != (AssignedGuardianForceDurationScale is null)
            || !Exemptions.IsDefault && (Exemptions.Length > 64 || Exemptions.Any(entry => entry is null || !Commands.Contains(entry.Command))
                || Exemptions.Distinct().Count() != Exemptions.Length))
        {
            throw new InvalidDataException("A Fatigue rule requires unique native commands, bounded duration scales and valid command exemptions.");
        }
    }

    internal bool Applies(byte command, ushort actionId, bool physical)
    {
        return Commands.Contains(command) && (Exemptions.IsDefaultOrEmpty || !Exemptions.Any(entry => entry.Command == command
            && (entry.ActionId is null || entry.ActionId == actionId) && (entry.Physical is null || entry.Physical == physical)));
    }
}

public sealed record BattleAutoRegenRule(
    [property: JsonRequired] uint PassiveMask,
    [property: JsonRequired] short Duration,
    uint ReplacesBattleStatusMask = 0)
{
    public void Validate()
    {
        if (!System.Numerics.BitOperations.IsPow2(PassiveMask) || PassiveMask > 0x800000u || Duration is < 1 or > 16000
            || (ReplacesBattleStatusMask & ~0xE0u) != 0)
        {
            throw new InvalidDataException("Auto-Regen requires one equipped passive flag, a positive timer and a valid replaced auto-status mask.");
        }
    }

    internal bool Applies(BattleCombatant actor)
    {
        return actor.IsPlayer && ((actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0) & PassiveMask) != 0;
    }
}

public sealed record BattleAutoStatusRule([property: JsonRequired] uint PassiveMask, [property: JsonRequired] uint BattleStatusMask)
{
    private const uint SupportedStatuses = 0x20 | 0x40 | 0x80 | 0x2000;

    public void Validate()
    {
        if (!System.Numerics.BitOperations.IsPow2(PassiveMask) || PassiveMask > 0x800000u || BattleStatusMask == 0 || (BattleStatusMask & ~SupportedStatuses) != 0)
        {
            throw new InvalidDataException("A permanent battle-entry status requires an equipped passive and one or more supported native statuses.");
        }
    }

    internal bool Applies(BattleCombatant actor)
    {
        return actor.IsPlayer && ((actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0) & PassiveMask) != 0;
    }
}

public sealed record BattleAutoBerserkRule([property: JsonRequired] uint PassiveMask)
{
    public void Validate()
    {
        if (!System.Numerics.BitOperations.IsPow2(PassiveMask) || PassiveMask > 0x800000u)
        {
            throw new InvalidDataException("Auto-Berserk requires one native equipped passive flag.");
        }
    }

    internal bool Applies(BattleCombatant actor)
    {
        return actor.IsPlayer && ((actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0) & PassiveMask) != 0;
    }
}

public sealed record BattleAtbTimingRule([property: JsonRequired] int GaugeSpeedBias, [property: JsonRequired] int ParticipantSpeedBias)
{
    public void Validate()
    {
        if (GaugeSpeedBias is < 1 or > 16 || ParticipantSpeedBias is < 0 or > 255)
        {
            throw new InvalidDataException("ATB timing requires bounded gauge and participant speed biases.");
        }
    }
}

public sealed record BattleStatusDurationRule([property: JsonRequired] int SpeedBias, [property: JsonRequired] int Multiplier)
{
    public void Validate()
    {
        if (SpeedBias is < 1 or > 16 || Multiplier is < 1 or > 16)
        {
            throw new InvalidDataException("Status duration requires a bounded speed bias and multiplier.");
        }
    }

    internal short Apply(byte speed, byte duration)
    {
        return unchecked((short)(Multiplier * (speed + SpeedBias) * duration));
    }
}

public sealed record BattleSummonTimingRule([property: JsonRequired] int SpeedBias, [property: JsonRequired] int Divisor, [property: JsonRequired] int Numerator, [property: JsonRequired] int ScaleDivisor)
{
    public void Validate()
    {
        if (SpeedBias is < 1 or > 16 || Divisor is < 1 or > 1024 || Numerator is < 1 or > 16 || ScaleDivisor is < 1 or > 16)
        {
            throw new InvalidDataException("Summon timing requires a bounded speed bias, divisor and final scale.");
        }
    }

    internal ushort Apply(byte speed, ushort compatibility)
    {
        return unchecked((ushort)(4 * ((speed + SpeedBias) * compatibility / Divisor * Numerator / ScaleDivisor)));
    }
}

public enum BattleWaitInteraction
{
    Commands,
    ActionList,
    Target,
    MagicCastCount,
    SlotSearch
}

public sealed record BattleWaitTimingRule(
    [property: JsonRequired] bool PauseInActionLists,
    [property: JsonRequired] bool PauseForTarget,
    [property: JsonRequired] bool PauseForMagicCastCount,
    [property: JsonRequired] bool PauseForSlotSearch,
    [property: JsonRequired] bool PauseDuringEscape)
{
    internal bool Pauses(BattleWaitInteraction interaction, bool escapeHeld)
    {
        if (escapeHeld && !PauseDuringEscape)
        {
            return false;
        }
        return interaction switch
        {
            BattleWaitInteraction.ActionList => PauseInActionLists,
            BattleWaitInteraction.Target => PauseForTarget,
            BattleWaitInteraction.MagicCastCount => PauseForMagicCastCount,
            BattleWaitInteraction.SlotSearch => PauseForSlotSearch,
            _ => false
        };
    }
}

public sealed record BattleInitialAtbRule([property: JsonRequired] int GuardianForce, [property: JsonRequired] int NegativePercentBonus,
    [property: JsonRequired] int LowPercentThreshold, [property: JsonRequired] int LowPercentBonus, [property: JsonRequired] int DisadvantagedPercent)
{
    public void Validate()
    {
        if (GuardianForce is < 0 or > 15 || NegativePercentBonus is < 0 or > 100 || LowPercentThreshold is < 0 or > 100
            || LowPercentBonus is < 0 or > 100 || DisadvantagedPercent is < 0 or > 100)
        {
            throw new InvalidDataException("An initial ATB rule requires a native Guardian Force and bounded gauge percentages.");
        }
    }

    public bool AppliesTo(int? partySlot, IReadOnlyList<int> assignedGuardianForces)
    {
        return partySlot is >= 0 and < NativeBattleSlots.AllyCount && assignedGuardianForces.Contains(GuardianForce);
    }
}

public sealed record BattleStatusTimingPolicy(BattleFatigueRule? Fatigue = null, BattleAutoRegenRule? AutoRegen = null, bool PreserveCurseWhenIncapacitated = false,
    BattleAtbTimingRule? Atb = null, BattleStatusDurationRule? StatusDuration = null, BattleSummonTimingRule? Summon = null, BattleWaitTimingRule? Wait = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<BattleAutoStatusRule> AutoStatuses = default, BattleInitialAtbRule? InitialAtb = null,
    BattleAutoBerserkRule? AutoBerserk = null, bool InclusiveLowHitPointThreshold = false)
{
    public void Validate()
    {
        if (Fatigue is null && AutoRegen is null && !PreserveCurseWhenIncapacitated && Atb is null && StatusDuration is null && Summon is null && Wait is null && AutoStatuses.IsDefaultOrEmpty && InitialAtb is null && AutoBerserk is null && !InclusiveLowHitPointThreshold)
        {
            throw new InvalidDataException("A battle status timing policy requires at least one rule.");
        }
        Fatigue?.Validate();
        AutoRegen?.Validate();
        Atb?.Validate();
        StatusDuration?.Validate();
        Summon?.Validate();
        InitialAtb?.Validate();
        AutoBerserk?.Validate();
        if (!AutoStatuses.IsDefault)
        {
            if (AutoStatuses.Length > 24 || AutoStatuses.Any(rule => rule is null) || AutoStatuses.Select(rule => rule.PassiveMask).Distinct().Count() != AutoStatuses.Length)
            {
                throw new InvalidDataException("A permanent battle-entry status may be declared once per equipped passive flag.");
            }
            foreach (BattleAutoStatusRule status in AutoStatuses)
            {
                status.Validate();
            }
        }
    }
}
