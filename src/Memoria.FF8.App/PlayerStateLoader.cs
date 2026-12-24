using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Reads player checkpoints with lazy access to the selected resources for historical initialization.</summary>
internal static partial class PlayerStateLoader
{
    internal static LaunchOptions Parse(string[] args, bool deferStateLoad = false)
    {
        bool hasLanguageOverride = args.Contains("--resource-language", StringComparer.Ordinal);
        return ResolveLanguage(LaunchOptions.Parse(args, loadConfiguredState: (path, options) => deferStateLoad ? options.InitialState : LoadConfigured(path, ResolveLanguage(options, hasLanguageOverride))), hasLanguageOverride);
    }

    internal static string LanguageSettingsPath(LaunchOptions options)
    {
        return options.SettingsDirectory is { } directory ? (ApplicationPaths.Current with { Configuration = directory }).LauncherSettings : LauncherSettings.DefaultPath;
    }

    private static LaunchOptions ResolveLanguage(LaunchOptions options, bool hasLanguageOverride)
    {
        if (hasLanguageOverride || options.ResourceLanguage is not null || options.ControlExclusive || options.IsDiagnosticGraphicalHost || string.IsNullOrWhiteSpace(options.GameDirectory) || !File.Exists(Path.Combine(options.GameDirectory, "main.zzz")))
        {
            return options;
        }
        LauncherSettings settings = LauncherSettings.Load(LanguageSettingsPath(options));
        GameLanguageChoice? choice = settings.LanguageChoiceFor(options.GameDirectory);
        string? language = choice is { Profile.Edition: "Remastered" } ? choice.Profile.ResourceLanguage : settings.LegacyResourceLanguageFor(options.GameDirectory);
        return options with { ResourceLanguage = GameResourceLanguages.Normalize(language) };
    }

    internal static GameState Load(string path, string? gameDirectory = null, GameAssets? sharedAssets = null, ResourceService? resources = null, IModelOverrideSource? modelOverrides = null, Func<GameplayTuningPolicy>? readGameplayPolicy = null, Func<NativeCharacterVitals, NativeCharacterVitals>? prepareCharacterDefinitions = null)
    {
        using FileStream selected = File.OpenRead(path);
        return Load(selected, path, gameDirectory, sharedAssets, resources, modelOverrides, readGameplayPolicy, prepareCharacterDefinitions);
    }

    internal static GameState Load(Stream selected, string path, string? gameDirectory = null, GameAssets? sharedAssets = null, ResourceService? resources = null, IModelOverrideSource? modelOverrides = null, Func<GameplayTuningPolicy>? readGameplayPolicy = null, Func<NativeCharacterVitals, NativeCharacterVitals>? prepareCharacterDefinitions = null)
    {
        GameplaySaveComponentDocument? document = ReadGameplayDocument(selected);
        if (document is not null)
        {
            string directory = gameDirectory ?? sharedAssets?.GameDirectory ?? LaunchOptions.ConfiguredGameDirectory;
            if (sharedAssets is null && resources is null && modelOverrides is null && readGameplayPolicy is null && prepareCharacterDefinitions is null)
            {
                using GameResourceHost host = GameResourceHost.OpenForPlayerLoad(new() { GameDirectory = directory }, document.Progression?.Rules.Preferences.Difficulty);
                return GameplaySaveSessionLoader.Restore(document, directory, modelOverrides: host);
            }
            return GameplaySaveSessionLoader.Restore(document, directory, sharedAssets, resources, modelOverrides, readGameplayPolicy, prepareCharacterDefinitions);
        }
        GameState legacy = LoadLegacy(selected, path, gameDirectory, sharedAssets, resources);
        return ProjectLegacyPlayerState(legacy, gameDirectory ?? sharedAssets?.GameDirectory ?? LaunchOptions.ConfiguredGameDirectory, sharedAssets, resources, modelOverrides, readGameplayPolicy, prepareCharacterDefinitions);
    }

    internal static GameState LoadForPlayer(Stream source, string path, string gameDirectory, GameResourceHost live, GameAssets? sharedAssets, Func<BattleDifficulty, GameResourceHost> selectProfile)
    {
        GameplaySaveComponentDocument? document = ReadGameplayDocument(source);
        if (document is not null)
        {
            return RestoreForPlayer(document, gameDirectory, live, sharedAssets, selectProfile);
        }

        GameState legacy = LoadLegacy(source, path, gameDirectory, sharedAssets, live.Resources);
        GameResourceHost selected = legacy.Scene == SceneKind.Title ? live : selectProfile(legacy.GameplayPreferences.Difficulty);
        return ProjectLegacyPlayerState(legacy, gameDirectory, ReferenceEquals(live, selected) ? sharedAssets : null, selected.Resources, selected);
    }

