using System.Text.Json;
using System.Text.Json.Serialization;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public sealed record BattleStatusTimingMods(BattleStatusTimingPolicy? Policy, IReadOnlySet<string> PackageIds)
{
    internal const string EnemyStatusProtectionCapability = "native-enemy-status-protection-v1";
    internal const string ClassicWaitConfigCapability = "native-classic-wait-config-v1";
    internal const string Contract = "native-status-timing-v1";
    public const string PayloadPath = "gameplay/status-timing.json";
    private const int MaximumSize = 32 * 1024;
    private const string InvalidDocument = "Memoria.InvalidBattleStatusTiming";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, BattleFatigueRule? Fatigue, BattleAutoRegenRule? AutoRegen, bool? PreserveCurseWhenIncapacitated,
        BattleAtbTimingRule? Atb, BattleStatusDurationRule? StatusDuration, BattleSummonTimingRule? Summon, BattleWaitTimingRule? Wait, BattleAutoStatusRule[]? AutoStatuses,
        BattleInitialAtbRule? InitialAtb, BattleAutoBerserkRule? AutoBerserk, bool? InclusiveLowHitPointThreshold, bool? HideCurseInJunctionDefense, BattleDoubleStatusRule? DoubleStatus, BattleStatusProtectionRule? StatusProtection, uint[]? SuppressLevelUpBonusFlags, BattleRegenAmountRule? RegenAmount, BattlePoisonMitigationRule? PoisonMitigation, BattleEnemyCounterStatusRule? EnemyCounterStatus, int? ReturnDamageDivisor, BattleEnemyFormationHpRule[]? EnemyFormationHp, bool? AllowMagicalAuraAndCurseTogether, int[]? AutoPotionHighMissingHpItems, bool? ReadEnemyVitZeroResistance, uint? CardImmunityMask, uint? DevourImmunityMask, ushort? ClearBattleExitSavedStatuses, BattleGuardianStatusChanceRule? GuardianStatusChance, uint? EnemyCriticalStatusMask, bool? ShowStatusDuringEffects, EnemyStatusProtectionSource? EnemyStatusProtection);

    internal static bool ValidateCompatibilityDocuments(ModCatalogSnapshot catalog, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        return Read(catalog, resolveReferencedTables: false, out _, out diagnostics);
    }

    public static bool TryPrepare(ModCatalogSnapshot catalog, out BattleStatusTimingMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        return Read(catalog, resolveReferencedTables: true, out result, out diagnostics);
    }

    private static bool Read(ModCatalogSnapshot catalog, bool resolveReferencedTables, out BattleStatusTimingMods result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedBattleStatusTimingMods is { } prepared)
        {
            result = prepared;
            diagnostics = [];
            return true;
        }
        Dictionary<string, ModPackage> packages = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        BattleFatigueRule? fatigue = null;
        BattleAutoRegenRule? autoRegen = null;
        bool? preserveCurse = null;
        BattleAtbTimingRule? atb = null;
        BattleStatusDurationRule? duration = null;
        BattleSummonTimingRule? summon = null;
        BattleWaitTimingRule? wait = null;
        BattleInitialAtbRule? initialAtb = null;
        BattleAutoBerserkRule? autoBerserk = null;
        bool? inclusiveLowHp = null;
        bool? hideCurseInJunctionDefense = null;
        BattleDoubleStatusRule? doubleStatus = null;
        BattleStatusProtectionRule? statusProtection = null;
        uint suppressedLevelUpBonuses = 0;
        BattleRegenAmountRule? regenAmount = null;
        BattlePoisonMitigationRule? poisonMitigation = null;
        uint? counterBattleStatuses = null;
        ushort? counterSavedStatuses = null;
        int? returnDamageDivisor = null;
        bool? allowMagicalAuraAndCurseTogether = null;
        int[]? autoPotionHighMissingHpItems = null;
        bool? readEnemyVitZeroResistance = null;
        uint? cardImmunityMask = null;
        uint? devourImmunityMask = null;
        ushort? clearBattleExitSavedStatuses = null;
        BattleGuardianStatusChanceRule? guardianStatusChance = null;
        uint? enemyCriticalStatusMask = null;
        bool? showStatusDuringEffects = null;
        Dictionary<uint, BattleEnemyStatusProtectionRule> enemyStatusProtections = [];
        Dictionary<byte, BattleEnemyFormationHpRule> enemyFormationHp = [];
        Dictionary<uint, BattleAutoStatusRule> autoStatuses = [];
        HashSet<string> owners = new(StringComparer.OrdinalIgnoreCase);
        HashSet<(string PackageId, string Rule)> declarations = [];
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.Files.Where(IsInput))
        {
            if (!packages.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("Battle status timing rules require a native mod descriptor.");
                }
                if (file.AbsolutePath is { } expected && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != expected)
                {
                    throw new InvalidDataException("Battle status timing rules must stay inside their mod directory.");
                }
                if (file.ContentStamp is { Length: > MaximumSize })
                {
                    throw new InvalidDataException("Battle status timing rules exceed their document size limit.");
                }
                byte[] source = file.ReadBytes();
                Document? document = source.Length <= MaximumSize ? JsonSerializer.Deserialize<Document>(source, Json) : null;
                if (document is not { SchemaVersion: 1 } || document is { Fatigue: null, AutoRegen: null, PreserveCurseWhenIncapacitated: null, Atb: null, StatusDuration: null, Summon: null, Wait: null, AutoStatuses: null or { Length: 0 }, InitialAtb: null, AutoBerserk: null, InclusiveLowHitPointThreshold: null, HideCurseInJunctionDefense: null, DoubleStatus: null, StatusProtection: null, SuppressLevelUpBonusFlags: null or { Length: 0 }, RegenAmount: null, PoisonMitigation: null, EnemyCounterStatus: null, ReturnDamageDivisor: null, EnemyFormationHp: null or { Length: 0 }, AllowMagicalAuraAndCurseTogether: null, AutoPotionHighMissingHpItems: null or { Length: 0 }, ReadEnemyVitZeroResistance: null, CardImmunityMask: null, DevourImmunityMask: null, ClearBattleExitSavedStatuses: null, GuardianStatusChance: null, EnemyCriticalStatusMask: null, ShowStatusDuringEffects: null, EnemyStatusProtection: null })
                {
                    throw new InvalidDataException("Battle status timing requires bounded schema version 1 rule definitions.");
                }
                document.Fatigue?.Validate();
                document.AutoRegen?.Validate();
                document.Atb?.Validate();
                document.StatusDuration?.Validate();
                document.Summon?.Validate();
                document.InitialAtb?.Validate();
                document.AutoBerserk?.Validate();
                document.DoubleStatus?.Validate();
                document.StatusProtection?.Validate();
                if (document.EnemyStatusProtection is { } protection)
                {
                    protection.Validate();
                    BattleEnemyStatusProtectionRule? resolved = resolveReferencedTables ? protection.Read(catalog, file) : null;
                    for (uint remaining = protection.BattleStatusMask; remaining != 0; remaining &= remaining - 1)
                    {
                        uint bit = remaining & (0u - remaining);
                        if (!declarations.Add((package.Id, $"EnemyStatusProtection.{bit}")))
                        {
                            throw new InvalidDataException($"'{package.Name}' declares enemy status protection more than once for the same status.");
                        }
                        if (resolved is not null && enemyStatusProtections.TryAdd(bit, resolved with { BattleStatusMask = bit }))
                        {
                            owners.Add(package.Id);
                        }
                    }
                }
                document.RegenAmount?.Validate();
                document.PoisonMitigation?.Validate();
                document.EnemyCounterStatus?.Validate();
                document.GuardianStatusChance?.Validate();
                if (document.EnemyCriticalStatusMask is uint criticalMask && !System.Numerics.BitOperations.IsPow2(criticalMask))
                {
                    throw new InvalidDataException("An enemy critical rule requires a single battle status bit.");
                }
                if ((document.ClearBattleExitSavedStatuses.GetValueOrDefault() & ~0x1C98) != 0)
                {
                    throw new InvalidDataException("Battle exit status cleanup requires supported temporary marker bits.");
                }
                if (document.CardImmunityMask is uint cardMask && !System.Numerics.BitOperations.IsPow2(cardMask)
                    || document.DevourImmunityMask is uint devourMask && !System.Numerics.BitOperations.IsPow2(devourMask))
                {
                    throw new InvalidDataException("Card and Devour immunity rules require a single battle status bit each.");
                }
                if (document.ReturnDamageDivisor is < 1 or > 16)
                {
                    throw new InvalidDataException("Return Damage requires a supported retained damage divisor.");
                }
                SelectRule(nameof(Document.Fatigue), document.Fatigue, ref fatigue);
                SelectRule(nameof(Document.AutoRegen), document.AutoRegen, ref autoRegen);
                SelectRule(nameof(Document.PreserveCurseWhenIncapacitated), document.PreserveCurseWhenIncapacitated, ref preserveCurse);
                SelectRule(nameof(Document.Atb), document.Atb, ref atb);
                SelectRule(nameof(Document.StatusDuration), document.StatusDuration, ref duration);
                SelectRule(nameof(Document.Summon), document.Summon, ref summon);
                SelectRule(nameof(Document.Wait), document.Wait, ref wait);
                SelectRule(nameof(Document.InitialAtb), document.InitialAtb, ref initialAtb);
                SelectRule(nameof(Document.AutoBerserk), document.AutoBerserk, ref autoBerserk);
                SelectRule(nameof(Document.InclusiveLowHitPointThreshold), document.InclusiveLowHitPointThreshold, ref inclusiveLowHp);
                SelectRule(nameof(Document.HideCurseInJunctionDefense), document.HideCurseInJunctionDefense, ref hideCurseInJunctionDefense);
                SelectRule(nameof(Document.DoubleStatus), document.DoubleStatus, ref doubleStatus);
                SelectRule(nameof(Document.StatusProtection), document.StatusProtection, ref statusProtection);
                SelectRule(nameof(Document.RegenAmount), document.RegenAmount, ref regenAmount);
                SelectRule(nameof(Document.PoisonMitigation), document.PoisonMitigation, ref poisonMitigation);
                if (document.EnemyCounterStatus is { } counter)
                {
                    SelectRule(nameof(counter.BlockedBattleStatuses), counter.BlockedBattleStatuses, ref counterBattleStatuses);
                    SelectRule(nameof(counter.BlockedSavedStatuses), counter.BlockedSavedStatuses, ref counterSavedStatuses);
                }
                SelectRule(nameof(Document.AllowMagicalAuraAndCurseTogether), document.AllowMagicalAuraAndCurseTogether, ref allowMagicalAuraAndCurseTogether);
                SelectRule(nameof(Document.ReturnDamageDivisor), document.ReturnDamageDivisor, ref returnDamageDivisor);
                if (document.AutoPotionHighMissingHpItems is { } autoPotionItems && (autoPotionItems.Length is < 1 or > 6
                    || autoPotionItems.Any(item => item is not (1 or 2 or 3 or 4 or 5 or 9)) || autoPotionItems.Distinct().Count() != autoPotionItems.Length))
                {
                    throw new InvalidDataException("Auto-Potion requires distinct supported recovery item IDs.");
                }
                SelectRule(nameof(Document.AutoPotionHighMissingHpItems), document.AutoPotionHighMissingHpItems, ref autoPotionHighMissingHpItems);
                SelectRule(nameof(Document.ReadEnemyVitZeroResistance), document.ReadEnemyVitZeroResistance, ref readEnemyVitZeroResistance);
                SelectRule(nameof(Document.CardImmunityMask), document.CardImmunityMask, ref cardImmunityMask);
                SelectRule(nameof(Document.DevourImmunityMask), document.DevourImmunityMask, ref devourImmunityMask);
                SelectRule(nameof(Document.ClearBattleExitSavedStatuses), document.ClearBattleExitSavedStatuses, ref clearBattleExitSavedStatuses);
                SelectRule(nameof(Document.GuardianStatusChance), document.GuardianStatusChance, ref guardianStatusChance);
                SelectRule(nameof(Document.ShowStatusDuringEffects), document.ShowStatusDuringEffects, ref showStatusDuringEffects);
                SelectRule(nameof(Document.EnemyCriticalStatusMask), document.EnemyCriticalStatusMask, ref enemyCriticalStatusMask);
                if (document.EnemyFormationHp is { } formations)
                {
                    if (formations.Length > 32 || formations.Any(rule => rule is null))
                    {
                        throw new InvalidDataException("Enemy HP formation rules require at most 32 original first enemy model bytes.");
                    }
                    foreach (BattleEnemyFormationHpRule rule in formations)
                    {
                        rule.Validate();
                        BattleEnemyFormationHpRule? selected = enemyFormationHp.GetValueOrDefault(rule.OriginalFirstModel);
                        SelectRule($"{nameof(Document.EnemyFormationHp)}.{rule.OriginalFirstModel}", rule, ref selected);
                        enemyFormationHp[rule.OriginalFirstModel] = selected!;
                    }
                }
                if (document.SuppressLevelUpBonusFlags is { } bonusFlags)
                {
                    if (bonusFlags.Length > 5 || bonusFlags.Distinct().Count() != bonusFlags.Length || bonusFlags.Any(flag => !System.Numerics.BitOperations.IsPow2(flag)
                        || (flag & BattleNativeCharacterGrowth.LevelUpAbilityBonusFlags) == 0))
                    {
                        throw new InvalidDataException("Level-up bonus suppression requires distinct supported character ability flags.");
                    }
                    foreach (uint flag in bonusFlags)
                    {
                        if ((suppressedLevelUpBonuses & flag) == 0)
                        {
                            suppressedLevelUpBonuses |= flag;
                            owners.Add(package.Id);
                        }
                    }
                }
                if (document.AutoStatuses is { } entries)
                {
                    if (entries.Length > 24 || entries.Any(status => status is null))
                    {
                        throw new InvalidDataException("A permanent entry status list requires at most one rule per native passive flag.");
                    }
                    foreach (BattleAutoStatusRule autoStatus in entries)
                    {
                        autoStatus.Validate();
                        BattleAutoStatusRule? selected = autoStatuses.GetValueOrDefault(autoStatus.PassiveMask);
                        SelectRule($"{nameof(Document.AutoStatuses)}.{autoStatus.PassiveMask}", autoStatus, ref selected);
                        autoStatuses[autoStatus.PassiveMask] = selected!;
                    }
                }

                void SelectRule<T>(string rule, T supplied, ref T selected)
                {
                    if (supplied is null)
                    {
                        return;
                    }
                    if (!declarations.Add((package.Id, rule)))
                    {
                        throw new InvalidDataException($"'{package.Name}' declares battle status timing rule '{rule}' more than once.");
                    }
                    if (selected is null)
                    {
                        selected = supplied;
                        owners.Add(package.Id);
                    }
                }
            }
            catch (Exception exception) when (exception is JsonException or IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                errors.Add(new(InvalidDocument, exception.Message, file.PackageId, file.RelativePath));
            }
        }

        BattleEnemyCounterStatusRule? enemyCounterStatus = counterBattleStatuses.HasValue || counterSavedStatuses.HasValue ? new(counterBattleStatuses, counterSavedStatuses) : null;
        ImmutableArray<BattleAutoStatusRule> permanent = autoStatuses.Values.ToImmutableArray();
        bool hasRules = fatigue is not null || autoRegen is not null || preserveCurse is true || atb is not null || duration is not null || summon is not null || wait is not null
            || !permanent.IsEmpty || initialAtb is not null || autoBerserk is not null || inclusiveLowHp is true || hideCurseInJunctionDefense is true || doubleStatus is not null
            || statusProtection is not null || suppressedLevelUpBonuses != 0 || regenAmount is not null || poisonMitigation is not null || enemyCounterStatus is not null
            || returnDamageDivisor is not null || enemyFormationHp.Count != 0 || allowMagicalAuraAndCurseTogether is true || autoPotionHighMissingHpItems is not null
            || readEnemyVitZeroResistance is true || cardImmunityMask is not null || devourImmunityMask is not null || clearBattleExitSavedStatuses.GetValueOrDefault() != 0
            || guardianStatusChance is not null || enemyCriticalStatusMask is not null || showStatusDuringEffects == true || enemyStatusProtections.Count > 0;
        BattleStatusTimingPolicy? policy = hasRules ? new(
            Fatigue: fatigue, AutoRegen: autoRegen, PreserveCurseWhenIncapacitated: preserveCurse is true,
            Atb: atb, StatusDuration: duration, Summon: summon, Wait: wait, AutoStatuses: permanent, InitialAtb: initialAtb,
            AutoBerserk: autoBerserk, InclusiveLowHitPointThreshold: inclusiveLowHp is true, HideCurseInJunctionDefense: hideCurseInJunctionDefense is true,
            DoubleStatus: doubleStatus, StatusProtection: statusProtection, SuppressedLevelUpBonusFlags: suppressedLevelUpBonuses,
            RegenAmount: regenAmount, PoisonMitigation: poisonMitigation, EnemyCounterStatus: enemyCounterStatus, ReturnDamageDivisor: returnDamageDivisor,
            EnemyFormationHp: enemyFormationHp.Values.ToImmutableArray(), AllowMagicalAuraAndCurseTogether: allowMagicalAuraAndCurseTogether is true,
            AutoPotionHighMissingHpItems: autoPotionHighMissingHpItems is null ? default : [.. autoPotionHighMissingHpItems], ReadEnemyVitZeroResistance: readEnemyVitZeroResistance is true,
            CardImmunityMask: cardImmunityMask, DevourImmunityMask: devourImmunityMask, ClearBattleExitSavedStatuses: clearBattleExitSavedStatuses.GetValueOrDefault(), GuardianStatusChance: guardianStatusChance,
            EnemyCriticalStatusMask: enemyCriticalStatusMask, ShowStatusDuringEffects: showStatusDuringEffects ?? false, EnemyStatusProtections: enemyStatusProtections.Values.ToImmutableArray())
            : null;
        result = errors.Count == 0 ? new(policy, owners) : new(null, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        diagnostics = errors.AsReadOnly();
        return errors.Count == 0;
    }

    private static bool IsInput(ModFile file)
    {
        return file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(PayloadPath, StringComparison.OrdinalIgnoreCase));
    }
}
