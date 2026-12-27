using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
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
    private readonly Ff9GameStart start;
    private readonly WorldSwitchRequest<Ff9Session> deferredSwitch = new();
    private Ff9Session? session;
    private readonly string mediaToolsDirectory;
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
    private readonly FixedStepClock simulation = new();
    private bool paused;
    private readonly LaunchOptions options;
    private readonly bool captureRun;
    private bool captured;
    private int frames;
    private double titleSeconds;
    private CrossoverAppearance? appearance;
    private CrossoverFf9Host? guests;
    private CrossWorldMenu? crossWorld;
    private WorldTransferPresentation? transfer;
    protected override bool CanPresentFrame => transfer?.CanDraw ?? true;

    public Ff9Game(Ff9GameStart start, Ff9Session? session, string mediaToolsDirectory, bool autoPlay, LaunchOptions options)
    {
        this.options = options;
        captureRun = options.CaptureFramePath != null && (options.ExitAfterFrames.HasValue || options.ExitAfterSeconds.HasValue);
        this.start = start;
        this.session = session;
        this.mediaToolsDirectory = mediaToolsDirectory;
        automatic = autoPlay ? new Ff9AutoPlayController(session ?? throw new ArgumentNullException(nameof(session))) : null;
        GlobalSettingsPaths paths = new(isolatedDirectory: options.SettingsDirectory);
        preferences = UiPreferences.Load(paths.UiPreferencesPath);
        keyboard.Profile = ControlsProfile.Load(paths.ControlsPreferencesPath);
        keyboard.RecoveryNavigationEnabled = true;
        physicalInput = new HostPhysicalInput(!captureRun, () => IsActive, Keyboard.GetState, () => controller?.Read() ?? default, Mouse.GetState);
        clock.Configure(preferences.FastForwardMultiplier, preferences.BattleSpeedPercent);
        ConfigurePresentation(preferences, options, () => preferences, "Memoria - Final Fantasy IX", maximize: false, transfer: WorldProcessHandoff.Current?.Specification.Window, offscreen: captureRun);
    }

    protected override void LoadGameContent()
    {
        controller = new ControllerDevice();
        if (automatic == null && !captureRun && options.AcceptsPhysicalInput)
        {
            feedback = new ControllerFeedback(controller.SetVibration);
        }
        start.OpenCrossWorld += OpenCrossWorld;
        start.PrepareGuests = PrepareGuests;
        scene = CreateScene(start.Resources);
        if (session != null)
        {
            AttachSession(session);
        }
        if (WorldProcessHandoff.Current is { } incoming)
        {
            transfer = new WorldTransferPresentation(incoming, true, NoPlatform, NoPlatform, RevealTransferWindow, Exit, !windowMode!.SupportsHiddenPresentation);
        }
    }

    private static void NoPlatform()
    {
        // FFIX does not own an external platform session.
    }

    private void OpenCrossWorld()
    {
        if (session != null && (session.GameOver || session.Battle != null || scene.ShowingResult || session.State.Naming.HasValue))
        {
            scene.Notice("Finish the battle, rewards or naming before switching worlds.");
            return;
        }
        CombinedSessionSave current = guests?.Current ?? new() { ActiveGame = SessionGame.Ff9 };
        if (session != null)
        {
            current = current with { Ff9Payload = session.Capture() };
        }
        crossWorld = new CrossWorldMenu(GraphicsDevice, options, current, physicalInput.ReadMouse(), target =>
        {
            WorldProcessHandoff next = WorldProcessHandoff.Start(options with { MediaToolsDirectory = mediaToolsDirectory }, target, windowMode!.CaptureTransfer());
            transfer = new WorldTransferPresentation(next, false, NoPlatform, NoPlatform, RevealTransferWindow, Exit);
            CloseCrossWorld();
        }, CloseCrossWorld, session == null);
        controls.Clear();
        keyboard.SuppressHeldUiInput();
        feedback?.Stop();
    }

    private void CloseCrossWorld()
    {
        crossWorld?.Dispose();
        crossWorld = null;
        keyboard.SuppressHeldUiInput();
        ResetElapsedTime();
    }

    private bool UpdateCrossWorld(GameTime time, InputFrame input)
    {
        bool available = transfer == null && crossWorld == null && automatic == null;
        if (available && keyboard.DebugRoomRequested && session is { GameOver: false } current && (current.Battle != null || scene.ShowingResult || deferredSwitch.Pending))
        {
            bool pending = deferredSwitch.Toggle(current);
            string key = pending ? "crossworld.after-battle" : "crossworld.cancelled";
            scene.Notice(Resources.Localization.SystemTextCatalog.Translate(null, key, pending ? "Open after battle" : "Pending switch cancelled.", start.Resources.Language));
            return true;
        }
        bool ready = available && session is { GameOver: false, Battle: null } && !scene.ShowingResult && !session.State.Naming.HasValue;
        if (deferredSwitch.TakeWhenReady(session?.GameOver == true ? null : session, ready) || available && keyboard.DebugRoomRequested)
        {
            OpenCrossWorld();
            return true;
        }
        if (transfer == null && crossWorld == null)
        {
            return false;
        }
        if (session != null)
        {
            scene.UpdateAudio(session, fieldAudio, time.ElapsedGameTime, true);
            scene.UpdateMovie(session, true);
        }
        if (crossWorld != null)
        {
            crossWorld.Update(input, physicalInput.ReadMouse(), BackBufferBounds, keyboard.UiTabRequested);
            return true;
        }
        try
        {
            transfer!.Update(time.ElapsedGameTime);
            if (!transfer.Complete)
            {
                return true;
            }
        }
        catch (Exception failure) when (WorldProcessHandoff.Current == null && transfer is { Committed: false } && failure is IOException or InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            string message = "World transfer failed. " + failure.Message;
            if (session == null)
            {
                start.ShowNotice(message);
            }
            else
            {
                scene.Notice(message);
            }
        }
        transfer.Dispose();
        transfer = null;
        keyboard.SuppressHeldUiInput();
        ResetElapsedTime();
        return true;
    }

    private Ff9Scene CreateScene(Ff9Resources resources)
    {
        return GraphicsHostReadiness.Initialize(() => new Ff9Scene(GraphicsDevice, audioOutput, resources, mediaToolsDirectory, preferences, options.AudioEnabled));
    }

    private void PrepareGuests(Ff9Session candidate, CombinedSessionSave envelope)
    {
        CrossoverAppearance? prepared = CrossoverAppearance.Create(envelope, options);
        try
        {
            guests = CrossoverFf9Host.Attach(candidate, envelope, options, prepared);
            appearance = prepared;
        }
        catch
        {
            prepared?.Dispose();
            throw;
        }
    }

    private void AttachSession(Ff9Session session)
    {
        this.session = session;
        if (start.Envelope is { } envelope)
        {
            if (guests == null)
            {
                PrepareGuests(session, envelope);
            }
            scene.SetCrossoverAppearance(appearance);
            scene.GuestName = session.CharacterName;
        }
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
        fieldAudio = new Ff9FieldAudio(audioOutput, start.Resources, mediaToolsDirectory, error => scene.Notice($"Sound unavailable. {error.Message}"));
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
        keyboard.NamingNavigationEnabled = session?.State.Naming.HasValue == true && automatic == null;
        IBattleButtonSequence? sequence = session?.Battle?.ActiveSeries as IBattleButtonSequence;
        keyboard.NativeButtonsOwnInput = sequence != null;
        InputFrame input = keyboard.Read(physicalInput.ReadKeyboard(), pad, physicalInput.CanRead, mouse: physicalInput.ReadMouse());
        if (UpdateCrossWorld(gameTime, input))
        {
            ApplyPresentationSettings(preferences, preferences.MenuFps, scene.Invalidate);
            base.Update(gameTime);
            return;
        }
        if (session == null)
        {
            ApplyPresentationSettings(preferences, preferences.MenuFps, scene.Invalidate);
            if (captureRun || IsActive || !preferences.PauseOnFocusLoss)
            {
                titleSeconds += gameTime.ElapsedGameTime.TotalSeconds;
                Ff9Resources previous = start.Resources;
                if (start.UpdateTitle(input) is { } selected)
                {
                    if (previous != start.Resources)
                    {
                        scene.Dispose();
                        scene = CreateScene(start.Resources);
                    }
                    else
                    {
                        scene.CloseTitle();
                    }
                    AttachSession(selected);
                    keyboard.SuppressHeldUiInput();
                    ResetElapsedTime();
                }
            }
            base.Update(gameTime);
            return;
        }
        bool focusLost = !captureRun && !IsActive && preferences.PauseOnFocusLoss;
        bool endingInput = session.GameCompleted && !paused && !focusLost && scene.Blackjack.Update(input, keyboard.HeldControlButtons, keyboard.PauseRequested, gameTime.ElapsedGameTime);
        bool movie = !scene.ShowingResult && session.CanSkipMovie;
        if (movie && (input.Confirm || input.Cancel || keyboard.PauseRequested))
        {
            session.SkipMovie();
            scene.CloseMovie();
            keyboard.SuppressHeldUiInput();
            controls.Clear();
        }
        else if (!endingInput && keyboard.PauseRequested)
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

        bool suspended = paused || focusLost;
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
            if (!suspended && !endingInput && input.Confirm)
            {
                Exit();
            }
        }
        else if (!suspended && automatic == null && scene.UpdateNaming(session, input, keyboard, pad.IsConnected))
        {
            controls.Clear();
            simulation.Reset();
        }
        else if (!suspended)
        {
            if (sequence != null)
            {
                sequence.SampleButtons(keyboard);
                controls.Clear();
            }
            else if (!movie && automatic == null)
            {
                controls.Sample(input, keyboard.HeldControlButtons);
            }
            Advance(session, gameTime.ElapsedGameTime, pad.IsConnected);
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

    private void Advance(Ff9Session session, TimeSpan elapsed, bool controllerConnected)
    {
        if (!scene.ShowingResult && session.State.Movie is { Playing: true, Ended: false } movie)
        {
            // The decoder's clock starts on its first frame and also resumes at a restored seek.
            simulation.Reset();
            int due = scene.MovieTicks;
            while (movie.Ticks < due && !movie.Ended && movie.Playing && ReferenceEquals(session.State.Movie, movie))
            {
                session.Tick();
            }
            return;
        }

        TimeSpan delta = clock.Advance(elapsed, SceneKind.Field, battle: scene.ShowingResult || session.Battle != null);
        simulation.Accumulate(delta);
        while (simulation.TryStep(scene.TickRate(session)))
        {
            if (scene.ShowingResult)
            {
                scene.AdvanceResult(controls.Take(), automatic != null);
                if (!scene.ShowingResult)
                {
                    keyboard.SuppressHeldUiInput();
                    controls.Clear();
                    simulation.Reset();
                }
                continue;
            }
            if (scene.AdvanceBattleOpening(session))
            {
                controls.Clear();
                continue;
            }
            Ff9Battle? previous = session.Battle;
            FieldInput input = automatic?.NextInput() ?? controls.Take(previous == null && session.World == null ? session.State : null);
            session.Tick(input);
            if (session.Finished && previous == null)
            {
                controls.Clear();
                keyboard.SuppressHeldUiInput();
                simulation.Reset();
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
                simulation.Reset();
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
                simulation.Reset();
                break;
            }
        }
    }

    private void QuickSave()
    {
        if (session == null || session.GameOver)
        {
            return;
        }

        try
        {
            if (session.Battle?.HasGuests == true)
            {
                scene.Notice("Finish the guest battle before saving.");
                return;
            }
            CrossWorldSession.WriteFf9(start.SavePath, session, guests);
            scene.Notice($"Saved  ·  {Path.GetFileName(start.SavePath)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or NotSupportedException)
        {
            scene.Notice($"Save failed. {ex.Message}");
        }
    }

    protected override void Draw(GameTime gameTime)
    {
        if (session == null)
        {
            scene.DrawTitle(BackBufferBounds, titleSeconds, start);
        }
        else
        {
            scene.Draw(session, keyboard, BackBufferBounds, paused, automatic != null, gameTime.ElapsedGameTime);
        }
        crossWorld?.Draw(scene.Batch, BackBufferBounds, preferences.UiFontFamily);
        transfer?.Draw(scene.Batch, BackBufferBounds);
        if (!captured && options.CaptureFramePath is string path && gameTime.TotalGameTime.TotalSeconds >= options.CaptureAfterSeconds)
        {
            WriteBackBufferPng(path);
            captured = true;
            string state = session == null ? "title" : $"tick={session.Progress.Ticks} map={session.State.Map} battle={session.Battle?.Resources.Id}";
            Console.WriteLine($"FFIX frame={frames} {state} capture={path}");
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
        if (session != null)
        {
            session.SaveRequested -= QuickSave;
            if (fieldAudio != null)
            {
                session.Sound -= fieldAudio.Dispatch;
                fieldAudio.Dispose();
                fieldAudio = null;
            }
        }
        feedback?.Stop();
        controller?.Dispose();
        start.OpenCrossWorld -= OpenCrossWorld;
        start.PrepareGuests = null;
        crossWorld?.Dispose();
        transfer?.Dispose();
        scene?.Dispose();
        appearance?.Dispose();
        base.UnloadContent();
    }
}
