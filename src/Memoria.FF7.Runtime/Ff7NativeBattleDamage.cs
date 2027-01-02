using System.Text.Json.Serialization;
using Memoria.Battle;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattleDamageActor(ushort Level, byte Attack, byte Magic, byte Dexterity, byte Luck, byte Evade, byte MagicEvade, ushort Defense, ushort MagicDefense, byte CriticalBonus = 0, uint Statuses = 0, bool IsEnemy = false, bool BackRow = false, bool Defending = false, sbyte AttackModifier = 0, sbyte MagicModifier = 0, sbyte DefenseModifier = 0, sbyte MagicDefenseModifier = 0, sbyte EvadeModifier = 0, sbyte DexterityModifier = 0, uint? CurrentHitPoints = null, uint? MaximumHitPoints = null, ushort? CurrentMagicPoints = null, ushort? MaximumMagicPoints = null)
{
    public uint NativeConditions { get; init; }
    public byte EquippedMateriaCount { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort Kills { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public uint WeakStatuses { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public uint AbsorbedStatuses { get; init; }
    public Ff7BattleParameterOperation? ParameterStatus { get; init; }
    public ushort OriginSavedStatuses { get; init; }
    public uint OriginBattleStatuses { get; init; }
}

[Flags]
public enum Ff7BattleDamageAffinity : byte
{
    Normal = 0,
    InstantDeath = 1,
    AlwaysHit = 2,
    Double = 4,
    Half = 16,
    Nullify = 32,
    Absorb = 64
}

public readonly record struct Ff7BattleDamageRandomScale(byte Mask, int Bias, int Divisor)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SkipRandomRoll { get; init; }

    internal int Scale(int amount, Ff7BattleRng random)
    {
        if (SkipRandomRoll && Mask != 0)
        {
            throw new InvalidDataException("Damage scaling without a random draw requires a zero mask.");
        }
        if (Bias is < 0 or > 255 || Divisor is < 1 or > 256)
        {
            throw new InvalidDataException("Random damage scaling requires a bounded nonnegative bias and positive divisor.");
        }
        return BattleDamageRandomScaling.Scale(amount, SkipRandomRoll ? (byte)0 : random.NextByte(), Mask, Bias, Divisor);
    }
}

public readonly record struct Ff7BattleDamageAction(byte Formula, byte Power, byte Accuracy, bool LongRange = false, bool BackAttack = false, byte BackAttackMultiplier = 16, bool Split = false, bool ForceCritical = false, bool Healing = false, bool CanBeBlinded = false, Ff7BattleDamageAffinity Affinity = Ff7BattleDamageAffinity.Normal, bool UsePhysicalStats = false, bool IgnoreDefense = false, bool HasStatusOperation = false, bool AddsStatuses = false, bool TargetsMagicPoints = false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HasNativeTargetEffect { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool NativeReflectPending { get; init; }
    public bool SuppressCritical { get; init; }
    public bool Reflectable { get; init; }
    internal bool GuestGroupPetrifyMiss { get; init; }
    internal bool ShowStatusMiss { get; init; }
    public ushort NativeElements { get; init; }
    public bool IsItem { get; init; }
    public Ff7MateriaCommandEffect LinkedMateriaEffects { get; init; }
    public bool IgnoreNativeAffinity { get; init; }
    public bool? NativePhysicalCategory { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AlwaysHits { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int? BaseDamage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int? FixedDamage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int? GuestHitPointDamageLimit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int? GuestHitPointRecoveryLimit { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool SourceMissingHitPoints { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SourceMaximumHitPointMultiplier { get; init; }
    public int DamageScalePercent { get; init; } = 100;
    public int OriginDamageMultiplier { get; init; } = 1;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public Ff7BattleDamageRandomScale? RandomScale { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LimitGuestInvincibility { get; init; }
    public uint GuestProcessBattleStatuses { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int MinimumDamage { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int FractionNumerator { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int FractionDenominator { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte RequiredTargetLevelMultiple { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RequiresKnockedOutTarget { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuestSupportEject { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuestSupportSearch { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte GuestTargetLevelPower { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte GuestDrainStatusAttack { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public uint GuestOriginBattleStatuses { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte GuestOriginStatusAttack { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort GuestOriginSavedStatuses { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleParameterOperation? ParameterOperation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    internal byte? GuestElementPercent { get; init; }
    internal int? ThrowAttackStat { get; init; }
    internal int? EnemyTargetLevelPower { get; init; }
    internal bool MultiplyAtEqualLevel { get; init; }
    internal byte MpTurboLevel { get; init; }
    internal bool QuadraMagic { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    internal int GuestElementAdjustment { get; init; }
    internal bool HasGuestElementDefense { get; init; }

    public static Ff7BattleDamageAction FromAttack(Ff7BattleAttack attack)
    {
        ArgumentNullException.ThrowIfNull(attack);
        int statusOperation = attack.StatusChange >> 6;
        bool hasStatus = statusOperation < 3 && attack.StatusMask != 0;
        bool physicalFamily = (attack.DamageCalculation >> 4) is 1 or 3 or 6 or 10 or 11;
        return new(attack.DamageCalculation, attack.Power, attack.Accuracy, LongRange: (attack.TargetFlags & 0x20) == 0, ForceCritical: (attack.SpecialFlags & 0x2000) == 0, Healing: attack.Elements != ushort.MaxValue && (attack.Elements & 0x200) != 0, CanBeBlinded: (attack.SpecialFlags & 4) == 0, UsePhysicalStats: physicalFamily || (attack.SpecialFlags & 4) == 0, IgnoreDefense: (attack.SpecialFlags & 0x400) == 0, HasStatusOperation: hasStatus, AddsStatuses: hasStatus && statusOperation == 0, TargetsMagicPoints: (attack.SpecialFlags & 1) == 0)
        {
            NativePhysicalCategory = physicalFamily || (attack.SpecialFlags & 4) == 0,
            NativeElements = attack.Elements == ushort.MaxValue ? (ushort)0 : attack.Elements,
            IgnoreNativeAffinity = (attack.SpecialFlags & 0x80) == 0,
            Reflectable = (attack.SpecialFlags & 0x200) == 0,
            MultiplyAtEqualLevel = attack.AdditionalEffect == 9
        };
    }
}

/// <summary>A negative damage value restores the targeted HP or MP pool.</summary>
public readonly record struct Ff7BattleDamageResult(bool Missed, bool Critical, int Damage)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public uint DiceFaces { get; init; }
}

/// <summary>Resolves the supported native per-target damage calculations against the battle random stream.</summary>
public static class Ff7NativeBattleDamage
{
    internal const ushort LuckySevensHitPoints = 7777;
    internal const byte EnemyLevelWeaponFormula = 0xA3;

    public static bool IsConditionImmune(Ff7BattleDamageActor target, Ff7BattleDamageAction action)
    {
        bool physical = action.NativePhysicalCategory ?? action.UsePhysicalStats;
        uint condition = physical ? 0x100U : 0x200U;
        return (target.NativeConditions & condition) != 0 || physical && !action.Healing && (target.OriginBattleStatuses & Ff7GuestBattleStatuses.OriginDefend) != 0;
    }
    private const uint Sadness = 0x10;
    private const uint Fury = 0x20;
    private const uint Frog = 0x800;
    private const uint Small = Ff7NativeBattleStatuses.Small;
    private const uint Barrier = 0x10000;
    private const uint MagicBarrier = 0x20000;
    private const uint Berserk = 0x800000;
    private const uint Darkness = 0x4000000;
    private const uint GuaranteedPhysicalHit = 0x02404445;
    private const uint GuaranteedStatusMagicHit = 0x02004445;

    internal static Ff7BattleDamageAction BindBattleOperands(Ff7BattleDamageAction action, uint sourceHitPoints, uint sourceMaximumHitPoints, ushort battleEscapes, uint elapsedSeconds)
    {
        return action.Formula switch
        {
            0x60 or 0x61 => BindSourceVitals(action, sourceHitPoints, sourceMaximumHitPoints),
            0x69 => action with { FixedDamage = battleEscapes },
            0x6B => action with { FixedDamage = checked((int)(elapsedSeconds / 3600 * 100 + elapsedSeconds / 60 % 60)) },
            _ => action
        };
    }

    /// <summary>Captures source-dependent operands before a command prepares its target contacts.</summary>
    public static Ff7BattleDamageAction BindSourceVitals(Ff7BattleDamageAction action, uint? sourceHitPoints, uint? sourceMaximumHitPoints)
    {
        if (action.Formula is 0x60 or 0x61 && action.FixedDamage is null)
        {
            if (sourceHitPoints is not uint hp || action.Formula == 0x61 && (sourceMaximumHitPoints is null || hp > sourceMaximumHitPoints))
            {
                throw new InvalidDataException("FFVII source HP damage requires valid source vitals.");
            }
            int currentWord = unchecked((ushort)hp);
            return action with { FixedDamage = action.Formula == 0x60 ? currentWord : checked((int)sourceMaximumHitPoints!.Value - currentWord) };
        }
        if (action.SourceMaximumHitPointMultiplier != 0)
        {
            if (action.Formula != 0x26 || action.FixedDamage is not null || sourceMaximumHitPoints is not uint sourceMaximum || action.SourceMaximumHitPointMultiplier < 0)
            {
                throw new InvalidDataException("A source maximum-HP action requires its current source HP pool and a positive multiplier.");
            }
            return action with { SourceMaximumHitPointMultiplier = 0, FixedDamage = checked((int)(sourceMaximum * action.SourceMaximumHitPointMultiplier)) };
        }
        if (!action.SourceMissingHitPoints)
        {
            return action;
        }
        if (action.Formula != 0x26 || action.FixedDamage is not null || sourceHitPoints is not uint current || sourceMaximumHitPoints is not uint maximum || current > maximum || maximum > int.MaxValue)
        {
            throw new InvalidDataException("Source missing-HP recovery requires fixed-formula damage and valid source vitals.");
        }
        return action with { SourceMissingHitPoints = false, FixedDamage = checked((int)(maximum - current)) };
    }

    public static Ff7BattleDamageActor FromEnemy(SceneBattleEnemy enemy)
    {
        ArgumentNullException.ThrowIfNull(enemy);
        uint weak = 0;
        uint absorbed = 0;
        for (int index = 0; index < enemy.Affinities.Count; index++)
        {
            SceneEnemyAffinity affinity = enemy.Affinities[index];
            if (affinity.Type is < 32 or >= 64)
            {
                continue;
            }
            uint bit = 1u << (affinity.Type - 32);
            if (affinity.Rate == 2)
            {
                weak |= bit;
            }
            else if (affinity.Rate == 6)
            {
                absorbed |= bit;
            }
        }
        return new(enemy.Level, enemy.Strength, enemy.Magic, enemy.Speed, enemy.Luck, enemy.Evasion, 0, (ushort)(enemy.Defense * 2), (ushort)(enemy.MagicDefense * 2), IsEnemy: true) { WeakStatuses = weak, AbsorbedStatuses = absorbed };
    }

    public static Ff7BattleDamageAffinity ResolveEnemyAffinity(SceneBattleEnemy target, ushort elements)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (elements == ushort.MaxValue)
        {
            return Ff7BattleDamageAffinity.Normal;
        }
        Ff7BattleDamageAffinity result = Ff7BattleDamageAffinity.Normal;
        foreach (SceneEnemyAffinity affinity in target.Affinities)
        {
            if (affinity.Type >= 16 || (elements & (1 << affinity.Type)) == 0)
            {
                continue;
            }
            result |= affinity.Rate switch
            {
                0 => Ff7BattleDamageAffinity.InstantDeath,
                1 => Ff7BattleDamageAffinity.AlwaysHit,
                2 => Ff7BattleDamageAffinity.Double,
                4 => Ff7BattleDamageAffinity.Half,
                5 => Ff7BattleDamageAffinity.Nullify,
                6 => Ff7BattleDamageAffinity.Absorb,
                _ => throw new NotSupportedException($"FFVII enemy {target.Placement.EnemyId} has unsupported elemental affinity rate {affinity.Rate}.")
            };
        }
        return result;
    }

    internal static bool SupportsFormula(byte formula) => formula is 0x00 or 0x04 or 0x09 or 0x0A or 0x11 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 or 0x37 or 0x47 or 0x50 or 0x60 or 0x61 or >= 0x68 and <= 0x6D or 0x83 or EnemyLevelWeaponFormula or 0xB0 or 0xB1;

    public static Ff7BattleDamageResult Resolve(Ff7BattleDamageActor attacker, Ff7BattleDamageActor target, Ff7BattleDamageAction action, Ff7BattleRng random)
    {
        return Resolve(attacker, target, action, random, out _);
    }

    internal static Ff7BattleDamageResult Resolve(Ff7BattleDamageActor attacker, Ff7BattleDamageActor target, Ff7BattleDamageAction action, Ff7BattleRng random, out int? damageBeforeRandomScale)
    {
        ArgumentNullException.ThrowIfNull(random);
        damageBeforeRandomScale = null;
        const Ff7BattleDamageAffinity supportedAffinities = Ff7BattleDamageAffinity.InstantDeath | Ff7BattleDamageAffinity.AlwaysHit | Ff7BattleDamageAffinity.Double | Ff7BattleDamageAffinity.Half | Ff7BattleDamageAffinity.Nullify | Ff7BattleDamageAffinity.Absorb;
        if (!SupportsFormula(action.Formula) || (action.Affinity & ~supportedAffinities) != 0)
        {
            throw new NotSupportedException($"FFVII battle HP damage formula 0x{action.Formula:X2} or affinity 0x{(byte)action.Affinity:X2} is unsupported.");
        }
        if (action.Formula is 0x00 or 0x50)
        {
            if (action.RandomScale is { } zeroScale)
            {
                zeroScale.Scale(0, random);
            }
            return new(false, false, 0);
        }
        if (action.BaseDamage is < 0 || action.FixedDamage is < 0 || action.MinimumDamage < 0 || action.FractionDenominator < 0 || action.FractionNumerator < 0 || action.FractionDenominator == 0 && action.FractionNumerator != 0)
        {
            throw new InvalidDataException("Battle damage operands must describe nonnegative damage and a valid fraction.");
        }
        action = BindSourceVitals(action, attacker.CurrentHitPoints, attacker.MaximumHitPoints);
        if (action.DamageScalePercent is < 0 or > 100 || action.OriginDamageMultiplier is < 1 or > 5)
        {
            throw new InvalidDataException("Battle damage scaling requires a nonnegative bounded percentage.");
        }
        if (action.RequiredTargetLevelMultiple != 0 && target.Level % action.RequiredTargetLevelMultiple != 0)
        {
            return new(true, false, 0);
        }
        bool hasDamage = action.Power != 0 || action.BaseDamage is not null || action.FixedDamage is not null || action.FractionDenominator != 0;
        if (!hasDamage && !action.HasStatusOperation && !action.HasNativeTargetEffect)
        {
            return new(true, false, 0);
        }
        uint? fractionBasis = action.Formula switch
        {
            0x09 or 0x11 or EnemyLevelWeaponFormula or 0xB1 when action.FractionDenominator != 0 => action.TargetsMagicPoints ? target.CurrentMagicPoints : target.CurrentHitPoints,
            0x23 => action.TargetsMagicPoints ? target.CurrentMagicPoints : target.CurrentHitPoints,
            0x83 when hasDamage => action.TargetsMagicPoints ? target.CurrentMagicPoints : target.CurrentHitPoints,
            0x04 or 0x24 => action.TargetsMagicPoints ? target.MaximumMagicPoints : target.MaximumHitPoints,
            _ => 0
        };
        if (fractionBasis is not <= int.MaxValue)
        {
            throw new InvalidDataException("FFVII fractional damage requires the target's native vitals.");
        }

        action = action with { Affinity = TargetAffinity(target, action) };
        int accuracy = action.Accuracy;
        if (!hasDamage)
        {
            if ((action.Affinity & Ff7BattleDamageAffinity.Double) != 0)
            {
                accuracy *= 2;
            }
            if ((action.Affinity & Ff7BattleDamageAffinity.Half) != 0)
            {
                accuracy >>= 1;
            }
        }
        if (action.CanBeBlinded && (attacker.Statuses & Darkness) != 0)
        {
            accuracy /= 2;
        }

        bool physical = action.Formula is 0x09 or 0x11 or EnemyLevelWeaponFormula or 0xB1;
        bool specialPhysical = action.Formula >> 4 == 6;
        bool hit = action.Formula switch
        {
            0x11 or EnemyLevelWeaponFormula or 0xB0 or 0xB1 or >= 0x60 and < 0x70 => PhysicalHit(attacker, target, action, accuracy, random),
            0x83 => action.Accuracy == 0 || target.Level % action.Accuracy == 0,
            _ => (action.Formula >> 4) != 2 || MagicHit(attacker, target, action, accuracy, random)
        };
        bool critical = (specialPhysical || action.Formula is 0x11 or EnemyLevelWeaponFormula) && hit && !action.SuppressCritical && CriticalHit(attacker, target, random);
        if (!hasDamage || action.Formula == 0xB0)
        {
            if (hit && action.RandomScale is { } statusScale)
            {
                statusScale.Scale(0, random);
            }
            return new(!hit, critical, 0);
        }

        critical |= physical && action.ForceCritical;
        int damage;
        uint diceFaces = 0;
        if (physical)
        {
            damage = PhysicalDamage(attacker, target, action, critical, fractionBasis!.Value);
        }
        else if (action.Formula == 0x0A)
        {
            damage = action.FixedDamage ?? 0;
        }
        else if (action.Formula is 0x60 or 0x61 or 0x69 or 0x6B)
        {
            damage = action.FixedDamage ?? throw new InvalidDataException("FFVII damage requires the action's original battle operands.");
        }
        else if (action.Formula == 0x68)
        {
            damage = RollDice(attacker.Level, random, out diceFaces);
        }
        else if (action.Formula == 0x6A)
        {
            uint currentHp = target.CurrentHitPoints ?? throw new InvalidDataException("FFVII remaining-HP damage requires the target's native HP.");
            damage = checked((int)Math.Max(0L, (long)currentHp - 1));
        }
        else if (action.Formula == 0x6C)
        {
            damage = target.IsEnemy ? 0 : target.Kills * 10;
        }
        else if (action.Formula == 0x6D)
        {
            damage = target.IsEnemy ? 0 : target.EquippedMateriaCount * 1111;
        }
        else
        {
            damage = action.Formula is 0x04 or 0x23 or 0x24 or 0x83 ? action.FractionDenominator == 0 ? unchecked((int)fractionBasis.Value * action.Power) / 32 : checked((int)((long)fractionBasis.Value * action.FractionNumerator / action.FractionDenominator)) : MagicDamage(attacker, target, action);
            if (action.Formula is 0x04 or 0x23 or 0x24 or 0x83 && action.QuadraMagic)
            {
                damage >>= 1;
            }
        }

        if (action.MinimumDamage != 0)
        {
            damage = Math.Max(action.MinimumDamage, damage);
        }
        if (!specialPhysical && action.Formula is not (0x04 or 0x0A or 0x23 or 0x24 or 0x26 or 0x83) && !(physical && action.FractionDenominator != 0))
        {
            damage = Math.Max(1, damage * (3841 + random.NextByte()) >> 12);
        }
        if (!hit)
        {
            return new(true, false, 0) { DiceFaces = diceFaces };
        }
        if (action.MultiplyAtEqualLevel && attacker.Level == target.Level)
        {
            damage <<= 3;
        }
        bool immune = IsConditionImmune(target, action);
        if (!physical && !action.Healing && (target.OriginBattleStatuses & Ff7GuestBattleStatuses.OriginDefend) != 0)
        {
            damage >>= 1;
        }
        int elementalDamage = immune ? 0 : ApplyAffinity(damage, action.Affinity);
        bool zombie = Ff7OriginSavedStatusRules.IsZombie(target.OriginSavedStatuses);
        bool zombieHoly = zombie && !action.HasGuestElementDefense && (action.NativeElements & 0x100) != 0 && !action.Healing && !action.IgnoreNativeAffinity;
        if (!immune && zombieHoly)
        {
            elementalDamage = damage + damage * (action.GuestElementPercent ?? 100) / 100;
        }
        else if (!immune && !action.IgnoreNativeAffinity && action.GuestElementPercent is byte percent)
        {
            elementalDamage = CombatAffinities.MixPhysicalDamage(damage, elementalDamage, percent);
        }
        if (!immune && !zombieHoly && !action.IgnoreNativeAffinity && action.GuestElementAdjustment != 0)
        {
            if (action.GuestElementPercent is byte originPercent)
            {
                elementalDamage += damage * originPercent * action.GuestElementAdjustment / 10_000;
            }
            else
            {
                elementalDamage = elementalDamage * (100 + action.GuestElementAdjustment) / 100;
            }
        }
        elementalDamage = checked(elementalDamage * action.OriginDamageMultiplier);
        int limit = action.TargetsMagicPoints ? 999 : 9999;
        bool nullified = immune || (action.Affinity & Ff7BattleDamageAffinity.Nullify) != 0 && action.GuestElementPercent is null or 100;
        bool zombieHealing = zombie && action.Healing && !action.TargetsMagicPoints;
        bool healing = action.Healing && !zombieHealing;
        if (action.RandomScale is { } scale)
        {
            damageBeforeRandomScale = zombieHealing ? Math.Abs(elementalDamage) : healing ? -elementalDamage : elementalDamage;
            elementalDamage = scale.Scale(elementalDamage, random);
        }
        bool guestBounds = !action.TargetsMagicPoints && action.GuestHitPointDamageLimit is not null;
        damage = guestBounds ? elementalDamage : Math.Clamp(elementalDamage, -limit, limit);
        if (zombieHealing)
        {
            damage = Math.Abs(damage);
        }
        int result = healing ? -damage : damage;
        if (result > 0)
        {
            result = checked((int)((long)result * action.DamageScalePercent / 100));
        }
        if (guestBounds)
        {
            result = Math.Clamp(result, -(action.GuestHitPointRecoveryLimit ?? limit), action.GuestHitPointDamageLimit!.Value);
        }
        if (result != 0 && action.GuestHitPointDamageLimit is null && attacker.CurrentHitPoints is uint hp && unchecked((ushort)hp) == LuckySevensHitPoints)
        {
            result = Math.Sign(result) * LuckySevensHitPoints;
        }
        return new(false, critical && !nullified, result) { DiceFaces = diceFaces };
    }

    internal static Ff7BattleDamageAffinity TargetAffinity(Ff7BattleDamageActor target, Ff7BattleDamageAction action)
    {
        if (action.IgnoreNativeAffinity)
        {
            return Ff7BattleDamageAffinity.Normal;
        }
        Ff7BattleDamageAffinity affinity = Ff7NativeBattleStatuses.ShieldAffinity(target.Statuses, action.NativeElements, action.IsItem, action.Affinity);
        if ((target.OriginBattleStatuses & Ff7GuestBattleStatuses.OriginFloat) != 0 && (action.NativeElements & 8) != 0)
        {
            affinity |= Ff7BattleDamageAffinity.Nullify;
        }
        return affinity;
    }

    internal static Ff7BattleDamageAffinity ElementFlags(ushort elements, uint weak, uint half, uint nullify, uint absorb)
    {
        if (elements == ushort.MaxValue)
        {
            return Ff7BattleDamageAffinity.Normal;
        }
        return ((elements & weak) != 0 ? Ff7BattleDamageAffinity.Double : 0)
            | ((elements & half) != 0 ? Ff7BattleDamageAffinity.Half : 0)
            | ((elements & nullify) != 0 ? Ff7BattleDamageAffinity.Nullify : 0)
            | ((elements & absorb) != 0 ? Ff7BattleDamageAffinity.Absorb : 0);
    }

    internal static Ff7BattleDamageAffinity EffectiveAffinity(Ff7BattleDamageAffinity flags)
    {
        if ((flags & Ff7BattleDamageAffinity.Nullify) != 0)
        {
            return Ff7BattleDamageAffinity.Nullify;
        }
        if ((flags & Ff7BattleDamageAffinity.Absorb) != 0)
        {
            return Ff7BattleDamageAffinity.Absorb;
        }
        return (flags & (Ff7BattleDamageAffinity.Double | Ff7BattleDamageAffinity.Half)) switch
        {
            Ff7BattleDamageAffinity.Double => Ff7BattleDamageAffinity.Double,
            Ff7BattleDamageAffinity.Half => Ff7BattleDamageAffinity.Half,
            _ => Ff7BattleDamageAffinity.Normal
        };
    }

    private static int ApplyAffinity(int damage, Ff7BattleDamageAffinity flags) => EffectiveAffinity(flags) switch
    {
        Ff7BattleDamageAffinity.Nullify => 0,
        Ff7BattleDamageAffinity.Absorb => -damage,
        Ff7BattleDamageAffinity.Double => damage * 2,
        Ff7BattleDamageAffinity.Half => (damage + 1) >> 1,
        _ => damage
    };

    private static int RollDice(ushort level, Ff7BattleRng random, out uint faces)
    {
        faces = uint.MaxValue;
        int count = Math.Clamp(level / 10, 2, 6);
        Span<int> frequencies = stackalloc int[6];
        frequencies.Clear();
        int sum = 0;
        int largest = 0;
        for (int i = 0; i < count; i++)
        {
            int face = random.NextByte() * 6 >> 8;
            random.AdvanceStream();
            int shift = i * 4;
            faces = (faces & ~(15u << shift)) | ((uint)face << shift);
            sum += face + 1;
            frequencies[face]++;
            largest = Math.Max(largest, frequencies[face]);
        }
        return sum * largest * 100;
    }

    private static bool PhysicalHit(Ff7BattleDamageActor attacker, Ff7BattleDamageActor target, Ff7BattleDamageAction action, int accuracy, Ff7BattleRng random)
    {
        int hitRate = 255;
        if (!action.AlwaysHits && !action.BackAttack && !GuaranteesHit(action) && (target.Statuses & GuaranteedPhysicalHit) == 0)
        {
            int dexterity = ApplyModifier(attacker.Dexterity, attacker.DexterityModifier);
            int attackerEvade = ApplyModifier(attacker.Evade + (attacker.IsEnemy ? 0 : attacker.Dexterity / 4), attacker.EvadeModifier);
            int targetEvade = ApplyModifier(target.Evade + (target.IsEnemy ? 0 : target.Dexterity / 4), target.EvadeModifier);
            hitRate = ApplyFury(accuracy + dexterity / 4 + attackerEvade - targetEvade, attacker.Statuses);
        }

        hitRate = Math.Max(hitRate, 1);
        int luckRoll = ScaleByteToPercent(random.NextByte());
        if (luckRoll < attacker.Luck / 4)
        {
            hitRate = 255;
        }
        else if (attacker.IsEnemy && !target.IsEnemy && luckRoll < target.Luck / 4)
        {
            hitRate = 0;
        }
        return RollPercent(random) < hitRate;
    }

    private static bool CriticalHit(Ff7BattleDamageActor attacker, Ff7BattleDamageActor target, Ff7BattleRng random)
    {
        int criticalRate = (attacker.Luck + attacker.Level - target.Level) / 4;
        if (!attacker.IsEnemy)
        {
            criticalRate += attacker.CriticalBonus;
        }
        return RollPercent(random) <= ((attacker.Statuses & Ff7NativeBattleStatuses.LuckyGirl) != 0 ? 255 : criticalRate);
    }

    private static bool MagicHit(Ff7BattleDamageActor attacker, Ff7BattleDamageActor target, Ff7BattleDamageAction action, int accuracy, Ff7BattleRng random)
    {
        int evadeRoll = ScaleByteToPercent(random.NextByte());
        int hitRoll = ScaleByteToPercent(random.NextByte()) + 1;
        if (action.AlwaysHits || accuracy >= 255 || GuaranteesHit(action) || (action.Reflectable && (target.Statuses & Ff7NativeBattleStatuses.Reflect) != 0) || (!action.AddsStatuses && (target.Statuses & GuaranteedStatusMagicHit) != 0))
        {
            return true;
        }
        return evadeRoll >= target.MagicEvade && hitRoll < ApplyFury(accuracy, attacker.Statuses) + attacker.Level - target.Level / 2;
    }

    private static int PhysicalDamage(Ff7BattleDamageActor attacker, Ff7BattleDamageActor target, Ff7BattleDamageAction action, bool critical, uint fractionBasis)
    {
        int attack = action.ThrowAttackStat ?? ApplyModifier(attacker.Attack, attacker.AttackModifier);
        int defense = action.IgnoreDefense ? 0 : Math.Min(512, ApplyModifier(target.Defense, target.DefenseModifier));
        int level = attacker.Level;
        int basis = attack + (attack * level / 32) * ((attack + level) / 32);
        int power = action.Formula == EnemyLevelWeaponFormula ? action.EnemyTargetLevelPower ?? (target.IsEnemy ? target.Level : 0) : action.Power;
        int damage = action.FractionDenominator != 0 ? checked((int)((long)fractionBasis * action.FractionNumerator / action.FractionDenominator)) : basis * (512 - defense) * power / 8192;
        if (critical)
        {
            damage *= 2;
        }
        if ((attacker.Statuses & Berserk) != 0)
        {
            damage = damage * 3 >> 1;
        }
        if (!action.LongRange && (attacker.BackRow || target.BackRow))
        {
            damage /= 2;
        }
        if (target.Defending)
        {
            damage /= 2;
        }
        if (action.BackAttack)
        {
            damage = damage * action.BackAttackMultiplier >> 3;
        }
        if ((attacker.Statuses & Frog) != 0)
        {
            damage >>= 2;
        }
        damage = ApplyDamageModifiers(damage, target.Statuses, Barrier, action);
        return (attacker.Statuses & Small) == 0 ? damage : 0;
    }

    private static int MagicDamage(Ff7BattleDamageActor attacker, Ff7BattleDamageActor target, Ff7BattleDamageAction action)
    {
        if (action.Formula == 0x26)
        {
            return action.FixedDamage ?? action.Power * 20;
        }
        int stat = action.UsePhysicalStats ? ApplyModifier(attacker.Attack, attacker.AttackModifier) : ApplyModifier(attacker.Magic, attacker.MagicModifier);
        int basis = 6 * (stat + attacker.Level);
        uint barrier = action.UsePhysicalStats ? Barrier : MagicBarrier;
        if (action.Formula == 0x25)
        {
            return ApplyDamageModifiers(basis + action.Power * 22, target.Statuses & ~Sadness, barrier, action);
        }
        int defense = action.UsePhysicalStats ? ApplyModifier(target.Defense, target.DefenseModifier) : ApplyModifier(target.MagicDefense, target.MagicDefenseModifier);
        defense = action.IgnoreDefense ? 0 : Math.Min(512, defense);
        if (action.Formula is 0x37 or 0x47)
        {
            return (512 - defense) * action.Power / 32;
        }
        int damage = action.BaseDamage is int supplied ? checked((int)((long)supplied * (512 - defense) / 512)) : basis * (512 - defense) * action.Power / 8192;
        return ApplyDamageModifiers(damage, target.Statuses, barrier, action);
    }

    private static int ApplyDamageModifiers(int damage, uint statuses, uint barrier, Ff7BattleDamageAction action)
    {
        damage = ApplySadness(damage, statuses);
        return LinkedDamage(damage, action.QuadraMagic, action.Split, (statuses & barrier) != 0, action.MpTurboLevel);
    }

    public static int LinkedDamage(int damage, bool quadraMagic, bool split, bool barrier, byte mpTurboLevel)
    {
        if (quadraMagic)
        {
            damage >>= 1;
        }
        else if (split)
        {
            damage = damage * 2 / 3;
        }
        if (barrier)
        {
            damage /= 2;
        }
        return damage + damage * mpTurboLevel / 10;
    }

    private static int ApplyModifier(int value, int modifier) => value + value * modifier / 100;

    public static CombatModifiers PersistentModifiers(byte saved)
    {
        uint statuses = Ff7NativeBattleStatusClock.ReadPersistentStatuses(saved);
        return new((statuses & Fury) != 0 ? rate => ApplyFury(rate, statuses) : null,
            (statuses & Sadness) != 0 ? amount => ApplySadness(amount, statuses) : null);
    }

    private static int ApplySadness(int amount, uint statuses) => (statuses & Sadness) != 0 ? amount - amount * 3 / 10 : amount;

    private static int ApplyFury(int value, uint statuses) => value < 255 && (statuses & Fury) != 0 ? value - value * 3 / 10 : value;

    private static bool GuaranteesHit(Ff7BattleDamageAction action)
        => action.GuestElementPercent is null or 100 && (action.Affinity & (Ff7BattleDamageAffinity.InstantDeath | Ff7BattleDamageAffinity.AlwaysHit | Ff7BattleDamageAffinity.Absorb | Ff7BattleDamageAffinity.Nullify)) != 0;

    private static int RollPercent(Ff7BattleRng random) => 1 + random.NextWord() * 99 / 65535;

    private static int ScaleByteToPercent(byte value) => value * 100 >> 8;
}
