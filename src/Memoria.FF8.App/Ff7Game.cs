using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class Ff7Game : GamePresentationHost
{
    private readonly Ff7Installation installation;
    private readonly string mediaToolsDirectory;
    private readonly string savePath;
    private readonly Ff7ProjectionDepth projection;
    private readonly Func<int, Ff7MovieSource>? resolveMovie;
    private readonly IFf7ActorAppearance? appearance;
    private readonly CombinedSessionSave? initialEnvelope;
    private readonly LaunchOptions launchOptions;
    private readonly UiPreferences initialPresentationPreferences;
    private SpriteBatch batch = null!;
    private Ff7Scene scene = null!;
    private readonly KeyboardInput keyboard = new();
    private readonly GameplayClock gameplayClock = new();
    private ControllerDevice? controller;
    private ControllerFeedback? controllerFeedback;
    private readonly HostPhysicalInput physicalInput;
    private int updateFrames;
    private bool frameCaptured;
    private WorldTransferPresentation? worldTransfer;

    public Ff7Game(Ff7Installation installation, string mediaToolsDirectory, string savePath, Ff7ProjectionDepth projection, Func<int, Ff7MovieSource>? resolveMovie, LaunchOptions launchOptions, CombinedSessionSave? envelope = null, IFf7ActorAppearance? appearance = null)
    {
        this.installation = installation;
        this.mediaToolsDirectory = mediaToolsDirectory;
        this.savePath = savePath;
        this.projection = projection;
        this.resolveMovie = resolveMovie;
        initialEnvelope = envelope;
        this.launchOptions = launchOptions;
        physicalInput = new(launchOptions.AcceptsPhysicalInput, () => IsActive, Keyboard.GetState, () => controller?.Read() ?? default, Mouse.GetState);
        this.appearance = appearance;
        initialPresentationPreferences = UiPreferences.Load(new GlobalSettingsPaths(isolatedDirectory: launchOptions.SettingsDirectory).UiPreferencesPath);
        bool maximize = !launchOptions.IsDiagnosticGraphicalHost && !launchOptions.ResolutionSpecified && !launchOptions.ControlExclusive;
        ConfigurePresentation(initialPresentationPreferences, launchOptions, () => scene?.PresentationPreferences ?? initialPresentationPreferences, "Memoria - Final Fantasy VII", maximize, transfer: WorldProcessHandoff.Current?.Specification.Window, pace: !launchOptions.ControlStep);
        if (WorldProcessHandoff.Current is null)
        {
            InitializePlatform();
        }
    }

    protected override string WindowIconResource => ApplicationWindowIcon.Meteor;
    private bool PauseForWindowFocus => !IsActive && scene.PresentationPreferences.PauseOnFocusLoss && launchOptions.ControlDirectory is null;

    protected override void LoadGameContent()
    {
        batch = GraphicsHostReadiness.Initialize(() => new SpriteBatch(GraphicsDevice));
        scene = new Ff7Scene(GraphicsDevice, installation, mediaToolsDirectory, projection, resolveMovie, initialEnvelope, appearance, launchOptions.AudioEnabled, audioOutput, launchOptions.SettingsDirectory, appearanceOptions: launchOptions);
        scene.Ff9GameDirectory = launchOptions.Ff9GameDirectory;
        scene.ConfigureEnemyIntegrationMods(launchOptions.ModsDirectory, launchOptions.ModLocations);
        scene.InitializeTitleLanguages();
        scene.OpenOriginGameplayResources = difficulty => new(launchOptions.GameDirectory, modsDirectory: launchOptions.ModsDirectory, resourceLanguage: launchOptions.ResourceLanguage, modelSourceDirectory: launchOptions.ModelSourceDirectory, modLocations: launchOptions.ModLocations, startupDifficulty: difficulty, waitForStartupCapture: false);
        scene.ResolveMenuModServices = scene.OpenFf7ModLibrary;
        scene.ConfigureFf7SystemTextLocalization((key, original) => scene.OriginGameplayResources?.Resources.Localize(key, original) ?? original, () => scene.OriginGameplayResources?.EffectiveContentLanguage);
        scene.ConfigureCharacterIdentity(launchOptions.GameDirectory);
        scene.RenderLimit = launchOptions.WorldRenderLimit;
        Window.TextInput += (_, input) =>
        {
            if (physicalInput.CanRead && saveMenu?.IsOpen != true)
            {
                scene.EnterText(input.Character, input.Key);
            }
        };
        scene.ConfigureSharedDialogueDefaults(batch, launchOptions.GameDirectory, launchOptions.SettingsDirectory);
        keyboard.Profile = ControlsProfile.Load(new GlobalSettingsPaths(isolatedDirectory: launchOptions.SettingsDirectory).ControlsPreferencesPath);
        controller = new ControllerDevice();
        controllerFeedback = launchOptions.AcceptsPhysicalInput ? new ControllerFeedback(controller.SetVibration) : null;
        scene.ConfigureSharedControls(keyboard, gameplayClock, profile => profile.Save(new GlobalSettingsPaths(isolatedDirectory: launchOptions.SettingsDirectory).ControlsPreferencesPath));
        scene.InterpolatePresentation = !launchOptions.ControlStep;
        scene.ConfigureAutoPlayCheckpoint(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(savePath))!, "autoplay", "ff7", "current.ffsave"));
        InitializeUpdateHandoff();
        InitializePlayerSaves();
        if (!CrossWorldSession.Installed(launchOptions, SessionGame.Ff9))
        {
            scene.CheckWorldSwitchInstallation = () => GameInstallationCheck.RequireFf8(launchOptions, "Switching worlds requires Final Fantasy VIII.");
        }
        scene.WorldSwitchRequested += OpenWorldSwitchMapping;
        if (launchOptions.Ff7StartNewGame)
        {
            scene.StartNewGame();
        }
        else if (launchOptions.CrossoverStatePath is not null && initialEnvelope?.Ff7 is not null)
        {
            scene.Continue(initialEnvelope);
        }
        else if (initialEnvelope is null && Ff7OpeningSequence.ShouldPlay(launchOptions))
        {
            scene.BeginOpeningCredits();
        }
        if (WorldProcessHandoff.Current is { } incoming)
        {
            scene.PrepareMappedCombatForSwitch();
            worldTransfer = new WorldTransferPresentation(incoming, true, DisposePlatform, InitializePlatform, RevealTransferWindow, Exit, !windowMode!.SupportsHiddenPresentation);
            scene.SetFocusPaused(true);
        }
        if (launchOptions.ControlDirectory is string controlDirectory)
        {
            controls = new ControlQueue(controlDirectory, DispatchControl);
        }
    }

    private void RequestCrossover(CombinedSessionSave saved, bool openFf8Title)
    {
        saved.Validate();
        if (worldTransfer is not null)
        {
            throw new InvalidOperationException("A world transfer is already in progress.");
        }
        WorldProcessHandoff transfer = WorldProcessHandoff.Start(launchOptions with { MediaToolsDirectory = mediaToolsDirectory }, saved, windowMode!.CaptureTransfer(), openFf8Title: openFf8Title);
        worldTransfer = new WorldTransferPresentation(transfer, incoming: false, DisposePlatform, static () =>
        {
        }, static () =>
        {
        }, Exit);
        scene.SetFocusPaused(true);
    }

    protected override bool CanPresentFrame => worldTransfer?.CanDraw ?? true;

    protected override void OnDeactivated(object sender, EventArgs args)
    {
        physicalInput.LoseFocus();
        controllerFeedback?.Stop();
        keyboard.Read(default, default, false);
        base.OnDeactivated(sender, args);
    }

    protected override void Update(GameTime gameTime)
    {
        BeginPresentationUpdate();
        physicalInput.BeginFrame();
        WindowShortcut? shortcut = WindowHotkeys.Read(physicalInput);
        if (shortcut == WindowShortcut.Close)
        {
            Exit();
            return;
        }
        if (worldTransfer is not null)
        {
            controllerFeedback?.Stop();
            try
            {
                worldTransfer.Update(gameTime.ElapsedGameTime);
                if (worldTransfer.Complete)
                {
                    worldTransfer.Dispose();
                    worldTransfer = null;
                    scene.SetFocusPaused(PauseForWindowFocus);
                    keyboard.SuppressHeldUiInput();
                    ResetElapsedTime();
                }
            }
            catch (Exception failure) when (worldTransfer is { Committed: false } && WorldProcessHandoff.Current is null && failure is IOException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                worldTransfer.Dispose();
                worldTransfer = null;
                scene.ShowNotice("World transfer failed: " + failure.Message, 8);
                scene.SetFocusPaused(PauseForWindowFocus);
                ResetElapsedTime();
            }
            presentationPacer.RequestFrameLimit(60);
            return;
        }
        PumpPlatform();
        updateControls?.Poll();
        controls?.Poll();
        if (shortcut == WindowShortcut.ToggleMode)
        {
            scene.ToggleWindowMode();
        }
        scene.SetFocusPaused(mappingMenu is not null || saveMenu.IsOpen || updateSave.Paused || PauseForWindowFocus);
        if (!updateSave.Paused && (!launchOptions.ControlStep || mappingMenu != null))
        {
            GamePadState pad = physicalInput.ReadController();
            keyboard.ControllerPresentation = controller!.Presentation;
            keyboard.ControllerGeneration = controller.Generation;
            bool inputActive = physicalInput.CanRead || remainingInputFrames > 0;
            KeyboardState keys = ReadControlKeys();
            MouseState mouse = physicalInput.ReadMouse();
            if (saveMenu.IsOpen)
            {
                HandlePlayerSaveInput(keyboard.Read(keys, pad, inputActive, mouse: mouse));
            }
            else if (mappingMenu is not null)
            {
                InputFrame mappingInput = keyboard.Read(keys, pad, inputActive, mouse: mouse);
                mappingMenu.Update(mappingInput, mouse, GraphicsDevice.Viewport.Bounds, keyboard.UiTabRequested);
            }
            else
            {
                scene.Update(gameTime, keys, pad, mouse, inputActive);
            }
        }
        if (physicalInput.CanRead && !saveMenu.IsOpen && mappingMenu is null && !updateSave.Paused && !launchOptions.ControlStep && worldTransfer is null)
        {
            controllerFeedback?.Update(scene.VibrationProcess, keyboard.Profile.Controller);
        }
        else
        {
            controllerFeedback?.Stop();
        }
        UiPreferences preferences = scene.PresentationPreferences;
        int frameLimit = scene.GetPresentationFrameLimit(preferences, mappingMenu is not null || saveMenu.IsOpen);
        ApplyPresentationSettings(preferences, frameLimit, scene.InvalidateGraphicsPresentation);
        updateFrames++;
        if (launchOptions.ExitAfterFrames is int frames && updateFrames >= frames || launchOptions.ExitAfterSeconds is double seconds && gameTime.TotalGameTime.TotalSeconds >= seconds)
        {
            Exit();
        }
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        DrawGameFrame(gameTime);
        worldTransfer?.Draw(batch, GraphicsDevice.Viewport.Bounds);
    }

    private void DrawGameFrame(GameTime gameTime)
    {
        if (Window.Title != scene.LocationWindowTitle)
        {
            Window.Title = scene.LocationWindowTitle;
        }
        GraphicsDevice.Clear(Color.Black);
        Rectangle bounds = BackBufferBounds;
        scene.Draw(batch, bounds);
        mappingMenu?.Draw(batch, bounds, scene.PresentationPreferences.UiFontFamily);
        DrawPlayerSaveMenu(gameTime, bounds);
        string? capturePath = pendingCapture ?? (!frameCaptured && launchOptions.CaptureFramePath is string requested && gameTime.TotalGameTime.TotalSeconds >= launchOptions.CaptureAfterSeconds ? requested : null);
        if (capturePath is string path)
        {
            WriteBackBufferPng(path);
            frameCaptured = true;
            pendingCapture = null;
            Console.WriteLine($"ff7-captured={path} frame={updateFrames} field={scene.Session?.Field.Name ?? "title"} nativeTick={scene.Session?.Host.Process.Tick ?? 0} error={scene.Error ?? "none"}");
        }
        base.Draw(gameTime);
    }

    protected override void UnloadContent()
    {
        DisposePlatform();
        worldTransfer?.Dispose();
        controllerFeedback?.Stop();
        controller?.Dispose();
        mappingMenu?.Dispose();
        scene?.Dispose();
        controlAppearanceAssets?.Dispose();
        batch?.Dispose();
        base.UnloadContent();
    }
}
