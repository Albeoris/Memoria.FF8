using System.Collections.ObjectModel;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public enum NativeStartupRule
{
    SkipPublisherMovie,
    SkipSquareLogo,
    SkipCreditsPause,
    SkipCreditsImages
}

public enum NativeGameplaySetting
{
    DrawBonus,
    ApMultiplier,
    ExperienceMultiplier,
    GuardianExperienceMultiplier,
    UnlimitedMagic,
    MaximumDamage,
    RareItemFirst,
    RareItemSecond,
    RareItemThird,
    RareItemFourth,
    UnrestrictedScanRotation,
    UseStandardScan,
    RevealScanAffinities,
    UseExpandedEnemyTypes,
    UseRegularRenzokukenAgainstStoppedTargets,
    SharedExperienceScaleLimit,
    ExperienceBoostPassiveMask,
    ExperienceBlockPassiveMask,
    UseSavedExperienceSetting,
    MugRateGuardianForce,
    MugRateGuardianForceMultiplier,
    GuaranteedMugCharacter,
    DuelTimerWeapon,
    DuelTimerRawBonus,
    DuelManualLearnedMask,
    ShotTimerWeapon,
    ShotTimerRawBonus,
    CrisisLevelOneGuardianForce,
    ScanHiddenHpModel,
    PermanentStatIncrement,
    BattleMinorRevivalDivisor,
    FieldMagicRevivalDivisor,
    FieldItemRevivalDivisor,
    AngeloSearchSuccessText,
    DeathResistanceGuardianForce,
    DeathResistanceBonus,
    HonorDuelFinisherFlag,
    DisablePauseDuringDuel,
    AiAddRandomOnOperand203,
    UseCrtBattleRandom,
    ShowStatusImmunityFeedback,
    MultiItemCommand,
    IndividualBattleExperience,
    ReserveExperienceDivisor,
    GuardianExperienceBelowOwnerLevel,
    ForceLimitOncePerTurn,
    ProtectedCommonCardMaximumId,
    CountFieldItemTransfers,
    UseTripleTriadTurnClock,
    UseTripleTriadRandomLevel,
    PresentTargetlessActionFailure,
    UsePreMitigationReturnDamage,
    UsePoisonElementalAffinity,
    ConsumeReflectOnBounce,
    UseSummonItemPowerForGuardianRecovery,
    DuelChordWindowPolls
}

public sealed record NativeGameplayOverride([property: JsonRequired] NativeGameplaySetting Setting, [property: JsonRequired] decimal Value);

/// <summary>Startup and tuning contributions from active native packages.</summary>
public sealed record NativeGameplayRules(IReadOnlySet<NativeStartupRule> Startup, IReadOnlyDictionary<NativeGameplaySetting, (decimal Value, string Owner)> Tuning, IReadOnlySet<string> PackageIds)
{
    public NativeSlotsPolicy? Slots { get; init; }
    public string? SlotsOwnerName { get; init; }
    public NativeEquipmentStatBonuses? EquipmentStatBonuses { get; init; }
    public NativeCardRateRule? CardRate { get; init; }
    public NativeEscapeHealthRule? EscapeHealth { get; init; }
    public NativeDevourHpRule? DevourHp { get; init; }
    public NativeHealingStatRule? HealingStat { get; init; }
    public NativeSharedExperienceRule? SharedExperienceOnDefeat { get; init; }

