using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

public sealed partial class MenuController
{
    private Func<UiPreferences>? _readPreferences;
    private UiPreferences demoFontPreferences = new();
    private Action<MenuAction>? _writePreferences;
    private bool IsHostSettingsScreen => ScreenId == "debug-battle";
    private bool UseHostControls => !IsFixtureContext && IsControlsScreen;
    private Func<bool>? _hasActiveBattle;
    private Action<bool>? _completeActiveBattle;
    private Func<bool>? hasOutcomeContext;
    private Func<bool>? canCompleteOutcome;
    private Func<bool>? isTripleTriadOutcome;

    internal void ConnectInstantOutcomes(Func<bool> hasContext, Func<bool> canComplete, Action<bool> complete, Func<bool>? isTripleTriad = null)
    {
        hasOutcomeContext = hasContext;
        canCompleteOutcome = canComplete;
        isTripleTriadOutcome = isTripleTriad;
        _completeActiveBattle = complete;
    }

    internal IReadOnlyList<MenuEntry> InstantOutcomeEntries()
    {
        if (!(hasOutcomeContext?.Invoke() ?? _hasActiveBattle?.Invoke() ?? false))
        {
            return [];
        }
        bool enabled = canCompleteOutcome?.Invoke() ?? _hasActiveBattle?.Invoke() == true;
        bool cards = isTripleTriadOutcome?.Invoke() == true;
        string unavailable = SystemText("debug.outcome.turn-required", "Available on your turn.");
        return
        [
            new("instant-victory", cards ? SystemText("debug.outcome.win.cards", "Win current Triple Triad match") : SystemText("debug.outcome.win.battle", "Win current battle"), SystemText("debug.outcome.win.help", "End the current event with a victory."), Action: new("battle-debug-outcome", Value: "Victory"), Enabled: enabled) { DisabledReason = unavailable },
            new("instant-defeat", cards ? SystemText("debug.outcome.lose.cards", "Lose current Triple Triad match") : SystemText("debug.outcome.lose.battle", "Lose current battle"), SystemText("debug.outcome.lose.help", "End the current event with a defeat."), Action: new("battle-debug-outcome", Value: "Defeat"), Enabled: enabled) { DisabledReason = unavailable }
        ];
    }

    internal void ConnectBattleSettings(Func<bool> hasActiveBattle, Action<bool> completeActiveBattle)
    {
        _hasActiveBattle = hasActiveBattle;
        _completeActiveBattle = completeActiveBattle;
    }

    internal IReadOnlyList<MenuEntry> BattleSettingsEntries()
    {
        return
        [
            .. DebugEntries(
                (new("weapons-limits", LoadoutText("title", "Weapons & Limit Breaks"), BattleLoadoutEditorEntryHelp, Action: new("loadout-open"), Enabled: BattleLoadoutEditorAvailable), BattleLoadoutEditorAvailable),
                (new("battle-laboratory", SystemText("ui.battlesettingsentries.entry.label.battle.laboratory", "Battle laboratory…"), SystemText("ui.battlesettingsentries.entry.help.edit.an.isolated.scenario.start.launches.it.explicitly", "Edit an isolated scenario; Start launches it explicitly."), Action: new("open-battle-debug"), Enabled: BattleDebugAvailable), BattleDebugAvailable),
                (new("gameplay-rules", SystemText("debug.battle.game-rules", "Current game rules"), SystemText("debug.battle.game-rules.help", "Adjust Draw, rewards, magic, damage, Rare Item and Scan rules."), Action: new("gameplay-rule-open"), Enabled: GameplayTuningAvailable), GameplayTuningAvailable)),
            .. (ConnectedDebugToolsOnly && _writePreferences is null ? [] : HostSettingsEntries("Battle policy", "Random encounters")),
            .. (ConnectedDebugToolsOnly ? [] : HostSettingsEntries("Battle Assist"))
        ];
    }

    private static int MinimumAdditionalEnemies(UiPreferences preferences)
    {
        GameplayPreferences gameplay = new() { Difficulty = preferences.Difficulty };
        return gameplay.GetMinimumAdditionalEnemies();
    }

