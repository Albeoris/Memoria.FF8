using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Loads an explicitly selected semantic gameplay document into an isolated normal-load process.</summary>
internal static class GameplaySaveSessionLoader
{
    internal static GameState Load(string path, string gameDirectory, GameAssets? sharedAssets = null, ResourceService? resources = null, IModelOverrideSource? modelOverrides = null, Func<GameplayTuningPolicy>? readGameplayPolicy = null, Func<NativeCharacterVitals, NativeCharacterVitals>? prepareCharacterDefinitions = null, Action<string>? reportWarning = null, Func<FieldSceneMods>? readSceneMods = null)
    {
        using FileStream source = File.OpenRead(path);
        return Restore(GameplaySaveCodec.Read(source), gameDirectory, sharedAssets, resources, modelOverrides, readGameplayPolicy, prepareCharacterDefinitions, reportWarning: reportWarning, readSceneMods: readSceneMods);
    }

    internal static GameState RestoreInitialRoster(GameplaySaveComponentDocument document, GameState initialized)
    {
        if (document.Resume.Kind != GameplaySaveResumeKind.NewGame || document.Resume.FieldId != initialized.FieldId || document.Progression is not { FieldContinuation: null, SceneFacts: null })
        {
            throw new InvalidDataException("A fresh roster cannot carry a field continuation.");
        }
        return initialized with
        {
            CharacterVitals = document.RestoreCharacterVitals(initialized.CharacterVitals!),
            Economy = document.Economy.Restore(initialized.Economy!),
            LimitProgress = document.Limits.Restore(initialized.LimitProgress!),
            BattleLoadouts = document.BattleLoadouts?.DeepCopy()
        };
    }

