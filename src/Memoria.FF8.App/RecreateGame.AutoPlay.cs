using System.Diagnostics;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private AutoPlayController? autoPlay;
    private bool autoPlayAdvancedThisFrame;
    private bool autoPlayFailureHeld;
    private bool renderedAutoPlay;
    private string? autoPlayHostError;
    private TaskCompletionSource? autoPlayFieldFrame;
    private long autoPlayFieldFrameStarted;

    private ValueTask YieldAutoPlayFieldWork()
    {
        if (Stopwatch.GetElapsedTime(autoPlayFieldFrameStarted) < TimeSpan.FromMilliseconds(250))
        {
            return ValueTask.CompletedTask;
        }
        // The next host update releases this boundary without advancing the native clock.
        autoPlayFieldFrame = new();
        return new(autoPlayFieldFrame.Task);
    }

    private void CancelAutoPlayFieldFrame()
    {
        TaskCompletionSource? fieldFrame = autoPlayFieldFrame;
        autoPlayFieldFrame = null;
        fieldFrame?.TrySetCanceled();
    }

    private void StopAutoPlayForPlayerSession()
    {
        autoPlay?.Stop();
        CancelAutoPlayFieldFrame();
        WriteTerminalRenderedAutoPlayProfile();
        autoPlay?.Dispose();
        autoPlay = null;
        autoPlayAdvancedThisFrame = false;
        autoPlayFailureHeld = false;
        renderedAutoPlay = false;
        autoPlayHostError = null;
    }

    private void InitializeAutoPlayUi()
    {
        gameMenus!.ConnectAutoPlay(ReadAutoPlayMenuState, ApplyAutoPlayCommand);
    }

    private AutoPlayMenuState ReadAutoPlayMenuState()
    {
        return autoPlay is null ? new AutoPlayMenuState(false, false, LocalizeAuthored("debug.autoplay.ready", "Ready. Start a new game with fixed seed 1."), HasLiveGame: world is not null) : new AutoPlayMenuState(autoPlay.Running, autoPlay.Paused, autoPlay.Status, autoPlayHostError ?? autoPlay.Error, autoPlay.ReproductionPath, autoPlay.ResumeCommand, HasLiveGame: world is not null);
    }

    private void ApplyAutoPlayCommand(string command)
    {
        autoPlay ??= new AutoPlayController(session, () => world ??= CreateWorld(), RestorePlayerState, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(options.SavePath))!, "autoplay"), createColdProcess: () => GameWorld.CreateColdProcess(options.GameDirectory))
        {
            ForwardOnlyDialogue = options.AutoPlayForwardOnlyDialogue,
            LocalizeStatus = LocalizeAuthored
        };
        try
        {
            switch (command)
            {
                case "start":
                    EnterAchievementToolSession();
                    autoPlayHostError = null;
                    autoPlayFailureHeld = false;
                    userPaused = false;
                    autoPlay.Start();
                    ShowAutoPlayFailure();
                    break;
                case "pause":
                    autoPlay.Pause();
                    break;
                case "resume":
                    autoPlay.Resume();
                    gameMenus!.Close();
                    break;
                case "stop":
                    autoPlay.SaveAndStop();
                    if (autoPlay.WaitingToStopAfterBattle)
                    {
                        gameMenus!.Close();
                    }
                    autoPlayFailureHeld = false;
                    break;
                case "load-reproduction":
                    EnterAchievementToolSession();
                    autoPlayHostError = null;
                    autoPlayFailureHeld = false;
                    autoPlay.ReplayFailure();
                    break;
                default:
                    throw new ArgumentException($"Unknown automatic play command '{command}'.", nameof(command));
            }
        }
        catch (Exception exception)
        {
            autoPlayHostError = exception.Message;
            autoPlay.Stop();
            ShowAutoPlayFailure();
            Console.Error.WriteLine(exception);
        }
        SynchronizeUiMoviePause();
    }

    private bool UpdateAutoPlay(GameTime gameTime, InputFrame input)
    {
        if (autoPlay?.Running != true)
        {
            CancelAutoPlayFieldFrame();
        }
        if (autoPlay?.Running != true && !autoPlayFailureHeld)
        {
            return false;
        }
        if (battleDebug is not null)
        {
            if (autoPlay!.Running && !autoPlay.Paused)
            {
                autoPlay.Pause();
            }
            UpdateBattleDebugUi(input);
            return true;
        }
        if (textureBrowser is not null)
        {
            if (autoPlay!.Running && !autoPlay.Paused)
            {
                autoPlay.Pause();
            }
            UpdateTextureBrowserUi(input);
            return true;
        }
        if (modelBrowser is not null)
        {
            if (autoPlay!.Running && !autoPlay.Paused)
            {
                autoPlay.Pause();
            }
            UpdateModelBrowserUi(input, gameTime.ElapsedGameTime);
            return true;
        }
        if (sceneInspector is not null)
        {
            if (autoPlay!.Running && !autoPlay.Paused)
            {
                autoPlay.Pause();
            }
            UpdateSceneInspectorUi(input);
            return true;
        }
        if (keyboard.DebugRoomRequested || gameMenus?.IsOpen == true)
        {
            autoPlay?.ResetIdleDeadline();
            UpdateGameUi(gameTime.ElapsedGameTime, input, hostOnly: true);
            return true;
        }
        if (autoPlayFailureHeld || autoPlay!.Paused || (autoPlayAdvancedThisFrame && RenderedAutoPlayBattleSpeed is not > 1))
        {
            return true;
        }
        autoPlayAdvancedThisFrame = true;
        using (diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.AutoPlayAdvance))
        {
            autoPlayFieldFrameStarted = Stopwatch.GetTimestamp();
            if (autoPlayFieldFrame is { } fieldFrame)
            {
                autoPlayFieldFrame = null;
                fieldFrame.SetResult();
            }
            else
            {
                autoPlay.Advance(256, active => AdvanceAutoPlayBattlePresentation(active, gameTime.ElapsedGameTime), renderedAutoPlay ? (horizontal, vertical) => UpdateMovie(gameTime, new InputFrame(-horizontal, vertical, false, false, false, false), automatic: true) : null, renderedAutoPlay ? PrepareRenderedAutoPlayBattleEntry : null, renderedAutoPlay ? YieldAutoPlayFieldWork : null);
            }
        }
        if (autoPlayBattleEntryPreparation is not null)
        {
            return true;
        }
        if (renderedAutoPlay)
        {
            PreserveCompletedMovieFrame();
            if (!session.IsMoviePlaying && movie is not null)
            {
                movie.Dispose();
                movie = null;
                movieIndex = -1;
                world?.ReleaseMovieRenderer();
            }
        }
        fieldSeconds = 0;
        presentedDialogue = null;
        dialoguePages.Clear();
        gameMenus?.InvalidateLiveData();
        ShowAutoPlayFailure();
        fieldAudio?.Update();
        return true;
    }

    private int? RenderedAutoPlayBattleSpeed => renderedAutoPlay && ActiveBattle is not null && autoPlay is { Running: true, Paused: false } controller
        ? controller.StrategicBattleSpeedMultiplier
        : null;

    private void AdvanceAutoPlayBattlePresentation(BattleSession active, TimeSpan presentationElapsed)
    {
        TimeSpan elapsed = gameplayClock.Advance(presentationElapsed, session.State.Scene, events?.IsScriptedInterface == true, battle: true, battleMultiplier: RenderedAutoPlayBattleSpeed);
        using IDisposable visibleArea = BeginBattleUpdateVisibleArea();
        EnsureBattleHud(active);
        AdvanceMeasuredBattlePresentation(active, elapsed, presentationElapsed);
        battlePresentationUpdated = true;
        presentationTiming.ObservePresentationSource(active, active.PreparedPresentation, presentationElapsed.Ticks > 0 ? elapsed.Ticks / (double)presentationElapsed.Ticks : 1);
        world!.SynchronizeBattlePresentation();
        if (ReferenceEquals(active, world.Battle))
        {
            battleHud!.AdvancePresentation(elapsed, presentationElapsed);
        }
        else
        {
            SynchronizeBattleAudio(active);
        }
        SynchronizeBattleAudio();
    }

    private void ShowAutoPlayFailure()
    {
        WriteTerminalRenderedAutoPlayProfile();
        if (autoPlay is { Running: false } && (autoPlay.Error is not null || autoPlayHostError is not null))
        {
            autoPlayFailureHeld = true;
            fieldFaulted = true;
            fieldRenderFaulted = true;
            gameMenus!.Open("debug-autoplay", true);
        }
    }

    private void WriteTerminalRenderedAutoPlayProfile(bool disposing = false)
    {
        if (renderedAutoPlay && autoPlay is { } controller && (disposing || !controller.Running))
        {
            controller.WriteRenderedTerminalPerformanceProfile();
        }
    }

    private void ReportAutoPlayHostFailure(Exception exception)
    {
        if (autoPlay?.Running == true)
        {
            autoPlay.ReportHostFailure(exception);
            ShowAutoPlayFailure();
        }
    }

    private void DrawAutoPlayStatus(Rectangle bounds)
    {
        if (autoPlay?.Running == true && gameMenus?.IsOpen != true)
        {
            // The changing step counter should not displace resident menu and HUD labels.
            using var frameTextures = text.UseFrameTextures();
            DrawNoticeUi(bounds, "Auto · " + autoPlay.Status, false);
        }
    }
}
