using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record BattleFatigueExemption([property: JsonRequired] byte Command, ushort? ActionId = null, bool? Physical = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ClearExisting = false);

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
                || Exemptions.DistinctBy(entry => (entry.Command, entry.ActionId, entry.Physical)).Count() != Exemptions.Length))
        {
            throw new InvalidDataException("A Fatigue rule requires unique native commands, bounded duration scales and valid command exemptions.");
        }
    }

    internal bool? ExemptionClearsCurse(byte command, ushort actionId, bool physical)
    {
        if (Exemptions.IsDefaultOrEmpty)
        {
            return null;
        }
        bool? clears = null;
        foreach (BattleFatigueExemption entry in Exemptions)
        {
            if (entry.Command == command && (entry.ActionId is null || entry.ActionId == actionId) && (entry.Physical is null || entry.Physical == physical))
            {
                if (entry.ClearExisting)
                {
                    return true;
                }
                clears = false;
            }
        }
        return clears;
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

public sealed record BattleDoubleStatusRule(uint AutoPassiveMask = 0)
{
    internal const uint Alias = 0x800;
    internal const uint Original = 0x20000;

    public void Validate()
    {
        if (AutoPassiveMask != 0 && (!System.Numerics.BitOperations.IsPow2(AutoPassiveMask) || AutoPassiveMask > 0x800000u))
        {
            throw new InvalidDataException("Auto-Double requires one native equipped passive flag.");
        }
    }

    internal bool AppliesAutomatically(BattleCombatant actor)
    {
        return actor.IsPlayer && ((actor.NativePlayerStatRules?.NativeStatusPassiveFlags ?? 0) & AutoPassiveMask) != 0;
    }

    internal static uint Project(uint statuses)
    {
        return (statuses & ~(Alias | Original)) | ((statuses & Alias) == 0 ? 0u : Original);
    }
}

public sealed record BattleStatusProtectionRule([property: JsonRequired] uint OwnerBattleStatusMask, [property: JsonRequired] ushort SavedStatusMask, [property: JsonRequired] uint BattleStatusMask)
{
    public void Validate()
    {
        if (OwnerBattleStatusMask == 0 || (OwnerBattleStatusMask & ~0x08020000u) != 0 || (SavedStatusMask & ~0x7F) != 0
            || (BattleStatusMask & ~0x0101D60Du) != 0 || SavedStatusMask == 0 && BattleStatusMask == 0)
        {
            throw new InvalidDataException("Status protection requires supported owner statuses and original negative status bits.");
        }
    }

    internal bool Blocks(uint current, uint incoming, bool battle)
    {
        return (current & OwnerBattleStatusMask) != 0 && (incoming & (battle ? BattleStatusMask : SavedStatusMask)) != 0;
    }
}

public sealed record BattleRegenAmountRule([property: JsonRequired] int GuardianForce, [property: JsonRequired] int Divisor)
{
    public void Validate()
    {
        if (GuardianForce is < 0 or > 15 || Divisor is < 1 or > 100)
        {
            throw new InvalidDataException("A Regen potency rule requires a supported Guardian Force and HP divisor.");
        }
    }

    internal int Calculate(BattleCombatant recipient)
    {
        bool assigned = recipient.IsPlayer && recipient.NativeActorIndex < NativeBattleSlots.AllyCount && recipient.EquipmentIds.Contains(GuardianForce);
        return recipient.MaximumHp / (assigned ? Divisor : 20);
    }
}

public sealed record BattlePoisonMitigationRule([property: JsonRequired] int Divisor)
{
    public void Validate()
    {
        if (Divisor is < 1 or > 16)
        {
            throw new InvalidDataException("Enemy poison mitigation requires a supported integer divisor.");
        }
    }

    internal int Apply(BattleCombatant recipient, int damage)
    {
        return !recipient.IsPlayer && (recipient.NativeCombatantFlags & 0x10000) != 0 ? damage / Divisor : damage;
    }
}

public sealed record BattleEnemyStatusProtectionRule([property: JsonRequired] uint BattleStatusMask, [property: JsonRequired] ImmutableArray<int> ExceptModels)
{
    public void Validate()
    {
        if (BattleStatusMask == 0 || ExceptModels.IsDefault || ExceptModels.Any(model => model < 0) || ExceptModels.Distinct().Count() != ExceptModels.Length)
        {
            throw new InvalidDataException("Enemy status protection requires a nonzero mask and distinct nonnegative enemy model IDs.");
        }
    }

    internal bool Blocks(BattleCombatant recipient, uint incoming)
    {
        return !recipient.IsPlayer && (BattleStatusMask & incoming) != 0 && !ExceptModels.Contains(recipient.ModelId);
    }
}

public sealed record BattleEnemyCounterStatusRule(uint? BlockedBattleStatuses = null, ushort? BlockedSavedStatuses = null)
{
    public void Validate()
    {
        if (BlockedBattleStatuses is null && BlockedSavedStatuses is null || (BlockedBattleStatuses.GetValueOrDefault() & ~0x10009u) != 0
            || (BlockedSavedStatuses.GetValueOrDefault() & ~0x27) != 0)
        {
            throw new InvalidDataException("Enemy counter rules require supported saved or battle status gates.");
        }
    }
}

public sealed record BattleEnemyFormationHpRule([property: JsonRequired] byte OriginalFirstModel, [property: JsonRequired] int SpecialEncounter,
    [property: JsonRequired] byte SpecialCoefficient, [property: JsonRequired] byte OtherCoefficient)
{
    public void Validate()
    {
        if (OriginalFirstModel < 16 || SpecialEncounter is < 0 or >= 1024)
        {
            throw new InvalidDataException("Enemy formation HP rules require an original enemy model byte and formation ID.");
        }
    }

    internal byte SelectCoefficient(int encounter)
    {
        return encounter == SpecialEncounter ? SpecialCoefficient : OtherCoefficient;
    }
}

public sealed record BattleGuardianStatusChanceRule([property: JsonRequired] int GuardianForce, [property: JsonRequired] byte MinimumChance,
    [property: JsonRequired] byte MaximumChance, [property: JsonRequired] byte AddChance)
{
    public void Validate()
    {
        if (GuardianForce is < 0 or > 15 || MinimumChance > MaximumChance || AddChance == 0 || MaximumChance + AddChance > 255)
        {
            throw new InvalidDataException("A Guardian Force status chance rule requires a bounded chance range and addition.");
        }
    }

    internal byte Apply(BattleNativeAction action)
    {
        uint excluded = action.KernelSection switch
        {
            4 when action.Command is 1 or 12 or 243 or 248 or 251 or 253 => 0x8000,
            1 or 19 or 21 => 0x8000,
            7 => 0x80,
            _ => 0
        };
        return excluded != 0 && (action.Statuses1 & excluded) == 0 && action.StatusAttack >= MinimumChance && action.StatusAttack <= MaximumChance
            ? checked((byte)(action.StatusAttack + AddChance)) : action.StatusAttack;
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

public sealed record BattleSavedStatusDuration([property: JsonRequired] ushort Mask, [property: JsonRequired] byte PartyDuration, [property: JsonRequired] byte EnemyDuration);

public sealed record BattleStatusDurationRule([property: JsonRequired] int SpeedBias, [property: JsonRequired] int Multiplier)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> EnemyDurations { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<BattleSavedStatusDuration> SavedStatuses { get; init; }

    internal int SavedTimerCount => SavedStatuses.IsDefault ? 0 : SavedStatuses.Length;

    public void Validate()
    {
        if (!EnemyDurations.IsDefault && EnemyDurations.Length != 14)
        {
            throw new InvalidDataException("Enemy status durations require one value per native battle timer.");
        }
        if (!SavedStatuses.IsDefault && (SavedStatuses.Length is < 1 or > 2 || SavedStatuses.Any(rule => rule is null || rule.Mask is not (8 or 16)) || SavedStatuses.DistinctBy(rule => rule.Mask).Count() != SavedStatuses.Length))
        {
            throw new InvalidDataException("Saved status timers require distinct Blind or Silence masks.");
        }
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
    public bool ForceWait { get; init; }
    public bool PauseEscapeClock { get; init; }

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
    BattleAutoBerserkRule? AutoBerserk = null, bool InclusiveLowHitPointThreshold = false, bool HideCurseInJunctionDefense = false, BattleDoubleStatusRule? DoubleStatus = null, BattleStatusProtectionRule? StatusProtection = null, uint SuppressedLevelUpBonusFlags = 0, BattleRegenAmountRule? RegenAmount = null, BattlePoisonMitigationRule? PoisonMitigation = null, BattleEnemyCounterStatusRule? EnemyCounterStatus = null, int? ReturnDamageDivisor = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<BattleEnemyFormationHpRule> EnemyFormationHp = default, bool AllowMagicalAuraAndCurseTogether = false, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<int> AutoPotionHighMissingHpItems = default, bool ReadEnemyVitZeroResistance = false, uint? CardImmunityMask = null, uint? DevourImmunityMask = null, ushort ClearBattleExitSavedStatuses = 0, BattleGuardianStatusChanceRule? GuardianStatusChance = null, uint? EnemyCriticalStatusMask = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ShowStatusDuringEffects = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<BattleEnemyStatusProtectionRule> EnemyStatusProtections = default)
{
    public byte? SelectEnemyFormationHpCoefficient(int encounter, int originalFirstModel)
    {
        if (EnemyFormationHp.IsDefaultOrEmpty)
        {
            return null;
        }
        return EnemyFormationHp.FirstOrDefault(rule => rule.OriginalFirstModel == originalFirstModel)?.SelectCoefficient(encounter);
    }

    public void Validate()
    {
        if (Fatigue is null && AutoRegen is null && !PreserveCurseWhenIncapacitated && Atb is null && StatusDuration is null && Summon is null && Wait is null && AutoStatuses.IsDefaultOrEmpty && InitialAtb is null && AutoBerserk is null && !InclusiveLowHitPointThreshold && !HideCurseInJunctionDefense && DoubleStatus is null && StatusProtection is null && SuppressedLevelUpBonusFlags == 0 && RegenAmount is null && PoisonMitigation is null && EnemyCounterStatus is null && ReturnDamageDivisor is null && EnemyFormationHp.IsDefaultOrEmpty && !AllowMagicalAuraAndCurseTogether && AutoPotionHighMissingHpItems.IsDefaultOrEmpty && !ReadEnemyVitZeroResistance && CardImmunityMask is null && DevourImmunityMask is null && ClearBattleExitSavedStatuses == 0 && GuardianStatusChance is null && EnemyCriticalStatusMask is null && !ShowStatusDuringEffects && EnemyStatusProtections.IsDefaultOrEmpty)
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
        DoubleStatus?.Validate();
        StatusProtection?.Validate();
        RegenAmount?.Validate();
        PoisonMitigation?.Validate();
        EnemyCounterStatus?.Validate();
        GuardianStatusChance?.Validate();
        if (EnemyCriticalStatusMask is uint criticalMask && !System.Numerics.BitOperations.IsPow2(criticalMask))
        {
            throw new InvalidDataException("An enemy critical rule requires a single battle status bit.");
        }
        if ((ClearBattleExitSavedStatuses & ~0x1C98) != 0)
        {
            throw new InvalidDataException("Battle exit status cleanup requires supported temporary marker bits.");
        }
        if (CardImmunityMask is uint cardMask && !System.Numerics.BitOperations.IsPow2(cardMask)
            || DevourImmunityMask is uint devourMask && !System.Numerics.BitOperations.IsPow2(devourMask))
        {
            throw new InvalidDataException("Card and Devour immunity rules require a single battle status bit each.");
        }
        if (ReturnDamageDivisor is < 1 or > 16)
        {
            throw new InvalidDataException("Return Damage requires a supported retained damage divisor.");
        }
        if ((SuppressedLevelUpBonusFlags & ~BattleNativeCharacterGrowth.LevelUpAbilityBonusFlags) != 0)
        {
            throw new InvalidDataException("Level-up bonus suppression requires supported character ability flags.");
        }
        if (!AutoPotionHighMissingHpItems.IsDefaultOrEmpty && (AutoPotionHighMissingHpItems.Length > 6
            || AutoPotionHighMissingHpItems.Any(item => item is not (1 or 2 or 3 or 4 or 5 or 9)) || AutoPotionHighMissingHpItems.Distinct().Count() != AutoPotionHighMissingHpItems.Length))
        {
            throw new InvalidDataException("Auto-Potion requires distinct supported recovery item IDs.");
        }
        if (!EnemyStatusProtections.IsDefaultOrEmpty)
        {
            uint declared = 0;
            foreach (BattleEnemyStatusProtectionRule protection in EnemyStatusProtections)
            {
                if (protection is null || (declared & protection.BattleStatusMask) != 0)
                {
                    throw new InvalidDataException("Enemy status protection may be configured once for each battle status.");
                }
                protection.Validate();
                declared |= protection.BattleStatusMask;
            }
        }
        if (!EnemyFormationHp.IsDefaultOrEmpty)
        {
            if (EnemyFormationHp.Length > 32 || EnemyFormationHp.Any(rule => rule is null) || EnemyFormationHp.Select(rule => rule.OriginalFirstModel).Distinct().Count() != EnemyFormationHp.Length)
            {
                throw new InvalidDataException("Enemy HP formation rules require distinct original first enemy model bytes.");
            }
            foreach (BattleEnemyFormationHpRule rule in EnemyFormationHp)
            {
                rule.Validate();
            }
        }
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
