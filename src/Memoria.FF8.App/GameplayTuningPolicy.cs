using System.Collections.Immutable;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Composition of reviewed package rules in catalog priority order.</summary>
internal sealed class GameplayTuningPolicy
{
    internal const string LevelBasedStatBonusesPackageId = "Memoria/Level-Based Stat Bonuses";
    private bool hardcoreStatBonuses;
    private NativeSlotsPolicy? slots;
    private NativeCardRateRule? cardRate;
    private NativeEscapeHealthRule? escapeHealth;
    private NativeDevourHpRule? devourHp;
    private NativeHealingStatRule? healingStat;
    private NativeSharedExperienceRule? sharedExperience;
    private string? slotsOwner;
    internal const string ExtendedRosterPackageId = "Memoria/Extended FFVIII Roster";
    private IReadOnlyDictionary<NativeGameplaySetting, (decimal Value, string Owner)> settings = new Dictionary<NativeGameplaySetting, (decimal Value, string Owner)>();
    public static GameplayTuningPolicy Empty { get; } = new();
    public bool ExtendedRosterEnabled { get; private init; }
    public bool LevelBasedStatBonusesEnabled { get; private init; }
    public ImmutableArray<StatusStatModifier> StatusStatModifiers { get; private init; } = [];
    public AngelWingPolicy? AngelWingPolicy { get; private init; }
    public AngelWingWeaponPolicy? AngelWingWeaponPolicy { get; private init; }
    public string? AngelWingPackageId { get; private init; }
    public ImmutableArray<CompelledCommandExclusion> CompelledCommandExclusions { get; private init; } = [];
    public ImmutableArray<PostActionHpCost> PostActionHpCosts { get; private init; } = [];
    public BattleDrawPolicy? DrawPolicy { get; private init; }
    public BattleStatusTimingPolicy? StatusTimingPolicy { get; private init; }
    public NativeEquipmentStatBonuses? EquipmentStatBonuses { get; private set; }
    public IReadOnlySet<string> BattleStatusTimingPackageIds { get; private init; } = System.Collections.Frozen.FrozenSet<string>.Empty;
    public NativeMenuRules MenuRules { get; private init; } = NativeMenuRules.Original;
    public IReadOnlyDictionary<(int Id, string InputSha256, string KernelSha256), NativeTutorialUnavailability> TutorialUnavailability { get; private init; } = System.Collections.Frozen.FrozenDictionary<(int Id, string InputSha256, string KernelSha256), NativeTutorialUnavailability>.Empty;
    public bool CapStatJunctionStockAtLevel { get; private init; }
    public int? JunctionFullStockAt { get; private init; }
    public bool RequireFieldMagicForSpell { get; private init; }
    public bool ForcesLimitOncePerTurn => settings.TryGetValue(NativeGameplaySetting.ForceLimitOncePerTurn, out var entry) && entry.Value == 1;
    public IReadOnlySet<string> BattleDrawPackageIds { get; private init; } = System.Collections.Frozen.FrozenSet<string>.Empty;
    public IReadOnlySet<string> PostActionHpCostPackageIds { get; private init; } = System.Collections.Frozen.FrozenSet<string>.Empty;

