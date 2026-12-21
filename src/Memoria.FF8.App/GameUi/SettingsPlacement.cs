namespace Memoria.FF8.GameUi;

internal enum SettingsAudience
{
    Player,
    Developer,
    Fixture,
    Excluded
}
internal sealed record SettingsPage(string Label, string Help, string[] Items);
internal sealed record SettingPlacement(string Identity, string LegacyKey, SettingsAudience Audience, string Page, string Group, int Order, string Target, string Scope, string Kind = "scalar")
{
    internal string DefaultSource => Target.StartsWith("ControlsProfile", StringComparison.Ordinal) ? "ControlsProfile.CreateDefault" : Audience is SettingsAudience.Fixture or SettingsAudience.Excluded ? "MenuSettings fixture" : "UiPreferences / GameplayPreferences defaults";
    internal string DomainSource => "MenuSettings.Definitions:" + LegacyKey;
    internal string CommandOwner => LegacyKey == "Quick saves" ? "PlayerSaveStore.CommitQuickSaveCount" : LegacyKey == "Vibration" ? "ControlsProfile" : "Existing config command provider";
    internal string Application => LegacyKey == "Graphics backend" ? "Requires restart; applies on next start" : LegacyKey == "Quick saves" ? "Staged; persist then prune after exact-count review" : Scope.StartsWith("Game", StringComparison.Ordinal) ? "Session; normal game save; owner checks may defer/reject" : "Immediate global preference";
}

/// <summary>Explicit placement adapts legacy command keys without changing persistence owners.</summary>
internal static class SettingsPlacement
{
    internal static readonly IReadOnlyDictionary<string, SettingsPage> Pages = new Dictionary<string, SettingsPage>(StringComparer.Ordinal)
    {
        ["config-graphics"] = new("Display & Graphics", "Configure display output, image quality and frame rates.",
            ["Window mode", "On focus loss", "V-Sync", "Anti-aliasing", "Texture filtering", "Native field shadows", "Field side bars", "Show FPS", "config-frame-limits", "Graphics backend"]),
        ["config-frame-limits"] = new("Frame rate limits", "Presentation caps; simulation speed is unchanged. V-Sync can limit output further.",
            ["Field FPS", "World FPS", "Battle FPS", "Menu FPS"]),
        ["config-graphics-api"] = new("Graphics API", "Choose an available graphics API. It applies after restarting.", []),
        ["config-audio"] = new("Audio", "Output levels shared across saves.",
            ["Music volume", "Effect volume", "Voice volume"]),
        ["config-controls"] = new("Controls", "Player bindings and controller preferences.",
            ["config-keyboard", "config-controller-settings", MenuController.WorldCameraScreen]),
        ["config-interface"] = new("Interface & Language", "Configure language, interface style, dialogue and battle hints.",
            ["language", MenuController.TitleMusicScreen, "Text scale", "UI presentation", "Battle HP gauges", "Highlight HP changes", "ATB gauges", "Field message", "Cursor", "Achievement progress", "Enemy spell names", "Scan hints", "Turn order", "Turn order position", "Bestiary item reveal", "config-text"]),
        [MenuController.TitleMusicScreen] = new("Title screen music", "Choose the music for this game's title screen.", []),
        ["config-text"] = new("Advanced text and fonts", "Menu text uses design pixels multiplied by text scale. Dialogue uses field pixels.",
            ["Text fonts", "Text layout", "Native font profile", "UI font", "UI font size", "Dialogue font", "Dialogue font size"]),
        ["config-gameplay"] = new("Game & Battle", "Adjust rules and preferences for battles, travel and rewards.",
            ["config-combat", "config-speed", "config-magic", "config-exploration", "config-chocobo"]),
        ["config-speed"] = new("Game speed", "Fast-forward multiplies the configured speeds. Battle sound effects stay synchronized.",
            ["World movement speed", "Field movement speed", "Battle speed", "Fast-forward multiplier"]),
        ["config-chocobo"] = new("Chocobo World", "Choose a reward provider; acquired rewards remain recorded when switching modes.", ["Chocobo World"]),
        ["config-combat"] = new("Battle rules", "Choose battle timing, party capacity and optional combat rules.",
            ["Difficulty", "Battle ATB mode", "ATB", "Gunblade trigger", "Limit once per turn", "Selphie card Slots", "Invincibility once per battle", "Battle roster size", "Additional enemies", "Experience gains"]),
        ["config-magic"] = new("Magic and Guardian Forces", "Changes can require review or remain pending until a safe boundary. Save the game to retain game rules.",
            ["Draw once per spell", "Shared magic stock", "Infinite magic", "GF Transformations"]),
        ["config-triple-triad"] = new("Triple Triad", "Rules apply to this game; Title sets new-game defaults. Rare-card markers are shared across saves.",
            ["Triple Triad width", "Triple Triad height", "Triple Triad blocked cells", "Triple Triad hand size", "Triple Triad Random redraws", "Triple Triad assistance", "Triple Triad modified Same/Plus", "Rare card markers"]),
        ["config-exploration"] = new("Weapons and items", "Choose weapon upgrade and card conversion rules.",
            ["Weapon magazine required", "Weapon upgrade order", "Card Mod once"]),
        ["config-saves"] = new("Saves", "Configure quick-save retention and automatic saves.",
            ["Quick saves", "Autosaves", "Autosave on location entry", "Autosaves to keep", "Autosave interval"])
    };

