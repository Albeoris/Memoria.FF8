using System.Text.Json.Serialization;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleDamageStages(int? MagicPowerShift, BattleDamageShiftScale? ShellScale, int? Vit0SpiritShift, int? DarksideMultiplier, BattleDamageShiftScale? ProtectScale = null)
{
    public BattleGuardianCurePower[]? GuardianCurePower { get; init; }
    public BattleGuardianElementAttack[]? GuardianElementAttack { get; init; }
    public BattleDamageShiftScale? CoverScale { get; init; }
    public int? AngelWingDamageMultiplier { get; init; }
    public BattleStatusActionDamageMultiplier? StatusActionDamageMultiplier { get; init; }
    public BattleGuardianActionPower[]? GuardianActionPower { get; init; }
    public int? PhysicalAuraPowerPercent { get; init; }
    public int? SharedPhysicalAuraRandomBase { get; init; }
    public int? KamikazeMaxHpMultiplier { get; init; }
    public NativeGunbladeSharedPhysical? GunbladeSharedPhysical { get; init; }
    public bool? GunbladeChecksAccuracy { get; init; }
    public bool? MaximumHitChecksAccuracy { get; init; }
    public bool? AverageElementDefense { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? DamageVarianceRadius { get; init; }
    public int? PhysicalDefenseBase { get; init; }
    public int? MagicDefenseBase { get; init; }
    public bool? MagicDoublesCasterStat { get; init; }
    public bool? HalveEnemyMagicDamage { get; init; }
    public int? LegacyGunbladeVitalityShift { get; init; }
    public int? LegacyGunbladeTimingBase { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public NativeBattleBarrierLimits BarrierLimits { get; init; }

    public void Validate()
    {
        if (MagicPowerShift is not (null or 7 or 8) || !IsSupportedMitigation(ShellScale) || !IsSupportedMitigation(ProtectScale) || !IsSupportedCoverScale(CoverScale) || Vit0SpiritShift is < 0 or > 8 || DarksideMultiplier is < 1 or > 4 ||
            AngelWingDamageMultiplier is < 1 or > 5 || StatusActionDamageMultiplier is { IsValid: false } ||
            PhysicalAuraPowerPercent is < 100 or > 200 || SharedPhysicalAuraRandomBase is < 240 or > 511 || KamikazeMaxHpMultiplier is < 1 or > 5 || GunbladeSharedPhysical is { IsValid: false } ||
            DamageVarianceRadius is < 0 or > 127 || PhysicalDefenseBase is < 255 or > 511 || MagicDefenseBase is < 255 or > 511 || LegacyGunbladeVitalityShift is < 0 or > 8 || LegacyGunbladeTimingBase is < 1 or > 8 ||
            GuardianCurePower is { } cure && (cure.Length is < 1 or > 16 || cure.Any(rule => rule is null || rule.GuardianForce is < 0 or > 15 || rule.AddPower is < 1 or > 32) || cure.Select(rule => rule.GuardianForce).Distinct().Count() != cure.Length) ||
            GuardianElementAttack is { } element && (element.Length is < 1 or > 16 || element.Any(rule => rule is null || !rule.IsValid) || element.Select(rule => rule.GuardianForce).Distinct().Count() != element.Length) ||
            GuardianActionPower is { } action && (action.Length is < 1 or > 16 || action.Any(rule => rule is null || !rule.IsValid) || action.Select(rule => rule.GuardianForce).Distinct().Count() != action.Length))
        {
            throw new InvalidDataException("The selected battle damage stages contain unsupported integer operands.");
        }
    }

    private static bool IsSupportedMitigation(BattleDamageShiftScale? scale)
    {
        return scale is null or { Shift: 1, Multiplier: 1 } or { Shift: 2, Multiplier: 1 or 2 or 3 };
    }

    internal static bool IsSupportedCoverScale(BattleDamageShiftScale? scale) => scale is { Shift: 0, Multiplier: 1 } || IsSupportedMitigation(scale);
}

public sealed record BattleGuardianActionPower([property: JsonRequired] int GuardianForce, [property: JsonRequired] byte Command, [property: JsonRequired] int KernelSection, [property: JsonRequired] byte ElementMask, [property: JsonRequired] int AddPower)
{
    internal bool IsValid => GuardianForce is >= 0 and <= 15 && KernelSection is >= 0 and <= 255 && ElementMask != 0 && AddPower is >= 1 and <= 255;
}

public sealed record BattleStatusActionDamageMultiplier([property: JsonRequired] uint RequiredBattleStatus, [property: JsonRequired] byte Command, [property: JsonRequired] byte Action, [property: JsonRequired] byte Multiplier)
{
    internal bool IsValid => System.Numerics.BitOperations.IsPow2(RequiredBattleStatus) && Multiplier is >= 1 and <= 5;
}

public sealed record BattleGuardianCurePower([property: JsonRequired] int GuardianForce, [property: JsonRequired] int AddPower);

public sealed record BattleGuardianElementAttack([property: JsonRequired] int GuardianForce, [property: JsonRequired] byte Element, [property: JsonRequired] byte AddPercent)
{
    internal bool IsValid => GuardianForce is >= 0 and <= 15 && System.Numerics.BitOperations.IsPow2(Element) && AddPercent > 0;
}

public sealed record BattleDamageShiftScale(int Shift, int Multiplier)
{
    internal int Apply(int damage) => (damage >> Shift) * Multiplier;
}

public sealed record NativeBattleWeaponDamageRules(NativeBattleWeaponSelector[]? IgnorePhysicalZombieMitigation, NativeBattleWeaponMagicPowerRule[]? MagicBasePower, NativeBattleWeaponTriggerPowerRule[]? TriggerPower = null)
{
    private const int MaximumStageRules = 1024;
    public NativeBattleWeaponPhysicalPowerRule[]? PhysicalBasePower { get; init; }
    public NativeBattleWeaponPhysicalPowerRule[]? PhysicalTriggerPower { get; init; }
    public NativeBattleWeaponElementAttackRule[]? PhysicalElementAttack { get; init; }
    public NativeBattleWeaponRandomBonus[]? AttackRandomBonus { get; init; }
    public NativeBattleWeaponCoverScale[]? CoveredAttackScale { get; init; }
    public NativeBattleWeaponAttackStatusRule[]? AttackStatus { get; init; }
    public NativeBattleWeaponSetupPowerRule[]? WeaponSetupPower { get; init; }

    public static NativeBattleWeaponDamageRules Compose(IReadOnlyList<NativeBattleWeaponDamageRules> contributions)
    {
        NativeBattleWeaponSelector[] bypass = contributions.SelectMany(rules => rules.IgnorePhysicalZombieMitigation ?? []).Distinct().ToArray();
        NativeBattleWeaponMagicPowerRule[] power = contributions.SelectMany(rules => rules.MagicBasePower ?? []).DistinctBy(rule => rule.Selector).ToArray();
        NativeBattleWeaponTriggerPowerRule[] trigger = contributions.SelectMany(rules => rules.TriggerPower ?? []).DistinctBy(rule => rule.Selector).ToArray();
        NativeBattleWeaponElementAttackRule[] element = contributions.SelectMany(rules => rules.PhysicalElementAttack ?? []).DistinctBy(rule => rule.Selector).ToArray();
        NativeBattleWeaponRandomBonus[] bonuses = contributions.SelectMany(rules => rules.AttackRandomBonus ?? []).DistinctBy(rule => rule.Equipped).ToArray();
        NativeBattleWeaponCoverScale[] covers = contributions.SelectMany(rules => rules.CoveredAttackScale ?? []).DistinctBy(rule => rule.Equipped).ToArray();
        NativeBattleWeaponAttackStatusRule[] statuses = contributions.SelectMany(rules => rules.AttackStatus ?? []).DistinctBy(rule => rule.Equipped).ToArray();
        NativeBattleWeaponSetupPowerRule[] setup = contributions.SelectMany(rules => rules.WeaponSetupPower ?? []).DistinctBy(rule => rule.Selector).ToArray();
        NativeBattleWeaponDamageRules result = new(bypass.Length == 0 ? null : bypass, power.Length == 0 ? null : power, trigger.Length == 0 ? null : trigger)
        {
            PhysicalBasePower = SelectPhysical(rules => rules.PhysicalBasePower),
            PhysicalTriggerPower = SelectPhysical(rules => rules.PhysicalTriggerPower),
            PhysicalElementAttack = element.Length == 0 ? null : element,
            AttackRandomBonus = bonuses.Length == 0 ? null : bonuses,
            CoveredAttackScale = covers.Length == 0 ? null : covers,
            AttackStatus = statuses.Length == 0 ? null : statuses,
            WeaponSetupPower = setup.Length == 0 ? null : setup
        };
        result.Validate();
        return result;

        NativeBattleWeaponPhysicalPowerRule[]? SelectPhysical(Func<NativeBattleWeaponDamageRules, NativeBattleWeaponPhysicalPowerRule[]?> select)
        {
            NativeBattleWeaponPhysicalPowerRule[] rules = contributions.SelectMany(item => select(item) ?? []).DistinctBy(rule => rule.Selector).ToArray();
            return rules.Length == 0 ? null : rules;
        }
    }

    public void Validate()
    {
        if (IgnorePhysicalZombieMitigation is { } bypass && (bypass.Length is < 1 or > MaximumStageRules || bypass.Any(entry => entry is null || !entry.IsValid) || bypass.Distinct().Count() != bypass.Length) ||
            MagicBasePower is { } power && (power.Length is < 1 or > MaximumStageRules || power.Any(entry => entry is null || !entry.IsValid) || power.DistinctBy(entry => entry.Selector).Count() != power.Length) ||
            TriggerPower is { } trigger && (trigger.Length is < 1 or > MaximumStageRules || trigger.Any(entry => entry is null || !entry.IsValid) || trigger.DistinctBy(entry => entry.Selector).Count() != trigger.Length) ||
            InvalidPhysical(PhysicalBasePower, trigger: false) || InvalidPhysical(PhysicalTriggerPower, trigger: true) ||
            PhysicalElementAttack is { } element && (element.Length is < 1 or > MaximumStageRules || element.Any(rule => rule is null || !rule.IsValid) || element.DistinctBy(rule => rule.Selector).Count() != element.Length) ||
            AttackRandomBonus is { } bonuses && (bonuses.Length is < 1 or > MaximumStageRules || bonuses.Any(rule => rule is null || !rule.IsValid) || bonuses.DistinctBy(rule => rule.Equipped).Count() != bonuses.Length) ||
            CoveredAttackScale is { } covers && (covers.Length is < 1 or > MaximumStageRules || covers.Any(rule => rule is null || !rule.IsValid) || covers.DistinctBy(rule => rule.Equipped).Count() != covers.Length) ||
            AttackStatus is { } statuses && (statuses.Length is < 1 or > MaximumStageRules || statuses.Any(rule => rule is null || !rule.IsValid) || statuses.DistinctBy(rule => rule.Equipped).Count() != statuses.Length) ||
            WeaponSetupPower is { } setup && (setup.Length is < 1 or > MaximumStageRules || setup.Any(rule => rule is null || !rule.IsValid) || setup.DistinctBy(rule => rule.Selector).Count() != setup.Length))
        {
            throw new InvalidDataException("Weapon damage rules require valid nonduplicate equipment selectors and bounded formula operands.");
        }
    }

    private static bool InvalidPhysical(NativeBattleWeaponPhysicalPowerRule[]? entries, bool trigger)
    {
        return entries is not null && (entries.Length is < 1 or > MaximumStageRules || entries.Any(entry => entry is null || !entry.IsValid || trigger && (entry.ContactClass is not null || entry.Command is not (243 or 248 or 251 or 253))) || entries.DistinctBy(entry => entry.Selector).Count() != entries.Length);
    }
}

public sealed record NativeBattleWeaponAttackStatusRule([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] bool BattleBank, [property: JsonRequired] uint Mask, [property: JsonRequired] bool AddWhenPresent, [property: JsonRequired] byte MinimumChance, [property: JsonRequired] byte MaximumChance, [property: JsonRequired] byte AddChance)
{
    internal bool IsValid => Equipped is { IsValid: true } && System.Numerics.BitOperations.IsPow2(Mask) && (BattleBank || Mask <= ushort.MaxValue) && MinimumChance <= MaximumChance && MaximumChance + AddChance <= byte.MaxValue;

    internal BattleNativeAction Apply(BattleNativeAction action, ref byte chance)
    {
        uint current = BattleBank ? action.Statuses1 : action.Statuses0;
        if (!AddWhenPresent && (current & Mask) != 0)
        {
            return action;
        }
        if (chance >= MinimumChance && chance <= MaximumChance)
        {
            chance += AddChance;
        }
        int shift = System.Numerics.BitOperations.TrailingZeroCount(Mask) & ~7;
        uint updatedByte = unchecked((byte)((current >> shift) + (Mask >> shift)));
        uint updated = (current & ~(0xFFu << shift)) | (updatedByte << shift);
        return BattleBank ? action with { Statuses1 = updated, StatusAttack = chance } : action with { Statuses0 = (ushort)updated, StatusAttack = chance };
    }
}

public sealed record NativeBattleWeaponCoverScale([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] BattleDamageShiftScale Scale)
{
    internal bool IsValid => Equipped is { IsValid: true } && Scale is not null && NativeBattleDamageStages.IsSupportedCoverScale(Scale);
}

public sealed record NativeBattleWeaponRandomBonus([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] System.Collections.Immutable.ImmutableArray<ushort> QuartileAmounts)
{
    internal bool IsValid => Equipped is { IsValid: true } && !QuartileAmounts.IsDefault && QuartileAmounts.Length == 4 && QuartileAmounts.All(amount => amount <= 60_000);

    internal int AddToSignedAmount(int damage, int roll)
    {
        int bonus = QuartileAmounts[roll >> 6];
        return damage < 0 ? damage - bonus : damage + bonus;
    }
}

public sealed record NativeBattleWeaponElementAttackRule([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] byte Element, [property: JsonRequired] byte AddPercent)
{
    internal bool IsValid => Equipped is { IsValid: true } && System.Numerics.BitOperations.IsPow2(Element) && AddPercent > 0;
    internal (NativeBattleWeaponSelector Equipped, byte Element) Selector => (Equipped, Element);
}

public sealed record NativeBattleWeaponTriggerPowerRule([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] byte Command, [property: JsonRequired] byte BasePower, [property: JsonRequired] byte ResultPower)
{
    internal bool IsValid => Equipped is { IsValid: true } && Command is 243 or 248 or 251 or 253;
    internal (NativeBattleWeaponSelector Equipped, byte Command, byte BasePower) Selector => (Equipped, Command, BasePower);

    internal bool Matches(BattleCombatant actor, byte command, byte power) => command == Command && power == BasePower && Equipped.Matches(actor);
}

public sealed record NativeBattleWeaponSelector([property: JsonRequired] int Character, [property: JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.Never)] int? Weapon)
{
    internal bool IsValid => Character is >= 0 and <= 10 && Weapon is null or >= 0 and <= byte.MaxValue;

    internal bool Matches(BattleCombatant actor) => actor.IsPlayer && actor.NativePlayerStatRules?.CharacterId == Character && (Weapon is null || actor.WeaponId == Weapon);
}

public sealed record NativeBattleWeaponPhysicalPowerRule([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] int AddPower, byte? Command = null, byte? ContactClass = null, NativeEnemyType? TargetEnemyType = null, uint? RequiredTargetBattleStatus = null)
{
    internal bool IsValid => Equipped is { IsValid: true } && AddPower is >= 1 and <= 255 && (TargetEnemyType is null or NativeEnemyType.Demon or NativeEnemyType.Beast or NativeEnemyType.Dragon or NativeEnemyType.Mechanical or NativeEnemyType.Humanoid) && RequiredTargetBattleStatus is null or > 0;
    internal (NativeBattleWeaponSelector Equipped, byte? Command, byte? ContactClass, NativeEnemyType? TargetEnemyType, uint? RequiredTargetBattleStatus) Selector => (Equipped, Command, ContactClass, TargetEnemyType, RequiredTargetBattleStatus);

    internal bool Matches(BattleCombatant actor, BattleCombatant target, byte command, byte contactClass, uint targetStatuses)
    {
        return Equipped.Matches(actor) && (Command is null || Command == command) && (ContactClass is null || ContactClass == contactClass) &&
            (TargetEnemyType is not { } targetType || (target.EnemyTypes & targetType) != 0) &&
            (RequiredTargetBattleStatus is not uint status || (targetStatuses & status) == status);
    }
}

public sealed record NativeBattleWeaponMagicPowerRule([property: JsonRequired] NativeBattleWeaponSelector Equipped, [property: JsonRequired] int AddPower, byte? Command = null, byte? ExceptCommand = null, byte? Element = null, bool RequiresElement = false, byte? MinimumPower = null, byte? MaximumPower = null, byte? StatusChance = null)
{
    internal bool IsValid => Equipped is { IsValid: true } && AddPower is >= 0 and <= 255 && (AddPower != 0 || StatusChance.HasValue) &&
        (!Command.HasValue || Command != ExceptCommand) && (!RequiresElement || Element != 0) && (!MaximumPower.HasValue || !MinimumPower.HasValue || MinimumPower <= MaximumPower);
    internal (NativeBattleWeaponSelector Equipped, byte? Command, byte? ExceptCommand, byte? Element, bool RequiresElement, byte? MinimumPower, byte? MaximumPower) Selector =>
        (Equipped, Command, ExceptCommand, Element, RequiresElement, MinimumPower, MaximumPower);

    internal bool Matches(BattleCombatant actor, BattleNativeAction action)
    {
        return Equipped.Matches(actor) && (!Command.HasValue || Command == action.Command) && ExceptCommand != action.Command &&
            (!Element.HasValue || Element == action.Element) && (!RequiresElement || action.Element != 0) &&
            (!MinimumPower.HasValue || action.Power >= MinimumPower) && (!MaximumPower.HasValue || action.Power <= MaximumPower);
    }
}

/// <summary>Integer operation order from original492C40,491AD0,493280; RNG byte is supplied by the battle owner.</summary>
public static class NativeBattleDamage
{
    public static int HitPointLimit(byte attackFlags) => (attackFlags & 8) != 0 ? 60_000 : 9_999;

    public static int PrimaryHitPointLimit(byte attackFlags, int? nativeLimit, int tuningLimit)
    {
        return tuningLimit == 9_999 ? nativeLimit ?? HitPointLimit(attackFlags) : tuningLimit;
    }

    public static Ff8ElementRule ElementRule(NativeBattleDamageStages? stages, NativeBattleDamagePreparation? preparation)
    {
        NativeBattleZombieMagicRule? rule = preparation?.ZombieMagic;
        return new(stages?.AverageElementDefense == true, rule?.ElementMask ?? 0, rule?.Defense ?? 0);
    }

    public static int Element(int damage, byte elementMask, int defense, bool physical, int elementPercent)
    {
        if (elementMask == 0)
        {
            return damage;
        }
        return physical ? damage + damage * elementPercent * (800 - defense) / 10_000 : damage * (900 - defense) / 100;
    }

    public static int MagicMitigation(int damage, byte attackFlags, uint statuses, BattleDamageShiftScale? shellScale = null)
    {
        if ((attackFlags & 3) == 1 && (statuses & 0x40) != 0)
        {
            damage = shellScale?.Apply(damage) ?? (damage >> 1);
        }
        if ((statuses & 0x80000) != 0)
        {
            damage >>= 1;
        }
        return damage;
    }

    public static bool GuaranteesPhysicalHit(int hit, uint targetStatus, bool checkMaximumHit)
    {
        return (targetStatus & 9) != 0 || hit == 255 && !checkMaximumHit;
    }

    public static bool PhysicalHits(int hit, int luck, int evasion, int targetLuck, ushort savedStatus, uint targetStatus, int randomByte, bool checkMaximumHit = false)
    {
        if (GuaranteesPhysicalHit(hit, targetStatus, checkMaximumHit))
        {
            return true;
        }
        if ((savedStatus & 8) != 0)
        {
            hit >>= 2;
        }
        int chance = 255 * Math.Max(0, hit + (luck >> 1) - evasion - targetLuck) / 100;
        return chance != 0 && chance >= randomByte;
    }

    public static bool PhysicalCritical(int critical, int luck, int randomByte)
    {
        int chance = critical + luck;
        return chance != 0 && chance >= randomByte;
    }

    internal static int VarianceNumerator(int randomByte, int? varianceRadius, int? randomBase = null)
    {
        int radius = varianceRadius ?? 16;
        return randomByte % (2 * radius + 1) + (randomBase ?? 256 - radius);
    }

    public static int Physical(int strength, int vitality, int power, int randomByte, int powerPercent = 100, int? randomBase = null, int defenseBase = 265, int? varianceRadius = null)
    {
        int basePower = power * ((defenseBase - vitality) * (strength + strength * strength / 16) / 256) / 16;
        if (powerPercent != 100)
        {
            basePower = basePower * powerPercent / 100;
        }
        return VarianceNumerator(randomByte, varianceRadius, randomBase) * basePower / 256;
    }

    public static int Magic(int magic, int spirit, int power, int randomByte, bool enemy, BattleDifficulty difficulty = BattleDifficulty.Normal, int powerShift = 8, int defenseBase = 265, bool doubleCasterStat = false, int? varianceRadius = null)
    {
        int attackStat = magic + (doubleCasterStat ? magic : power);
        int value = VarianceNumerator(randomByte, varianceRadius) * (power * ((defenseBase - spirit) * attackStat / 4) / (1 << powerShift)) / 256;
        return enemy && difficulty.ReducesEnemyMagicDamage() ? value >> 1 : value;
    }

    public static int GuardianForce(int spirit, int power, int level, int levelCoefficient, int constantPower, int damagePercent, int randomByte, int boostPercent = 100, int? varianceRadius = null)
    {
        return VarianceNumerator(randomByte, varianceRadius) * ((damagePercent + 100) * (boostPercent * (power * ((265 - spirit) * (levelCoefficient * level / 10 + power + constantPower) / 8) / 256) / 100) / 100) / 256;
    }

    public static int Cure(int magic, int power, int randomByte, int? varianceRadius = null)
    {
        return power * VarianceNumerator(randomByte, varianceRadius) * ((power + magic) / 2) / 256;
    }
}
