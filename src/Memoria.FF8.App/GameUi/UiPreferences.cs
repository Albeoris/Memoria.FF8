using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Platform;

namespace Memoria.FF8.GameUi;

[JsonConverter(typeof(JsonStringEnumConverter<AchievementNotificationMode>))]
internal enum AchievementNotificationMode
{
    Off,
    Unlocks,
    Progress
}

/// <summary>Local presentation preferences and battle settings applied to the running game.</summary>
internal sealed partial record UiPreferences
{
    public MenuPresentation MenuPresentation { get; init; } = MenuPresentation.Vector;
    public GraphicsPreferences Graphics { get; init; } = new();
    public int WindowWidth { get; init; } = 1024;
    public int WindowHeight { get; init; } = 768;
    public bool BorderlessWindow { get; init; }
    public bool PauseOnFocusLoss { get; init; } = true;
    internal string FocusLossLabel => PauseOnFocusLoss ? "Pause" : "Keep running";
    public bool VSync { get; init; } = true;
    public bool NativeFieldShadows { get; init; } = true;
    public bool BlurFieldSideBars { get; init; }
    public bool ShowFps { get; init; }
    public AchievementNotificationMode AchievementNotifications { get; init; } = AchievementNotificationMode.Unlocks;
    public bool ShowEnemySpellNames { get; init; }
    public bool ShowBattleHpGauges { get; init; }
    public bool HighlightBattleHpChanges { get; init; }
    public BattleScanHintMode BattleScanHints { get; init; } = BattleScanHintMode.Targets;
    public BattleTurnOrderMode BattleTurnOrder { get; init; } = BattleTurnOrderMode.Off;
    public BattleTurnOrderPreset BattleTurnOrderPreset { get; init; } = BattleTurnOrderPreset.Classic;
    public double? BattleTurnOrderX { get; init; }
    public double? BattleTurnOrderY { get; init; }
    public BattleTurnOrderPosition BattleTurnOrderPosition { get; init; } = BattleTurnOrderPosition.TopLeft;
    public BattleAtbGaugeMode BattleAtbGauges { get; init; } = BattleAtbGaugeMode.On;
    /// <summary>Defeats of one enemy that reveal its dropped items in the Bestiary.</summary>
    public int BestiaryRevealDefeats { get; init; } = DefaultBestiaryRevealDefeats;
    public const int DefaultBestiaryRevealDefeats = 10;
    public static readonly int[] BestiaryRevealDefeatChoices = [1, 5, 10, 20];
    public int FieldFps { get; init; } = 60;
    public int WorldFps { get; init; } = 60;
    public int BattleFps { get; init; } = 60;
    internal static IReadOnlyList<int> MenuFrameLimits { get; } = [15, 30, 60, 90, 120, 144, 240, 0];
    public int MenuFps { get; init; } = 60;
    public int WorldMovementSpeedPercent { get; init; } = 100;
    public int FieldMovementSpeedPercent { get; init; } = 100;
    public int BattleSpeedPercent { get; init; } = 100;
    public int FastForwardMultiplier { get; init; } = 3;
    public int MusicVolume { get; init; } = 100;
    public string Ff7TitleMusic { get; init; } = TitleMusicTrack.Default;
    public string Ff8TitleMusic { get; init; } = TitleMusicTrack.Default;
    public int SoundVolume { get; init; } = 100;
    public int VoiceVolume { get; init; } = 100;
    public int TextScale { get; init; } = 100;
    public int QuickSaveCount { get; init; } = 9;
    public bool AutoSaveEnabled { get; init; } = true;
    public int AutoSaveCount { get; init; } = DefaultAutoSaveCount;
    public bool AutoSaveOnLocationEntry { get; init; } = true;
    public int AutoSaveIntervalMinutes { get; init; } = DefaultAutoSaveIntervalMinutes;

    internal const int DefaultAutoSaveCount = 3;
    internal const int DefaultAutoSaveIntervalMinutes = 10;
    internal const int MaximumAutoSaveCount = 999;
    internal const int MaximumAutoSaveIntervalMinutes = 999;
    internal static readonly string[] AutoSaveSettingKeys = ["Autosaves", "Autosaves to keep", "Autosave on location entry", "Autosave interval"];

    private static readonly IMenuPresentation ClassicFontDefaults = new ClassicMenuPresentation();
    private static readonly IMenuPresentation VectorFontDefaults = new VectorMenuPresentation();
    private string legacyUiFontFamily = SystemFontCatalog.DefaultFamily;