    internal static GameState Restore(GameplaySaveComponentDocument document, string gameDirectory, GameAssets? sharedAssets = null, ResourceService? resources = null, IModelOverrideSource? modelOverrides = null, Func<GameplayTuningPolicy>? readGameplayPolicy = null, Func<NativeCharacterVitals, NativeCharacterVitals>? prepareCharacterDefinitions = null, NativeBattleEffectMemory? executionEnvironment = null, NativeMusicPlaybackState? musicProcessHistory = null, Action<string>? reportWarning = null, Func<FieldSceneMods>? readSceneMods = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Validate();
        GameResourceHost? selectedHost = modelOverrides as GameResourceHost;
        if (selectedHost is not null)
        {
            resources ??= sharedAssets?.Resources ?? selectedHost.Resources;
            readGameplayPolicy ??= () => selectedHost.GameplayPolicy;
            prepareCharacterDefinitions ??= initialized => GameplaySaveGuardianForceDefinitions.Select(initialized, selectedHost);
            readSceneMods ??= () => selectedHost.SceneMods;
        }
        if (document.CompletedGame is not null)
        {
            GameSession transfer = GameWorld.CreateColdProcess(gameDirectory);
            transfer.StartNewGame();
            if (selectedHost?.Mods.Catalog.Hardcore == true)
            {
                // Reading a transfer must not switch the live profile. The saved preferences are applied to the transfer below.
                transfer.SetGameplayPreferences(transfer.State.GameplayPreferences with { Difficulty = BattleDifficulty.Hardcore });
            }
            using (MovieClock transferClock = new(transfer, gameDirectory))
            using (GameWorld transferWorld = new(transfer, gameDirectory, transferClock, resources, sharedAssets: sharedAssets, modelOverrides: modelOverrides, readGameplayPolicy: readGameplayPolicy))
            {
                // Resource owners only; do not load or advance an ending scene.
            }
            GameState transferInitialized = transfer.State;
            if (prepareCharacterDefinitions is not null)
            {
                transferInitialized = transferInitialized with { CharacterVitals = prepareCharacterDefinitions(transferInitialized.CharacterVitals!) };
            }
            return CompletedGameData.ToTransferState(document, transferInitialized);
        }
        if (document.Progression is { RuntimeOwnershipVersion: null } legacy)
        {
            const string warning = "Older save: missing presentation values use hidden bars, no camera shake and a hidden salary notification; missing music playback uses the saved scene selection and default settings. Existing saved values and gameplay progress are preserved.";
            (reportWarning ?? (message => Console.Error.WriteLine("Warning: " + message)))(warning);
            document = document with { Progression = legacy.RestoreMissingRuntimeData() };
        }
        if (document.Progression?.FieldContinuation is not null)
        {
            document = document with { Progression = document.Progression.NormalizeFieldContinuation() };
        }
        bool newGame = document.Resume.Kind == GameplaySaveResumeKind.NewGame;
        GameplaySaveSceneFacts? facts = newGame ? null : RequireSupportedReconstruction(document);
        using GameAssets? ownedAssets = sharedAssets is null ? new GameAssets(gameDirectory, resources: resources, modelOverrides: modelOverrides) : null;
        GameAssets assets = sharedAssets ?? ownedAssets!;
        ResourceService selectedResources = resources ?? assets.Resources;
        BattleDifficulty difficulty = document.Progression!.Rules.Preferences.Difficulty;
        if (selectedHost is not null && !selectedHost.HasGameplayDifficulty(difficulty))
        {
            selectedHost.PrepareStartupGameplayDifficulty(difficulty);
        }
        GameplayTuningPolicy? policy = readGameplayPolicy?.Invoke();
        Func<GameplayTuningPolicy>? selectedPolicy = policy is null ? null : () => policy;
        GameSession initializer;
        if (executionEnvironment is null)
        {
            initializer = GameWorld.CreateColdProcess(assets);
        }
        else
        {
            NativeBattleRetainedMemory cold = assets.ReadColdProcessNativeBattleMemory();
            initializer = GameSession.CreateColdProcess(cold with { EffectMemory = cold.EffectMemory! with { ExecutionStack = executionEnvironment.ExecutionStack, HeroCrtStack = executionEnvironment.HeroCrtStack } });
        }
        initializer.StartNewGame();
        if (musicProcessHistory is not null)
        {
            NativeGlobalSoundProcess sound = initializer.GlobalSoundProcess ?? throw new InvalidDataException("Same-process reconstruction requires its initialized sound owner.");
            NativeMusicPlaybackState playback = sound.MusicPlayback ?? throw new InvalidDataException("Same-process reconstruction requires initialized music playback.");
            initializer.SetGlobalSoundProcess(sound with { MusicPlayback = playback with { BattleFirstLoadB8B7D4 = musicProcessHistory.BattleFirstLoadB8B7D4 } });
        }
        GameplaySaveRules rules = document.Progression!.Rules;
        initializer.Restore(initializer.State with { GameplayPreferences = rules.Preferences, ConfiguredGameplayTuning = rules.ConfiguredTuning });
        using (MovieClock initialClock = new(initializer, gameDirectory))
        using (GameWorld initialWorld = new(initializer, gameDirectory, initialClock, selectedResources, sharedAssets: assets, modelOverrides: modelOverrides, readGameplayPolicy: selectedPolicy))
        {
            // Constructor initialization selects current definitions; no field VM is loaded or advanced.
        }
        GameState initialized = initializer.State;
        if (prepareCharacterDefinitions is not null)
        {
            initialized = initialized with { CharacterVitals = prepareCharacterDefinitions(initialized.CharacterVitals ?? throw new InvalidOperationException("Gameplay restoration requires initialized character definitions.")) };
        }
        if (initialized.CharacterVitals is { } vitals)
        {
            NativeCharacterVitals selected = GameplaySaveGuardianForceDefinitions.BindAbilityBehavior(vitals, assets, policy ?? GameplayTuningPolicy.Empty, initialized.ConfiguredGameplayTuning ?? initialized.GameplayPreferences.Tuning);
            initialized = initialized with { CharacterVitals = selected };
        }
        if (newGame)
        {
            return RestoreInitialRoster(document, initialized);
        }
        GameState restored = GameplaySaveStateRestoration.Restore(document, initialized);
        if (restored.SavedWorld?.DormantScriptedReturn is { } scriptedEndpoint)
        {
            string reset = scriptedEndpoint.EntityType is 65 or 66 ? "body heading and camera velocity" : "camera velocity";
            (reportWarning ?? (message => Console.Error.WriteLine("Warning: " + message)))($"Saved scripted world endpoint restored. A subsequent scripted departure will use cold-process {reset} for the missing presentation values.");
        }
        if (document.Resume.Kind == GameplaySaveResumeKind.Field)
        {
            restored = restored with { FieldLoadContext = document.Progression.FieldContinuation is null ? NativeFieldLoadContext.FromGameplaySave(restored.FieldId) : NativeFieldLoadContext.FromGameplayContinuation(restored.FieldId) };
        }
        else
        {
            GameplaySaveWorldResumeMetadata metadata = GameplaySaveWorldMetadataResolver.Resolve(document, selectedResources);
            restored = GameplaySaveWorldResume.Complete(document, restored, metadata);
        }
        GameSession candidateSession = new(restored);
        using MovieClock clock = new(candidateSession, gameDirectory);
        using GameWorld candidate = new(candidateSession, gameDirectory, clock, selectedResources, sharedAssets: assets, modelOverrides: modelOverrides, readGameplayPolicy: selectedPolicy, gameplaySaveFacts: facts, readSceneMods: readSceneMods) { AllocateSoftwareFieldFramebuffer = false };
        candidate.EnsureField();
        if (document.Resume.Kind == GameplaySaveResumeKind.Field)
        {
            if (document.Progression.FieldContinuation is { } continuation)
            {
                NativeFieldFadeState durableFade = restored.FieldFade ?? throw new InvalidDataException("Gameplay continuation requires its saved fade words.");
                NativeFieldFadeState allocatedFade = candidateSession.FieldFade ?? throw new InvalidDataException("Gameplay continuation requires its allocated fade owner.");
                candidateSession.SetFieldFade(allocatedFade with { Saved = durableFade.Saved, MapFadeDisabled = durableFade.MapFadeDisabled });
                if (restored.WorldControls is { } controls)
                {
                    // Resource allocation performs normal field-entry resets; a continuation resumes its saved controls.
                    candidateSession.SetWorldControls(controls);
                }
                candidate.Events.RestoreGameplaySaveFieldContinuation(continuation, facts!);
            }
            else
            {
                candidate.Events.InitializeGameplaySaveFieldParty(document.Progression.FieldLocation);
            }
        }
        else if (document.Progression.WorldUi is { } worldUi)
        {
            candidate.RestoreGameplayWorldUi(worldUi);
        }
        GameState snapshot = candidateSession.PrepareSnapshot();
        if (document.Resume.Kind == GameplaySaveResumeKind.Field)
        {
            snapshot = snapshot with { FieldName = candidate.Field!.Name };
        }
        _ = new GameSession(snapshot);
        return snapshot with { AudioPresentation = document.AudioPresentation };
    }

    private static GameplaySaveSceneFacts RequireSupportedReconstruction(GameplaySaveComponentDocument document)
    {
        if (document.Progression?.SceneFacts is not { PersistentBattleMode: not null, ActiveBattleMode: not null } facts)
        {
            throw new NotSupportedException("Gameplay loading requires complete current components and current scene battle-mode words.");
        }
        if (facts.FieldId != document.Resume.FieldId)
        {
            throw new InvalidDataException("Gameplay scene facts must identify the current resume field.");
        }
        if (document.Progression.FieldContinuation is { } continuation && (document.Resume.Kind != GameplaySaveResumeKind.Field || continuation.Scripts.FieldId != document.Resume.FieldId))
        {
            throw new InvalidDataException("Gameplay field continuation does not match its resume descriptor.");
        }
        document.Progression.FieldContinuation?.ValidateResume(document.Resume, facts);
        if (document.Resume.Kind == GameplaySaveResumeKind.Field)
        {
            if (facts.Origin != GameplaySaveSceneFactsOrigin.Field || facts.FieldParty[0] == 255)
            {
                throw new NotSupportedException("Gameplay field reconstruction requires current field facts and a leading field-party member.");
            }
        }
        return facts;
    }
}