    private string AdditionalEnemiesHelpDetails()
    {
        string party = SystemText("ui.configentries.additional-enemies.party", "+1 enemy per party member beyond three.");
        return MinimumAdditionalEnemies(FontPreferences) > 0 ? party + " " + SystemText("ui.configentries.additional-enemies.hardcore", "Hardcore: minimum 1.") : party;
    }

    private UiElement BuildBattleSettingsRows()
    {
        IReadOnlyList<MenuEntry> entries = Entries;
        var rows = new UiGrid { Columns = 1, Gap = 0 };
        for (int index = 0; index < entries.Count; index++)
        {
            int selected = index;
            MenuEntry entry = entries[index];
            rows.RowDefinitions.Add(UiGridLength.Pixel(38 * TextScale));
            UiElement row = new UiButton
            {
                Text = entry.Label,
                FontSize = 19 * TextScale,
                TextInset = 23,
                DrawBackground = false,
                HighlightSelection = false,
                Enabled = entry.Enabled,
                Click = () => Activate(selected)
            };
            row.Id = entry.Id;
            row.FocusChanged = focused => SelectConfigRow(focused, selected);
            Place(rows, row, selected);
        }
        return rows;
    }

    internal IReadOnlyList<string> BattleSettingsDetails() => [battleSource?.Invoke() ?? (_hasActiveBattle?.Invoke() == true ? SystemText("ui.battlesettingsdetails.details.active.battle", "Active battle") : SystemText("ui.battlesettingsdetails.details.no.active.battle", "No active battle")), FormatSystemText("ui.battlesettingsdetails.details.encounter.execution.template", "Encounter execution: {0}", (HostSettingValue("Battle policy") == "Instant victory" ? SystemText("ui.battlesettingsdetails.details.automatic.victory", "Automatic victory") : SystemText("ui.battlesettingsdetails.details.full.combat", "Full combat"))), SystemText("ui.battlesettingsdetails.details.applies.to.the.current.game.at.title.it", "Applies to the current game; at Title it is the new-game default."), SystemText("ui.battlesettingsdetails.details.save.normally.to.retain.current.game.changes", "Save normally to retain current-game changes."), SelectedEntry?.Help ?? ""];
    private Func<string>? battleSource;
    private bool pendingEncounterPolicy;
    private Func<bool>? hasPendingEncounter;
    private Func<bool>? encounterPolicyHasConsequence;
    internal void ConnectEncounterPolicyConsequence(Func<bool> read) => encounterPolicyHasConsequence = read;
    internal void ConnectPendingEncounter(Func<bool> read) => hasPendingEncounter = read;
    internal void ConnectBattleSource(Func<string> read) => battleSource = read;

    internal void ConnectPreferences(Func<UiPreferences> read, Action<MenuAction>? write = null)
    {
        _readPreferences = read;
        _writePreferences = write;
    }

    internal IReadOnlyList<MenuEntry> HostSettingsEntries(params string[] keys)
    {
        return keys.Select(key =>
        {
            MenuSetting setting = MenuSettings.Definitions.Single(setting => setting.Id == key);
            string value = HostSettingValue(key);
            int next = (Array.IndexOf(setting.Values, value) + 1) % setting.Values.Length;
            if (key == "Battle Assist")
            {
                return new MenuEntry(key, SystemText("debug.battle.assist", "Battle Assist"), SystemText("debug.battle.assist.help", "Immortal Phoenix revives the party after a full knockout and increases its stats. Remastered fills HP and ATB and enables Limit Breaks."), Action: new MenuAction("host-config", key, Value: setting.Values[next]), Enabled: _writePreferences is not null);
            }
            return new MenuEntry(key, key == "Battle policy" ? FormatSystemText("ui.hostsettingsentries.entry.label.encounter.execution.template", "Encounter execution   {0}", (value == "Instant victory" ? SystemText("ui.hostsettingsentries.entry.label.automatic.victory", "Automatic victory") : value)) : $"{key}   {value}", setting.Description, Action: new MenuAction("host-config", key, Value: setting.Values[next]), Enabled: _writePreferences is not null);
        }).ToArray();
    }