    internal static GameState RestoreForPlayer(GameplaySaveComponentDocument document, string gameDirectory, GameResourceHost live, GameAssets? sharedAssets, Func<BattleDifficulty, GameResourceHost> selectProfile)
    {
        GameResourceHost selected = document.CompletedGame is null && document.Progression is { } progression ? selectProfile(progression.Rules.Preferences.Difficulty) : live;
        return GameplaySaveSessionLoader.Restore(document, gameDirectory, ReferenceEquals(live, selected) ? sharedAssets : null, selected.Resources, selected);
    }

    internal static GameState LoadConfigured(string path, LaunchOptions options)
    {
        using FileStream source = File.OpenRead(path);
        GameplaySaveComponentDocument? document = ReadGameplayDocument(source);
        GameResourceHost? selected = null;
        try
        {
            if (document is not null)
            {
                selected = GameResourceHost.OpenForPlayerLoad(options, document.Progression?.Rules.Preferences.Difficulty);
                return GameplaySaveSessionLoader.Restore(document, options.GameDirectory, modelOverrides: selected);
            }
            GameState legacy = LoadLegacy(source, path, options.GameDirectory, openAssets: () =>
            {
                selected ??= GameResourceHost.OpenForPlayerLoad(options);
                return new(options.GameDirectory, resources: selected.Resources, modelOverrides: selected);
            });
            if (!RequiresLegacyGameplayProjection(legacy))
            {
                return legacy;
            }
            selected ??= GameResourceHost.OpenForPlayerLoad(options, legacy.GameplayPreferences.Difficulty);
            return ProjectLegacyPlayerState(legacy, options.GameDirectory, resources: selected.Resources, modelOverrides: selected, readGameplayPolicy: () => selected.GameplayPolicy, prepareCharacterDefinitions: initialized => GameplaySaveGuardianForceDefinitions.Select(initialized, selected));
        }
        finally
        {
            selected?.Dispose();
        }
    }

    internal static GameState LoadEditorBaseline(string path, LaunchOptions options, GameResourceHost? selected)
    {
        if (!HasOriginalPcEnvelope(path))
        {
            return LoadConfigured(path, options);
        }
        using GameResourceHost? owned = selected is null ? GameResourceHost.OpenForPlayerLoad(options) : null;
        GameResourceHost host = selected ?? owned!;
        using GameAssets assets = new(options.GameDirectory, resources: host.Resources, modelOverrides: host);
        return OriginalPlayerSaveLoader.Load(path, options.GameDirectory, assets, host.Resources, options.MediaToolsDirectory, host.ResolveGameFile);
    }

    private static bool HasOriginalPcEnvelope(string path)
    {
        using FileStream source = File.OpenRead(path);
        const int longestLiteralEncoding = 4 + NativePcSaveData.BlockSize + (NativePcSaveData.BlockSize + 7) / 8;
        if (source.Length is < 5 or > longestLiteralEncoding)
        {
            return false;
        }
        Span<byte> length = stackalloc byte[4];
        source.ReadExactly(length);
        return BinaryPrimitives.ReadUInt32LittleEndian(length) == source.Length - length.Length;
    }

    private static GameplaySaveComponentDocument? ReadGameplayDocument(Stream source)
    {
        if (Memoria.FF7.Runtime.CombinedSessionCodec.HasSignature(source))
        {
            return CrossoverSaveAdapter.ReadFf8ForResume(Memoria.FF7.Runtime.CombinedSessionCodec.Read(source));
        }
        return GameplaySaveCodec.HasSignature(source) ? GameplaySaveCodec.Read(source) : null;
    }

    private static GameState LoadLegacy(Stream selected, string path, string? gameDirectory, GameAssets? sharedAssets = null, ResourceService? resources = null, Func<GameAssets>? openAssets = null)
    {
        GameAssets? ownedAssets = null;
        try
        {
            GameState loaded = AutoPlayCheckpointStore.Load(selected, path, () =>
            {
                GameAssets assets = sharedAssets ?? (ownedAssets ??= openAssets?.Invoke() ?? new GameAssets(gameDirectory ?? LaunchOptions.ConfiguredGameDirectory, resources: resources));
                return assets.ReadNewGameLimitProgress();
            });
            if (loaded.NativeBattleMemory?.EffectMemory is { ModuleSpriteBillboard21DFED0: null } effects)
            {
                GameAssets assets = sharedAssets ?? (ownedAssets ??= openAssets?.Invoke() ?? new GameAssets(gameDirectory ?? LaunchOptions.ConfiguredGameDirectory, resources: resources));
                NativeBattleEffectMemory reset = assets.ReadColdProcessNativeBattleMemory().EffectMemory ?? throw new InvalidDataException("Selected resources do not supply battle presentation initialization.");
                loaded = loaded with { NativeBattleMemory = loaded.NativeBattleMemory with { EffectMemory = effects with { ModuleSpriteBillboard21DFED0 = reset.ModuleSpriteBillboard21DFED0 } } };
            }
            return loaded;
        }
        finally
        {
            ownedAssets?.Dispose();
        }
    }
}
