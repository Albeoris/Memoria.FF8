using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public static class NativeActionFormulaResources
{
    public static ResourceKey Key { get; } = new("tables/battle-action-formulas");
    public const string Contract = "native-battle-action-formulas-v1";
    public const string TargetMissingHpPowerCapability = "native-target-missing-hp-power-v1";
    public static ResourceKey PrimaryDamageLimit { get; } = new("tables/primary-damage-limit");
    public const string PrimaryDamageLimitContract = "native-primary-damage-limit-v1";
    public const string DamageStagesContract = "native-battle-damage-stages-v1";
    public const string DamageVarianceCapability = "native-battle-damage-variance-v1";
    public const string BarrierChargesCapability = "native-battle-barrier-charges-v1";
    public const string DamageStagesDirectory = "tables/damage-stages/";
    public const string WeaponDamageContract = "native-weapon-damage-v1";
    public const string WeaponDamageDirectory = "tables/weapon-damage/";

    private static readonly ResourceKey PhysicalZombieMitigation = new("tables/native-weapon-damage/physical-zombie-mitigation");
    private static readonly ResourceKey MagicBasePower = new("tables/native-weapon-damage/magic-base-power");
    private static readonly ResourceKey TriggerPower = new("tables/native-weapon-damage/trigger-power");
    private static readonly ResourceKey PhysicalBasePower = new("tables/native-weapon-damage/physical-base-power");
    private static readonly ResourceKey PhysicalTriggerPower = new("tables/native-weapon-damage/physical-trigger-power");
    private static readonly ResourceKey PhysicalElementAttack = new("tables/native-weapon-damage/physical-element-attack");
    private static readonly ResourceKey AttackRandomBonus = new("tables/native-weapon-damage/attack-random-bonus");
    private static readonly ResourceKey CoveredAttackScale = new("tables/native-weapon-damage/covered-attack-scale");
    private static readonly ResourceKey AttackStatus = new("tables/native-weapon-damage/attack-status");
    private static readonly ResourceKey WeaponSetupPower = new("tables/native-weapon-damage/weapon-setup-power");

    private enum DamageStage { MagicPowerShift, ShellScale, Vit0SpiritShift, DarksideMultiplier, ProtectScale, GuardianCurePower, GuardianElementAttack, CoverScale, AngelWingDamageMultiplier, StatusActionDamageMultiplier, GuardianActionPower, PhysicalAuraPowerPercent, SharedPhysicalAuraRandomBase, KamikazeMaxHpMultiplier, GunbladeSharedPhysical, LegacyGunbladeVitalityShift, LegacyGunbladeTimingBase, PhysicalDefenseBase, MagicDefenseBase, MagicDoublesCasterStat, HalveEnemyMagicDamage, AverageElementDefense, GunbladeChecksAccuracy, MaximumHitChecksAccuracy, DamageVarianceRadius, ProtectCharges, ShellCharges, ReflectCharges }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<BattleActionDamageFormula>(allowIntegerValues: false), new JsonStringEnumConverter<BattleActionStatusOperation>(allowIntegerValues: false), new JsonStringEnumConverter<DamageStage>(allowIntegerValues: false), new JsonStringEnumConverter<NativeEnemyType>(allowIntegerValues: false) }
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] Entry[] Formulas);
    private sealed record Entry([property: JsonRequired] byte AttackType, [property: JsonRequired] BattleActionDamageFormula Damage, [property: JsonRequired] BattleActionStatusOperation Statuses, BattleTargetMissingHpPower? TargetMissingHpPower);
    private sealed record DamageLimitDocument([property: JsonRequired] int SchemaVersion, [property: JsonRequired] int Maximum);
    private sealed record DamageStageDocument([property: JsonRequired] int SchemaVersion, [property: JsonRequired] DamageStage Stage, [property: JsonRequired] int Value, int? Multiplier, int? GuardianForce, byte? Element, uint? RequiredBattleStatus, byte? Command, byte? Action, int? KernelSection);
    private sealed record WeaponDamageDocument([property: JsonRequired] int SchemaVersion, [property: JsonRequired] NativeBattleWeaponDamageRules Rules);

    public static ResourceKey ValidateWeaponDamage(byte[] bytes) => ReadWeaponDamage(bytes, authored: true) switch
    {
        { IgnorePhysicalZombieMitigation: not null } => PhysicalZombieMitigation,
        { MagicBasePower: not null } => MagicBasePower,
        { TriggerPower: not null } => TriggerPower,
        { PhysicalBasePower: not null } => PhysicalBasePower,
        { PhysicalTriggerPower: not null } => PhysicalTriggerPower,
        { PhysicalElementAttack: not null } => PhysicalElementAttack,
        { AttackRandomBonus: not null } => AttackRandomBonus,
        { CoveredAttackScale: not null } => CoveredAttackScale,
        { WeaponSetupPower: not null } => WeaponSetupPower,
        _ => AttackStatus
    };

    public static byte[] ComposeWeaponDamage(IReadOnlyList<byte[]> contributions)
    {
        NativeBattleWeaponDamageRules rules = NativeBattleWeaponDamageRules.Compose(contributions.Select(bytes => ReadWeaponDamage(bytes, authored: true)).ToArray());
        return JsonSerializer.SerializeToUtf8Bytes(new WeaponDamageDocument(1, rules), Json);
    }

    internal static NativeBattleWeaponDamageRules? ReadWeaponDamage(ResourceService resources)
    {
        ResourceKey[] keys = [PhysicalZombieMitigation, MagicBasePower, TriggerPower, PhysicalBasePower, PhysicalTriggerPower, PhysicalElementAttack, AttackRandomBonus, CoveredAttackScale, AttackStatus, WeaponSetupPower];
        NativeBattleWeaponDamageRules[] selected = keys.Select(resources.ReadOptionalEncoded).OfType<byte[]>().Select(bytes => ReadWeaponDamage(bytes)).ToArray();
        return selected.Length == 0 ? null : NativeBattleWeaponDamageRules.Compose(selected);
    }

    private static NativeBattleWeaponDamageRules ReadWeaponDamage(byte[] bytes, bool authored = false)
    {
        WeaponDamageDocument? document = JsonSerializer.Deserialize<WeaponDamageDocument>(bytes, Json);
        if (document is not { SchemaVersion: 1, Rules: { } rules })
        {
            throw new InvalidDataException("A weapon damage document must select one supported formula stage.");
        }
        Array?[] stages = [rules.IgnorePhysicalZombieMitigation, rules.MagicBasePower, rules.TriggerPower, rules.PhysicalBasePower, rules.PhysicalTriggerPower, rules.PhysicalElementAttack, rules.AttackRandomBonus, rules.CoveredAttackScale, rules.AttackStatus, rules.WeaponSetupPower];
        if (stages.Count(value => value is not null) != 1)
        {
            throw new InvalidDataException("A weapon damage document must select one supported formula stage.");
        }
        rules.Validate();
        if (authored && stages.Any(stage => stage?.Length > 32))
        {
            throw new InvalidDataException("A weapon damage document permits up to 32 selectors.");
        }
        return rules;
    }

    public static ResourceKey ValidateDamageStage(byte[] bytes)
    {
        return ValidateDamageStage(bytes, out _);
    }

    public static ResourceKey ValidateDamageStage(byte[] bytes, out string? requiredCapability)
    {
        DamageStageDocument selected = ReadDamageStage(bytes);
        requiredCapability = selected.Stage switch
        {
            DamageStage.DamageVarianceRadius => DamageVarianceCapability,
            DamageStage.ProtectCharges or DamageStage.ShellCharges or DamageStage.ReflectCharges => BarrierChargesCapability,
            _ => null
        };
        return DamageStageKey(selected.Stage, selected.GuardianForce);
    }

    internal static NativeBattleDamageStages? ReadDamageStages(ResourceService resources)
    {
        DamageStageDocument? Read(DamageStage stage, int? guardianForce = null) => resources.ReadOptionalEncoded(DamageStageKey(stage, guardianForce)) is { } bytes ? ReadDamageStage(bytes, stage, guardianForce) : null;

        byte? Charges(DamageStage stage) => checked((byte?)Read(stage)?.Value);
        NativeBattleBarrierLimits barriers = new(Charges(DamageStage.ProtectCharges), Charges(DamageStage.ShellCharges), Charges(DamageStage.ReflectCharges));
        int? magic = Read(DamageStage.MagicPowerShift)?.Value;
        int? varianceRadius = Read(DamageStage.DamageVarianceRadius)?.Value;
        int? physicalDefenseBase = Read(DamageStage.PhysicalDefenseBase)?.Value;
        int? magicDefenseBase = Read(DamageStage.MagicDefenseBase)?.Value;
        int? gunbladeChecksAccuracy = Read(DamageStage.GunbladeChecksAccuracy)?.Value;
        int? maximumHitChecksAccuracy = Read(DamageStage.MaximumHitChecksAccuracy)?.Value;
        int? averageElementDefense = Read(DamageStage.AverageElementDefense)?.Value;
        int? doubleCasterStat = Read(DamageStage.MagicDoublesCasterStat)?.Value;
        int? halveEnemyMagicDamage = Read(DamageStage.HalveEnemyMagicDamage)?.Value;
        DamageStageDocument? shell = Read(DamageStage.ShellScale);
        int? spirit = Read(DamageStage.Vit0SpiritShift)?.Value;
        int? darkside = Read(DamageStage.DarksideMultiplier)?.Value;
        DamageStageDocument? protect = Read(DamageStage.ProtectScale);
        DamageStageDocument? cover = Read(DamageStage.CoverScale);
        int? angelWing = Read(DamageStage.AngelWingDamageMultiplier)?.Value;
        DamageStageDocument? statusAction = Read(DamageStage.StatusActionDamageMultiplier);
        int? physicalAuraPowerPercent = Read(DamageStage.PhysicalAuraPowerPercent)?.Value;
        int? sharedPhysicalAuraRandomBase = Read(DamageStage.SharedPhysicalAuraRandomBase)?.Value;
        int? kamikazeMaxHpMultiplier = Read(DamageStage.KamikazeMaxHpMultiplier)?.Value;
        DamageStageDocument? gunblade = Read(DamageStage.GunbladeSharedPhysical);
        int? legacyGunbladeVitalityShift = Read(DamageStage.LegacyGunbladeVitalityShift)?.Value;
        int? legacyGunbladeTimingBase = Read(DamageStage.LegacyGunbladeTimingBase)?.Value;
        BattleGuardianCurePower[] guardianCurePower = Enumerable.Range(0, 16).Select(gf => Read(DamageStage.GuardianCurePower, gf)).OfType<DamageStageDocument>().Select(stage => new BattleGuardianCurePower(stage.GuardianForce!.Value, stage.Value)).ToArray();
        BattleGuardianElementAttack[] guardianElementAttack = Enumerable.Range(0, 16).Select(gf => Read(DamageStage.GuardianElementAttack, gf)).OfType<DamageStageDocument>().Select(stage => new BattleGuardianElementAttack(stage.GuardianForce!.Value, stage.Element!.Value, checked((byte)stage.Value))).ToArray();
        BattleGuardianActionPower[] guardianActionPower = Enumerable.Range(0, 16).Select(gf => Read(DamageStage.GuardianActionPower, gf)).OfType<DamageStageDocument>().Select(stage => new BattleGuardianActionPower(stage.GuardianForce!.Value, stage.Command!.Value, stage.KernelSection!.Value, stage.Element!.Value, stage.Value)).ToArray();
        return barriers == default && magic is null && varianceRadius is null && shell is null && spirit is null && darkside is null && protect is null && cover is null && angelWing is null && statusAction is null && guardianCurePower.Length == 0 && guardianElementAttack.Length == 0 && guardianActionPower.Length == 0 && physicalAuraPowerPercent is null && sharedPhysicalAuraRandomBase is null && kamikazeMaxHpMultiplier is null && gunblade is null && legacyGunbladeVitalityShift is null && legacyGunbladeTimingBase is null
            && physicalDefenseBase is null && magicDefenseBase is null && doubleCasterStat is null && halveEnemyMagicDamage is null && averageElementDefense is null && maximumHitChecksAccuracy is null && gunbladeChecksAccuracy is null
            ? null : new(magic, ToScale(shell), spirit, darkside, ToScale(protect))
            {
                BarrierLimits = barriers,
                DamageVarianceRadius = varianceRadius,
                GunbladeChecksAccuracy = gunbladeChecksAccuracy.HasValue ? gunbladeChecksAccuracy.Value != 0 : null,
                MaximumHitChecksAccuracy = maximumHitChecksAccuracy.HasValue ? maximumHitChecksAccuracy.Value != 0 : null,
                AverageElementDefense = averageElementDefense.HasValue ? averageElementDefense.Value != 0 : null,
                PhysicalDefenseBase = physicalDefenseBase,
                MagicDefenseBase = magicDefenseBase,
                MagicDoublesCasterStat = doubleCasterStat.HasValue ? doubleCasterStat.Value != 0 : null,
                HalveEnemyMagicDamage = halveEnemyMagicDamage.HasValue ? halveEnemyMagicDamage.Value != 0 : null,
                GuardianCurePower = guardianCurePower.Length == 0 ? null : guardianCurePower,
                GuardianElementAttack = guardianElementAttack.Length == 0 ? null : guardianElementAttack,
                CoverScale = ToScale(cover),
                AngelWingDamageMultiplier = angelWing,
                StatusActionDamageMultiplier = statusAction is null ? null : new(statusAction.RequiredBattleStatus!.Value, statusAction.Command!.Value, statusAction.Action!.Value, checked((byte)statusAction.Value)),
                GuardianActionPower = guardianActionPower.Length == 0 ? null : guardianActionPower,
                PhysicalAuraPowerPercent = physicalAuraPowerPercent,
                SharedPhysicalAuraRandomBase = sharedPhysicalAuraRandomBase,
                KamikazeMaxHpMultiplier = kamikazeMaxHpMultiplier,
                GunbladeSharedPhysical = gunblade is null ? null : new(gunblade.Value, gunblade.Multiplier!.Value),
                LegacyGunbladeVitalityShift = legacyGunbladeVitalityShift,
                LegacyGunbladeTimingBase = legacyGunbladeTimingBase
            };

        static BattleDamageShiftScale? ToScale(DamageStageDocument? stage) => stage is null ? null : new(stage.Value, stage.Multiplier!.Value);
    }

    private static ResourceKey DamageStageKey(DamageStage stage, int? guardianForce = null)
    {
        string path = $"tables/native-damage-stage/{stage.ToString().ToLowerInvariant()}";
        return new(guardianForce is int gf ? $"{path}/{gf}" : path);
    }

    private static DamageStageDocument ReadDamageStage(byte[] bytes, DamageStage? expected = null, int? expectedGuardianForce = null)
    {
        DamageStageDocument? document = JsonSerializer.Deserialize<DamageStageDocument>(bytes, Json);
        if (document is not { SchemaVersion: 1 } || expected.HasValue && (document.Stage != expected || document.GuardianForce != expectedGuardianForce) ||
            document.Stage != DamageStage.StatusActionDamageMultiplier && (document.RequiredBattleStatus is not null || document.Action is not null) ||
            document.Stage is not (DamageStage.StatusActionDamageMultiplier or DamageStage.GuardianActionPower) && document.Command is not null ||
            document.Stage != DamageStage.GuardianActionPower && document.KernelSection is not null || document is not
            ({ Stage: DamageStage.MagicPowerShift, Value: 7 or 8, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.ShellScale or DamageStage.ProtectScale, Value: 1, Multiplier: 1, GuardianForce: null, Element: null } or
             { Stage: DamageStage.ShellScale or DamageStage.ProtectScale, Value: 2, Multiplier: 1 or 2 or 3, GuardianForce: null, Element: null } or
             { Stage: DamageStage.ProtectCharges or DamageStage.ShellCharges or DamageStage.ReflectCharges, Value: >= 0 and <= 255, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.DamageVarianceRadius, Value: >= 0 and <= 127, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.PhysicalDefenseBase or DamageStage.MagicDefenseBase, Value: >= 255 and <= 511, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.MagicDoublesCasterStat or DamageStage.HalveEnemyMagicDamage or DamageStage.AverageElementDefense or DamageStage.GunbladeChecksAccuracy or DamageStage.MaximumHitChecksAccuracy, Value: 0 or 1, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.CoverScale, Value: 0 or 1, Multiplier: 1, GuardianForce: null, Element: null } or
             { Stage: DamageStage.CoverScale, Value: 2, Multiplier: 1 or 2 or 3, GuardianForce: null, Element: null } or
             { Stage: DamageStage.AngelWingDamageMultiplier, Value: >= 1 and <= 5, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.StatusActionDamageMultiplier, Value: >= 1 and <= 5, Multiplier: null, GuardianForce: null, Element: null, RequiredBattleStatus: > 0, Command: not null, Action: not null } or
             { Stage: DamageStage.GuardianActionPower, Value: >= 1 and <= 255, Multiplier: null, GuardianForce: >= 0 and <= 15, Element: > 0, Command: not null, KernelSection: >= 0 and <= 255 } or
             { Stage: DamageStage.Vit0SpiritShift, Value: >= 0 and <= 8, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.PhysicalAuraPowerPercent, Value: >= 100 and <= 200, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.SharedPhysicalAuraRandomBase, Value: >= 240 and <= 511, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.KamikazeMaxHpMultiplier, Value: >= 1 and <= 5, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.GunbladeSharedPhysical, Value: >= 1 and <= 8, Multiplier: >= 256 and <= 512, GuardianForce: null, Element: null } or
             { Stage: DamageStage.LegacyGunbladeVitalityShift, Value: >= 0 and <= 8, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.LegacyGunbladeTimingBase, Value: >= 1 and <= 8, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.DarksideMultiplier, Value: >= 1 and <= 4, Multiplier: null, GuardianForce: null, Element: null } or
             { Stage: DamageStage.GuardianCurePower, Value: >= 1 and <= 32, Multiplier: null, GuardianForce: >= 0 and <= 15, Element: null } or
             { Stage: DamageStage.GuardianElementAttack, Value: >= 1 and <= 255, Multiplier: null, GuardianForce: >= 0 and <= 15, Element: 1 or 2 or 4 or 8 or 16 or 32 or 64 or 128 }))
        {
            throw new InvalidDataException("A damage stage document must select a supported native stage and valid integer operands.");
        }
        if (document.RequiredBattleStatus is uint status && !System.Numerics.BitOperations.IsPow2(status))
        {
            throw new InvalidDataException("A status action multiplier requires a single native battle status bit.");
        }
        return document;
    }

    internal static IReadOnlyDictionary<byte, BattleActionFormula> Read(ResourceService resources)
    {
        return resources.ReadOptionalEncoded(Key) is { } bytes ? Read(bytes) : new Dictionary<byte, BattleActionFormula>();
    }

    public static byte[] ValidateDocument(byte[] bytes)
    {
        _ = Read(bytes);
        return bytes;
    }

    public static byte[] ComposeFormulas(IReadOnlyList<byte[]> documents)
    {
        if (documents.Count == 1)
        {
            return ValidateDocument(documents[0]);
        }
        Dictionary<byte, Entry> selected = [];
        foreach (byte[] bytes in documents)
        {
            foreach ((byte type, BattleActionFormula formula) in Read(bytes))
            {
                selected.TryAdd(type, new(type, formula.Damage, formula.Statuses, formula.TargetMissingHpPower));
            }
        }
        return JsonSerializer.SerializeToUtf8Bytes(new Document(1, selected.Values.OrderBy(entry => entry.AttackType).ToArray()), Json);
    }

    internal static int? ReadPrimaryDamageLimit(ResourceService resources)
    {
        return resources.ReadOptionalEncoded(PrimaryDamageLimit) is { } bytes ? ReadPrimaryDamageLimit(bytes) : null;
    }

    public static byte[] ValidatePrimaryDamageLimit(byte[] bytes)
    {
        _ = ReadPrimaryDamageLimit(bytes);
        return bytes;
    }

    private static int ReadPrimaryDamageLimit(byte[] bytes)
    {
        DamageLimitDocument? document = JsonSerializer.Deserialize<DamageLimitDocument>(bytes, Json);
        if (document is not { SchemaVersion: 1, Maximum: >= 1 and <= ushort.MaxValue })
        {
            throw new InvalidDataException("A primary damage limit requires schema version 1 and a maximum between 1 and 65535.");
        }
        return document.Maximum;
    }

    private static IReadOnlyDictionary<byte, BattleActionFormula> Read(byte[] bytes)
    {
        Document? document = JsonSerializer.Deserialize<Document>(bytes, Json);
        if (document is not { SchemaVersion: 1, Formulas.Length: > 0 and <= 221 })
        {
            throw new InvalidDataException("A battle action formula document requires schema version 1 and at least one unused attack type binding.");
        }
        Dictionary<byte, BattleActionFormula> result = [];
        foreach (Entry entry in document.Formulas)
        {
            if (entry is null || entry.AttackType is not (30 or 31 or >= 37) || !result.TryAdd(entry.AttackType, new(entry.Damage, entry.Statuses) { TargetMissingHpPower = entry.TargetMissingHpPower }))
            {
                throw new InvalidDataException("Battle action formula bindings require distinct empty dispatch types 30, 31 or 37 through 255.");
            }
            entry.TargetMissingHpPower?.Validate();
        }
        return result;
    }
}