    internal const string Contract = "native-gameplay-rules-v1";
    internal const string MultiItemCapability = "native-battle-multi-item-v1";
    internal const string HealingStatCapability = "native-healing-stat-v1";
    internal const string LimitTurnPolicyCapability = "native-limit-turn-policy-v1";
    internal const string CardProtectionCapability = "native-card-protection-v1";
    internal const string TripleTriadTurnClockCapability = "native-triple-triad-turn-clock-v1";
    internal const string TripleTriadRandomLevelCapability = "native-triple-triad-random-level-v1";
    internal const string ConsumableReflectCapability = "native-consumable-reflect-v1";
    internal const string SummonItemRecoveryCapability = "native-summon-item-guardian-recovery-v1";
    internal const string TargetlessActionFailureCapability = "native-targetless-action-failure-v1";
    internal const string ReturnDamageRoutingCapability = "native-return-damage-routing-v1";
    internal const string PoisonElementalAffinityCapability = "native-poison-elemental-affinity-v1";
    internal const string ExperienceDistributionCapability = "native-experience-distribution-v1";
    internal const string CountedFieldItemsCapability = "native-counted-field-items-v1";
    public const string PayloadPath = "gameplay/rules.json";
    internal const string InvalidDocument = "Memoria.InvalidGameplayRules";
    private const int MaximumBytes = 64 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        Converters =
        {
            new JsonStringEnumConverter<NativeStartupRule>(allowIntegerValues: false),
            new JsonStringEnumConverter<NativeGameplaySetting>(allowIntegerValues: false),
            new JsonStringEnumConverter<NativeEquipmentBonusStat>(allowIntegerValues: false)
        }
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, IReadOnlyList<NativeStartupRule>? Startup, IReadOnlyList<NativeGameplayOverride>? Tuning, NativeSlotsPolicy? Slots = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] ImmutableArray<NativeEquipmentStatBonus> EquipmentStatBonuses = default, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeCardRateRule? CardRate = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeDevourHpRule? DevourHp = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeSharedExperienceRule? SharedExperienceOnDefeat = null, NativeEscapeHealthRule? EscapeHealth = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeHealingStatRule? HealingStat = null);

    private static bool IsInput(ModFile file)
    {
        return file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase));
    }

    internal static byte[] Encode(IReadOnlyList<NativeStartupRule> startup, IReadOnlyList<NativeGameplayOverride> tuning)
    {
        return JsonSerializer.SerializeToUtf8Bytes(new Document(1, startup, tuning), Json);
    }

    public static bool TryPrepare(ModCatalogSnapshot catalog, out NativeGameplayRules rules, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedNativeGameplayRules is { } prepared)
        {
            rules = prepared;
            diagnostics = [];
            return true;
        }

        HashSet<NativeStartupRule> startup = [];
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<NativeGameplaySetting, (decimal Value, string Owner)> tuning = [];
        List<ModDiagnostic> errors = [];
        List<(string Owner, NativeSlotsPolicy Policy)> slots = [];
        Dictionary<(byte CharacterId, byte WeaponId, NativeEquipmentBonusStat Stat), NativeEquipmentStatBonus> equipment = [];
        NativeCardRateRule? cardRate = null;
        NativeEscapeHealthRule? escapeHealth = null;
        NativeDevourHpRule? devourHp = null;
        NativeHealingStatRule? healingStat = null;
        NativeSharedExperienceRule? sharedExperience = null;
        Dictionary<string, ModPackage> packages = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var group in catalog.Files.Where(IsInput).Where(file => packages.ContainsKey(file.PackageId)).GroupBy(file => file.PackageId, StringComparer.OrdinalIgnoreCase))
        {
            ModPackage package = packages[group.Key];
            HashSet<NativeStartupRule> startupLayer = [];
            Dictionary<NativeGameplaySetting, decimal> tuningLayer = [];
            Dictionary<(byte CharacterId, byte WeaponId, NativeEquipmentBonusStat Stat), NativeEquipmentStatBonus> equipmentLayer = [];
            NativeCardRateRule? cardRateLayer = null;
            NativeEscapeHealthRule? escapeHealthLayer = null;
            NativeDevourHpRule? devourHpLayer = null;
            NativeHealingStatRule? healingStatLayer = null;
            NativeSharedExperienceRule? sharedExperienceLayer = null;
            foreach (ModFile file in group)
            {
                try
                {
                    if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                    {
                        throw new InvalidDataException("Gameplay rules require a native mod descriptor.");
                    }
                    if (file.AbsolutePath is { } expected && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != expected)
                    {
                        throw new InvalidDataException("Gameplay rules must be inside their mod directory.");
                    }
                    Document source = Read(file);
                    if (source.Slots is { } slotsLayer)
                    {
                        slotsLayer.Validate();
                        slots.Add((package.Name, slotsLayer));
                    }
                    if (!source.EquipmentStatBonuses.IsDefault)
                    {
                        new NativeEquipmentStatBonuses(source.EquipmentStatBonuses).Validate();
                        foreach (NativeEquipmentStatBonus entry in source.EquipmentStatBonuses)
                        {
                            var key = (entry.CharacterId, entry.WeaponId, entry.Stat);
                            if (equipmentLayer.TryGetValue(key, out NativeEquipmentStatBonus previous) && previous.Amount != entry.Amount)
                            {
                                throw new InvalidDataException($"Conflicting equipment bonus for character {entry.CharacterId}, weapon {entry.WeaponId} and {entry.Stat}.");
                            }
                            equipmentLayer[key] = entry;
                        }
                    }
                    if (source.CardRate is { } card && cardRateLayer is not null && cardRateLayer != card || source.DevourHp is { } hp && devourHpLayer is not null && devourHpLayer != hp)
                    {
                        throw new InvalidDataException("Conflicting special action rules in one package.");
                    }
                    if (source.SharedExperienceOnDefeat is { } experience && sharedExperienceLayer is not null && sharedExperienceLayer != experience)
                    {
                        throw new InvalidDataException("Conflicting shared experience rules in one package.");
                    }
                    source.CardRate?.Validate();
                    if (source.EscapeHealth is { } escape)
                    {
                        escape.Validate();
                        if (escapeHealthLayer is not null && escapeHealthLayer != escape)
                        {
                            throw new InvalidDataException("A package specifies conflicting health-scaled escape thresholds.");
                        }
                        escapeHealthLayer = escape;
                    }
                    source.DevourHp?.Validate();
                    if (source.HealingStat is { } healing)
                    {
                        healing.Validate();
                        if (healingStatLayer is not null && healingStatLayer != healing)
                        {
                            throw new InvalidDataException("A package specifies conflicting healing statistic rules.");
                        }
                        healingStatLayer = healing;
                    }
                    cardRateLayer ??= source.CardRate;
                    devourHpLayer ??= source.DevourHp;
                    source.SharedExperienceOnDefeat?.Validate();
                    sharedExperienceLayer ??= source.SharedExperienceOnDefeat;
                    startupLayer.UnionWith(source.Startup ?? []);
                    foreach (NativeGameplayOverride rule in source.Tuning ?? [])
                    {
                        if (tuningLayer.TryGetValue(rule.Setting, out decimal previous) && previous != rule.Value)
                        {
                            throw new InvalidDataException($"Conflicting gameplay rule '{rule.Setting}' in '{package.Name}'.");
                        }
                        tuningLayer[rule.Setting] = rule.Value;
                    }
                }
                catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
                {
                    errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
                }
            }

            try
            {
                // A probability table is one operation. Resolve its complete four-slot assignment together.
                int probabilityFields = tuningLayer.Keys.Count(IsRareItemField);
                if (probabilityFields is > 0 and < 4)
                {
                    throw new InvalidDataException("Rare Item rules require all four selection probabilities.");
                }
                GameplayTuning effective = new();
                foreach ((NativeGameplaySetting setting, decimal value) in tuningLayer)
                {
                    effective = Apply(effective, setting, value);
                }
                effective.Validate();
            }
            catch (Exception exception) when (exception is InvalidDataException or OverflowException)
            {
                errors.Add(new(InvalidDocument, exception.Message, package.Id, group.First().RelativePath));
            }
            startup.UnionWith(startupLayer);
            foreach ((NativeGameplaySetting setting, decimal value) in tuningLayer)
            {
                tuning.TryAdd(setting, (value, package.Name));
            }
            foreach (var (key, entry) in equipmentLayer)
            {
                equipment.TryAdd(key, entry);
            }
            cardRate ??= cardRateLayer;
            escapeHealth ??= escapeHealthLayer;
            devourHp ??= devourHpLayer;
            healingStat ??= healingStatLayer;
            sharedExperience ??= sharedExperienceLayer;
            owners.Add(package.Id);
        }
        diagnostics = errors.AsReadOnly();
        rules = new(startup, new ReadOnlyDictionary<NativeGameplaySetting, (decimal Value, string Owner)>(tuning), owners)
        {
            Slots = slots.Count == 0 ? null : new NativeSlotsPolicy
            {
                DefaultThresholds = slots.Select(layer => layer.Policy.DefaultThresholds).FirstOrDefault(thresholds => thresholds is not null),
                WeaponBuckets = slots.SelectMany(layer => layer.Policy.WeaponBuckets).DistinctBy(rule => rule.WeaponId).OrderBy(rule => rule.WeaponId).ToImmutableArray(),
                LevelOverrides = slots.SelectMany(layer => layer.Policy.LevelOverrides).DistinctBy(rule => rule.WeaponId).OrderBy(rule => rule.WeaponId).ToImmutableArray()
            },
            SlotsOwnerName = slots.Count == 0 ? null : slots[0].Owner,
            EquipmentStatBonuses = equipment.Count == 0 ? null : new(equipment.Values.OrderBy(entry => entry.CharacterId).ThenBy(entry => entry.WeaponId).ThenBy(entry => entry.Stat).ToImmutableArray()),
            CardRate = cardRate,
            EscapeHealth = escapeHealth,
            DevourHp = devourHp,
            HealingStat = healingStat,
            SharedExperienceOnDefeat = sharedExperience
        };
        return errors.Count == 0;
    }

    private static Document Read(ModFile file)
    {
        if (file.ContentStamp is { Length: > MaximumBytes })
        {
            throw new InvalidDataException("A gameplay rule document exceeds its size limit.");
        }
        byte[] content = file.ReadBytes();
        if (content.Length > MaximumBytes)
        {
            throw new InvalidDataException("A gameplay rule document exceeds its size limit.");
        }
        Document? source = JsonSerializer.Deserialize<Document>(content, Json);
        if (source is not { SchemaVersion: 1 } || (source.Startup?.Count ?? 0) + (source.Tuning?.Count ?? 0) == 0 && source.Slots is null && source.EquipmentStatBonuses.IsDefault && source.CardRate is null && source.DevourHp is null && source.SharedExperienceOnDefeat is null && source.EscapeHealth is null && source.HealingStat is null
            || source.Startup is { } startup && (startup.Distinct().Count() != startup.Count)
            || source.Tuning is { } changes && (changes.Any(rule => rule is null) || changes.Select(rule => rule.Setting).Distinct().Count() != changes.Count))
        {
            throw new InvalidDataException("A gameplay rule document needs schema version 1 and distinct supported startup or gameplay operations.");
        }
        return source;
    }

    public static string SettingField(NativeGameplaySetting setting)
    {
        return IsRareItemField(setting) ? nameof(GameplayTuning.RareItem) : setting.ToString();
    }

    private static bool IsRareItemField(NativeGameplaySetting setting)
    {
        return setting is NativeGameplaySetting.RareItemFirst or NativeGameplaySetting.RareItemSecond or NativeGameplaySetting.RareItemThird or NativeGameplaySetting.RareItemFourth;
    }

    public static GameplayTuning Apply(GameplayTuning tuning, NativeGameplaySetting setting, decimal value)
    {
        return setting switch
        {
            NativeGameplaySetting.DrawBonus => tuning with { DrawBonus = Integer(value) },
            NativeGameplaySetting.ApMultiplier => tuning with { ApMultiplier = Integer(value) },
            NativeGameplaySetting.ExperienceMultiplier => tuning with { ExperienceMultiplier = Integer(value) },
            NativeGameplaySetting.GuardianExperienceMultiplier => tuning with { GuardianExperienceMultiplier = Integer(value) },
            NativeGameplaySetting.UnlimitedMagic => tuning with { UnlimitedMagic = Boolean(value) },
            NativeGameplaySetting.MaximumDamage => tuning with { MaximumDamage = Integer(value) },
            NativeGameplaySetting.UnrestrictedScanRotation => tuning with { UnrestrictedScanRotation = Boolean(value) },
            NativeGameplaySetting.UseStandardScan => tuning with { UseStandardScan = Boolean(value) },
            NativeGameplaySetting.RevealScanAffinities => tuning with { RevealScanAffinities = Boolean(value) },
            NativeGameplaySetting.UseExpandedEnemyTypes => tuning with { UseExpandedEnemyTypes = Boolean(value) },
            NativeGameplaySetting.UseRegularRenzokukenAgainstStoppedTargets => tuning with { UseRegularRenzokukenAgainstStoppedTargets = Boolean(value) },
            NativeGameplaySetting.CountFieldItemTransfers => tuning with { CountFieldItemTransfers = Boolean(value) },
            NativeGameplaySetting.UseTripleTriadTurnClock => tuning with { UseTripleTriadTurnClock = Boolean(value) },
            NativeGameplaySetting.UseTripleTriadRandomLevel => tuning with { UseTripleTriadRandomLevel = Boolean(value) },
            NativeGameplaySetting.UseSummonItemPowerForGuardianRecovery => tuning with { UseSummonItemPowerForGuardianRecovery = Boolean(value) },
            NativeGameplaySetting.ConsumeReflectOnBounce => tuning with { ConsumeReflectOnBounce = Boolean(value) },
            NativeGameplaySetting.PresentTargetlessActionFailure => tuning with { PresentTargetlessActionFailure = Boolean(value) },
            NativeGameplaySetting.UsePreMitigationReturnDamage => tuning with { UsePreMitigationReturnDamage = Boolean(value) },
            NativeGameplaySetting.UsePoisonElementalAffinity => tuning with { UsePoisonElementalAffinity = Boolean(value) },
            NativeGameplaySetting.SharedExperienceScaleLimit => tuning with { SharedExperienceScaleLimit = Integer(value) },
            NativeGameplaySetting.IndividualBattleExperience => tuning with { IndividualBattleExperience = Boolean(value) },
            NativeGameplaySetting.ReserveExperienceDivisor => tuning with { ReserveExperienceDivisor = Integer(value) },
            NativeGameplaySetting.GuardianExperienceBelowOwnerLevel => tuning with { GuardianExperienceBelowOwnerLevel = Boolean(value) },
            NativeGameplaySetting.ExperienceBoostPassiveMask => tuning with { ExperienceBoostPassiveMask = checked((uint)Integer(value)) },
            NativeGameplaySetting.ExperienceBlockPassiveMask => tuning with { ExperienceBlockPassiveMask = checked((uint)Integer(value)) },
            NativeGameplaySetting.UseSavedExperienceSetting => tuning with { UseSavedExperienceSetting = Boolean(value) },
            NativeGameplaySetting.MugRateGuardianForce => tuning with { MugRateGuardianForce = Integer(value) },
            NativeGameplaySetting.MugRateGuardianForceMultiplier => tuning with { MugRateGuardianForceMultiplier = Integer(value) },
            NativeGameplaySetting.GuaranteedMugCharacter => tuning with { GuaranteedMugCharacter = Integer(value) },
            NativeGameplaySetting.DuelTimerWeapon => tuning with { DuelTimerWeapon = Integer(value) },
            NativeGameplaySetting.DuelTimerRawBonus => tuning with { DuelTimerRawBonus = Integer(value) },
            NativeGameplaySetting.DuelChordWindowPolls => tuning with { DuelChordWindowPolls = Integer(value) },
            NativeGameplaySetting.DuelManualLearnedMask => tuning with { DuelManualLearnedMask = checked((ushort)Integer(value)) },
            NativeGameplaySetting.HonorDuelFinisherFlag => tuning with { HonorDuelFinisherFlag = Boolean(value) },
            NativeGameplaySetting.DisablePauseDuringDuel => tuning with { DisablePauseDuringDuel = Boolean(value) },
            NativeGameplaySetting.ForceLimitOncePerTurn => tuning with { ForceLimitOncePerTurn = Boolean(value) },
            NativeGameplaySetting.ProtectedCommonCardMaximumId => tuning with { ProtectedCommonCardMaximumId = Integer(value) },
            NativeGameplaySetting.AiAddRandomOnOperand203 => tuning with { AiAddRandomOnOperand203 = Boolean(value) },
            NativeGameplaySetting.UseCrtBattleRandom => tuning with { UseCrtBattleRandom = Boolean(value) },
            NativeGameplaySetting.ShowStatusImmunityFeedback => tuning with { ShowStatusImmunityFeedback = Boolean(value) },
            NativeGameplaySetting.MultiItemCommand => tuning with { MultiItemCommand = Integer(value) },
            NativeGameplaySetting.ShotTimerWeapon => tuning with { ShotTimerWeapon = Integer(value) },
            NativeGameplaySetting.ShotTimerRawBonus => tuning with { ShotTimerRawBonus = Integer(value) },
            NativeGameplaySetting.CrisisLevelOneGuardianForce => tuning with { CrisisLevelOneGuardianForce = Integer(value) },
            NativeGameplaySetting.ScanHiddenHpModel => tuning with { ScanHiddenHpModel = checked((byte)Integer(value)) },
            NativeGameplaySetting.PermanentStatIncrement => tuning with { PermanentStatIncrement = Integer(value) },
            NativeGameplaySetting.BattleMinorRevivalDivisor => tuning with { BattleMinorRevivalDivisor = Integer(value) },
            NativeGameplaySetting.FieldMagicRevivalDivisor => tuning with { FieldMagicRevivalDivisor = Integer(value) },
            NativeGameplaySetting.FieldItemRevivalDivisor => tuning with { FieldItemRevivalDivisor = Integer(value) },
            NativeGameplaySetting.AngeloSearchSuccessText => tuning with { AngeloSearchSuccessText = checked((byte)Integer(value)) },
            NativeGameplaySetting.DeathResistanceGuardianForce => tuning with { DeathResistanceGuardianForce = Integer(value) },
            NativeGameplaySetting.DeathResistanceBonus => tuning with { DeathResistanceBonus = Integer(value) },
            NativeGameplaySetting.RareItemFirst => tuning with { RareItem = tuning.RareItem with { First = value } },
            NativeGameplaySetting.RareItemSecond => tuning with { RareItem = tuning.RareItem with { Second = value } },
            NativeGameplaySetting.RareItemThird => tuning with { RareItem = tuning.RareItem with { Third = value } },
            NativeGameplaySetting.RareItemFourth => tuning with { RareItem = tuning.RareItem with { Fourth = value } },
            _ => throw new InvalidDataException($"Unsupported gameplay setting '{setting}'.")
        };
    }

    private static int Integer(decimal value)
    {
        return value == decimal.Truncate(value) ? checked((int)value) : throw new InvalidDataException("An integer gameplay rule requires a whole number.");
    }

    private static bool Boolean(decimal value)
    {
        return value is 0 or 1 ? value == 1 : throw new InvalidDataException("A boolean gameplay rule requires zero or one.");
    }
}
