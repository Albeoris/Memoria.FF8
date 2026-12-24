using Memoria.FF7.Resources;
using Memoria.FF8.Mods;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly SeventhHeavenMount ff7Mount = new();
    private readonly Lazy<string?> ff7InstallationIssue;
    private CombinedSessionSave? crossover;
    private readonly CombinedSessionSave? initialCrossover;
    private Ff7Scene? ff7Scene;
    internal Ff7Scene? ActiveFf7Scene => ff7Scene;
    internal GameResourceHost ActiveResourceHost => resourceHost ?? throw new InvalidOperationException("The selected game resources are unavailable.");
    private CrossoverMappingMenu? crossoverSetup;
    private CombinedSessionSave? pendingMixedOriginResume;
    private bool InFf7 => crossover?.ActiveGame == SessionGame.Ff7;

    internal static ModCatalogGame InGameModCatalog(SceneKind scene, CombinedSessionSave? worlds)
    {
        return scene != SceneKind.Title && worlds is { Ff7: not null } && (worlds.Mappings.Length != 0 || worlds.GetMixedCombatBindings().Count != 0)
            ? ModCatalogGame.CrossWorld : ModCatalogGame.Ff8;
    }

    protected override string WindowIconResource => InFf7 ? ApplicationWindowIcon.Meteor : base.WindowIconResource;

    private CombinedSessionSave? ReadInitialCrossover()
    {
        if (initialCrossover is not null)
        {
            return initialCrossover;
        }
        string? path = options.CrossoverStatePath ?? options.StatePath;
        return path is null ? null : CrossoverSaveAdapter.ReadEnvelope(path);
    }

    internal string? Ff8WorldSwitchUnavailable()
    {
        if (ff7InstallationIssue.Value is string issue)
        {
            return issue;
        }
        SaveBoundaryState boundary = ReadSaveBoundaryState(ignoreInterface: true);
        if (boundary.Assess() != SaveBoundaryStatus.Ready)
        {
            return "World switching requires a playable save boundary without an active interaction.";
        }
        if (session.State.Scene == SceneKind.Field && (session.State.WorldControls?.Menu209 & 1) != 1)
        {
            return "World switching is available only where saving is allowed.";
        }
        return null;
    }

    internal static string? GetFf7InstallationIssue(string? directory, string? language = null)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return "No FINAL FANTASY VII folder was selected. Select the installation in the launcher's FINAL FANTASY VII tab, then start the game again.";
        }
        try
        {
            Ff7PcExecutableData.LoadForPlay(Ff7Installation.Discover(directory, language));
            return null;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return $"{exception.Message} Select a supported installation in the launcher's FINAL FANTASY VII tab, then start the game again.";
        }
    }

    private byte[] CaptureFf8Payload()
    {
        GameplaySaveComponentDocument document = (world ?? throw new InvalidOperationException("No FFVIII game is active.")).CaptureGameplaySave();
        document = document with { AudioPresentation = fieldAudio?.CapturePlaybackPositions() ?? document.AudioPresentation };
        using MemoryStream destination = new();
        GameplaySaveCodec.Write(destination, document);
        return destination.ToArray();
    }

    private void OpenCrossoverSetup()
    {
        OpenCrossoverSetup(InFf7 ? ff7Scene?.Capture() : null);
    }

    private void OpenCrossoverSetup(CombinedSessionSave? outgoing)
    {
        OpenCrossoverSetup(outgoing, null);
    }

    private void OpenCrossoverSetup(CombinedSessionSave? outgoing, CharacterAppearanceMapping[]? setupMappings)
    {
        SessionGame destination = InFf7 ? SessionGame.Ff8 : SessionGame.Ff7;
        string? reason;
        if (InFf7)
        {
            reason = ff7Scene?.CanSave != true ? "World switching is available only where saving is allowed." : null;
        }
        else
        {
            reason = Ff8WorldSwitchUnavailable();
            SynchronizeExtendedRosterCrossover();
        }
        if (reason is not null)
        {
            throw new InvalidOperationException(reason);
        }
        GameplaySaveCharacters? suspended = outgoing?.Ff8Payload is { Length: > 0 } ? CrossoverSaveAdapter.ReadFf8(outgoing).Characters : null;
        NativeCharacterVitals? live = destination == SessionGame.Ff7 ? session.State.CharacterVitals as NativeCharacterVitals : null;
        bool? configuredRoster = resourceHost?.GameplayPolicy.ExtendedRosterEnabled;
        bool extendedRosterEnabled = destination == SessionGame.Ff8 ? configuredRoster ?? suspended?.ExtendedRosterEnabled ?? false : live?.ExtendedRosterEnabled == true && configuredRoster != false;
        CharacterAppearanceMapping[] currentMappings = setupMappings ?? outgoing?.Mappings ?? crossover?.Mappings ?? [];
        if (!extendedRosterEnabled)
        {
            currentMappings = CrossoverSaveAdapter.WithoutExtendedRosterMappings(currentMappings);
        }
        CrossoverMappingMenu menu = new(GraphicsDevice, ff7Mount.Open(options, ActiveResourceHost.Mods.Catalog), options.GameDirectory, currentMappings, physicalInput.ReadKeyboard(), physicalInput.ReadMouse(), text, uiCanvas!, () => CreateUiTheme(), destination, suspended?.Records ?? live?.Records, extendedRosterEnabled,
            () => uiPreferences.TextScale / 100f * uiPreferences.UiFontSize / 24f, LocalizeAuthored);
        menu.Cancelled += CloseCrossoverSetup;
        menu.Confirmed += mappings =>
        {
            try
            {
                if (destination == SessionGame.Ff8)
                {
                    CombinedSessionSave current = outgoing ?? throw new InvalidOperationException("The outgoing FFVII continuation is absent.");
                    CombinedSessionSave target = PrepareTransferToFf8(CrossoverSaveAdapter.WithMappings(current, mappings));
                    BeginWorldTransfer(target, openFf8Title: target.ActiveGame == SessionGame.Ff7);
                }
                else
                {
                    BeginWorldTransfer(PrepareTransferToFf7(mappings));
                }
                CloseCrossoverSetup();
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or InvalidOperationException)
            {
                menu.SetNotice(exception.Message);
            }
        };
        crossoverSetup?.Dispose();
        crossoverSetup = menu;
        ff7Scene?.SetFocusPaused(true);
    }

    private void CloseCrossoverSetup()
    {
        crossoverSetup?.Dispose();
        crossoverSetup = null;
        ff7Scene?.SuppressInitialPresses();
        ff7Scene?.SetFocusPaused(worldTransfer is not null || focusPaused || updateSave.Paused);
        keyboard.SuppressHeldUiInput();
        drainUiButtons = true;
    }

    private void ConfigureFf7Presentation(Ff7Scene scene)
    {
        scene.ConfigureFf7SystemTextLocalization(LocalizeUiResource, EffectiveUiLanguage);
        scene.ConfigureQuickSaveRetention(count => ff7PlayerSaves.PreviewQuickSaveCount(count), CommitQuickSaveRetention);
        scene.PerformanceTraceRequested += StartPerformanceTrace;
        // A prepared scene can still be discarded. Follow the active world on the shared canvas.
        uiCanvas!.ReadFf7MenuResources = () => ff7Scene?.MenuResources;
        scene.ConfigureDialoguePresentation(() => uiPreferences, text, uiCanvas, () => CreateUiTheme(), preferences =>
        {
            bool backendChanged = uiPreferences.Graphics.Backend != preferences.Graphics.Backend;
            preferences.Save(UiPreferencesPath);
            uiPreferences = preferences;
            gameMenus?.InvalidateLiveData();
            ApplyDisplaySettings();
            text.FontFamily = uiPreferences.UiFontFamily;
            if (backendChanged)
            {
                RequestGraphicsRestartConfirmation(uiPreferences.Graphics.Backend);
            }
        });
    }

    private Ff7Scene PrepareFf7Scene(CombinedSessionSave state, GameResourceHost? selectedResources = null)
    {
        GameResourceHost selected = selectedResources ?? ActiveResourceHost;
        Ff7Installation installation = ff7Mount.Open(options, selected.Mods.Catalog);
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        string tools = movieClock.ToolsDirectory;
        Ff7Scene scene = new(GraphicsDevice, installation, tools, new Ff7ProjectionDepth(native.FieldNearPlane, native.FieldFarPlane), null, state, audioEnabled: options.AudioEnabled, audioOutput: audioOutput, isolatedSettingsDirectory: options.SettingsDirectory);
        try
        {
            scene.ConfigureEnemyIntegrationMods(options.ModsDirectory, options.ModLocations);
            scene.UseSharedOriginGameplayResources(selected);
            scene.PrepareMappedAppearance(options.GameDirectory, selected);
            scene.ConfigureCharacterIdentity(options.GameDirectory);
            ConfigureFf7Presentation(scene);
            scene.ConfigureSharedControls(keyboard, gameplayClock, profile => profile.Save(new GlobalSettingsPaths(isolatedDirectory: options.SettingsDirectory).ControlsPreferencesPath));
            scene.PlayerSaveRequested += input => UpdatePlayerSaves(input);
            scene.WriteAutoSave = ff7PlayerSaves.SaveAutoFf7;
            scene.ContinueRequested += () => OpenPlayerSaveMenu(PlayerSaveMenuMode.Load);
            scene.RenderLimit = options.WorldRenderLimit;
            scene.InterpolatePresentation = !options.ControlStep;
            scene.ConfigureAutoPlayCheckpoint(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.SavePath))!, "autoplay", "ff7", "current.ffsave"));
            scene.Continue(state);
            scene.SuppressInitialPresses();
            scene.SaveRequested += saved =>
            {
                if (options.ControlExclusive)
                {
                    SaveCrossoverFromFf7(saved);
                }
                else
                {
                    OpenPlayerSaveMenu(PlayerSaveMenuMode.Save);
                }
            };
            scene.WorldSwitchRequested += OpenCrossoverSetup;
            scene.MixedCombatSettled += saved =>
            {
                crossover = saved;
            };
            scene.MixedOriginResumeRequested += saved => pendingMixedOriginResume = saved;
            return scene;
        }
        catch
        {
            scene.Dispose();
            throw;
        }
    }

    internal CombinedSessionSave PrepareTransferToFf7(CharacterAppearanceMapping[] mappings)
    {
        string? reason = Ff8WorldSwitchUnavailable();
        if (reason is not null)
        {
            throw new InvalidOperationException(reason);
        }
        byte[] payload = CaptureFf8Payload();
        SynchronizeExtendedRosterCrossover();
        CombinedSessionSave current = crossover ?? new CombinedSessionSave { ActiveGame = SessionGame.Ff8, Ff8Payload = payload, Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec };
        if (session.State.CharacterVitals is { ExtendedRosterEnabled: false })
        {
            mappings = CrossoverSaveAdapter.WithoutExtendedRosterMappings(mappings);
        }
        current = CrossoverSaveAdapter.WithMappings(current, mappings) with { TurnBasedBattle = null };
        WorldSwitch transaction = new(current);
        transaction.ToFf7(new(true), payload, CrossoverSaveAdapter.Ff8Codec, () =>
        {
            using Ff7Session firstVisit = Ff7Session.NewGame(ff7Mount.Open(options, ActiveResourceHost.Mods.Catalog));
            firstVisit.SetFullCombatEnabled(session.State.FullBattlePlaythrough != false);
            return firstVisit.Capture();
        }, _ =>
        {
            // The destination process prepares resources before acknowledging readiness.
        });
        CrossoverFf8BattleKit.ValidateWorldSwitchMappings(transaction.State, options.GameDirectory);
        return transaction.State;
    }

    private GameState RestoreFf8Payload(CombinedSessionSave saved, Func<BattleDifficulty, GameResourceHost> selectProfile)
    {
        GameplaySaveComponentDocument document = CrossoverSaveAdapter.ReadFf8ForResume(saved);
        return PlayerStateLoader.RestoreForPlayer(document, options.GameDirectory, resourceHost!, world?.ValidationAssets, selectProfile);
    }

    internal CombinedSessionSave PrepareTransferToFf8(CombinedSessionSave outgoing)
    {
        if (crossover is null)
        {
            throw new InvalidOperationException("No combined game is active.");
        }
        return CrossoverSaveAdapter.PrepareFf8WorldSwitch(outgoing, ff7Scene?.CanSave == true);
    }

    private void RestoreCrossover(CombinedSessionSave? saved)
    {
        if (saved is not null)
        {
            bool? extendedRosterEnabled = saved.ActiveGame == SessionGame.Ff8 ? session.State.CharacterVitals?.ExtendedRosterEnabled : null;
            saved = CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(saved, extendedRosterEnabled);
        }
        Ff7Scene? prepared = saved?.ActiveGame == SessionGame.Ff7 ? PrepareFf7Scene(saved) : null;
        CommitCrossover(saved, prepared);
    }

    private void CommitCrossover(CombinedSessionSave? saved, Ff7Scene? prepared)
    {
        if (prepared is null)
        {
            gameMenus?.EnsureNativeTutorialMenus();
        }
        else
        {
            prepared.ConfigureSharedControls(keyboard, gameplayClock, profile => profile.Save(new GlobalSettingsPaths(isolatedDirectory: options.SettingsDirectory).ControlsPreferencesPath));
        }
        ff7Scene?.Dispose();
        ff7Scene = prepared;
        uiCanvas?.InvalidateCrossoverCardImages();
        crossover = saved is null ? null : CrossoverSaveAdapter.ConsumeActiveFf8AtbOverride(saved);
        fieldAudio?.SetFocusPaused(InFf7);
        Window.Title = InFf7 ? "Memoria - Final Fantasy VII" : "Memoria - Final Fantasy VIII";
        RefreshWindowIcon();
    }

    private void SynchronizeExtendedRosterCrossover()
    {
        if (session.State.CharacterVitals is not { ExtendedRosterEnabled: false })
        {
            return;
        }
        if (crossover is { ActiveGame: SessionGame.Ff8 } saved)
        {
            crossover = CrossoverSaveAdapter.RemoveDisabledExtendedRosterBindings(saved, extendedRosterEnabled: false);
        }
    }

    private void SaveCrossoverFromFf7(CombinedSessionSave saved)
    {
        if (ff7Scene?.CanSave != true)
        {
            throw new InvalidOperationException("Saving is unavailable at the current FFVII boundary.");
        }
        CombinedSessionCodec.Save(options.ControlExclusive ? options.SavePath : options.CrossoverSavePath, saved);
        crossover = saved;
    }

    private bool UpdateCrossover(GameTime time)
    {
        if (InFf7)
        {
            DiscardResourceRebindCandidate();
            resourceHost?.Pump(boundaryReason: "Saved FFVIII mod changes will apply after returning from FFVII.");
            ApplyDisplaySettings();
            UpdateAchievements();
        }
        if (InFf7 || crossoverSetup is not null)
        {
            controls?.Poll();
        }
        if (crossoverSetup is not null)
        {
            keyboard.NativeButtonsOwnInput = false;
            keyboard.TextEntryEnabled = false;
            keyboard.NamingNavigationEnabled = false;
            keyboard.ControllerPresentation = controller!.Presentation;
            keyboard.ControllerGeneration = controller.Generation;
            var input = keyboard.Read(physicalInput.ReadKeyboard(), physicalInput.ReadController(), physicalInput.CanRead && !focusPaused && IsActive, mouse: physicalInput.ReadMouse());
            crossoverSetup.Update(input, physicalInput.ReadMouse(), GraphicsDevice.Viewport.Bounds, keyboard.UiTabRequested);
            return true;
        }
        if (!InFf7)
        {
            return false;
        }
        if (saveMenu.IsOpen)
        {
            ff7Scene!.SetFocusPaused(true);
            keyboard.NativeButtonsOwnInput = false;
            keyboard.TextEntryEnabled = false;
            keyboard.NamingNavigationEnabled = false;
            keyboard.ControllerPresentation = controller!.Presentation;
            keyboard.ControllerGeneration = controller.Generation;
            InputFrame input = keyboard.Read(physicalInput.ReadKeyboard(), physicalInput.ReadController(), physicalInput.CanRead && !focusPaused && IsActive, mouse: physicalInput.ReadMouse());
            UpdatePlayerSavePointer();
            UpdatePlayerSaveMenuAsync(input);
            return true;
        }
        ff7Scene!.SetFocusPaused(focusPaused || updateSave.Paused);
        if (updateSave.Paused)
        {
            return true;
        }
        if (UpdateFocusPause())
        {
            return true;
        }
        if (!options.ControlStep)
        {
            GamePadState pad = physicalInput.ReadController();
            keyboard.ControllerPresentation = controller!.Presentation;
            keyboard.ControllerGeneration = controller.Generation;
            ff7Scene!.Update(time, physicalInput.ReadKeyboard(), pad, physicalInput.ReadMouse(), physicalInput.CanRead);
        }
        if (pendingMixedOriginResume is { } mixedOrigin)
        {
            pendingMixedOriginResume = null;
            ResumeFf8AfterMixedDefeat(mixedOrigin);
            return true;
        }
        UpdateDiagnosticExit(time);
        return true;
    }

    private void ResumeFf8AfterMixedDefeat(CombinedSessionSave saved)
    {
        try
        {
            BeginWorldTransfer(saved with { ActiveGame = SessionGame.Ff8 });
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or UnauthorizedAccessException)
        {
            ff7Scene?.ShowNotice("World transfer failed: " + exception.Message, 8);
        }
    }

    private bool DrawCrossover(GameTime time)
    {
        if (crossoverSetup is not null)
        {
            BeginMeasuredFrame();
            GraphicsDevice.Clear(Color.Black);
            crossoverSetup.Draw(batch, GraphicsDevice.Viewport.Bounds, uiPreferences.UiFontFamily);
            DrawCrossoverOverlays();
            CapturePresentedFrame(time);
            base.Draw(time);
            return true;
        }
        if (!InFf7)
        {
            return false;
        }
        BeginMeasuredFrame();
        GraphicsDevice.Clear(Color.Black);
        bool nativeFonts = uiCanvas!.UseNativeFonts;
        try
        {
            // The shared canvas's atlas is bound to the FFVIII language and cannot encode an independent FFVII translation.
            uiCanvas.UseNativeFonts = nativeFonts && !ff7Scene!.HasLocalizedText;
            ff7Scene!.Draw(batch, GraphicsDevice.Viewport.Bounds);
            if (Window.Title != ff7Scene.LocationWindowTitle)
            {
                Window.Title = ff7Scene.LocationWindowTitle;
            }
            DrawCrossoverOverlays();
        }
        finally
        {
            uiCanvas.UseNativeFonts = nativeFonts;
        }
        CapturePresentedFrame(time);
        base.Draw(time);
        return true;
    }

    private void DrawCrossoverOverlays()
    {
        text.BeginFrame();
        batch.Begin();
        if (saveMenu.IsOpen)
        {
            DrawPlayerSaveMenu(GraphicsDevice.Viewport.Bounds, 1);
        }
        DrawFps(GraphicsDevice.Viewport.Bounds);
        DrawGameConfirmation(GraphicsDevice.Viewport.Bounds);
        DrawWindowCloseConfirmation(GraphicsDevice.Viewport.Bounds);
        DrawPlayerLoadFade(GraphicsDevice.Viewport.Bounds);
        batch.End();
    }

    private GameState WriteCombinedPlayerSave(string path, Action<GameState>? validateContinuation, DateTime? savedAtUtc)
    {
        string temporary = path + ".ff8-" + Guid.NewGuid().ToString("N");
        try
        {
            GameState savedState = world!.WriteGameplaySave(temporary, validateContinuation, savedAtUtc, fieldAudio?.CapturePlaybackPositions());
            SynchronizeExtendedRosterCrossover();
            CombinedSessionSave combined = crossover! with { ActiveGame = SessionGame.Ff8, Ff8Payload = File.ReadAllBytes(temporary), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec };
            CombinedSessionCodec.Save(path, combined);
            crossover = combined;
            return savedState;
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }
}
