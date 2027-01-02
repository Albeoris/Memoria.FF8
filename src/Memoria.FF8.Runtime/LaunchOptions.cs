using Memoria.FF8.Platform;

namespace Memoria.FF8.Runtime;

public sealed record LaunchOptions
{
    public static string ConfiguredGameDirectory => ApplicationInstallation.ConfiguredGameDirectory;
    public string GameDirectory { get; init; } = ConfiguredGameDirectory;
    public static string? ConfiguredFf7GameDirectory
    {
        get
        {
            string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
            return string.IsNullOrWhiteSpace(directory) ? null : Path.GetFullPath(directory);
        }
    }
    public string? Ff9GameDirectory { get; init; } = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
    public string? Ff9Language { get; init; }
    public string? Ff9ResumePath { get; init; }
    public string Ff9SavePath { get; init; } = ApplicationPaths.Current.Ff9QuickSave;
    public string? Ff7GameDirectory { get; init; } = ConfiguredFf7GameDirectory;
    public string? Ff7ResourceLanguage { get; init; }
    public bool Ff7Debug { get; init; }
    public bool Ff7StartNewGame { get; init; }
    public string? CrossoverStatePath { get; init; }
    public string CrossoverSavePath { get; init; } = Path.Combine(ApplicationPaths.Current.Saves, "crossover.ffsave");
    public string? ResourceLanguage { get; init; }
    public string? ModelSourceDirectory { get; init; } = Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_SOURCE_DIR");
    public string? ModsDirectory { get; init; }
    public bool IsolatedMods { get; init; }
    public ModDirectories? ModLocations { get; init; }
    public string? StatePath { get; init; }
    public string? FieldEditorSessionDirectory { get; init; }
    public bool FieldEditorFreshEntry { get; init; }
    public int? FieldEditorTargetField { get; init; }
    public string SavePath { get; init; } = ApplicationPaths.Current.DefaultCheckpoint;
    public string? MediaToolsDirectory { get; init; }
    public GameState InitialState { get; init; } = new();
    public double? ExitAfterSeconds { get; init; }
    public bool ValidateOnly { get; init; }
    public GraphicsBackend? RequestedGraphicsBackend { get; init; }
    public string? CaptureFramePath { get; init; }
    public double CaptureAfterSeconds { get; init; } = 2;
    public int? ExitAfterFrames { get; init; }
    public int Width { get; init; } = 1024;
    public int Height { get; init; } = 768;
    public bool ResolutionSpecified { get; init; }
    public string? ControlDirectory { get; init; }
    public bool ControlExclusive { get; init; }
    public bool AcceptsPhysicalInput => !ControlExclusive && !IsDiagnosticGraphicalHost;
    public string? IsolatedPlayerSaveDirectory
    {
        get
        {
            if (FieldEditorSessionDirectory is { } editor)
            {
                return Path.Combine(editor, "player-saves");
            }
            if (ControlExclusive)
            {
                return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(SavePath))!, "player-saves");
            }
            if (IsDiagnosticGraphicalHost)
            {
                return Path.Combine(Path.GetFullPath(SettingsDirectory ?? ApplicationPaths.Current.Configuration), "player-saves");
            }
            return null;
        }
    }
    public string? UpdateControlDirectory { get; init; }
    public bool ControlStep { get; init; }
    public bool StrategicCombat { get; init; }
    public bool AutoPlayForwardOnlyDialogue { get; init; }
    public string? AutoPlayGoalHintsPath { get; init; }
    public BattleAtbMode? StrategicBattleAtbMode { get; init; }
    public int? StrategicBattleSpeedMultiplier { get; init; }
    public bool MuteAudio { get; init; }
    public bool AudioEnabled => !MuteAudio && (ControlDirectory is null || IsDiagnosticGraphicalHost) && !System.Diagnostics.Debugger.IsAttached;
    public int WorldRenderLimit { get; init; } = 2048;
    public bool SoftwareRenderer { get; init; }
    public bool OpenModManager { get; init; }
    public string? DebugUiScreen { get; init; }
    public string? BattleTestPath { get; init; }
    public string? EffectPreviewPath { get; init; }
    public bool IsDiagnosticGraphicalHost => BattleTestPath is not null || EffectPreviewPath is not null;
    public string? SettingsDirectory { get; init; } = Environment.GetEnvironmentVariable("MEMORIA_FF8_SETTINGS_DIRECTORY");
    public bool AchievementsLocalOnly { get; init; }
    public bool IsAchievementToolSession => FieldEditorSessionDirectory is not null || ValidateOnly || ControlDirectory is not null || CaptureFramePath is not null || ExitAfterSeconds is not null || ExitAfterFrames is not null || DebugUiScreen is not null || IsDiagnosticGraphicalHost;

    public LaunchOptions? WithModArgument(string argument, Func<string> value)
    {
        return argument switch
        {
            "--mods-dir" => this with { ModsDirectory = Path.GetFullPath(value()) },
            "--isolated-mods" => this with { IsolatedMods = true },
            _ => null
        };
    }

    public LaunchOptions WithIsolatedModLocations()
    {
        if (!IsolatedMods)
        {
            return this;
        }
        string root = ModsDirectory ?? throw new ArgumentException("--isolated-mods requires an explicit --mods-dir.");
        return this with { ModLocations = new(root, [root], root, root) };
    }

    public LaunchOptions? WithPresentationArgument(string argument, Func<string> value)
    {
        return argument switch
        {
            "--media-tools" => this with { MediaToolsDirectory = Path.GetFullPath(value()) },
            "--graphics-backend" => this with { RequestedGraphicsBackend = GraphicsBackendSelection.Parse(value()) },
            "--exit-after" => this with { ExitAfterSeconds = double.Parse(value(), System.Globalization.CultureInfo.InvariantCulture) },
            "--capture-frame" => this with { CaptureFramePath = Path.GetFullPath(value()) },
            "--capture-after" => this with { CaptureAfterSeconds = double.Parse(value(), System.Globalization.CultureInfo.InvariantCulture) },
            "--frames" => this with { ExitAfterFrames = int.Parse(value()) },
            "--resolution" => SetResolution(this, value()),
            "--mute-audio" => this with { MuteAudio = true },
            "--settings-dir" => this with { SettingsDirectory = Path.GetFullPath(value()) },
            _ => null
        };
    }

    public static LaunchOptions Parse(string[] args, Func<string, string, GameState>? loadState = null, Func<string, LaunchOptions, GameState>? loadConfiguredState = null)
    {
        const string gameDirectoryPrefix = "--game-dir=";
        const string ff7DebugPrefix = "--ff7-debug=";
        const string ff7ResourceLanguagePrefix = "--ff7-resource-language=";
        var options = new LaunchOptions();
        bool ff7ResourceLanguageSpecified = false;
        bool ff7DebugRequested = args.Any(argument => argument is "--ff7-debug" or "--ff7-new-game" || argument.StartsWith(ff7DebugPrefix, StringComparison.Ordinal));
        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            string Value()
            {
                if (++index >= args.Length)
                {
                    throw new ArgumentException($"Missing value for {argument}.");
                }
                return args[index];
            }
            string? Ff7LanguageValue(string value)
            {
                ff7ResourceLanguageSpecified = true;
                return NormalizeFf7ResourceLanguage(value);
            }
            options = argument switch
            {
                "--game-dir" => options with { GameDirectory = Path.GetFullPath(Value()) },
                _ when argument.StartsWith(gameDirectoryPrefix, StringComparison.Ordinal) => options with { GameDirectory = Path.GetFullPath(argument[gameDirectoryPrefix.Length..]) },
                "--ff9-game-dir" => options with { Ff9GameDirectory = Path.GetFullPath(Value()) },
                "--ff9-resource-language" => options with { Ff9Language = Value() },
                "--ff7-game-dir" => options with { Ff7GameDirectory = Path.GetFullPath(Value()) },
                "--ff7-resource-language" => options with { Ff7ResourceLanguage = Ff7LanguageValue(Value()) },
                _ when argument.StartsWith(ff7ResourceLanguagePrefix, StringComparison.Ordinal) => options with { Ff7ResourceLanguage = Ff7LanguageValue(argument[ff7ResourceLanguagePrefix.Length..]) },
                "--ff7-debug" => options with { Ff7Debug = true },
                _ when argument.StartsWith(ff7DebugPrefix, StringComparison.Ordinal) => options with { Ff7Debug = true, Ff7GameDirectory = Path.GetFullPath(argument[ff7DebugPrefix.Length..]) },
                "--ff7-new-game" => options with { Ff7Debug = true, Ff7StartNewGame = true },
                "--crossover-state" => options with { CrossoverStatePath = Path.GetFullPath(Value()) },
                "--crossover-save" => options with { CrossoverSavePath = Path.GetFullPath(Value()) },
                "--resource-language" => options with { ResourceLanguage = GameResourceLanguages.Normalize(Value()) },
                "--model-source-dir" => options with { ModelSourceDirectory = Path.GetFullPath(Value()) },
                "--achievements-local-only" => options with { AchievementsLocalOnly = true },
                "--state" when ff7DebugRequested => options with { CrossoverStatePath = Path.GetFullPath(Value()) },
                "--state" => options with { StatePath = Path.GetFullPath(Value()) },
                "--save-state" => options with { SavePath = Path.GetFullPath(Value()) },
                "--scene" => options with { InitialState = options.InitialState with { Scene = Enum.Parse<SceneKind>(Value(), true) } },
                "--field" => SetField(options, Value()),
                "--entry" => options with { InitialState = options.InitialState with { EntryPoint = int.Parse(Value()) } },
                "--movie" => options with { InitialState = options.InitialState with { Scene = SceneKind.Movie, MovieIndex = int.Parse(Value()) } },
                "--movie-time" => options with { InitialState = options.InitialState with { MovieSeconds = double.Parse(Value(), System.Globalization.CultureInfo.InvariantCulture) } },
                "--open-mod-manager" => options with { OpenModManager = true },
                "--validate" => options with { ValidateOnly = true },
                "--control-dir" => options with { ControlDirectory = Path.GetFullPath(Value()) },
                "--control-exclusive" => options with { ControlExclusive = true },
                "--update-control-dir" => options with { UpdateControlDirectory = Path.GetFullPath(Value()) },
                "--control-step" => options with { ControlStep = true },
                "--strategic-combat" => options with { StrategicCombat = true },
                "--autoplay-forward-only-dialogue" => options with { AutoPlayForwardOnlyDialogue = true },
                "--autoplay-goal-hints" => options with { AutoPlayGoalHintsPath = Path.GetFullPath(Value()) },
                "--strategic-battle-mode" => options with { StrategicBattleAtbMode = ParseStrategicBattleMode(Value()) },
                "--strategic-battle-speed" => options with { StrategicBattleSpeedMultiplier = ParseStrategicBattleSpeed(Value()) },
                "--world-render-limit" => options with { WorldRenderLimit = int.Parse(Value()) },
                "--software-renderer" => options with { SoftwareRenderer = true },
                "--battle-test" => options with { BattleTestPath = Path.GetFullPath(Value()) },
                "--effect-preview" => options with { EffectPreviewPath = Path.GetFullPath(Value()) },
                "--debug-room" => options with { DebugUiScreen = "debug-room" },
                "--ui-screen" => options with { DebugUiScreen = Value() },
                _ => options.WithModArgument(argument, Value) ?? options.WithPresentationArgument(argument, Value) ?? throw new ArgumentException($"Unknown argument: {argument}")
            };
        }
        if (options.BattleTestPath is not null && options.EffectPreviewPath is not null)
        {
            throw new ArgumentException("Select either --battle-test or --effect-preview.");
        }
        if (options.IsDiagnosticGraphicalHost && (options.StatePath is not null || options.DebugUiScreen is not null || options.ControlStep || options.SoftwareRenderer || options.ValidateOnly || options.InitialState.Scene != SceneKind.Title))
        {
            throw new ArgumentException("--battle-test requires a fresh graphical GPU host with normal real-time pacing; state, scene, debug UI, validation, software rendering and control stepping are incompatible.");
        }
        if ((options.IsDiagnosticGraphicalHost || options.ControlExclusive) && (options.SettingsDirectory is null || options.ControlDirectory is null || !args.Contains("--save-state", StringComparer.Ordinal) || options.ControlExclusive && !args.Contains("--settings-dir", StringComparer.Ordinal)))
        {
            throw new ArgumentException("A diagnostic or --control-exclusive host requires isolated --settings-dir, --control-dir and an explicit disposable --save-state path; --control-exclusive requires --settings-dir explicitly.");
        }
        if (options.IsDiagnosticGraphicalHost || options.ControlExclusive)
        {
            string[] paths = [Path.GetFullPath(options.SettingsDirectory!), Path.GetFullPath(options.ControlDirectory!), Path.GetDirectoryName(Path.GetFullPath(options.SavePath))!];
            string global = ApplicationPaths.Current.Configuration;
            if (paths.Any(path => IsWithin(path, global) || IsWithin(global, path)))
            {
                throw new ArgumentException("Diagnostic output and settings must not overlap the user's global settings directory.");
            }
            if (options.ControlExclusive && paths.Any(path => IsWithin(path, ApplicationPaths.Current.Saves) || IsWithin(ApplicationPaths.Current.Saves, path)))
            {
                throw new ArgumentException("--control-exclusive output and settings must not overlap the user's normal player-save directory.");
            }
            for (int i = 0; i < paths.Length; i++)
            {
                for (int j = i + 1; j < paths.Length; j++)
                {
                    if (IsWithin(paths[i], paths[j]) || IsWithin(paths[j], paths[i]))
                    {
                        throw new ArgumentException("Diagnostic settings, control and disposable save directories must be distinct and non-overlapping.");
                    }
                }
            }
            string? inputState = options.CrossoverStatePath ?? options.StatePath;
            if (options.ControlExclusive && inputState is not null && string.Equals(Path.GetFullPath(inputState), Path.GetFullPath(options.SavePath), StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("--control-exclusive requires a save destination distinct from its input --state snapshot.");
            }
        }
        ApplicationPaths applicationPaths = ApplicationPaths.Current;
        if (options.SettingsDirectory is string settingsDirectory)
        {
            applicationPaths = applicationPaths with { Configuration = settingsDirectory };
        }
        LauncherSettings launcherSettings = LauncherSettings.Load(applicationPaths.LauncherSettings);
        if (options.Ff9GameDirectory is null && launcherSettings.Ff9GameDirectory is { } ff9 && Path.IsPathFullyQualified(ff9))
        {
            options = options with { Ff9GameDirectory = ff9 };
        }
        options = options with { Ff9Language = options.Ff9Language ?? launcherSettings.Ff9ResourceLanguage };
        if (options.Ff7GameDirectory is null && launcherSettings.Ff7GameDirectory is { } directory && Path.IsPathFullyQualified(directory))
        {
            options = options with { Ff7GameDirectory = directory };
        }
        options = options.WithIsolatedModLocations();
        string? modGameDirectory = options.Ff7Debug && !Directory.Exists(options.GameDirectory) ? options.Ff7GameDirectory : options.GameDirectory;
        if (options.ModsDirectory is null && !options.IsDiagnosticGraphicalHost && !options.ControlExclusive && !string.IsNullOrWhiteSpace(modGameDirectory))
        {
            string data = ApplicationInstallation.DataDirectory;
            string standalonePackage = ApplicationInstallation.ResolveModPackageDirectory(data);
            string package = applicationPaths.RecompLauncherData is null ? ApplicationInstallation.ConfiguredModPackageDirectory(standalonePackage) : standalonePackage;
            ModDirectories locations = ApplicationInstallation.ResolveModDirectories(package, modGameDirectory, applicationPaths, launcherSettings);
            if (!ApplicationInstallation.ModPathComparer.Equals(package, standalonePackage))
            {
                locations = locations with { Discovery = locations.Discovery.Append(Path.Combine(standalonePackage, "Mods")).Distinct(ApplicationInstallation.ModPathComparer).ToArray() };
            }
            options = options with { ModLocations = locations };
        }
        if (!ff7ResourceLanguageSpecified)
        {
            options = options with { Ff7ResourceLanguage = NormalizeFf7ResourceLanguage(launcherSettings.Ff7ResourceLanguage) };
        }
        if (options.StatePath is not null)
        {
            GameState initial = loadConfiguredState is not null ? loadConfiguredState(options.StatePath, options) : loadState is not null ? loadState(options.StatePath, options.GameDirectory) : GameSession.Load(options.StatePath);
            options = options with { InitialState = initial };
        }
        if (options.InitialState.EntryPoint != 0)
        {
            throw new NotSupportedException("--entry currently supports zero only. Use --state for exact VM continuation.");
        }
        if (options.ControlStep && options.ControlDirectory is null)
        {
            throw new ArgumentException("--control-step requires --control-dir.");
        }
        if (options.StrategicCombat && (!options.ControlExclusive || options.ControlStep || options.Ff7Debug || options.IsDiagnosticGraphicalHost))
        {
            throw new ArgumentException("Graphical --strategic-combat requires an isolated real-time FFVIII control host.");
        }
        if (!options.StrategicCombat && (options.StrategicBattleAtbMode is not null || options.StrategicBattleSpeedMultiplier is not null))
        {
            throw new ArgumentException("Strategic battle mode and speed require --strategic-combat.");
        }
        if (options.WorldRenderLimit is < 64 or > 4096)
        {
            throw new ArgumentOutOfRangeException(nameof(args), "World render limit must be within64..4096 pixels on the longest side.");
        }
        return options;
    }

    private static bool IsWithin(string path, string root) => string.Equals(Path.TrimEndingDirectorySeparator(path), Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase) || path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static string? NormalizeFf7ResourceLanguage(string? value)
    {
        string? language = value?.Trim().ToLowerInvariant();
        return language switch
        {
            null or "" or "auto" => null,
            "jp" => "ja",
            "en" or "fr" or "de" or "es" or "ja" => language,
            _ => throw new ArgumentException("FFVII resource language must be auto, en, fr, de, es or ja.", nameof(value))
        };
    }

    private static BattleAtbMode ParseStrategicBattleMode(string value) => value.ToLowerInvariant() switch
    {
        "normal" => BattleAtbMode.Normal,
        "turn-based" => BattleAtbMode.TurnBased,
        _ => throw new ArgumentException("Strategic battle mode must be normal or turn-based.")
    };

    private static int ParseStrategicBattleSpeed(string value)
    {
        if (!int.TryParse(value, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int multiplier) || multiplier is < 1 or > 10)
        {
            throw new ArgumentException("Strategic battle speed must be a multiplier between 1 and 10.");
        }
        return multiplier;
    }

    private static LaunchOptions SetField(LaunchOptions options, string value)
    {
        int fieldId = value switch { "start0" => 74, "bghoke_1" => 179, "bghoke_2" => 180, "bghoke_3" => 181, "bgroad_6" => 229, _ => int.Parse(value) };
        var session = new GameSession(options.InitialState);
        session.RequestField(fieldId, options.InitialState.EntryPoint);
        return options with { InitialState = session.State };
    }

    private static LaunchOptions SetResolution(LaunchOptions options, string value)
    {
        string[] dimensions = value.ToLowerInvariant().Split('x');
        if (dimensions.Length != 2 || !int.TryParse(dimensions[0], out int width) || !int.TryParse(dimensions[1], out int height) || width < 1 || height < 1)
        {
            throw new ArgumentException("Resolution must be positive WIDTHxHEIGHT.");
        }
        return options with { Width = width, Height = height, ResolutionSpecified = true };
    }
}
