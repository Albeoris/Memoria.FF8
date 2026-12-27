using Memoria.Battle;
using Memoria.Battle.Profiles;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>One mixed combat profile for native action families; visual effect identifiers never select mechanics.</summary>
internal static class CrossoverBattleAbilityRules
{
    internal static byte HostTargetFlags(byte nativeFlags)
    {
        // VII carries self, all-participant and random selection separately
        // on its command and contact records. Its cursor describes the pool.
        CombatTargeting target = Ff8BattleProfile.Targets(nativeFlags);
        return Ff7BattleProfile.Targets(target.Scope switch
        {
            TargetScope.Everyone => new(TargetScope.Group, true, true),
            TargetScope.Self => target with { Scope = TargetScope.Single },
            TargetScope.Random => target with { Scope = TargetScope.Group },
            _ => target
        });
    }

    internal static bool IsGuardianEjection(BattleNativeAction action) => action is { Command: 245 or 254, Statuses1: 0x10000 };

    private static bool IsMoogleDance(BattleNativeAction action)
    {
        return action is { KernelSection: 9, KernelIndex: 6, AttackType: 24, HitCount: 1 } &&
            action is { Command: 38, ActionId: 255 } or { Command: 254, SummonEffect.Kind: GuardianEffectKind.MiniMog };
    }