    // The original shared setting used Arial directly in Classic and as a placeholder for Vector's default.
    // Preserve other shared choices for both skins until each skin receives its own override.
    [System.Text.Json.Serialization.JsonPropertyName("UiFontFamily")]
    public string LegacyUiFontFamily
    {
        get => legacyUiFontFamily;
        init => legacyUiFontFamily = value;
    }
    public string? ClassicUiFontFamily { get; init; }
    public string? VectorUiFontFamily { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string UiFontFamily
    {
        get => GetUiFontFamily(MenuPresentation);
        init => legacyUiFontFamily = value;
    }

    public string GetUiFontFamily(MenuPresentation presentation)
    {
        string? family = presentation == MenuPresentation.Vector ? VectorUiFontFamily : ClassicUiFontFamily;
        if (family is not null)
        {
            return family;
        }
        if (!string.Equals(legacyUiFontFamily, SystemFontCatalog.DefaultFamily, StringComparison.OrdinalIgnoreCase))
        {
            return legacyUiFontFamily;
        }
        IMenuPresentation provider = presentation == MenuPresentation.Vector ? VectorFontDefaults : ClassicFontDefaults;
        return provider.PreferredFontFamily;
    }
    public int UiFontSize { get; init; } = 24;
    public string DialogueFontFamily { get; init; } = SystemFontCatalog.DefaultFamily;
    public int DialogueFontSize { get; init; } = 10;
    public GameTextFontMode TextFontMode { get; init; } = GameTextFontMode.System;
    public GameTextLayoutMode TextLayoutMode { get; init; } = GameTextLayoutMode.Adaptive;
    public string NativeFontProfileId { get; init; } = "Auto";

    public BattleDifficulty Difficulty { get; init; } = BattleDifficulty.Normal;
    public bool LimitOncePerTurn { get; init; }
    public bool InvincibilityOncePerBattle { get; init; }
    public bool SelphieCardSlots { get; init; }
    public int BattleAllyCount { get; init; }
    public int AdditionalEnemies { get; init; }
    public bool DrawOncePerSpell { get; init; }
    public bool CardModOnce { get; init; }
    public bool WeaponMagazineRequired { get; init; }
    public bool WeaponUpgradeOrder { get; init; }
    public BattleAtbMode AtbMode { get; init; } = BattleAtbMode.TurnBased;
    public BattleGunbladeMode GunbladeMode { get; init; } = BattleGunbladeMode.Automatic;
    public BattleAssistMode BattleAssist { get; init; }
    public string BattlePolicy { get; init; } = "NewGameFullCombat";
    [System.Text.Json.Serialization.JsonIgnore]
    public string BattlePolicyLabel => BattlePolicy == "NewGameFullCombat" ? "Full combat" : "Instant victory";
    public bool GuardianFormsEnabled { get; init; }
    public bool RandomEncounters { get; init; } = true;
    public bool RareCardMarkers { get; init; }
    public TripleTriadSettings TripleTriad { get; init; } = new();
    public ChocoboPaletteSettings ChocoboPalette { get; init; } = new();
    public ChocoboAudioSettings ChocoboAudio { get; init; } = new();
    public bool CursorMemory { get; init; }
    public string ModelBrowserDefaultVariant { get; init; } = "original";
    public int FieldMessageSpeed { get; init; } = 3;

    public (int Width, int Height) WindowSize(LaunchOptions options)
    {
        return options.ResolutionSpecified ? (options.Width, options.Height) : (WindowWidth, WindowHeight);
    }

    public BattleInput[] CreateBattleSettingsInputs()
    {
        Validate();
        return [new BattleInput(BattleInputKind.ConfigurePlaythrough, FullCombat: BattlePolicy == "NewGameFullCombat"), new BattleInput(BattleInputKind.ConfigureEncounters, RandomEncounters: RandomEncounters)];
    }

    public static UiPreferences Load(string path)
    {
        return Load(path, RecompLauncherEnvironment.IsBigPicture);
    }

    internal static UiPreferences Load(string path, bool defaultBorderlessWindow)
    {
        JsonObject? document = GraphicsBackendPreferences.LoadDocument(path, out _);
        if (document is null)
        {
            return new UiPreferences { BorderlessWindow = defaultBorderlessWindow };
        }
        UiPreferences preferences = document.Deserialize<UiPreferences>() ?? throw new InvalidDataException("Empty UI preferences.");
        if (defaultBorderlessWindow && !document.ContainsKey(nameof(BorderlessWindow)))
        {
            preferences = preferences with { BorderlessWindow = true };
        }
        if (!document.ContainsKey(nameof(AchievementNotifications)) && document["ShowAchievementProgress"]?.GetValue<bool>() == true)
        {
            preferences = preferences with { AchievementNotifications = AchievementNotificationMode.Progress };
        }
        preferences = preferences with
        {
            TextLayoutMode = preferences.TextFontMode == GameTextFontMode.System && preferences.TextLayoutMode == GameTextLayoutMode.OriginalCompatible ? GameTextLayoutMode.Adaptive : preferences.TextLayoutMode,
            WorldMovementSpeedPercent = Math.Clamp(preferences.WorldMovementSpeedPercent, 50, 300),
            FieldMovementSpeedPercent = Math.Clamp(preferences.FieldMovementSpeedPercent, 50, 300),
            BattleSpeedPercent = Math.Clamp(preferences.BattleSpeedPercent, 50, 300),
            FastForwardMultiplier = Math.Clamp(preferences.FastForwardMultiplier, 2, 10),
            FieldFps = preferences.FieldFps switch
            {
                15 => 30,
                0 or 90 or 144 or 240 => 60,
                _ => preferences.FieldFps
            },
            BattleFps = preferences.BattleFps switch
            {
                0 or 30 or 90 or 144 or 240 => 60,
                _ => preferences.BattleFps
            }
        };
        preferences = NewGameSettings.Normalize(preferences);
        preferences.Validate();
        return preferences;
    }

    public UiPreferences WithSetting(string key, string value, bool allowDifficultyChange = false)
    {
        if (NewGameSettings.IsLocked(key, Difficulty) && !(allowDifficultyChange && key == "Difficulty"))
        {
            throw new InvalidOperationException("Hardcore is permanent and its gameplay rules cannot be changed.");
        }
        if (TripleTriadSettingKeys.Contains(key))
        {
            TripleTriadSettings settings = key switch
            {
                "Triple Triad width" => TripleTriad with { Width = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) },
                "Triple Triad height" => TripleTriad with { Height = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) },
                "Triple Triad blocked cells" => TripleTriad with { BlockedCellCount = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) },
                "Triple Triad hand size" => TripleTriad with { HandSize = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) },
                "Triple Triad Random redraws" => TripleTriad with { RandomRedraws = int.Parse(value, System.Globalization.CultureInfo.InvariantCulture) },
                "Triple Triad assistance" => TripleTriad with { Assistance = Enum.Parse<TripleTriadAssistance>(value) },
                "Triple Triad modified Same/Plus" => TripleTriad with
                {
                    UseModifiedSamePlus = value switch
                    {
                        "On" => true,
                        "Off" => false,
                        _ => throw new ArgumentException("Elemental Same/Plus requires On or Off.")
                    }
                },
                _ => throw new ArgumentException("Unknown Triple Triad setting.")
            };
            settings = settings.NormalizeForDifficulty(Difficulty);
            settings.Validate(Difficulty);
            return this with { TripleTriad = settings };
        }
        if (key == "UI presentation")
        {
            return value switch
            {
                "Vector" => this with { MenuPresentation = MenuPresentation.Vector },
                "Classic" or "Custom" => this with { MenuPresentation = MenuPresentation.Classic },
                _ => throw new ArgumentException("UI presentation requires Vector or Custom.")
            };
        }
        if (IsAppearanceSetting(key))
        {
            return WithAppearanceSetting(key, value);
        }
        if (key == "Graphics backend")
        {
            return this with { Graphics = Graphics with { Backend = Memoria.FF8.Platform.GraphicsBackendSelection.Parse(value) } };
        }
        if (key == "Texture filtering")
        {
            bool enabled = value switch
            {
                "On" => true,
                "Off" => false,
                _ => throw new ArgumentException("Texture filtering requires On or Off.")
            };
            return this with { Graphics = Graphics with { TextureFiltering = enabled } };
        }
        if (key == "Anti-aliasing")
        {
            int samples = value switch
            {
                "Off" => 0,
                "MSAA 2x" => 2,
                "MSAA 4x" => 4,
                "MSAA 8x" => 8,
                _ => throw new ArgumentException("Anti-aliasing requires Off, MSAA 2x, MSAA 4x or MSAA 8x.")
            };
            return this with { Graphics = Graphics with { MsaaSamples = samples } };
        }
        if (key == "Show FPS")
        {
            return value switch
            {
                "On" => this with { ShowFps = true },
                "Off" => this with { ShowFps = false },
                _ => throw new ArgumentException("Show FPS requires On or Off.")
            };
        }
        if (key == "Scan hints")
        {
            BattleScanHintMode mode = value switch
            {
                "Off" => BattleScanHintMode.Off,
                "Targets" => BattleScanHintMode.Targets,
                "Full" => BattleScanHintMode.Full,
                _ => throw new ArgumentException("Scan hints requires Off, Targets or Full.")
            };
            return this with { BattleScanHints = mode };
        }
        if (key == "Turn order")
        {
            BattleTurnOrderMode mode = value switch
            {
                "Off" => BattleTurnOrderMode.Off,
                "Names" => BattleTurnOrderMode.Names,
                "Portraits" => BattleTurnOrderMode.Portraits,
                _ => throw new ArgumentException("Turn order requires Off, Names or Portraits.")
            };
            return this with { BattleTurnOrder = mode };
        }
        if (key == "Turn order layout")
        {
            string[] parts = value.Split('|');
            if (parts.Length != 3 || !Enum.TryParse(parts[0], out BattleTurnOrderPreset preset) || !Enum.IsDefined(preset))
            {
                throw new ArgumentException("Turn order layout requires a preset and normalized coordinates.");
            }
            double? x = parts[1] == "" ? null : double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            double? y = parts[2] == "" ? null : double.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
            UiPreferences result = this with { BattleTurnOrderPreset = preset, BattleTurnOrderX = x, BattleTurnOrderY = y };
            result.Validate();
            return result;
        }
        if (key == "Turn order position")
        {
            BattleTurnOrderPosition position = value switch
            {
                nameof(BattleTurnOrderPosition.TopLeft) => BattleTurnOrderPosition.TopLeft,
                nameof(BattleTurnOrderPosition.TopRight) => BattleTurnOrderPosition.TopRight,
                nameof(BattleTurnOrderPosition.BottomLeft) => BattleTurnOrderPosition.BottomLeft,
                nameof(BattleTurnOrderPosition.BottomRight) => BattleTurnOrderPosition.BottomRight,
                _ => throw new ArgumentException("Turn order position requires TopLeft, TopRight, BottomLeft or BottomRight.")
            };
            return this with { BattleTurnOrderPosition = position, BattleTurnOrderX = null, BattleTurnOrderY = null };
        }
        if (key == "Bestiary item reveal")
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int defeats) || !BestiaryRevealDefeatChoices.Contains(defeats))
            {
                throw new ArgumentException("Bestiary item reveal requires 1, 5, 10 or 20 defeats.");
            }
            return this with { BestiaryRevealDefeats = defeats };
        }
        if (key == "ATB gauges")
        {
            BattleAtbGaugeMode mode = value switch
            {
                nameof(BattleAtbGaugeMode.On) => BattleAtbGaugeMode.On,
                nameof(BattleAtbGaugeMode.HiddenInTurnBased) => BattleAtbGaugeMode.HiddenInTurnBased,
                nameof(BattleAtbGaugeMode.Off) => BattleAtbGaugeMode.Off,
                _ => throw new ArgumentException("ATB gauges requires On, HiddenInTurnBased or Off.")
            };
            return this with { BattleAtbGauges = mode };
        }
        if (key == "Enemy spell names")
        {
            return value switch
            {
                "On" => this with { ShowEnemySpellNames = true },
                "Off" => this with { ShowEnemySpellNames = false },
                _ => throw new ArgumentException("Enemy spell names requires On or Off.")
            };
        }
        if (key is "Battle HP gauges" or "Highlight HP changes")
        {
            bool enabled = value switch
            {
                "On" => true,
                "Off" => false,
                _ => throw new ArgumentException($"{key} requires On or Off.")
            };
            return key == "Battle HP gauges" ? this with { ShowBattleHpGauges = enabled } : this with { HighlightBattleHpChanges = enabled };
        }
        if (key == "Achievement progress")
        {
            return value switch
            {
                nameof(AchievementNotificationMode.Off) => this with { AchievementNotifications = AchievementNotificationMode.Off },
                nameof(AchievementNotificationMode.Unlocks) => this with { AchievementNotifications = AchievementNotificationMode.Unlocks },
                nameof(AchievementNotificationMode.Progress) => this with { AchievementNotifications = AchievementNotificationMode.Progress },
                _ => throw new ArgumentException("Achievement notifications require Off, Unlocks or Progress.")
            };
        }
        if (key == "Window mode")
        {
            return value switch
            {
                "Windowed" => this with { BorderlessWindow = false },
                "Borderless" => this with { BorderlessWindow = true },
                _ => throw new ArgumentException("Window mode requires Windowed or Borderless.")
            };
        }
        if (key == "On focus loss")
        {
            return value switch
            {
                "Pause" => this with { PauseOnFocusLoss = true },
                "Keep running" => this with { PauseOnFocusLoss = false },
                _ => throw new ArgumentException("Focus loss requires Pause or Keep running.")
            };
        }
        if (key == "V-Sync")
        {
            return value switch
            {
                "On" => this with { VSync = true },
                "Off" => this with { VSync = false },
                _ => throw new ArgumentException("V-Sync requires On or Off.")
            };
        }
        if (key == "Native field shadows")
        {
            return value switch
            {
                "On" => this with { NativeFieldShadows = true },
                "Off" => this with { NativeFieldShadows = false },
                _ => throw new ArgumentException("Native field shadows requires On or Off.")
            };
        }
        if (key == "Field side bars")
        {
            return value switch
            {
                "Black" => this with { BlurFieldSideBars = false },
                "Blur" => this with { BlurFieldSideBars = true },
                _ => throw new ArgumentException("Field side bars requires Black or Blur.")
            };
        }
        if (key == "Battle FPS")
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int fps) || fps is not (15 or 60 or 120))
            {
                throw new ArgumentException("Battle FPS must be 15, 60 or 120.");
            }
            return this with { BattleFps = fps };
        }
        if (key == "Menu FPS")
        {
            int fps = value == "Unlimited" ? 0 : int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
            if (!MenuFrameLimits.Contains(fps))
            {
                throw new ArgumentException("Unsupported presentation frame limit.");
            }
            return this with { MenuFps = fps };
        }
        if (key is "Field FPS" or "World FPS")
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int fps) || !ValidTravelFps(fps))
            {
                throw new ArgumentException($"{key} must be 30, 60 or 120.");
            }
            return key == "Field FPS" ? this with { FieldFps = fps } : this with { WorldFps = fps };
        }
        if (key == "Fast-forward multiplier")
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int multiplier) || multiplier is < 2 or > 10)
            {
                throw new ArgumentException("Fast-forward multiplier must be between 2 and 10.");
            }
            return this with { FastForwardMultiplier = multiplier };
        }
        if (key == "Quick saves")
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int count) || count < 1)
            {
                throw new ArgumentException("Quick saves must be a positive integer.");
            }
            return this with { QuickSaveCount = count };
        }
        if (key is "Autosaves" or "Autosave on location entry")
        {
            bool enabled = value switch
            {
                "On" => true,
                "Off" => false,
                _ => throw new ArgumentException($"{key} requires On or Off.")
            };
            return key == "Autosaves" ? this with { AutoSaveEnabled = enabled } : this with { AutoSaveOnLocationEntry = enabled };
        }
        if (key == "Autosaves to keep")
        {
            if (!int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out int count) || count is < 1 or > MaximumAutoSaveCount)
            {
                throw new ArgumentException($"Autosaves to keep must be between 1 and {MaximumAutoSaveCount}.");
            }
            return this with { AutoSaveCount = count };
        }
        if (key == "Autosave interval")
        {
            if (!int.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out int minutes) || minutes is < 0 or > MaximumAutoSaveIntervalMinutes)
            {
                throw new ArgumentException($"Autosave interval must be between 0 and {MaximumAutoSaveIntervalMinutes} minutes.");
            }
            return this with { AutoSaveIntervalMinutes = minutes };
        }
        if (key == "Cursor")
        {
            return value switch
            {
                "Initial" => this with { CursorMemory = false },
                "Memory" => this with { CursorMemory = true },
                _ => throw new ArgumentException("Cursor requires Initial or Memory.")
            };
        }
        if (key == "Field message")
        {
            if (!int.TryParse(value, out int speed) || speed is < 1 or > 5)
            {
                throw new ArgumentException("Field message speed must be between 1 and 5.");
            }
            return this with { FieldMessageSpeed = speed };
        }
        if (key == "Text fonts")
        {
            GameTextFontMode mode = Enum.Parse<GameTextFontMode>(value);
            return this with { TextFontMode = mode, TextLayoutMode = mode == GameTextFontMode.System ? GameTextLayoutMode.Adaptive : TextLayoutMode };
        }
        if (key == "Text layout")
        {
            GameTextLayoutMode mode = value == "Original-compatible" ? GameTextLayoutMode.OriginalCompatible : value == "Adaptive" ? GameTextLayoutMode.Adaptive : throw new ArgumentException("Unknown text presentation policy.");
            return this with { TextLayoutMode = TextFontMode == GameTextFontMode.System ? GameTextLayoutMode.Adaptive : mode };
        }
        if (key == "Native font profile")
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            return this with { NativeFontProfileId = value };
        }
        if (key is "UI font" or "Dialogue font")
        {
            string family = SystemFontCatalog.Families.FirstOrDefault(family => string.Equals(family, value, StringComparison.OrdinalIgnoreCase)) ?? throw new ArgumentException("Choose an installed OS font family.");
            if (key == "Dialogue font")
            {
                return this with { DialogueFontFamily = family };
            }
            return MenuPresentation == MenuPresentation.Vector ? this with { VectorUiFontFamily = family } : this with { ClassicUiFontFamily = family };
        }
        if (key is "UI font size" or "Dialogue font size")
        {
            if (!int.TryParse(value, out int size) || size is < 6 or > 48)
            {
                throw new ArgumentException("Font size must be between 6 and 48 pixels.");
            }
            return key == "UI font size" ? this with { UiFontSize = size } : this with { DialogueFontSize = size };
        }
        if (key == "Rare card markers")
        {
            return value switch
            {
                "On" => this with { RareCardMarkers = true },
                "Off" => this with { RareCardMarkers = false },
                _ => throw new ArgumentException("Rare card markers requires On or Off.")
            };
        }
        if (key == "Random encounters")
        {
            return value switch
            {
                "On" => this with { RandomEncounters = true },
                "Off" => this with { RandomEncounters = false },
                _ => throw new ArgumentException("Random encounters requires On or Off.")
            };
        }
        if (key == "Battle roster size")
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int count) || count < 3 || !GameplayPreferences.IsBattleAllyCountSupported(count))
            {
                throw new ArgumentException($"Battle roster size requires a value from 3 to {NativeCharacterVitals.ExtendedRecordCount}.");
            }
            return this with { BattleAllyCount = count };
        }
        if (key == "Additional enemies")
        {
            if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int count) || count is < 0 or > GameplayPreferences.MaximumAdditionalEnemies)
            {
                throw new ArgumentException($"Additional enemies requires a value from 0 to {GameplayPreferences.MaximumAdditionalEnemies}.");
            }
            return this with { AdditionalEnemies = count };
        }
        if (key == "GF Transformations")
        {
            return value switch
            {
                "On" => this with { GuardianFormsEnabled = true },
                "Off" => this with { GuardianFormsEnabled = false },
                _ => throw new ArgumentException("GF Transformations requires On or Off.")
            };
        }
        if (key == "Invincibility once per battle")
        {
            return value switch
            {
                "On" => this with { InvincibilityOncePerBattle = true },
                "Off" => this with { InvincibilityOncePerBattle = false },
                _ => throw new ArgumentException("Invincibility once per battle requires On or Off.")
            };
        }
        if (key == "Limit once per turn")
        {
            return value switch
            {
                "On" => this with { LimitOncePerTurn = true },
                "Off" => this with { LimitOncePerTurn = false },
                _ => throw new ArgumentException("Limit once per turn requires On or Off.")
            };
        }
        if (key == "Selphie card Slots")
        {
            return value switch
            {
                "On" => this with { SelphieCardSlots = true },
                "Off" => this with { SelphieCardSlots = false },
                _ => throw new ArgumentException("Selphie card Slots requires On or Off.")
            };
        }
        if (key == "Weapon magazine required")
        {
            return value switch
            {
                "On" => this with { WeaponMagazineRequired = true },
                "Off" => this with { WeaponMagazineRequired = false },
                _ => throw new ArgumentException("Weapon magazine required requires On or Off.")
            };
        }
        if (key == "Weapon upgrade order")
        {
            return value switch
            {
                "On" => this with { WeaponUpgradeOrder = true },
                "Off" => this with { WeaponUpgradeOrder = false },
                _ => throw new ArgumentException("Weapon upgrade order requires On or Off.")
            };
        }
        if (key == "Card Mod once")
        {
            return value switch
            {
                "On" => this with { CardModOnce = true },
                "Off" => this with { CardModOnce = false },
                _ => throw new ArgumentException("Card Mod once requires On or Off.")
            };
        }
        if (key == "Draw once per spell")
        {
            return value switch
            {
                "On" => this with { DrawOncePerSpell = true },
                "Off" => this with { DrawOncePerSpell = false },
                _ => throw new ArgumentException("Draw once per spell requires On or Off.")
            };
        }
        if (key == "Difficulty")
        {
            return value switch
            {
                "Normal" => this with { Difficulty = BattleDifficulty.Normal },
                "Hard" => this with { Difficulty = BattleDifficulty.Hard },
                "Hardcore" => NewGameSettings.Normalize(this with { Difficulty = BattleDifficulty.Hardcore }),
                _ => throw new ArgumentException("Difficulty requires Normal, Hard or Hardcore.")
            };
        }
        if (key == "Battle ATB mode")
        {
            return value switch
            {
                "Classic" or "Normal" => this with { AtbMode = BattleAtbMode.Normal },
                "Turn Based" or "TurnBased" => this with { AtbMode = BattleAtbMode.TurnBased },
                _ => throw new ArgumentException("Unsupported battle ATB mode.")
            };
        }
        if (key == "Gunblade trigger")
        {
            return value switch
            {
                "Manual" => this with { GunbladeMode = BattleGunbladeMode.Manual },
                "Automatic" => this with { GunbladeMode = BattleGunbladeMode.Automatic },
                _ => throw new ArgumentException("Gunblade trigger requires Manual or Automatic.")
            };
        }
        if (key == "Battle Assist")
        {
            return this with
            {
                BattleAssist = value switch
                {
                    "Off" => BattleAssistMode.Off,
                    "ImmortalPhoenix" => BattleAssistMode.ImmortalPhoenix,
                    "Remastered" => BattleAssistMode.Remastered,
                    _ => throw new ArgumentException("Battle Assist requires Off, Immortal Phoenix or Remastered.")
                }
            };
        }
        if (key == "Battle policy")
        {
            return value switch
            {
                "Instant victory" or "ResearchInstantVictory" => this with { BattlePolicy = "ResearchInstantVictory" },
                "Full combat" or "NewGameFullCombat" => this with { BattlePolicy = "NewGameFullCombat" },
                _ => throw new ArgumentException("Unsupported battle policy.")
            };
        }
        if (!int.TryParse(value.TrimEnd('%'), out int number))
        {
            throw new ArgumentException("A presentation preference requires a percentage.");
        }
        return key switch
        {
            "World movement speed" when number is >= 50 and <= 300 => this with { WorldMovementSpeedPercent = number },
            "Field movement speed" when number is >= 50 and <= 300 => this with { FieldMovementSpeedPercent = number },
            "Battle speed" when number is >= 50 and <= 300 => this with { BattleSpeedPercent = number },
            "World movement speed" or "Field movement speed" or "Battle speed" => throw new ArgumentException("Speed must be between 50% and 300%."),
            "Voice volume" when number is >= 0 and <= 100 => this with { VoiceVolume = number },
            "Music volume" when number is >= 0 and <= 100 => this with { MusicVolume = number },
            "Effect volume" or "Sound volume" when number is >= 0 and <= 100 => this with { SoundVolume = number },
            "Text scale" when number is 100 or 125 or 150 => this with { TextScale = number },
            "Music volume" or "Effect volume" or "Sound volume" or "Voice volume" or "Text scale" => throw new ArgumentException("Presentation preference is outside its supported range."),
            _ => throw new NotSupportedException($"The host does not implement setting '{key}'.")
        };
    }

    public UiPreferences WithInstallationSetting(string key, string value, bool activeGame, bool allowDifficultyChange = false)
    {
        if (activeGame && (TripleTriadSettingKeys.Contains(key) || key is "Weapon magazine required" or "Weapon upgrade order" or "Card Mod once" or "Draw once per spell" or "Limit once per turn" or "Invincibility once per battle" or "Selphie card Slots" or "Difficulty" or "Battle ATB mode" or "Gunblade trigger" or "Battle policy" or "Battle Assist" or "Random encounters" or "GF Transformations" or "Battle roster size" or "Additional enemies"))
        {
            return this;
        }
        return WithSetting(key, value, allowDifficultyChange);
    }

    public void Save(string path)
    {
        Validate();
        GraphicsBackendPreferences.SaveDocument(path, JsonSerializer.SerializeToUtf8Bytes(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static bool ValidTravelFps(int fps) => fps is 30 or 60 or 120;

    internal static readonly string[] TripleTriadSettingKeys = ["Triple Triad width", "Triple Triad height", "Triple Triad blocked cells", "Triple Triad hand size", "Triple Triad Random redraws", "Triple Triad assistance", "Triple Triad modified Same/Plus"];

    private void Validate()
    {
        ValidateAppearance();
        if (Graphics is null)
        {
            throw new InvalidDataException("Graphics preferences must be an object.");
        }
        Graphics.Validate();
        if (!Enum.IsDefined(AchievementNotifications))
        {
            throw new InvalidDataException("Invalid achievement notification mode.");
        }
        if (!Enum.IsDefined(BattleAssist))
        {
            throw new InvalidDataException("Invalid Battle Assist mode.");
        }
        if (!Enum.IsDefined(BattleScanHints))
        {
            throw new InvalidDataException("Invalid Scan hint mode.");
        }
        if (!Enum.IsDefined(BattleTurnOrder))
        {
            throw new InvalidDataException("Invalid turn order mode.");
        }
        if (!Enum.IsDefined(BattleTurnOrderPreset) || BattleTurnOrderX.HasValue != BattleTurnOrderY.HasValue || BattleTurnOrderX is { } x && (!double.IsFinite(x) || x < 0 || x > 1) || BattleTurnOrderY is { } y && (!double.IsFinite(y) || y < 0 || y > 1))
        {
            throw new InvalidDataException("Invalid turn order layout.");
        }
        if (!Enum.IsDefined(BattleTurnOrderPosition))
        {
            throw new InvalidDataException("Invalid turn order position.");
        }
        if (!Enum.IsDefined(BattleAtbGauges))
        {
            throw new InvalidDataException("Invalid ATB gauge mode.");
        }
        if (!BestiaryRevealDefeatChoices.Contains(BestiaryRevealDefeats))
        {
            throw new InvalidDataException("Invalid Bestiary item reveal count.");
        }
        if (WorldMovementSpeedPercent is < 50 or > 300 || FieldMovementSpeedPercent is < 50 or > 300 || BattleSpeedPercent is < 50 or > 300 || FastForwardMultiplier is < 2 or > 10)
        {
            throw new InvalidDataException("Speed preferences are outside their supported ranges.");
        }
        if (!GameplayPreferences.IsBattleAllyCountSupported(BattleAllyCount))
        {
            throw new InvalidDataException("Invalid battle roster size.");
        }
        if (AdditionalEnemies is < 0 or > GameplayPreferences.MaximumAdditionalEnemies)
        {
            throw new InvalidDataException("Invalid additional enemies setting.");
        }
        if (TripleTriad is null)
        {
            throw new InvalidDataException("Triple Triad settings are missing.");
        }
        TripleTriad.Validate(Difficulty);
        if (!Enum.IsDefined(TextFontMode) || !Enum.IsDefined(TextLayoutMode) || string.IsNullOrWhiteSpace(NativeFontProfileId) || TextLayoutMode == GameTextLayoutMode.OriginalCompatible && TextFontMode != GameTextFontMode.Native)
        {
            throw new InvalidDataException("Text presentation requires a valid font mode/profile and native fonts for original-compatible layout.");
        }
        if (WindowWidth < 1 || WindowHeight < 1)
        {
            throw new InvalidDataException("Window dimensions must be positive.");
        }
        if (AutoSaveCount is < 1 or > MaximumAutoSaveCount || AutoSaveIntervalMinutes is < 0 or > MaximumAutoSaveIntervalMinutes)
        {
            throw new InvalidDataException("Autosave preferences are outside their supported ranges.");
        }
        if (!Enum.IsDefined(MenuPresentation) || QuickSaveCount < 1 || !ValidTravelFps(FieldFps) || !ValidTravelFps(WorldFps) || BattleFps is not (15 or 60 or 120) || !MenuFrameLimits.Contains(MenuFps) || MusicVolume is < 0 or > 100 || SoundVolume is < 0 or > 100 || VoiceVolume is < 0 or > 100 || TextScale is not (100 or 125 or 150) || FieldMessageSpeed is < 1 or > 5 || UiFontSize is < 6 or > 48 || DialogueFontSize is < 6 or > 48 || string.IsNullOrWhiteSpace(LegacyUiFontFamily) || ClassicUiFontFamily is not null && string.IsNullOrWhiteSpace(ClassicUiFontFamily) || VectorUiFontFamily is not null && string.IsNullOrWhiteSpace(VectorUiFontFamily) || string.IsNullOrWhiteSpace(DialogueFontFamily) || !Enum.IsDefined(Difficulty) || !Enum.IsDefined(AtbMode) || !Enum.IsDefined(GunbladeMode) || BattlePolicy is not ("ResearchInstantVictory" or "NewGameFullCombat"))
        {
            throw new InvalidDataException("UI presentation preferences are outside their supported ranges.");
        }
    }
}

public enum BattleScanHintMode
{
    Off,
    Targets,
    Full
}

/// <summary>Turn-Based battle turn order list: hidden, names only, or names with party/GF portraits.</summary>
public enum BattleTurnOrderMode
{
    Off,
    Names,
    Portraits
}

/// <summary>Party ATB gauges: always shown, hidden only in Turn-Based battles, or always hidden. A charging GF gauge stays visible.</summary>
public enum BattleAtbGaugeMode
{
    On,
    HiddenInTurnBased,
    Off
}

/// <summary>Corner of the battle layout that holds the turn order list.</summary>
public enum BattleTurnOrderPosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public enum GameTextFontMode
{
    System,
    Native
}

public enum GameTextLayoutMode
{
    Adaptive,
    OriginalCompatible
}

public enum BattleTurnOrderPreset
{
    Classic,
    Compact
}
