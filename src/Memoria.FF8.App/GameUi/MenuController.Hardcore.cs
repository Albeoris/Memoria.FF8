using Memoria.FF8.Mods;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal Func<bool>? HasNewGamePlusLevelRules { get; set; }

    private bool ExecuteHardcoreConfirmation(ref MenuAction action)
    {
        if (action.Kind == "hardcore-confirm")
        {
            if (ScreenId != "hardcore-confirm")
            {
                return true;
            }
            Back();
            _liveData = null;
            if (!IsConfigSettingsScreen || !ConfigEntries().Any(entry => entry.Id == "Difficulty" && entry.Enabled))
            {
                return true;
            }
            action = new MenuAction("config", "Difficulty", Value: nameof(BattleDifficulty.Hardcore));
            return false;
        }
        if (action.Kind != "config" || action.SubjectId != "Difficulty" || action.Value != nameof(BattleDifficulty.Hardcore) || ConfigValue("Difficulty") == nameof(BattleDifficulty.Hardcore))
        {
            return false;
        }
        bool newGame = ScreenId == "new-game-options" || IsSettingsTitle?.Invoke() == true;
        bool newGamePlus = IsNewGamePlusSetup || !newGame && !IsFixtureContext && HasNewGamePlusLevelRules?.Invoke() == true;
        string Warning() => newGame
            ? SystemText("hardcore.confirm.before-begin", "You can disable Hardcore until Begin. After that it is permanent.")
            : SystemText("hardcore.confirm.in-game", "This change is permanent. Hardcore cannot be disabled in this game.");
        string[] rules = HardcoreConfirmationRules(newGamePlus).ToArray();
        Register(new MenuScreenDefinition
        {
            Id = "hardcore-confirm",
            Title = SystemText("ui.executehardcoreconfirmation.panel.enable.hardcore", "Enable Hardcore?"),
            TitleText = c => c.SystemText("ui.executehardcoreconfirmation.panel.enable.hardcore", "Enable Hardcore?"),
            Help = Warning(),
            HelpText = _ => Warning(),
            Entries = _ =>
            [
                new MenuEntry("no", SystemText("ui.executehardcoreconfirmation.entry.label.no", "No"), SystemText("ui.executehardcoreconfirmation.entry.help.keep.the.current.difficulty.and.rules", "Keep the current difficulty and rules."), Action: new MenuAction("menu-back")),
                new MenuEntry("yes", SystemText("ui.executehardcoreconfirmation.entry.label.yes.enable.hardcore", "Yes, enable Hardcore"), Warning(), Action: new MenuAction("hardcore-confirm"))
            ],
            Details = _ => [Warning(), .. rules],
            BuildContent = (menus, root) => root.Children.Add(menus.BuildSettingsReview())
        });
        Push("hardcore-confirm");
        Select(0, Entries.Count);
        return true;
    }

    private IEnumerable<string> HardcoreConfirmationRules(bool newGamePlus)
    {
        const BattleDifficulty difficulty = BattleDifficulty.Hardcore;
        foreach (NewGameOption option in GameplayPreferences.NewGameOptions.Where(option => option.RequiredOnHardcore && (!Ff7Settings || Data.SupportedActions.Contains("config:" + option.Label))))
        {
            yield return FormatSystemText("hardcore.confirm.locked-on", "{0}: On (locked)", ConfigLabel(option.Label));
        }

        if (!Ff7Settings && !difficulty.ReducesEnemyMagicDamage())
        {
            yield return SystemText("hardcore.confirm.enemy-magic", "Enemies deal full magic damage.");
        }
        if (!Ff7Settings && difficulty.SkipsRandomEnemyIdleTurns())
        {
            yield return SystemText("hardcore.confirm.enemy-turns", "Random idle rolls are bypassed during enemy turns.");
        }
        if (!Ff7Settings && difficulty.PreservesOmegaTurnAfterPotion())
        {
            yield return SystemText("hardcore.confirm.omega-potion", "Omega Weapon continues its attack cycle after Potion heals it.");
        }

        if (!Ff7Settings)
        {
            int additionalEnemies = new GameplayPreferences { Difficulty = difficulty }.GetMinimumAdditionalEnemies();
            yield return FormatSystemText("hardcore.confirm.additional-enemies", "Additional enemies: requests at least {0} in eligible random encounters.", additionalEnemies);
        }
        if (newGamePlus)
        {
            yield return SystemText("hardcore.confirm.ng-plus-levels", "New Game+ uses the level rules set for its run.");
        }
        else
        {
            GameplayLevelRules levels = GameplayLevelRules.ForDifficulty(difficulty);
            yield return FormatSystemText("hardcore.confirm.enemy-level", "Enemy level cap: {0}. Scaled enemies use the party's average level +{1}.", levels.MaximumEnemyLevel, levels.AdditionalPartyLevel);
        }

        if (!Ff7Settings)
        {
            TripleTriadSettings board = new TripleTriadSettings
            {
                Width = ConfigPreviewInt("Triple Triad width", 3),
                Height = ConfigPreviewInt("Triple Triad height", 3),
                BlockedCellCount = ConfigPreviewInt("Triple Triad blocked cells", 0),
                RandomRedraws = ConfigPreviewInt("Triple Triad Random redraws", 0),
                Assistance = Enum.TryParse(ConfigValue("Triple Triad assistance"), out TripleTriadAssistance assistance) ? assistance : TripleTriadAssistance.Off
            }.NormalizeForDifficulty(difficulty);
            yield return FormatSystemText("hardcore.confirm.triad-board", "Triple Triad board: {1} × {2} (minimum {0} × {0}).", TripleTriadSettings.HardcoreMinimumBoardSide, board.Width, board.Height);
            yield return FormatSystemText("hardcore.confirm.triad-blocks", "Blocked cells: {1} (minimum {0}).", TripleTriadSettings.HardcoreMinimumBlockedCells, board.BlockedCellCount);
            yield return FormatSystemText("hardcore.confirm.triad-redraws", "Random redraws: {1} (maximum {0}).", TripleTriadSettings.HardcoreMaximumRandomRedraws, board.RandomRedraws);
            yield return FormatSystemText("hardcore.confirm.triad-assistance", "Move assistance: {1} (up to {0}).", LocalizeSettingValue("Triple Triad assistance", TripleTriadSettings.HardcoreMaximumAssistance.ToString()), LocalizeSettingValue("Triple Triad assistance", board.Assistance.ToString()));
        }

        foreach (string rule in HardcoreModConfirmationRules())
        {
            yield return rule;
        }
        if (difficulty.RequiresMemoriaSave())
        {
            yield return SystemText("hardcore.confirm.save-format", "Saving this difficulty requires a Memoria save slot.");
        }
    }

    private IEnumerable<string> HardcoreModConfirmationRules()
    {
        IReadOnlyList<ModPackage> installed = modService?.InstalledPackages ?? [];
        foreach (HardcoreModRequirement requirement in ModRuntime.HardcoreRequiredPackages.OrderBy(requirement => requirement.Name, StringComparer.Ordinal))
        {
            ModPackage? package = installed.FirstOrDefault(package => package.Id.Equals(requirement.PackageId, StringComparison.OrdinalIgnoreCase));
            string name = package?.Name ?? requirement.Name;
            if (package is null && modService is not null)
            {
                yield return FormatSystemText("hardcore.confirm.mod-missing", "{0}: required when installed. This package is missing.", name);
                continue;
            }

            yield return FormatSystemText("hardcore.confirm.locked-on", "{0}: On (locked)", name);
            if (requirement.LockDefaults)
            {
                IReadOnlyList<BehaviorModSetting> settings = modService?.ReadBehaviorSettings(requirement.PackageId) ?? [];
                if (settings.Count == 0)
                {
                    yield return FormatSystemText("hardcore.confirm.mod-defaults", "{0} uses its locked package defaults.", name);
                }
                foreach (BehaviorModSetting setting in settings)
                {
                    yield return FormatSystemText("hardcore.confirm.mod-default-value", "{0} · {1}: {2}{3} (locked default).", name, ModSettingLabel(setting), setting.DefaultValue, setting.Unit);
                }
            }
            if (requirement.DescriptionKey is { } descriptionKey && SystemTextCatalog.Defaults.TryGetValue(descriptionKey, out string? description))
            {
                yield return SystemText(descriptionKey, description);
            }
        }
    }
}