    internal void PopulateHostSettingValues(MenuData data, IEnumerable<string> keys)
    {
        foreach (string key in keys)
        {
            data.Settings[key] = HostSettingValue(key);
            data.SupportedActions.Add("config:" + key);
        }
    }

    private string HostSettingValue(string key)
    {
        UiPreferences preferences = FontPreferences;
        return key switch
        {
            "Graphics backend" => preferences.Graphics.Backend.ToString(),
            "Anti-aliasing" => preferences.Graphics.AntiAliasingLabel,
            "Texture filtering" => preferences.Graphics.TextureFiltering ? "On" : "Off",
            "Window mode" => preferences.BorderlessWindow ? "Borderless" : "Windowed",
            "On focus loss" => preferences.FocusLossLabel,
            "V-Sync" => preferences.VSync ? "On" : "Off",
            "Native field shadows" => preferences.NativeFieldShadows ? "On" : "Off",
            "Field side bars" => preferences.BlurFieldSideBars ? "Blur" : "Black",
            "Field FPS" => preferences.FieldFps.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "World FPS" => preferences.WorldFps.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "Battle FPS" => preferences.BattleFps.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "Menu FPS" => preferences.MenuFps == 0 ? "Unlimited" : preferences.MenuFps.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "Show FPS" => preferences.ShowFps ? "On" : "Off",
            "Achievement progress" => preferences.AchievementNotifications.ToString(),
            "Enemy spell names" => preferences.ShowEnemySpellNames ? "On" : "Off",
            "Battle HP gauges" => preferences.ShowBattleHpGauges ? "On" : "Off",
            "Highlight HP changes" => preferences.HighlightBattleHpChanges ? "On" : "Off",
            "Scan hints" => preferences.BattleScanHints.ToString(),
            "Turn order" => preferences.BattleTurnOrder.ToString(),
            "Turn order position" => preferences.BattleTurnOrderPosition.ToString(),
            "Bestiary item reveal" => preferences.BestiaryRevealDefeats.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "ATB gauges" => preferences.BattleAtbGauges.ToString(),
            "Quick saves" => preferences.QuickSaveCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "Autosaves" => preferences.AutoSaveEnabled ? "On" : "Off",
            "Autosaves to keep" => preferences.AutoSaveCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "Autosave on location entry" => preferences.AutoSaveOnLocationEntry ? "On" : "Off",
            "Autosave interval" => preferences.AutoSaveIntervalMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "UI presentation" => preferences.MenuPresentation == MenuPresentation.Vector ? "Vector" : "Custom",
            "Text scale" => preferences.TextScale + "%",
            "World movement speed" => preferences.WorldMovementSpeedPercent + "%",
            "Field movement speed" => preferences.FieldMovementSpeedPercent + "%",
            "Battle speed" => preferences.BattleSpeedPercent + "%",
            "Fast-forward multiplier" => preferences.FastForwardMultiplier.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "UI font" => preferences.GetUiFontFamily(Presentation),
            "UI font size" => preferences.UiFontSize.ToString(),
            "Text fonts" => preferences.TextFontMode.ToString(),
            "Text layout" => preferences.TextLayoutMode == GameTextLayoutMode.OriginalCompatible ? "Original-compatible" : "Adaptive",
            "Native font profile" => preferences.NativeFontProfileId,
            "Dialogue font" => preferences.DialogueFontFamily,
            "Dialogue font size" => preferences.DialogueFontSize.ToString(),
            "Music volume" => preferences.MusicVolume + "%",
            "Effect volume" => preferences.SoundVolume + "%",
            "Voice volume" => preferences.VoiceVolume + "%",
            "Cursor" => preferences.CursorMemory ? "Memory" : "Initial",
            "Field message" => preferences.FieldMessageSpeed.ToString(),
            "Vibration" => CurrentControls.VibrationEnabled ? "On" : "Off",
            "Invincibility once per battle" => preferences.InvincibilityOncePerBattle ? "On" : "Off",
            "Limit once per turn" => preferences.LimitOncePerTurn ? "On" : "Off",
            "Selphie card Slots" => preferences.SelphieCardSlots ? "On" : "Off",
            "Card Mod once" => preferences.CardModOnce ? "On" : "Off",
            "Weapon magazine required" => preferences.WeaponMagazineRequired ? "On" : "Off",
            "Weapon upgrade order" => preferences.WeaponUpgradeOrder ? "On" : "Off",
            "Battle roster size" => (preferences.BattleAllyCount == 0 ? 3 : preferences.BattleAllyCount).ToString(System.Globalization.CultureInfo.InvariantCulture),
            "Draw once per spell" => preferences.DrawOncePerSpell ? "On" : "Off",
            "Difficulty" => preferences.Difficulty.ToString(),
            "Battle ATB mode" => preferences.AtbMode == Memoria.FF8.Runtime.BattleAtbMode.Normal ? "Classic" : "Turn Based",
            "Gunblade trigger" => preferences.GunbladeMode.ToString(),
            "Battle policy" => preferences.BattlePolicyLabel,
            "Triple Triad width" => preferences.TripleTriad.Width.ToString(),
            "Triple Triad height" => preferences.TripleTriad.Height.ToString(),
            "Triple Triad blocked cells" => preferences.TripleTriad.BlockedCellCount.ToString(),
            "Triple Triad hand size" => preferences.TripleTriad.HandSize.ToString(),
            "Triple Triad Random redraws" => preferences.TripleTriad.RandomRedraws.ToString(),
            "Triple Triad assistance" => preferences.TripleTriad.Assistance.ToString(),
            "Triple Triad modified Same/Plus" => preferences.TripleTriad.UseModifiedSamePlus ? "On" : "Off",
            "Rare card markers" => preferences.RareCardMarkers ? "On" : "Off",
            "Random encounters" => preferences.RandomEncounters ? "On" : "Off",
            "Battle Assist" => preferences.BattleAssist.ToString(),
            _ => throw new NotSupportedException($"Unknown local setting '{key}'.")
        };
    }