    internal static readonly IReadOnlyList<SettingPlacement> All = Create();

    private static IReadOnlyList<SettingPlacement> Create()
    {
        Dictionary<string, string> identities = new(StringComparer.Ordinal)
        {
            ["Show FPS"] = "frame-counter",
            ["Achievement progress"] = "achievement-progress",
            ["Enemy spell names"] = "enemy-spell-names",
            ["Battle HP gauges"] = "battle-hp-gauges",
            ["Highlight HP changes"] = "battle-hp-changes",
            ["Scan hints"] = "scan-hints",
            ["Turn order"] = "turn-order",
            ["Turn order position"] = "turn-order-position",
            ["ATB gauges"] = "atb-gauges",
            ["Bestiary item reveal"] = "bestiary-reveal",
            ["Window mode"] = "window-mode",
            ["On focus loss"] = "focus-loss",
            ["V-Sync"] = "vsync",
            ["Native field shadows"] = "native-field-shadows",
            ["Field side bars"] = "field-side-bars",
            ["Graphics backend"] = "graphics-backend",
            ["Anti-aliasing"] = "msaa",
            ["Texture filtering"] = "texture-filtering",
            ["Field FPS"] = "field-cap",
            ["World FPS"] = "world-cap",
            ["Battle FPS"] = "battle-cap",
            ["Menu FPS"] = "menu-cap",
            ["Sound"] = "native-sound",
            ["Controller"] = "native-controller",
            ["Quick saves"] = "quick-save-retention",
            ["Autosaves"] = "autosaves",
            ["Autosaves to keep"] = "autosave-retention",
            ["Autosave on location entry"] = "autosave-on-location-entry",
            ["Autosave interval"] = "autosave-interval",
            ["Cursor"] = "cursor-memory",
            ["ATB"] = "native-atb",
            ["Invincibility once per battle"] = "invincibility-once-per-battle",
            ["Limit once per turn"] = "limit-once-per-turn",
            ["Selphie card Slots"] = "selphie-card-slots",
            ["Card Mod once"] = "card-mod-once",
            ["Weapon magazine required"] = "weapon-magazine-required",
            ["Weapon upgrade order"] = "weapon-upgrade-order",
            ["Battle roster size"] = "battle-roster-size",
            ["Additional enemies"] = "additional-enemies",
            ["Draw once per spell"] = "draw-once-per-spell",
            ["Chocobo World"] = "chocobo-world",
            ["Difficulty"] = "difficulty",
            ["Battle ATB mode"] = "atb-mode",
            ["Shared magic stock"] = "shared-magic",
            ["Infinite magic"] = "infinite-magic",
            ["GF Transformations"] = "guardian-forms",
            ["Gunblade trigger"] = "gunblade",
            ["Battle policy"] = "encounter-execution",
            ["Battle Assist"] = "battle-assist",
            ["Triple Triad width"] = "triple-triad-width",
            ["Triple Triad height"] = "triple-triad-height",
            ["Triple Triad blocked cells"] = "triple-triad-blocked-cells",
            ["Triple Triad hand size"] = "triple-triad-hand-size",
            ["Triple Triad Random redraws"] = "triple-triad-random-redraws",
            ["Triple Triad assistance"] = "triple-triad-assistance",
            ["Triple Triad modified Same/Plus"] = "triple-triad-modified-same-plus",
            ["Rare card markers"] = "rare-card-markers",
            ["Random encounters"] = "random-encounters",
            ["Battle speed"] = "battle-speed",
            ["World movement speed"] = "world-movement-speed",
            ["Field movement speed"] = "field-movement-speed",
            ["Fast-forward multiplier"] = "fast-forward-multiplier",
            ["Battle message"] = "native-battle-message",
            ["Field message"] = "dialogue-speed",
            ["Scan"] = "native-scan",
            ["Experience gains"] = "experience-gains",
            ["Camera movement"] = "native-camera",
            ["Battle control"] = "native-battle-control",
            ["Vibration"] = "controller-vibration",
            ["Music volume"] = "music-volume",
            ["Effect volume"] = "effects-volume",
            ["Voice volume"] = "voice-volume",
            ["UI presentation"] = "interface-style",
            ["Text scale"] = "menu-scale",
            ["UI font"] = "menu-font",
            ["UI font size"] = "menu-font-size",
            ["Text fonts"] = "text-font-source",
            ["Text layout"] = "text-layout",
            ["Native font profile"] = "native-font-profile",
            ["Dialogue font"] = "dialogue-font",
            ["Dialogue font size"] = "dialogue-font-size"
        };
        List<SettingPlacement> result = [];
        foreach (MenuSetting setting in MenuSettings.Definitions)
        {
            if (!identities.TryGetValue(setting.Id, out string? identity))
            {
                throw new InvalidOperationException($"Setting '{setting.Id}' requires an explicit disposition.");
            }
            var placement = Pages.FirstOrDefault(page => page.Value.Items.Contains(setting.Id));
            SettingsAudience audience = setting.Id switch
            {
                "Sound" or "Controller" => SettingsAudience.Excluded,
                "Battle message" or "Scan" or "Camera movement" or "Battle control" => SettingsAudience.Fixture,
                "Battle policy" or "Battle Assist" or "Random encounters" => SettingsAudience.Developer,
                _ => SettingsAudience.Player
            };
            string page = placement.Key ?? (setting.Id == "Vibration" ? "config-controller-settings" : audience == SettingsAudience.Developer ? "debug-battle" : "");
            if (audience == SettingsAudience.Player && page.Length == 0)
            {
                throw new InvalidOperationException($"Player setting '{setting.Id}' has no canonical page.");
            }
            string scope = setting.Id switch
            {
                _ when UiPreferences.TripleTriadSettingKeys.Contains(setting.Id) => "Game / Title default",
                "Shared magic stock" or "Infinite magic" or "Chocobo World" => "Game / Title session",
                "Experience gains" or "ATB" => "Game",
                "Weapon magazine required" or "Weapon upgrade order" or "Card Mod once" or "Draw once per spell" or "Limit once per turn" or "Invincibility once per battle" or "Selphie card Slots" or "Difficulty" or "Battle ATB mode" or "Battle roster size" or "Additional enemies" or "GF Transformations" or "Gunblade trigger" or "Battle policy" or "Battle Assist" or "Random encounters" => "Game / Title default",
                _ => audience is SettingsAudience.Excluded or SettingsAudience.Fixture ? "Fixture" : "Global"
            };
            string target = setting.Id switch
            {
                "Show FPS" => "UiPreferences.ShowFps",
                "Achievement progress" => "UiPreferences.AchievementNotifications",
                "Enemy spell names" => "UiPreferences.ShowEnemySpellNames",
                "Battle HP gauges" => "UiPreferences.ShowBattleHpGauges",
                "Highlight HP changes" => "UiPreferences.HighlightBattleHpChanges",
                "Scan hints" => "UiPreferences.BattleScanHints",
                "Turn order" => "UiPreferences.BattleTurnOrder",
                "Turn order position" => "UiPreferences.BattleTurnOrderPosition",
                "ATB gauges" => "UiPreferences.BattleAtbGauges",
                "Bestiary item reveal" => "UiPreferences.BestiaryRevealDefeats",
                "Experience gains" => "NativeInputConfiguration.ExperienceDisabled",
                "ATB" => "NativeInputConfiguration.BattleWait",
                "Window mode" => "UiPreferences.BorderlessWindow",
                "On focus loss" => "UiPreferences.PauseOnFocusLoss",
                "V-Sync" => "UiPreferences.VSync",
                "Native field shadows" => "UiPreferences.NativeFieldShadows",
                "Field side bars" => "UiPreferences.BlurFieldSideBars",
                "Graphics backend" => "UiPreferences.Graphics.Backend",
                "Anti-aliasing" => "UiPreferences.Graphics.MsaaSamples",
                "Texture filtering" => "UiPreferences.Graphics.TextureFiltering",
                "Field FPS" => "UiPreferences.FieldFps",
                "World FPS" => "UiPreferences.WorldFps",
                "Battle FPS" => "UiPreferences.BattleFps",
                "Menu FPS" => "UiPreferences.MenuFps",
                "World movement speed" => "UiPreferences.WorldMovementSpeedPercent",
                "Field movement speed" => "UiPreferences.FieldMovementSpeedPercent",
                "Battle speed" => "UiPreferences.BattleSpeedPercent",
                "Fast-forward multiplier" => "UiPreferences.FastForwardMultiplier",
                "Quick saves" => "UiPreferences.QuickSaveCount",
                "Autosaves" => "UiPreferences.AutoSaveEnabled",
                "Autosaves to keep" => "UiPreferences.AutoSaveCount",
                "Autosave on location entry" => "UiPreferences.AutoSaveOnLocationEntry",
                "Autosave interval" => "UiPreferences.AutoSaveIntervalMinutes",
                "Cursor" => "UiPreferences.CursorMemory",
                "Invincibility once per battle" => "GameplayPreferences.InvincibilityOncePerBattle",
                "Limit once per turn" => "GameplayPreferences.LimitOncePerTurn",
                "Selphie card Slots" => "GameplayPreferences.SelphieCardSlots",
                "Card Mod once" => "GameplayPreferences.CardModOnce",
                "Weapon magazine required" => "GameplayPreferences.WeaponMagazineRequired",
                "Weapon upgrade order" => "GameplayPreferences.WeaponUpgradeOrder",
                "Draw once per spell" => "GameplayPreferences.DrawOncePerSpell",
                "Chocobo World" => "GameplayPreferences.ChocoboWorldMode",
                "Difficulty" => "GameplayPreferences.Difficulty",
                "Battle roster size" => "GameplayPreferences.BattleAllyCount",
                "Additional enemies" => "GameplayPreferences.AdditionalEnemies",
                "Battle ATB mode" => "GameplayPreferences.AtbMode",
                "Shared magic stock" => "GameplayPreferences.SharedMagicStock",
                "Infinite magic" => "GameplayPreferences.InfiniteMagic",
                "GF Transformations" => "GameplayPreferences.GuardianFormsEnabled",
                "Gunblade trigger" => "GameplayPreferences.GunbladeMode",
                "Battle policy" => "BattlePolicy.FullBattlePlaythrough",
                "Battle Assist" => "GameplayPreferences.BattleAssist",
                "Triple Triad width" => "GameplayPreferences.TripleTriad.Width",
                "Triple Triad height" => "GameplayPreferences.TripleTriad.Height",
                "Triple Triad blocked cells" => "GameplayPreferences.TripleTriad.BlockedCellCount",
                "Triple Triad hand size" => "GameplayPreferences.TripleTriad.HandSize",
                "Triple Triad Random redraws" => "GameplayPreferences.TripleTriad.RandomRedraws",
                "Triple Triad assistance" => "GameplayPreferences.TripleTriad.Assistance",
                "Triple Triad modified Same/Plus" => "GameplayPreferences.TripleTriad.UseModifiedSamePlus",
                "Rare card markers" => "UiPreferences.RareCardMarkers",
                "Random encounters" => "RandomEncounters.Enabled",
                "Field message" => "UiPreferences.FieldMessageSpeed",
                "Vibration" => "ControlsProfile.Controller.VibrationEnabled",
                "Music volume" => "UiPreferences.MusicVolume",
                "Effect volume" => "UiPreferences.SoundVolume",
                "Voice volume" => "UiPreferences.VoiceVolume",
                "UI presentation" => "UiPreferences.MenuPresentation",
                "Text scale" => "UiPreferences.TextScale",
                "UI font" => "UiPreferences.CurrentPresentationFont",
                "UI font size" => "UiPreferences.UiFontSize",
                "Text fonts" => "UiPreferences.TextFontMode",
                "Text layout" => "UiPreferences.TextLayoutMode",
                "Native font profile" => "UiPreferences.NativeFontProfileId",
                "Dialogue font" => "UiPreferences.DialogueFontFamily",
                "Dialogue font size" => "UiPreferences.DialogueFontSize",
                _ when audience is SettingsAudience.Fixture or SettingsAudience.Excluded => "Fixture." + identity,
                _ => throw new InvalidOperationException($"Setting '{setting.Id}' has no explicit command owner.")
            };
            result.Add(new(identity, setting.Id, audience, page, page == "config-text" ? setting.Id.StartsWith("Dialogue", StringComparison.Ordinal) || setting.Id == "Field message" ? "Dialogue" : "Menus" : page == "config-exploration" ? setting.Id == "Quick saves" || UiPreferences.AutoSaveSettingKeys.Contains(setting.Id) ? "Saving" : "Exploration" : "", placement.Value is null ? 0 : Array.IndexOf(placement.Value.Items, setting.Id), target, scope));
        }
        return result;
    }
}
