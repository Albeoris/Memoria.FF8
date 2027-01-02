using System.Diagnostics;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed record Ff7MenuModServices(ModRuntime Mods, IModLibraryService Library, string ResourceLanguage, Action? Pump = null);

internal sealed partial class Ff7Scene
{
    private ModRuntime? enemyIntegrationMods;
    private ModLibraryService? ff7ModLibrary;
    internal Func<Ff7MenuModServices>? ResolveMenuModServices { get; set; }
    private Ff7MenuModServices? menuModServices;
    private string? enemyIntegrationModsDirectory;
    private ModDirectories? enemyIntegrationModLocations;
    private Ff7EnemyExtensionCatalog enemyExtensionCatalog = Ff7EnemyExtensionCatalog.Empty;
    private Ff7GuestBalance? guestBalance;
    private bool RequiresGuestBalance => MixedCombatEnabled || suspendedGuests.HasPayload && envelope.Ff8GuestsInFf7.Length != 0;
    private bool HasVisitingMonsterCommands => MixedCombatEnabled || envelope.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).Length != 0;

    internal void ConfigureEnemyIntegrationMods(string? modsDirectory, ModDirectories? modLocations)
    {
        enemyIntegrationModsDirectory = modsDirectory;
        enemyIntegrationModLocations = modLocations;
    }

    private static ModRuntime CreateEnemyIntegrationMods(string? directory, ModDirectories? locations, string language, bool watch, Func<bool> requiresBalance, Action<Ff7EnemyExtensionCatalog, Ff7GuestBalance?> publish)
    {
        return new ModRuntime(ApplicationInstallation.DataDirectory, ModCompatibility.IsCompatibleWithFf7, candidate =>
        {
            if (!Ff7EnemyExtensionMods.TryPrepare(candidate, out Ff7EnemyExtensionCatalog prepared, out Ff7GuestBalance? balance, out IReadOnlyList<ModDiagnostic> diagnostics))
            {
                return new(false, Diagnostics: diagnostics);
            }
            if (requiresBalance() && balance is null)
            {
                return new(false, Diagnostics: [.. diagnostics, new("guest-balance", "FFVIII guests require the FFVII Enemy Integration bracelet rules.", ModRuntime.Ff7EnemyIntegrationPackageId, Ff7EnemyExtensionMods.GuestBalancePath)]);
            }
            return new(true, Diagnostics: diagnostics, Commit: () => publish(prepared, balance));
        }, watch: watch, modsDirectory: directory, modLocations: locations, useReadGenerations: true, edition: ModLibraryProfile.Ff7Edition, language: language);
    }

    internal static Ff7GuestBalance ReadGuestInventoryBalance(LaunchOptions options, string language)
    {
        Ff7GuestBalance? rules = null;
        using ModRuntime mods = CreateEnemyIntegrationMods(options.ModsDirectory, options.ModLocations, language, false, () => true, (_, balance) => rules = balance);
        mods.SetFf7BridgeEnemyIntegration(true);
        PublishEnemyIntegration(mods, needRules: true);
        return rules ?? throw MissingGuestBalance(mods);
    }

    private void AttachEnemyIntegration()
    {
        bool initialLoad = enemyIntegrationMods is null;
        enemyIntegrationMods ??= CreateEnemyIntegrationMods(enemyIntegrationModsDirectory, enemyIntegrationModLocations, installation.Language, true, () => RequiresGuestBalance, (prepared, balance) =>
        {
            enemyExtensionCatalog = prepared;
            guestBalance = balance;
        });
        UpdateEnemyIntegrationBridge(initialLoad);
        ApplyEnemyIntegration();
    }

    private void UpdateEnemyIntegrationBridge(bool initialLoad = false)
    {
        Ff7EnemyIntegrationContext integration = envelope.EnemyIntegration ?? new();
        ModRuntime? mods = enemyIntegrationMods;
        bool needRules = RequiresGuestBalance && guestBalance is null;
        bool automatic = integration.Preference == Ff7EnemyIntegrationPreference.Automatic && (integration.EnteredFromFf8 || HasVisitingMonsterCommands);
        if (mods is not null && (mods.SetFf7BridgeEnemyIntegration(RequiresGuestBalance || automatic) || initialLoad || needRules))
        {
            PublishEnemyIntegration(mods, needRules);
        }
        if (RequiresGuestBalance && guestBalance is null)
        {
            throw MissingGuestBalance(mods);
        }
    }

    private static InvalidDataException MissingGuestBalance(ModRuntime? mods)
    {
        string? detail = mods?.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Code is "guest-balance" or "Memoria.InvalidFf7GuestBalance" or "reload-failed")?.Message;
        return new($"FFVIII guests require a valid FFVII Enemy Integration package with bracelet rules. {detail}".TrimEnd());
    }

    internal static void PublishEnemyIntegration(ModRuntime mods, bool needRules)
    {
        // A concurrent publication can supersede the first catalog before the field has a chance to pump it.
        long start = Stopwatch.GetTimestamp();
        while (true)
        {
            if (mods.PreparePending(force: true) && (mods.CommitPending(out bool superseded) || !superseded))
            {
                return;
            }
            if (!needRules || !mods.IsReloadPending || mods.View.Outcome is ModUpdateOutcome.Failed or ModUpdateOutcome.Blocked or ModUpdateOutcome.ReviewRequired)
            {
                return;
            }
            if (Stopwatch.GetElapsedTime(start) >= TimeSpan.FromSeconds(2))
            {
                throw new IOException("The mod library is busy. FFVII guest rules could not be loaded.");
            }
            Thread.Sleep(5);
        }
    }

    private void ApplyEnemyIntegration()
    {
        Ff7EnemyIntegrationContext integration = envelope.EnemyIntegration ?? new();
        bool enabled = integration.Effective && enemyExtensionCatalog.Count > 0;
        Ff7EnemyExtensionCatalog active = Ff7EnemyExtensionCatalog.Empty;
        if (enabled)
        {
            active = enemyExtensionCatalog;
        }
        else if (MixedCombatEnabled || HasVisitingMonsterCommands && integration.Preference == Ff7EnemyIntegrationPreference.Automatic)
        {
            active = integration.Preference == Ff7EnemyIntegrationPreference.Automatic ? enemyExtensionCatalog.MonsterActionsOnly() : enemyExtensionCatalog.GuestRewardsOnly();
        }
        Session?.ConfigureEnemyExtensions(active, active.Count > 0, ReadEnemyIntegrationPartyLevels, () => ReadEnemyIntegrationLevelRules(enabled));
    }

    private Ff7EnemyLevelRules? ReadEnemyIntegrationLevelRules(bool extensionsEnabled)
    {
        GameplaySaveComponentDocument? campaign = suspendedGuests.TryRead();
        if (campaign is null && !extensionsEnabled)
        {
            return null;
        }
        return EnemyIntegrationLevelRules(campaign, campaign?.Progression?.Rules.Preferences.Difficulty ?? PresentationPreferences.Difficulty);
    }

    internal static Ff7EnemyLevelRules EnemyIntegrationLevelRules(GameplaySaveComponentDocument? campaign, BattleDifficulty difficulty)
    {
        GameplayLevelRules rules = campaign?.NewGamePlus?.LevelRules ?? GameplayLevelRules.ForDifficulty(difficulty);
        return new(rules.MaximumEnemyLevel, rules.MaximumCharacterLevel, rules.AdditionalPartyLevel) { CapFixedEnemyLevels = campaign is not null };
    }

    private IReadOnlyList<int> ReadEnemyIntegrationPartyLevels()
    {
        Ff7Session session = Session ?? throw new InvalidOperationException("Enemy levels require an active FFVII party.");
        Dictionary<int, int> guests = Session?.GuestFieldVitals?.ReadAll().ToDictionary(guest => guest.StoryCharacter, guest => guest.Level) ?? [];
        return session.Progress.Party.Where(id => id != 255).Select(id => guests.TryGetValue(id, out int level) ? level : session.Progress.Characters.Single(character => character.Id == Ff7NativeCharacterIdentity.RecordId(id)).Level).ToArray();
    }

    private void PumpEnemyIntegration()
    {
        string? boundary = Session?.Battle is null ? null : GameResourceHost.BattlePublicationBoundary;
        enemyIntegrationMods?.ObservePackagePublications(boundary);
        if (boundary is null && enemyIntegrationMods?.PreparePending() == true && enemyIntegrationMods.CommitPending())
        {
            ApplyEnemyIntegration();
            RefreshTitleLanguage();
            playerMenu?.InvalidateLiveData();
            guestPlayerMenu?.InvalidateLiveData();
        }
    }

    internal Ff7MenuModServices OpenFf7ModLibrary()
    {
        ModRuntime mods = enemyIntegrationMods ?? throw new InvalidOperationException("Initialize the FFVII mods before opening the library.");
        ff7ModLibrary ??= GameResourceHost.CreateFf7ModLibrary(mods, installation.RootDirectory, installation.Language);
        return new(mods, ff7ModLibrary, installation.Language);
    }

    private void RegisterEnemyIntegrationMenu(MenuController menu)
    {
        if (enemyIntegrationMods is not null)
        {
            menu.ConnectMods(enemyIntegrationMods);
        }
        menu.ScreenOpened += screen =>
        {
            if (screen != "ff7-enemy-integration")
            {
                return;
            }
            Ff7MenuModServices? services = sharedOriginGameplayResources is { } shared
                ? new(shared.Mods, shared.ModLibrary, shared.Resources.ResourceLanguage)
                : ResolveMenuModServices?.Invoke();
            if (services is null || ReferenceEquals(services.Library, menuModServices?.Library))
            {
                return;
            }
            menuModServices = services;
            menu.ConnectMods(services.Mods, sessionLocks: enemyIntegrationMods);
            menu.ConnectModLibrary(services.Library, () => !IsTitle && RequiresGuestBalance ? ModCatalogGame.CrossWorld : ModCatalogGame.Ff7);
            ModPreviewResourcesProfile profile = identityFf8Directory is not null
                ? CatalogPreviewPresentation.CreateProfile(identityFf8Directory, null, services.ResourceLanguage)
                : new ModPreviewResourcesProfile(string.Empty);
            menu.ConnectModPreview(profile with
            {
                Ff7GameDirectory = installation.RootDirectory,
                Ff7ResourceLanguage = installation.Language
            }, mediaToolsDirectory, audioEnabled, audioOutput);
        };
        menu.Register(new()
        {
            Id = "ff7-enemy-integration",
            Title = "Mods · FFVII Enemy Integration",
            Help = "Campaign preference is retained through world travel. Changes apply to the next encounter.",
            Entries = _ => Enum.GetValues<Ff7EnemyIntegrationPreference>().Select(preference => new MenuEntry(preference.ToString(), preference.ToString(), "Apply this preference to the next encounter.", Action: new("ff7-enemy-integration", Value: preference.ToString()))).Append(new("packages", "Mod library", "Manage installed mods, browse the catalog and review downloads.", "mods")).ToArray(),
            Details = _ =>
            [
                $"Preference: {(envelope.EnemyIntegration ?? new()).Preference}",
                NextEnemyIntegrationDescription(),
                enemyExtensionCatalog.Count == 0 ? "No active FFVII enemy extension package is available. Check installed packages and diagnostics." : $"Prepared enemy extensions: {enemyExtensionCatalog.Count}",
                (envelope.EnemyIntegration ?? new()).EnteredFromFf8 ? "This FFVII segment was entered from FFVIII." : "No FFVIII entry is recorded for this segment.",
                RequiresGuestBalance ? "Guest bracelet rules remain active with any enemy preference." : "The current encounter retains its captured rules."
            ]
        });
    }

    private string NextEnemyIntegrationDescription()
    {
        Ff7EnemyIntegrationContext integration = envelope.EnemyIntegration ?? new();
        if (enemyExtensionCatalog.Count > 0 && integration.Effective)
        {
            return "Enemy integration is enabled for the next encounter.";
        }
        if (integration.Preference == Ff7EnemyIntegrationPreference.Automatic && HasVisitingMonsterCommands && enemyExtensionCatalog.HasMonsterActions)
        {
            return "Monster interactions are enabled for the next mixed encounter.";
        }
        return "Enemy integration is disabled for the next encounter.";
    }

    private bool ApplyEnemyIntegrationMenuAction(MenuAction action)
    {
        if (action.Kind != "ff7-enemy-integration")
        {
            return false;
        }
        if (!Enum.TryParse(action.Value, out Ff7EnemyIntegrationPreference preference) || !Enum.IsDefined(preference))
        {
            throw new InvalidDataException("Unknown FFVII enemy integration preference.");
        }
        envelope = envelope with { EnemyIntegration = (envelope.EnemyIntegration ?? new()) with { Preference = preference } };
        UpdateEnemyIntegrationBridge();
        ApplyEnemyIntegration();
        return true;
    }
}