    public static GameplayTuningPolicy FromCatalog(ModCatalogSnapshot catalog, StatusMods? statusMods = null)
    {
        if (statusMods is null && !StatusMods.TryPrepare(catalog, out statusMods, out IReadOnlyList<ModDiagnostic> diagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, diagnostics.Select(diagnostic => diagnostic.Message)));
        }
        if (!AngelWingMods.TryPrepare(catalog, out AngelWingMods angelWingMods, out IReadOnlyList<ModDiagnostic> angelWingDiagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, angelWingDiagnostics.Select(diagnostic => diagnostic.Message)));
        }
        if (!CommandSelectionMods.TryPrepare(catalog, out CommandSelectionMods commandSelectionMods, out IReadOnlyList<ModDiagnostic> commandSelectionDiagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, commandSelectionDiagnostics.Select(diagnostic => diagnostic.Message)));
        }
        if (!PostActionHpCostMods.TryPrepare(catalog, out PostActionHpCostMods postActionHpCosts, out IReadOnlyList<ModDiagnostic> postActionHpCostDiagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, postActionHpCostDiagnostics.Select(diagnostic => diagnostic.Message)));
        }
        if (!BattleDrawMods.TryPrepare(catalog, out BattleDrawMods draw, out IReadOnlyList<ModDiagnostic> drawDiagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, drawDiagnostics.Select(diagnostic => diagnostic.Message)));
        }
        if (!BattleStatusTimingMods.TryPrepare(catalog, out BattleStatusTimingMods timing, out IReadOnlyList<ModDiagnostic> timingDiagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, timingDiagnostics.Select(diagnostic => diagnostic.Message)));
        }
        if (!NativeMenuRuleMods.TryPrepare(catalog, out NativeMenuRuleMods menu, out IReadOnlyList<ModDiagnostic> menuDiagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, menuDiagnostics.Select(diagnostic => diagnostic.Message)));
        }
        if (!NativeTutorialUnavailabilityMods.TryPrepare(catalog, out NativeTutorialUnavailabilityMods tutorials, out IReadOnlyList<ModDiagnostic> tutorialDiagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, tutorialDiagnostics.Select(diagnostic => diagnostic.Message)));
        }
        GameplayTuningPolicy policy = new()
        {
            StatusStatModifiers = statusMods.Modifiers,
            AngelWingPolicy = angelWingMods.Policy,
            AngelWingWeaponPolicy = angelWingMods.WeaponPolicy,
            AngelWingPackageId = angelWingMods.PackageId,
            CompelledCommandExclusions = commandSelectionMods.Exclusions,
            PostActionHpCosts = postActionHpCosts.Costs,
            DrawPolicy = draw.Policy,
            StatusTimingPolicy = timing.Policy,
            BattleStatusTimingPackageIds = timing.PackageIds,
            MenuRules = menu.Rules,
            TutorialUnavailability = tutorials.Lessons,
            JunctionFullStockAt = draw.JunctionFullStockAt,
            CapStatJunctionStockAtLevel = draw.CapStatJunctionStockAtLevel,
            RequireFieldMagicForSpell = draw.RequireFieldMagicForSpell,
            BattleDrawPackageIds = draw.PackageIds,
            PostActionHpCostPackageIds = postActionHpCosts.PackageIds,
            ExtendedRosterEnabled = catalog.Packages.Any(package => package.IsBundled && package.Status == ModEffectiveStatus.Active && package.Id.Equals(ExtendedRosterPackageId, StringComparison.OrdinalIgnoreCase)),
            LevelBasedStatBonusesEnabled = catalog.Packages.Any(package => package.IsBundled && package.Status == ModEffectiveStatus.Active && package.Id.Equals(LevelBasedStatBonusesPackageId, StringComparison.OrdinalIgnoreCase))
        };
        policy.hardcoreStatBonuses = catalog.Hardcore && policy.LevelBasedStatBonusesEnabled;
        if (!NativeGameplayRules.TryPrepare(catalog, out NativeGameplayRules rules, out IReadOnlyList<ModDiagnostic> gameplayRuleDiagnostics))
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, gameplayRuleDiagnostics.Select(diagnostic => diagnostic.Message)));
        }
        policy.settings = rules.Tuning;
        policy.slots = rules.Slots;
        policy.slotsOwner = rules.SlotsOwnerName;
        policy.EquipmentStatBonuses = rules.EquipmentStatBonuses;
        policy.cardRate = rules.CardRate;
        policy.escapeHealth = rules.EscapeHealth;
        policy.devourHp = rules.DevourHp;
        policy.healingStat = rules.HealingStat;
        policy.sharedExperience = rules.SharedExperienceOnDefeat;
        policy.Apply(new GameplayTuning()).Validate();
        return policy;
    }

    public GameplayTuning Apply(GameplayTuning configured)
    {
        GameplayTuning result = configured with { LevelBasedStatBonuses = LevelBasedStatBonusesEnabled, Slots = slots ?? configured.Slots, CardRate = cardRate ?? configured.CardRate, EscapeHealth = escapeHealth ?? configured.EscapeHealth, DevourHp = devourHp ?? configured.DevourHp, HealingStat = healingStat, ForceLimitOncePerTurn = false, ProtectedCommonCardMaximumId = null, UseTripleTriadTurnClock = false, UseTripleTriadRandomLevel = false, UsePreMitigationReturnDamage = false, UsePoisonElementalAffinity = false, SharedExperienceOnDefeat = sharedExperience ?? configured.SharedExperienceOnDefeat };
        foreach (var (setting, entry) in settings)
        {
            result = NativeGameplayRules.Apply(result, setting, entry.Value);
        }
        result.Validate();
        return result;
    }

    public string? UnavailableReason(string field)
    {
        if (field == nameof(GameplayTuning.Slots) && slotsOwner is not null)
        {
            return $"Controlled by {slotsOwner}. Change its mod option to release this rule.";
        }
        if (field == nameof(GameplayTuning.LevelBasedStatBonuses) && LevelBasedStatBonusesEnabled)
        {
            return hardcoreStatBonuses ? ModRuntime.HardcoreStatBonusesLockReason : "Controlled by Level-Based Stat Bonuses. Disable the mod to release this rule.";
        }
        foreach (var (setting, entry) in settings)
        {
            if (NativeGameplayRules.SettingField(setting) == field)
            {
                return $"Controlled by {entry.Owner}. Change its mod option to release this rule.";
            }
        }
        return null;
    }

    public GameplayTuning EditConfigured(GameplayTuning previous, GameplayTuning submitted)
    {
        submitted.Validate();
        GameplayTuning effective = Apply(previous);
        foreach (string field in ControlledFields)
        {
            System.Reflection.PropertyInfo property = typeof(GameplayTuning).GetProperty(field)!;
            if (!Equals(property.GetValue(effective), property.GetValue(submitted)))
            {
                throw new InvalidOperationException(UnavailableReason(field));
            }
        }
        GameplayTuning configured = submitted with { HealingStat = null };
        foreach (string field in ControlledFields)
        {
            System.Reflection.PropertyInfo property = typeof(GameplayTuning).GetProperty(field)!;
            property.SetValue(configured, property.GetValue(previous));
        }
        configured.Validate();
        return configured;
    }

    private IEnumerable<string> ControlledFields => settings.Keys.Select(NativeGameplayRules.SettingField)
        .Concat(LevelBasedStatBonusesEnabled ? [nameof(GameplayTuning.LevelBasedStatBonuses)] : [])
        .Concat(slots is null ? [] : [nameof(GameplayTuning.Slots)]).Distinct();

}