    private bool ExecuteHostSettingsAction(MenuAction action)
    {
        if (IsDemo && action.Kind == "demo-reset")
        {
            demoFontPreferences = new UiPreferences();
        }
        if (action.Kind == "encounter-policy-confirm")
        {
            if (ScreenId == "debug-policy-confirm" && pendingEncounterPolicy)
            {
                pendingEncounterPolicy = false;
                Back();
                _writePreferences?.Invoke(new("config", "Battle policy", Value: "Instant victory"));
                Message = "";
            }
            return true;
        }
        if (action.Kind == "battle-debug-outcome")
        {
            if (_completeActiveBattle is null || !(canCompleteOutcome?.Invoke() ?? _hasActiveBattle?.Invoke() == true))
            {
                SetSystemMessage(() => SystemText("ui.executehostsettingsaction.message.instant.outcomes.are.available.only.on.your.turn", "Instant outcomes are available only on your turn in battle or Triple Triad."));
                return true;
            }
            if (action.Value is not ("Victory" or "Defeat"))
            {
                throw new ArgumentException("Unsupported debug battle outcome.");
            }
            _completeActiveBattle(action.Value == "Victory");
            Message = "";
            return true;
        }
        if (action.Kind != "host-config")
        {
            return false;
        }
        if (_writePreferences is null)
        {
            SetSystemMessage(() => SystemText("ui.executehostsettingsaction.message.local.settings.are.not.connected.to.this.menu", "Local settings are not connected to this menu host."));
            return true;
        }
        if (action.SubjectId is not ("Battle policy" or "Random encounters" or "Battle Assist"))
        {
            SetSystemMessage(() => SystemText("ui.executehostsettingsaction.message.this.preference.has.its.canonical.editor.in.config", "This preference has its canonical editor in Config."));
            return true;
        }
        if (action.SubjectId == "Battle policy" && action.Value == "Instant victory" && (encounterPolicyHasConsequence?.Invoke() ?? (_hasActiveBattle?.Invoke() == true || hasPendingEncounter?.Invoke() == true)))
        {
            pendingEncounterPolicy = true;
            Push("debug-policy-confirm");
            return true;
        }
        _writePreferences(action with { Kind = "config" });
        Message = "";
        return true;
    }
}