    public static string? UnsupportedReason(BattleNativeAction action)
    {
        if (action.PresentationOnly)
        {
            return "This command requires its native invocation process.";
        }
        if (Ff8CombatActions.UsesWeapon(action.Command) || IsMoogleDance(action))
        {
            return null;
        }
        if (action.AttackType is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 11 or 13 or 15 or 16 or 18 or 20 or 21 or 22 or 25 or 26 or 27 or 28 or 29 or 32 or 35 or 36))
        {
            return $"Native attack type {action.AttackType} requires a combat operation that the bridge cannot represent.";
        }
        bool healing = Ff8CombatActions.IsHealing(action.AttackType);
        ushort unmappedSaved = (ushort)(action.Statuses0 & ~(Ff7GuestBattleStatuses.SupportedOrigin | Ff7OriginSavedStatusRules.Supported));
        uint unmappedBattle = IsGuardianEjection(action) ? 0 : action.Statuses1 & ~(Ff7GuestBattleStatuses.SupportedOriginBattle | Ff7GuestBattleStatuses.SupportedOwnedOriginBattle | NativeBattleParameterRules.DefenseReductionStatus | 0x8000u);
        if (!healing && !Ff8CombatActions.IgnoresStatuses(action.AttackType) && (unmappedSaved != 0 || unmappedBattle != 0))
        {
            return $"This command changes FFVIII statuses or execution flags with no direct FFVII counterpart (saved 0x{unmappedSaved:X4}, battle 0x{unmappedBattle:X8}).";
        }
        return null;
    }

    public static Ff7BattleGuestPhysicalHit Describe(CrossoverFf8BattleKit kit, BattleNativeAction action, int? abilityLevel = null, int damagePercent = 0, int? guardianForceDamageLimit = null)
    {
        if (UnsupportedReason(action) is { } reason)
        {
            throw new NotSupportedException(reason);
        }
        if (Ff8CombatActions.UsesWeapon(action.Command))
        {
            return CrossoverGunbladeHostAttack.ProjectWeaponCommand(CrossoverGunbladeHostAttack.ProjectContact(kit, 0), action.Command);
        }
        bool ejection = IsGuardianEjection(action);
        if (ejection)
        {
            action = action with { Statuses1 = 0 };
        }
        bool physical = Ff8CombatActions.Physical(action.AttackType);
        bool dance = IsMoogleDance(action);
        bool healing = Ff8CombatActions.IsHealing(action.AttackType) || dance;
        bool revive = Ff8CombatActions.Revival(action.AttackType);
        bool fraction = Ff8CombatActions.Fraction(action.AttackType);
        bool fixedDamage = action.AttackType is 4 or 18 or 25 or 27 or 29 or 35;
        bool guardian = Ff8CombatActions.Guardian(action.AttackType);
        int level = abilityLevel ?? kit.Level;
        ArgumentOutOfRangeException.ThrowIfLessThan(level, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(level, GameplayLevelRules.HighestLevel);
        ArgumentOutOfRangeException.ThrowIfNegative(damagePercent);
        if (action.AttackType == 26 && action.Hit == 0)
        {
            throw new InvalidDataException("A level-conditioned attack requires a nonzero target level divisor.");
        }
        uint statuses = revive ? Ff7NativeBattleActionResolver.Death : Ff8CombatActions.IgnoresStatuses(action.AttackType) ? 0 : Ff7GuestBattleStatuses.ToHostStatuses(action.Statuses0, action.Statuses1);
        if (healing && (action.Statuses1 & Ff7GuestBattleStatuses.DispellableOriginBattle) == Ff7GuestBattleStatuses.DispellableOriginBattle)
        {
            statuses |= Ff7NativeBattleStatuses.BeneficialDispelMask;
        }
        bool levelChange = action.AttackType is 13 or 16;
        byte formula = levelChange || dance ? (byte)0 : fixedDamage ? (byte)0x26 : physical ? (byte)0x11 : action.AttackType == 28 ? (byte)0x6A : fraction ? (byte)(action.AttackType == 8 ? 0x23 : 0x24) : healing ? (byte)0x25 : (byte)0x22;
        // The shared profile preserves the original opening magic/healing calibration across all source powers.
        // The remaining-HP formula uses nonzero power to mark a damaging action and reads its amount from the target.
        int power = Ff8CombatActions.Power(action);
        byte accuracy = physical ? action.Hit ?? checked((byte)kit.Stats.Hit) : healing ? byte.MaxValue : (byte)100;
        if (!physical && !revive && !Ff8CombatActions.IgnoresStatuses(action.AttackType) && action.AttackType != 26 && action.Hit is byte hit)
        {
            accuracy = hit == 255 ? byte.MaxValue : (byte)Math.Min(100, (int)hit);
        }
        uint originStatuses = Ff8CombatActions.IgnoresStatuses(action.AttackType) ? 0 : action.Statuses1 & Ff7GuestBattleStatuses.SupportedOwnedOriginBattle;
        ushort originSavedStatuses = Ff8CombatActions.IgnoresStatuses(action.AttackType) ? (ushort)0 : (ushort)(action.Statuses0 & Ff7OriginSavedStatusRules.Supported);
        NativeBattleParameterOperation? parameter = Ff8CombatActions.IgnoresStatuses(action.AttackType) ? null : NativeBattleParameterRules.Describe(action);
        Ff7BattleAttack? record = statuses == 0 && originStatuses == 0 ? null : new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)((healing ? 0x40 : 0) | (revive || action.StatusAttack > 100 ? 63 : (action.StatusAttack + 3) / 4)), byte.MaxValue, 0, statuses, 0, revive ? (ushort)(ushort.MaxValue & ~0x900) : ushort.MaxValue);
        Ff7BattleDamageActor source = CrossoverGunbladeHostAttack.ProjectPhysicalSource(kit) with { Magic = ProjectMagic(kit.Stats.Magic), CriticalBonus = physical ? (byte)(action.Critical.GetValueOrDefault() * 100 / 256) : (byte)0 };
        Ff7BattleDamageAction mechanics = new(formula, checked((byte)Math.Min(255, power)), accuracy, LongRange: !physical, Healing: healing, UsePhysicalStats: physical, IgnoreDefense: action.AttackType is 15 or 22 or 36, HasStatusOperation: record is not null || parameter is not null || originSavedStatuses != 0, AddsStatuses: (record is not null || parameter is not null || originSavedStatuses != 0) && !healing)
        {
            AlwaysHits = revive || Ff8CombatActions.IgnoresStatuses(action.AttackType) || action.Hit == 255,
            GuestSupportEject = ejection,
            GuestTargetLevelPower = levelChange ? action.Power : (byte)0,
            SourceMaximumHitPointMultiplier = action.AttackType == 18 ? NativeBattleOrdinaryCommandRules.KamikazeMultiplier : 0,
            Reflectable = NativeBattleReflectionRules.CanReflect(action.Command, action.AttackFlags, action.AttackType),
            SuppressCritical = !physical,
            RequiresKnockedOutTarget = revive,
            MinimumDamage = action.AttackType == 5 ? 1 : 0,
            RequiredTargetLevelMultiple = action.AttackType == 26 ? action.Hit ?? byte.MaxValue : (byte)0,
            BaseDamage = guardian && action.Power != 0 ? ProjectGuardianForceBase(action, level, damagePercent) : null,
            SourceMissingHitPoints = action.AttackType == 25,
            GuestHitPointDamageLimit = guardianForceDamageLimit ?? NativeBattleDamage.HitPointLimit(action.AttackFlags),
            GuestHitPointRecoveryLimit = NativeBattleDamage.HitPointLimit(action.AttackFlags),
            FixedDamage = Ff8CombatActions.FixedAmount(action, level),
            FractionNumerator = action.AttackType == 7 ? action.Power : action.AttackType == 20 ? level : 0,
            FractionDenominator = action.AttackType == 7 ? 16 : action.AttackType == 20 ? (action.PowerModifier ?? 0) - (action.LevelModifier ?? 0) + 100 : 0,
            GuestDrainStatusAttack = !healing && !Ff8CombatActions.IgnoresStatuses(action.AttackType) && (action.Statuses1 & 0x8000) != 0 ? action.StatusAttack : (byte)0,
            GuestOriginBattleStatuses = originStatuses,
            GuestOriginSavedStatuses = originSavedStatuses,
            GuestOriginStatusAttack = action.StatusAttack,
            ParameterOperation = parameter is null ? null : new(parameter.StatusMask, parameter.ResistanceIndex, parameter.VitalityReductionPercent, parameter.SpiritReductionPercent)
        };
        byte element = (byte)(action.Element & -action.Element);
        return new(source, mechanics, healing ? (ushort)0x200 : Ff7GuestBattleElements.ToHost(element)) { StatusRecord = record, ElementPercent = physical ? action.ElementPercent : null };
    }

    internal static bool CuresPetrify(BattleNativeAction action) => Ff8CombatActions.IsHealing(action.AttackType) && action.AttackType is not (5 or 6) && (action.Statuses0 & 4) != 0;

    private static int ProjectGuardianForceBase(BattleNativeAction action, int level, int damagePercent)
    {
        // Preserve the GF's own growth and learned bonuses; the host supplies defense, variance and the damage cap.
        int basis = (action.LevelModifier ?? 0) * level / 10 + action.Power + (action.PowerModifier ?? 0);
        return (damagePercent + 100) * (action.Power * basis / 8) / 100;
    }

    internal static byte ProjectMagic(int magic)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(magic);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(magic, 255);
        return checked((byte)(magic <= 6 ? magic * 23 / 6 : 23 + (magic - 6) * (255 - 23) / (255 - 6)));
    }
}
