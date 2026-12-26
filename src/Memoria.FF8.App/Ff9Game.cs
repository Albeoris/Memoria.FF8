using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using InputFrame = Memoria.FF8.Runtime.InputFrame;
using LaunchOptions = Memoria.FF8.Runtime.LaunchOptions;
using SceneKind = Memoria.FF8.Runtime.SceneKind;

namespace Memoria.FF8;

internal sealed class Ff9Game : GamePresentationHost
{
    private readonly Ff9Resources resources;
    private readonly Ff9Session session;
    private readonly string mediaToolsDirectory;
    private readonly string savePath;
    private readonly Ff9AutoPlayController? automatic;
    private readonly HostPhysicalInput physicalInput;
    private readonly KeyboardInput keyboard = new();
    private readonly GameplayClock clock = new();
    private readonly Ff9GameInput controls = new();
    private UiPreferences preferences;
    private ControllerDevice? controller;
    private ControllerFeedback? feedback;
    private Ff9Scene scene = null!;
    private Ff9FieldAudio? fieldAudio;
    private long tickUnits;
    private bool paused;
    private readonly LaunchOptions options;
    private readonly bool captureRun;
    private bool captured;
    private int frames;

    public Ff9Game(Ff9Resources resources, Ff9Session session, string mediaToolsDirectory, string? savePath, bool autoPlay, LaunchOptions options)
    {
        this.options = options;
        captureRun = options.CaptureFramePath != null && (options.ExitAfterFrames.HasValue || options.ExitAfterSeconds.HasValue);
        this.resources = resources;
        this.session = session;
        this.mediaToolsDirectory = mediaToolsDirectory;
        this.savePath = savePath ?? ApplicationPaths.Current.Ff9QuickSave;
        automatic = autoPlay ? new Ff9AutoPlayController(session) : null;
        GlobalSettingsPaths paths = new(isolatedDirectory: options.SettingsDirectory);
        preferences = UiPreferences.Load(paths.UiPreferencesPath);
        keyboard.Profile = ControlsProfile.Load(paths.ControlsPreferencesPath);
        keyboard.RecoveryNavigationEnabled = true;
        physicalInput = new HostPhysicalInput(!captureRun, () => IsActive, Keyboard.GetState, () => controller?.Read() ?? default, Mouse.GetState);
        clock.Configure(preferences.FastForwardMultiplier, preferences.BattleSpeedPercent);
        ConfigurePresentation(preferences, options, () => preferences, "Memoria - Final Fantasy IX", maximize: false, offscreen: captureRun);
    }

    protected override void LoadGameContent()
    {
        controller = new ControllerDevice();
        if (automatic == null && !captureRun && options.AcceptsPhysicalInput)
        {
            feedback = new ControllerFeedback(controller.SetVibration);
        }
        scene = GraphicsHostReadiness.Initialize(() => new Ff9Scene(GraphicsDevice, audioOutput, resources, mediaToolsDirectory, preferences, options.AudioEnabled));
        session.SaveRequested += QuickSave;
        Window.TextInput += (_, input) =>
        {
            if (automatic == null && !paused && physicalInput.CanRead && keyboard.AllowsNameText(input.Key))
            {
                scene.EnterNameCharacter(session, input.Character);
            }
        };
        if (!options.AudioEnabled)
        {
            return;
        }
        audioOutput.Music.Gain = preferences.MusicVolume / 100d;
        audioOutput.Effects.Gain = preferences.SoundVolume / 100d;
        audioOutput.Movie.Gain = preferences.SoundVolume / 100d;
        fieldAudio = new Ff9FieldAudio(audioOutput, resources, mediaToolsDirectory, error => scene.Notice($"Sound unavailable. {error.Message}"));
        fieldAudio.RestoreMusic(session.Progress.Music);
        session.Sound += fieldAudio.Dispatch;
    }

