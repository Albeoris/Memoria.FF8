using System.Globalization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    internal static readonly (string Id, string Label, string Help)[] ConfigCategories =
    [
        ("graphics", "Display & Graphics", "Configure display output, image quality and frame rates."),
        ("audio", "Audio", "Music, sound effects and dialogue voices. Shared across saves for this user."),
        ("controls", "Controls", "Player bindings and controller settings."),
        ("interface", "Interface & Language", "Configure language, interface style, dialogue and battle hints."),
        ("gameplay", "Game & Battle", "Adjust rules and preferences for battles, travel and rewards."),
        ("saves", "Saves", "Configure quick-save retention and automatic saves."),
        ("triple-triad", "Triple Triad", "Board dimensions, cards, Random redraws and move assistance for this game."),
        ("mods", "Mods", "Installed packages, requested enable state and resource status.")
    ];
    private bool IsConfigSettingsScreen => ScreenId == "config" || SettingsPlacement.Pages.ContainsKey(ScreenId) || ScreenId == "new-game-options";
    internal bool Ff7Settings { get; set; }
    internal Func<bool>? IsSettingsTitle { get; set; }

    private IReadOnlyList<MenuEntry> PlayerSettingsCategories() => ConfigCategories.Where(category => !Ff7Settings || category.Id is not ("triple-triad" or "mods")).Select(category => new MenuEntry("config-" + category.Id,
        SystemText("settings.section." + category.Id, category.Label), SystemText("settings.section." + category.Id + ".help", category.Help), category.Id == "mods" ? "mods" : "config-" + category.Id, Enabled: category.Id != "mods" || _screens.ContainsKey("mods"))).ToArray();

    private string ConfigLabel(string id) => LocalizeSettingLabel(id, id switch
    {
        "Triple Triad width" => "Board width",
        "Triple Triad height" => "Board height",
        "Triple Triad blocked cells" => "Blocked cells",
        "Triple Triad hand size" => "Hand size",
        "Triple Triad Random redraws" => "Random redraws",
        "Triple Triad assistance" => "Move assistance",
        "Triple Triad modified Same/Plus" => "Elemental Same/Plus",
        "Infinite magic" => "Spend spell uses instead of stock",
        "Show FPS" => "Frame-rate counter",
        "Field FPS" => "Field and movies",
        "World FPS" => "World map",
        "Battle FPS" => "Battle",
        "Menu FPS" => "Menus and title",
        "Effect volume" => "Sound effects volume",
        "Quick saves" => "Quick saves to keep",
        "Cursor" => "Battle cursor memory",
        "Achievement progress" => "Achievement notifications",
        "UI presentation" => "Interface style",
        "Text scale" => "Menu text scale",
        "UI font" => "Menu font family",
        "UI font size" => "Menu font size",
        "Dialogue font" => "Dialogue font family",
        "Field message" => "Dialogue text speed",
        "Battle ATB mode" => "ATB mode",
        "ATB" => "Battle menu timing",
        _ => MagicUiText.SettingLabel(id)
    });

    internal IReadOnlyList<MenuEntry> ConfigEntries()
    {
        if (ScreenId == "config")
        {
            return PlayerSettingsCategories();
        }
        if (ScreenId == TitleMusicScreen)
        {
            return TitleMusicEntries();
        }
        if (ScreenId == "config-graphics-api")
        {
            MenuSetting graphicsApi = MenuSettings.Definitions.Single(setting => setting.Id == "Graphics backend");
            return graphicsApi.Values.Select(value => new MenuEntry("graphics-api-" + value, LocalizeSettingValue(graphicsApi.Id, value), LocalizeSettingHelp(graphicsApi.Id, graphicsApi.Description),
                Action: new("config", graphicsApi.Id, Value: value))).ToArray();
        }
        bool newGame = ScreenId == "new-game-options";
        string[] ids = newGame ? NewGameSettings.Ids : SettingsPlacement.Pages[ScreenId].Items;
        if (Ff7Settings && ScreenId == "config-gameplay")
        {
            ids = IsSettingsTitle?.Invoke() == true
                ? ["config-speed"]
                : ids.Where(id => id is "config-combat" or "config-speed" || SettingsPlacement.Pages[id].Items.Any(key => Data.SupportedActions.Contains("config:" + key))).ToArray();
        }
        List<MenuEntry> entries = [];
        foreach (string id in ids)
        {
            if (id == TitleMusicScreen)
            {
                if (CanSetTitleMusic)
                {
                    entries.Add(new(id, TitleMusicLabel, TitleMusicHelp, Action: new("title-music-open")));
                }
                continue;
            }
            if (id == WorldCameraScreen)
            {
                if (!Ff7Settings)
                {
                    entries.Add(new(id, SystemText("screen.config-controls-camera.title", "Camera"), SystemText("screen.config-controls-camera.help", "Adjust the world map camera."), id));
                }
                continue;
            }
            if (id == "language")
            {
                if (readLanguages is not null)
                {
                    entries.Add(new(id, SystemText("settings.language.game", "Game language"), LanguageText("help", "Expand a language to see its available editions."), Destination: id));
                }
                continue;
            }
            if (SettingsPlacement.Pages.TryGetValue(id, out var child))
            {
                entries.Add(new MenuEntry(id, SystemText("settings.page." + id, child.Label), SystemText("settings.page." + id + ".help", child.Help), id));
                continue;
            }
            if (id is "config-keyboard" or "config-controller" or "config-controller-settings")
            {
                string label = id == "config-keyboard" ? SystemText("settings.controls.bindings", "Button bindings") : SystemText("settings.controls.gamepad", "Gamepad");
                entries.Add(new MenuEntry(id, label, SystemText("ui.configentries.entry.help.player.controls.shared.across.saves.for.this.user", "Player controls shared across saves for this user."), id));
                continue;
            }
            if (id == "Experience gains" && !Data.SupportedActions.Contains("config:Experience gains"))
            {
                continue;
            }
            if (id == "ATB" && !Data.SupportedActions.Contains("config:ATB"))
            {
                continue;
            }
            if (id == "Bestiary list" && !BestiaryEnabled)
            {
                continue;
            }
            MenuSetting setting = ResolveConfigSetting(MenuSettings.Definitions.Single(setting => setting.Id == id));
            if (!IsDemo && !Data.SupportedActions.Contains("config:" + setting.Id) && (Ff7Settings || !Data.SupportedActions.Contains("config")))
            {
                continue;
            }
            if (id == "Native font profile" && ConfigValue("Text fonts") != "Native")
            {
                continue;
            }
            string value = ConfigValue(setting.Id);
            int next = (Array.IndexOf(setting.Values, value) + 1) % setting.Values.Length;
            string? unavailableReason = setting.Id switch
            {
                "ATB" when Data.BattleWaitForced => SystemText("setting.native-atb.forced-wait", "The active rules require Wait during battle menu selection."),
                "Battle HP gauges" or "Highlight HP changes" when Presentation != MenuPresentation.Vector => SystemText("setting.battle-hp.vector-required", "Choose the Vector interface style to use battle HP gauges."),
                "Highlight HP changes" when ConfigValue("Battle HP gauges") != "On" => SystemText("setting.battle-hp-changes.gauges-required", "Turn on Battle HP gauges to highlight HP changes."),
                "Text layout" when ConfigValue("Text fonts") == "System" => SystemText("setting.text-layout.system", "System fonts always use Adaptive layout."),
                "Chocobo World" => Data.ChocoboWorldUnavailableReason,
                "Experience gains" when Data.ExperienceGainsPreferenceLocked => SystemText("setting.experience-gains.locked", "Experience gains can be changed between battles."),
                "GF Transformations" when Data.GuardianFormsPreferenceLocked => newGame ? SystemText("ui.configentries.unavailablereason.gf.transformations.is.unavailable.until.the.battle.ends", "GF Transformations is unavailable until the battle ends.") : SystemText("ui.configentries.unavailablereason.gf.transformations.is.unavailable.until.the.active.or", "GF Transformations is unavailable until the active or pending battle ends."),
                "Invincibility once per battle" when Data.InvincibilityOncePerBattlePreferenceLocked => SystemText("setting.invincibility-once-per-battle.locked", "Invincibility once per battle is unavailable until the active or pending battle ends."),
                "Limit once per turn" when Data.LimitOncePerTurnForced => SystemText("setting.limit-once-per-turn.forced", "The active rules limit each character to one Limit roll per ATB cycle."),
                "Limit once per turn" when Data.LimitOncePerTurnPreferenceLocked => SystemText("ui.configentries.unavailablereason.limit.once.per.turn.is.unavailable.until.the", "Limit once per turn is unavailable until the active or pending battle ends."),
                "Selphie card Slots" when Data.SelphieCardSlotsPreferenceLocked => SystemText("ui.configentries.unavailablereason.selphie.card.slots.is.unavailable.until.the.active", "Selphie card Slots is unavailable until the active or pending battle ends."),
                "Draw once per spell" when Data.DrawOncePerSpellPreferenceLocked => SystemText("ui.configentries.unavailablereason.draw.once.per.spell.is.unavailable.until.the", "Draw once per spell is unavailable until the active or pending battle ends."),
                "Shared magic stock" or "Infinite magic" => Data.MagicPreferencesUnavailableReason,
                _ => null
            };
            bool hardcoreLocked = IsConfigHardcoreLocked(setting.Id, newGame);
            if (hardcoreLocked)
            {
                unavailableReason = HardcoreConfigLockReason();
            }
            bool enabled = unavailableReason is null;
            string description = LocalizeSettingHelp(setting.Id, setting.Description);
            if (setting.Id == "Turn order position" && FontPreferences.BattleTurnOrderX.HasValue)
            {
                description = TurnOrderText("custom-position-help", "Custom placement is active. Choose any corner to replace it, or use Configure turn order to move the panel.") + " " + description;
            }
            if (setting.Id is "UI font" or "Dialogue font")
            {
                description = FontDisplayValue(setting.Id) + ". " + description;
            }
            string help = newGame && hardcoreLocked ? description : unavailableReason ?? description;
            if (setting.Id == "Additional enemies")
            {
                help += "\n" + AdditionalEnemiesHelpDetails();
            }
            if (setting.Id == "Graphics backend")
            {
                Memoria.FF8.Platform.GraphicsBackend backend = Memoria.FF8.Platform.GraphicsBackendSelection.Parse(value);
                help = (Memoria.FF8.Platform.GraphicsBackendSelection.UnavailableReason(backend, Memoria.FF8.Platform.HostPlatforms.Current) is string reason ? reason + " " : "") + help;
            }
            MenuAction? action = id switch
            {
                "UI presentation" => new("appearance-open"),
                "Graphics backend" => null,
                "Quick saves" when !newGame => new("quick-save-open"),
                "UI font" or "Dialogue font" => new("font-picker-open", id),
                _ => new("config", id, Value: setting.Values[next])
            };
            entries.Add(new MenuEntry(id, ConfigLabel(id), help, id == "Graphics backend" ? "config-graphics-api" : null, action, enabled) { DisabledReason = unavailableReason });
        }
        if (ScreenId == "config-chocobo")
        {
            entries.AddRange(ChocoboWorldActions());
        }
        if (newGame)
        {
            if (!IsNewGamePlusSetup && switchWorld != null)
            {
                entries.Add(new MenuEntry("cross-world", SystemText("crossworld.menu", "Cross-world"), SystemText("crossworld.help", "Choose a world and assign visiting characters."), Action: new MenuAction("new-game-crossworld")));
            }
            entries.Add(new MenuEntry("begin", IsNewGamePlusSetup ? NgText("configure", "Configure New Game+") : SystemText("ui.configentries.entry.label.begin", "Begin"), MagicText("SettingBeginHelp"), Action: new MenuAction("new-game-start")));
        }
        return entries;
    }

    private string ConfigValue(string id) => id switch
    {
        "UI presentation" => Presentation == MenuPresentation.Vector ? "Vector" : "Custom",
        "UI font" => FontPreferences.GetUiFontFamily(Presentation),
        "Limit once per turn" when Data.LimitOncePerTurnForced => "On",
        "Text layout" when ConfigValue("Text fonts") == "System" => "Adaptive",
        _ => Data.Settings.GetValueOrDefault(id, MenuSettings.Definitions.Single(setting => setting.Id == id).Values[0])
    };

    internal IReadOnlyList<MenuEntry> Ff7CombatSettingsEntries()
    {
        string[] hostKeys = Ff7Settings ? ["Battle policy", "Random encounters"] : ["Battle ATB mode", "Battle policy", "Random encounters"];
        IEnumerable<MenuEntry> hostEntries = HostSettingsEntries(hostKeys).Select(entry =>
        {
            MenuSetting setting = MenuSettings.Definitions.Single(option => option.Id == entry.Id);
            return entry with
            {
                Label = ConfigLabel(entry.Id),
                Help = LocalizeSettingHelp(entry.Id, setting.Description),
                Action = entry.Id == "Battle ATB mode" ? entry.Action! with { Kind = "config" } : entry.Action
            };
        });
        return Ff7Settings ? [.. ConfigEntries(), .. hostEntries] : hostEntries.ToArray();
    }

    private bool IsConfigHardcoreLocked(string id, bool newGame) => NewGameSettings.IsLocked(id, Enum.Parse<Memoria.FF8.Runtime.BattleDifficulty>(ConfigValue("Difficulty")), newGame || IsSettingsTitle?.Invoke() == true);

    private string HardcoreConfigLockReason() => SystemText("ui.configentries.unavailablereason.hardcore.is.permanent.and.requires.every.optional.gameplay", "Hardcore requires this gameplay rule to stay On; difficulty becomes permanent after Begin.");

    private MenuSetting ResolveConfigSetting(MenuSetting setting)
    {
        if (setting.Id == "Native font profile")
        {
            return setting with { Values = ReadNativeFontProfiles?.Invoke().ToArray() ?? ["Auto"] };
        }

        if (!UiPreferences.TripleTriadSettingKeys.Contains(setting.Id))
        {
            return setting;
        }
        bool hardcore = ConfigValue("Difficulty") == nameof(Memoria.FF8.Runtime.BattleDifficulty.Hardcore);
        int width = int.TryParse(Data.Settings.GetValueOrDefault("Triple Triad width"), CultureInfo.InvariantCulture, out int configuredWidth) ? configuredWidth : 3;
        int height = int.TryParse(Data.Settings.GetValueOrDefault("Triple Triad height"), CultureInfo.InvariantCulture, out int configuredHeight) ? configuredHeight : 3;
        if (hardcore)
        {
            width = Math.Max(TripleTriadSettings.HardcoreMinimumBoardSide, width);
            height = Math.Max(TripleTriadSettings.HardcoreMinimumBoardSide, height);
        }
        string[] values = setting.Id switch
        {
            "Triple Triad width" or "Triple Triad height" when hardcore => setting.Values.Where(value => int.Parse(value, CultureInfo.InvariantCulture) >= TripleTriadSettings.HardcoreMinimumBoardSide).ToArray(),
            "Triple Triad blocked cells" => setting.Values.Where(value => int.Parse(value, CultureInfo.InvariantCulture) >= (hardcore ? TripleTriadSettings.HardcoreMinimumBlockedCells : 0) && int.Parse(value, CultureInfo.InvariantCulture) <= width * height / 3).ToArray(),
            "Triple Triad Random redraws" when hardcore => setting.Values.Take(TripleTriadSettings.HardcoreMaximumRandomRedraws + 1).ToArray(),
            "Triple Triad assistance" when hardcore => setting.Values.Take((int)TripleTriadSettings.HardcoreMaximumAssistance + 1).ToArray(),
            _ => setting.Values
        };
        return setting with { Values = values };
    }

    private static bool TryConfigNumbers(MenuSetting setting, out float[] numbers)
    {
        List<float> values = [];
        foreach (string value in setting.Values)
        {
            if (!float.TryParse(value.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out float number))
            {
                numbers = [];
                return false;
            }
            values.Add(number);
        }
        numbers = values.Distinct().Order().ToArray();
        return numbers.Length > 1;
    }

    private void SetConfigValue(MenuSetting setting, float value)
    {
        if (setting.Id is "Music volume" or "Effect volume" or "Voice volume")
        {
            Execute(new MenuAction("config", setting.Id, Value: Math.Clamp((int)MathF.Round(value), 0, 100).ToString(CultureInfo.InvariantCulture) + "%"));
            return;
        }
        string closest = setting.Values.MinBy(candidate => MathF.Abs(float.Parse(candidate.TrimEnd('%'), CultureInfo.InvariantCulture) - value))!;
        Execute(new MenuAction("config", setting.Id, Value: closest));
    }

    private static bool IsConfigSlider(string id) => id is "Music volume" or "Effect volume" or "Voice volume" or "World movement speed" or "Field movement speed" or "Battle speed" or "Fast-forward multiplier"
        or "Additional enemies" or "Dialogue font size" or "UI font size" or "Battle roster size" or "Autosaves to keep" or "Autosave interval"
        or "Triple Triad width" or "Triple Triad height" or "Triple Triad blocked cells" or "Triple Triad hand size" or "Triple Triad Random redraws";

    private UiElement BuildConfigRow(MenuEntry entry, int index)
    {
        if (entry.Id == "UI presentation")
        {
            return new InterfaceStyleRow(LocalizeSettingValue(entry.Id, "Vector"), LocalizeSettingValue(entry.Id, "Custom"), Presentation == MenuPresentation.Vector, SelectInterfaceStyle)
            {
                Id = entry.Id,
                Text = entry.Label,
                ContentMeasured = true,
                FontSize = 21 * TextScale,
                PointerSize = 14 * TextScale,
                TextInset = 25 * TextScale,
                FocusChanged = focused => SelectConfigRow(focused, index)
            };
        }
        MenuSetting? definition = MenuSettings.Definitions.FirstOrDefault(candidate => candidate.Id == entry.Id);
        if (definition is null || entry.Id is "Quick saves" or "Graphics backend" or "UI font" or "Dialogue font")
        {
            string value = entry.Id switch
            {
                "UI font" or "Dialogue font" => FontDisplayValue(entry.Id) + " ›",
                "Quick saves" or "Graphics backend" => LocalizeSettingValue(entry.Id, ConfigValue(entry.Id)) + " ›",
                _ when entry.Destination is not null => "›",
                _ => ""
            };
            return BuildSettingsActionRow(entry, index, value);
        }

        MenuSetting setting = ResolveConfigSetting(definition);
        string current = entry.Action?.Kind == "host-config" ? HostSettingValue(entry.Id) : ConfigValue(setting.Id);
        UiElement row;
        if (setting.Values is ["On", "Off"] or ["Off", "On"] || entry.Id == "Cursor")
        {
            bool cursor = entry.Id == "Cursor";
            string on = cursor ? "Memory" : "On";
            string off = cursor ? "Initial" : "Off";
            row = new UiToggleSettingRow
            {
                Text = entry.Label,
                Value = current == on,
                OnText = LocalizeSettingValue(setting.Id, on),
                OffText = LocalizeSettingValue(setting.Id, off),
                ReadOnly = !entry.Enabled,
                ValueChanged = enabled => ApplySettingsValue(entry, enabled ? on : off)
            };
        }
        else if (IsConfigSlider(entry.Id) && TryConfigNumbers(setting, out float[] numbers))
        {
            var slider = new UiNumericSlider
            {
                Text = entry.Label,
                ContentMeasured = true,
                Max = numbers[^1],
                Min = numbers[0],
                Step = setting.Id is "Music volume" or "Effect volume" or "Voice volume" ? 1 : numbers[1] - numbers[0],
                Value = float.TryParse(current.TrimEnd('%'), CultureInfo.InvariantCulture, out float number) ? number : numbers[0],
                ValueFormat = setting.Id == "Fast-forward multiplier" ? "0'x'" : setting.Values[0].EndsWith('%') ? "0'%'" : "0",
                ForcedMinimum = setting.Id == "Additional enemies" ? MinimumAdditionalEnemies(FontPreferences) : 0,
                ValueWidth = 62 * TextScale,
                FontSize = 21 * TextScale,
                PointerSize = 14 * TextScale,
                TextInset = 25 * TextScale,
                TrackHeight = 18 * TextScale,
                ReadOnly = !entry.Enabled,
                ValueChanged = number => SetConfigValue(setting, number)
            };
            row = slider;
        }
        else
        {
            var choice = new UiChoiceRow
            {
                Text = entry.Label,
                Items = Enumerable.Range(0, setting.Values.Length).Select(option => LocalizeSettingValue(setting, option)).ToArray(),
                ReadOnly = !entry.Enabled,
                SelectedIndex = Math.Max(0, Array.IndexOf(setting.Values, current)),
                SelectionChanged = selected => ApplySettingsValue(entry, setting.Values[selected])
            };
            if (setting.Id == "Turn order position" && FontPreferences.BattleTurnOrderX.HasValue)
            {
                choice.Items = new[] { TurnOrderText("custom-position", "Custom placement") }.Concat(choice.Items).ToArray();
                choice.SelectedIndex = 0;
                choice.SelectionChanged = selected =>
                {
                    if (selected > 0)
                    {
                        ApplySettingsValue(entry, setting.Values[selected - 1]);
                    }
                };
            }
            int hardcore = Array.IndexOf(setting.Values, "Hardcore");
            if (setting.Id == "Difficulty" && current == "Hardcore" && hardcore >= 0)
            {
                choice.LockedItems.Add(hardcore);
            }
            row = choice;
        }

        if (row is UiSettingRow settingRow)
        {
            settingRow.ContentMeasured = true;
            settingRow.FontSize = 21 * TextScale;
            settingRow.PointerSize = 14 * TextScale;
            settingRow.TextInset = 25 * TextScale;
            settingRow.LabelLocked = !entry.Enabled;
        }
        row.Id = entry.Id;
        row.FocusChanged = focused => SelectConfigRow(focused, index);
        return row;
    }

    private UiElement BuildSettingsActionRow(MenuEntry entry, int index, string value = "", Action? openDetails = null, UiColor? labelColor = null)
    {
        return new UiActionSettingRow
        {
            Id = entry.Id,
            Text = entry.Label,
            LabelColor = labelColor,
            Value = value,
            ContentMeasured = true,
            FontSize = 21 * TextScale,
            PointerSize = 14 * TextScale,
            TextInset = 25 * TextScale,
            LabelLocked = !entry.Enabled,
            FocusChanged = focused => SelectConfigRow(focused, index),
            Click = () => Activate(index),
            OpenDetails = openDetails
        };
    }

    private void ApplySettingsValue(MenuEntry entry, string value)
    {
        if (entry.Action is { } action)
        {
            Execute(action with { Value = value });
            SoundRequested?.Invoke(actionSound ?? MenuSound.Move);
        }
    }

    private void SelectConfigRow(bool focused, int index)
    {
        if (!focused)
        {
            return;
        }
        if (settingsWorkspace is not null && settingsPaneScreen == ScreenId)
        {
            settingsPane = SettingsPane.Content;
        }
        if (SelectedIndex != index)
        {
            Select(index, Entries.Count);
        }
    }
}