    protected override void OnDeactivated(object sender, EventArgs args)
    {
        physicalInput.LoseFocus();
        feedback?.Stop();
        controls.Clear();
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
        if (shortcut == WindowShortcut.ToggleMode)
        {
            preferences = preferences with { BorderlessWindow = !preferences.BorderlessWindow };
        }

        GamePadState pad = physicalInput.ReadController();
        keyboard.ControllerGeneration = controller!.Generation;
        keyboard.ControllerPresentation = controller.Presentation;
        keyboard.TextEntryEnabled = scene.IsTypingName;
        keyboard.NamingNavigationEnabled = session.State.Naming.HasValue && automatic == null;
        InputFrame input = keyboard.Read(physicalInput.ReadKeyboard(), pad, physicalInput.CanRead, mouse: physicalInput.ReadMouse());
        bool movie = !scene.ShowingResult && session.State.Movie is { Playing: true, Ended: false };
        if (movie && (input.Confirm || input.Cancel || keyboard.PauseRequested))
        {
            session.SkipMovie();
            scene.CloseMovie();
            keyboard.SuppressHeldUiInput();
            controls.Clear();
        }
        else if (keyboard.PauseRequested)
        {
            paused = !paused;
            controls.Clear();
        }

        if (keyboard.SpeedToggleRequested)
        {
            clock.ToggleSpeed();
            scene.Notice($"Game speed ×{clock.SpeedMultiplier}");
        }
        if (input.Save)
        {
            QuickSave();
        }

        bool suspended = paused || !captureRun && !IsActive && preferences.PauseOnFocusLoss;
        bool gameOver = session.GameOver && !scene.ShowingResult;
        scene.UpdateAudio(session, fieldAudio, gameTime.ElapsedGameTime, suspended || gameOver);
        if (!scene.ShowingResult && !gameOver)
        {
            scene.UpdateMovie(session, suspended);
        }
        if (gameOver)
        {
            if (!suspended && scene.AdvanceGameOver(gameTime.ElapsedGameTime, input.Confirm))
            {
                Exit();
            }
        }
        else if (session.GameCompleted)
        {
            if (!suspended && input.Confirm)
            {
                Exit();
            }
        }
        else if (!suspended && automatic == null && scene.UpdateNaming(session, input, keyboard, pad.IsConnected))
        {
            controls.Clear();
            tickUnits = 0;
        }
        else if (!suspended)
        {
            if (!movie && automatic == null)
            {
                controls.Sample(input, keyboard.HeldControlButtons);
            }
            Advance(gameTime.ElapsedGameTime, pad.IsConnected);
        }

        if (feedback != null)
        {
            ControllerVibration request = default;
            if (IsActive && !suspended && !gameOver && !scene.ShowingResult && !session.State.MenuOpen)
            {
                request = session.Battle?.Vibration ?? session.State.Vibration?.Output ?? default;
            }
            feedback.Update(request.Left, request.Right, keyboard.Profile.Controller);
        }

        int limit = session.Battle != null || scene.ShowingResult ? preferences.BattleFps : preferences.FieldFps;
        ApplyPresentationSettings(preferences, limit, scene.Invalidate);
        base.Update(gameTime);
    }

    private void Advance(TimeSpan elapsed, bool controllerConnected)
    {
        if (!scene.ShowingResult && session.State.Movie is { Playing: true, Ended: false } movie)
        {
            // The decoder's clock starts on its first frame and also resumes at a restored seek.
            tickUnits = 0;
            int due = scene.MovieTicks;
            while (movie.Ticks < due && !movie.Ended && movie.Playing && ReferenceEquals(session.State.Movie, movie))
            {
                session.Tick();
            }
            return;
        }

        TimeSpan delta = clock.Advance(elapsed, SceneKind.Field, battle: scene.ShowingResult || session.Battle != null);
        tickUnits += delta.Ticks * Ff9Session.FieldTicksPerSecond;
        while (tickUnits >= TimeSpan.TicksPerSecond)
        {
            tickUnits -= TimeSpan.TicksPerSecond;
            if (scene.ShowingResult)
            {
                scene.AdvanceResult(controls.Take(), automatic != null);
                if (!scene.ShowingResult)
                {
                    keyboard.SuppressHeldUiInput();
                    controls.Clear();
                    tickUnits = 0;
                }
                continue;
            }
            if (session.Battle is { Frame: 0 } battle && scene.AdvanceBattleOpening(battle))
            {
                controls.Clear();
                continue;
            }
            FieldInput input = automatic?.NextInput() ?? controls.Take();
            Ff9Battle? previous = session.Battle;
            session.Tick(input);
            if (session.Finished && previous == null)
            {
                controls.Clear();
                keyboard.SuppressHeldUiInput();
                tickUnits = 0;
                break;
            }
            if (previous == null && session.Battle != null)
            {
                scene.BeginBattleEntry(session);
                controls.Clear();
                continue;
            }
            if (automatic == null && session.State.Naming.HasValue)
            {
                controls.Clear();
                keyboard.SuppressHeldNameInput();
                scene.UpdateNaming(session, default, keyboard, controllerConnected);
                tickUnits = 0;
                break;
            }
            if (previous is { Finished: true })
            {
                scene.ShowResult(previous, session.Progress);
                controls.Clear();
                continue;
            }
            if (session.State.Movie is { Playing: true, Ended: false })
            {
                controls.Clear();
                tickUnits = 0;
                break;
            }
        }
    }

    private void QuickSave()
    {
        if (session.GameOver)
        {
            return;
        }

        try
        {
            session.Save(savePath);
            scene.Notice($"Saved  ·  {Path.GetFileName(savePath)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            scene.Notice($"Save failed. {ex.Message}");
        }
    }

    protected override void Draw(GameTime gameTime)
    {
        scene.Draw(session, keyboard, BackBufferBounds, paused, automatic != null, gameTime.ElapsedGameTime);
        if (!captured && options.CaptureFramePath is string path && gameTime.TotalGameTime.TotalSeconds >= options.CaptureAfterSeconds)
        {
            WriteBackBufferPng(path);
            captured = true;
            Console.WriteLine($"FFIX frame={frames} tick={session.Progress.Ticks} map={session.State.Map} battle={session.Battle?.Resources.Id} capture={path}");
        }
        frames++;
        if (frames >= options.ExitAfterFrames || gameTime.TotalGameTime.TotalSeconds >= options.ExitAfterSeconds)
        {
            Exit();
        }
        base.Draw(gameTime);
    }

    protected override void UnloadContent()
    {
        session.SaveRequested -= QuickSave;
        if (fieldAudio != null)
        {
            session.Sound -= fieldAudio.Dispatch;
            fieldAudio.Dispose();
            fieldAudio = null;
        }
        feedback?.Stop();
        controller?.Dispose();
        scene?.Dispose();
        base.UnloadContent();
    }
}
