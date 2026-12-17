using System.Diagnostics;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private RecordedBattlePresentation? recordedBattle;
    private PendingBattleNative? pendingBattleNative;
    private Task? retiringBattleRecorder;
    private BattleSession? measuredBattle;
    private TimeSpan measuredNativeCost;
    private double measuredSceneMilliseconds;
    private TimeSpan deferredBattleTime;
    private (BattleSession Battle, long Catalog)? unrecordableBattle;
    private BattleNativeWorkMeasurement recordedNativeMeasurement;

    private readonly record struct BattleNativeContinuation(BattleSession Active, TimeSpan Elapsed, InputFrame Input, TimeSpan PresentationElapsed,
        bool DuelOwned, bool SlotsOwned, bool MouseHeld, bool ScanOwnsInput, bool SkipInput, bool BoostInput, bool GunbladeInput);

    private readonly record struct BattleNativeWorkMeasurement(long Elapsed, long AllocatedBytes, DiagnosticNativeFramePhases Phases, DiagnosticNativeFramePhases Allocations, DiagnosticNativeCpuCycles? CpuCycles);

    private readonly record struct CanonicalBattleSample(BattleSceneEndpoint Previous, BattleSceneEndpoint Current, float Phase);

    private sealed record PendingBattleNative(Task<BattleNativeWorkMeasurement> Work, BattleNativeContinuation Continuation, KeyboardState Keys, GamePadState Pad, MouseState Mouse);

    private bool TryAdvanceRecordedBattle(BattleNativeContinuation continuation)
    {
        BattleSession active = continuation.Active;
        if (!active.NativeEntryReady)
        {
            return false;
        }
        if (!CanRecordBattle(active))
        {
            SuspendRecordedBattle();
            return false;
        }
        if (recordedBattle is not { LastDrawn: not null } current || !active.WillAdvanceNativeGraphicsPresentation(continuation.Elapsed))
        {
            return false;
        }
        battleHud!.CaptureVitalsBeforeCallback(continuation.Elapsed, continuation.PresentationElapsed);
        KeyboardState keys = physicalInput.ReadKeyboard();
        GamePadState pad = physicalInput.ReadController();
        MouseState mouse = physicalInput.ReadMouse();
        TimeSpan elapsed = continuation.Elapsed;
        bool observe = diagnosticHostPhaseTiming.Enabled;
        bool cpuCycles = diagnosticHostPhaseTiming.RecordsNativeCpuCycles;
        Task<BattleNativeWorkMeasurement> work = Task.Run<BattleNativeWorkMeasurement>(() =>
        {
            using IDisposable area = BattleSceneVisibleArea.Begin(current.VisibleArea);
            if (!observe)
            {
                active.AdvanceNativeGraphicsPresentation(elapsed);
                return default;
            }

            var timing = new DiagnosticHostPhaseTiming(true, cpuCycles) { CaptureEnabled = true };
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            using (NativeBattlePhaseTiming.Observe(timing))
            {
                active.AdvanceNativeGraphicsPresentation(elapsed);
            }
            long duration = Stopwatch.GetTimestamp() - started;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            DiagnosticHostFramePhases measured = timing.CompleteInterval();
            return new(duration, allocated, measured.Native, measured.NativeAllocations, measured.NativeCpuCycles);
        });
        pendingBattleNative = new(work, continuation, keys, pad, mouse);
        battlePresentationUpdated = true;
        return true;
    }

    private bool DeferUpdateForBattleNativeWork(ref GameTime gameTime)
    {
        if (pendingBattleNative is { } pending)
        {
            physicalInput.BeginFrame();
            bool canWait = !focusPaused && IsActive && recordedBattle is { } scene && scene.Bounds == GraphicsDevice.Viewport.Bounds &&
                pending.Keys == physicalInput.ReadKeyboard() && pending.Pad == physicalInput.ReadController() && pending.Mouse == physicalInput.ReadMouse();
            if (canWait && !pending.Work.IsCompleted)
            {
                return DeferBattleUpdate(gameTime.ElapsedGameTime);
            }
            CompletePendingBattleNative();
            if (canWait && recordedBattle is { Suspended: false, LastDrawn: not null } current &&
                Stopwatch.GetTimestamp() - current.LastActualPresent >= current.PresentationRetryInterval)
            {
                return DeferBattleUpdate(gameTime.ElapsedGameTime);
            }
        }
        if (deferredBattleTime > TimeSpan.Zero)
        {
            TimeSpan elapsed = gameTime.ElapsedGameTime + deferredBattleTime;
            gameTime = new(gameTime.TotalGameTime, elapsed > PresentationTiming.MaximumElapsed ? PresentationTiming.MaximumElapsed : elapsed, gameTime.IsRunningSlowly);
            deferredBattleTime = TimeSpan.Zero;
        }
        return false;
    }

    private bool DeferBattleUpdate(TimeSpan elapsed)
    {
        deferredBattleTime += elapsed;
        BeginPresentationUpdate();
        return true;
    }

    private void CompletePendingBattleNative(bool publish = true)
    {
        if (pendingBattleNative is not { } pending)
        {
            return;
        }
        pendingBattleNative = null;
        try
        {
            BattleNativeWorkMeasurement measured = pending.Work.GetAwaiter().GetResult();
            if (measured.Elapsed != 0)
            {
                DiagnosticNativeCpuCycles? cycles = recordedNativeMeasurement.CpuCycles;
                if (measured.CpuCycles is { } nextCycles)
                {
                    cycles = cycles is null ? nextCycles : new(false, cycles.InvalidObservations + nextCycles.InvalidObservations + 1, null, null, null);
                }
                recordedNativeMeasurement = new(recordedNativeMeasurement.Elapsed + measured.Elapsed, recordedNativeMeasurement.AllocatedBytes + measured.AllocatedBytes,
                    recordedNativeMeasurement.Phases.Add(measured.Phases), recordedNativeMeasurement.Allocations.Add(measured.Allocations), cycles);
            }
            CompleteBattleUpdate(pending.Continuation);
            if (publish)
            {
                PublishRecordedBattle(pending.Continuation.Active);
            }
        }
        catch (Exception exception) when (IsBattleUpdateFailure(exception))
        {
            RetireRecordedBattle();
            ReportBattleUpdateFailure(exception);
        }
    }

    private DiagnosticHostFramePhases CompleteHostPresentationPhases()
    {
        DiagnosticHostFramePhases phases = diagnosticHostPhaseTiming.CompleteInterval();
        BattleNativeWorkMeasurement measurement = recordedNativeMeasurement;
        recordedNativeMeasurement = default;
        return phases with
        {
            BattleNativeWorker = measurement.Elapsed,
            BattleNativeWorkerAllocatedBytes = measurement.AllocatedBytes,
            Native = phases.Native.Add(measurement.Phases),
            NativeAllocations = phases.NativeAllocations.Add(measurement.Allocations),
            NativeCpuCycles = measurement.CpuCycles ?? phases.NativeCpuCycles
        };
    }

    private bool CanRecordBattle(BattleSession active)
    {
        NativeBattlePreparedPresentation? prepared = active.PreparedPresentation;
        if (GraphicsHostReadiness.Backend != "Direct3D12" || options.ControlStep || options.ControlDirectory is not null || effectPreview is not null || debugBattle is not null ||
            resourceHost is null || world?.Battle != active || battleHud is null || battleGpu is null || uiCanvas is null || battleScene is null ||
            !CanAdvanceBattleRenderPhase || !IsActive || userPaused || gameMenus?.IsOpen == true || worldTransfer is not null || startup.Active || saveMenu.IsOpen ||
            lightingEditor is not null || sceneInspector is not null || modelBrowser is not null || textureBrowser is not null ||
            TraceModalOpen || diagnosticDriver is not null || diagnosticIdleBattle is not null || autoPlay?.Running == true ||
            gameplayClock.EffectiveSpeed(session.State.Scene, battle: true, battleMultiplier: RenderedAutoPlayBattleSpeed) != 1 ||
            active.Outcome != BattleOutcome.Active || BattleModalBlocksGameplay ||
            active.GuardianAnimationSkipPending ||
            active.NativeRenzokukenGauge is not null || battleHud.NativeShotState is not null || battleHud.NativeDuelState is not null ||
            battleHud.ShowingDrawList || battleHud.ShowingMagicList || battleHud.ShowingGuardianFormList ||
            prepared is not { CanInterpolateMotion: true, GuardianAnimationSkipPending: false })
        {
            return false;
        }
        int displayRate = appliedFrameLimit ?? uiPreferences.BattleFps;
        return displayRate > BattlePresentationTiming.CallbacksPerSecond &&
            (active.NativeEntryReady || CanWarmUpOpeningRecording(active.EntryStageId, prepared.StageResourceId,
                battleEntryTransition is not null, ReferenceEquals(active, presentedBattle) && ReferenceEquals(active, texturePresentedBattle),
                battlePreload is not null || battleGpu.HasBattleStageTexturePreload));
    }

    internal static bool CanWarmUpOpeningRecording(int? expectedStage, int? publishedStage, bool wipeActive, bool ownsBattleTarget, bool preloadingTextures)
    {
        return !wipeActive && ownsBattleTarget && !preloadingTextures && expectedStage is not null && expectedStage == publishedStage;
    }

    internal static bool CanContinueOpeningRecording(bool hasPreparedFrame, TimeSpan elapsed) =>
        !hasPreparedFrame && elapsed < BattlePresentationTiming.ElapsedForCallbacks(2);

    private void ObserveSynchronousBattleNative(BattleSession active, long started)
    {
        TimeSpan cost = Stopwatch.GetElapsedTime(started);
        if (!ReferenceEquals(measuredBattle, active))
        {
            measuredBattle = active;
            measuredNativeCost = cost;
            measuredSceneMilliseconds = 0;
        }
        else
        {
            measuredNativeCost = TimeSpan.FromTicks((measuredNativeCost.Ticks * 3 + cost.Ticks) / 4);
        }
    }

    private void PublishRecordedBattle(BattleSession active)
    {
        if (!CanRecordBattle(active))
        {
            SuspendRecordedBattle();
            return;
        }
        GameResourceHost host = resourceHost!;
        Rectangle bounds = GraphicsDevice.Viewport.Bounds;
        int fps = appliedFrameLimit ?? uiPreferences.BattleFps;
        long catalog = host.Resources.CatalogGeneration;
        if (recordedBattle is { } existing)
        {
            if (existing.Recorder.Unavailable is { } failure)
            {
                Console.WriteLine($"Recorded battle presentation yielded to the device: {failure}");
                unrecordableBattle = (active, catalog);
            }
            else if (existing.LastPresent != 0 && Stopwatch.GetElapsedTime(existing.LastPresent) > BattlePresentationTiming.ElapsedForCallbacks(3))
            {
                existing.Suspend();
            }
            if (existing.Bounds != bounds || existing.FramesPerSecond != fps || existing.CatalogGeneration != catalog ||
                existing.TextureFiltering != uiPreferences.Graphics.TextureFiltering || unrecordableBattle == (active, catalog) || existing.Recorder.Closed.IsFaulted)
            {
                RetireRecordedBattle();
            }
        }
        if (unrecordableBattle is { } unsupported && ReferenceEquals(unsupported.Battle, active) && unsupported.Catalog == catalog)
        {
            return;
        }
        if (recordedBattle is null)
        {
            if (retiringBattleRecorder is { } retiring)
            {
                if (!retiring.IsCompleted)
                {
                    return;
                }
                retiringBattleRecorder = null;
                retiring.GetAwaiter().GetResult();
            }
            double frameMs = 1000d / fps;
            if (!ReferenceEquals(measuredBattle, active) || measuredNativeCost.TotalMilliseconds + measuredSceneMilliseconds < frameMs)
            {
                return;
            }
            PixelBounds size = ViewportLayout.WorldRenderTarget(bounds.Width, bounds.Height, options.WorldRenderLimit, false);
            bool filtering = uiPreferences.Graphics.TextureFiltering;
            var openResources = host.CaptureBattleRecordingResources(filtering, battleScene!.SmoothCompatibleMotion);
            recordedBattle = new(active, openResources, bounds, size, fps, host.Resources.CatalogGeneration, filtering,
                active.EntryStageId, session.State.Scene, session.State.FieldId, battleGpu!.SupportsNativePointAlternatePalette);
        }
        RecordedBattlePresentation current = recordedBattle;
        current.TraceContext = BattleTraceContext.Capture(active);
        current.DisplayAdmitted = active.NativeEntryReady;
        if (!current.DisplayAdmitted && !current.AllowOpeningWarmup())
        {
            current.Suspend();
            return;
        }
        if (current.Recorder.Blocked is { } blocked)
        {
            current.HandBackThroughCallback = blocked.Callback;
            current.Suspend();
        }
        if (current.HandBackThroughCallback is long lastBlocked && active.PreparedPresentation?.Callback <= lastBlocked)
        {
            return;
        }
        current.HandBackThroughCallback = null;
        current.Resume();
        SceneLightingState? lighting = world!.ReadSceneLighting();
        string gradePlace = active.EntryStageId is int stage ? FormattableString.Invariant($"battle/a0stg{stage:000}") : "battle";
        var grade = host.SceneColorGrades.Resolve(gradePlace, lighting) with { LinearTint = lighting?.Look is null ? null : lighting.Tint };
        var style = new BattleScenePresentation.FrameStyle(grade, SceneDirectionalLighting.Resolve(lighting), lighting?.Look?.FighterSun ?? 0);
        BattleScenePresentation.FrameSource source = battleScene!.CaptureRecordingFrame(active, current.Generation, style);
        battleScene.PrimeFrame(source with { Generation = active });
        current.Publish(source);
        if (current.Recorder.NeedsSourceAlignment)
        {
            current.AlignSourceClock();
        }
        if (!current.DisplayAdmitted)
        {
            return;
        }
        current.Timer = active.NativeExamTimer is { DisplayEnabled: true } timer ? timer : null;

        var hud = battleHud!;
        Func<string, UiRect?>? previousBounds = hud.TargetModelBounds;
        hud.TargetModelBounds = current.CaptureTargetBounds;
        try
        {
            hud.UpdateVitalsPresentationPhase(presentationTiming.PendingPresentationElapsed);
            var view = hud.BuildView();
            view.Resize(bounds.Width, bounds.Height);
            if (!current.Hud.Capture(view, uiTheme, uiCanvas!))
            {
                unrecordableBattle = (active, catalog);
                RetireRecordedBattle();
            }
            else
            {
                current.HudOwner = hud;
            }
        }
        finally
        {
            hud.TargetModelBounds = previousBounds;
        }
    }

    private bool? CanPresentRecordedBattle()
    {
        if (recordedBattle is not { Suspended: false, DisplayAdmitted: true } current || !ReferenceEquals(current.HudOwner, battleHud))
        {
            return pendingBattleNative is null ? null : false;
        }
        current.PresentedRecording = false;
        current.FallbackSample = null;
        long now = Stopwatch.GetTimestamp();
        long deadline = presentationPacer.ScheduledPresentationDeadline(now);
        current.ReadyToDraw = !focusPaused && current.Bounds == GraphicsDevice.Viewport.Bounds && current.Recorder.TryAcquire(deadline, current.LastDisplayPhase);
        if (current.ReadyToDraw)
        {
            return true;
        }
        if (pendingBattleNative is not null || current.LastDrawn is not null && now - current.LastActualPresent < current.PresentationRetryInterval)
        {
            return false;
        }
        if (current.Window is { } window &&
            current.Recorder.TrySample(deadline, window, out BattleSceneEndpoint? previous, out BattleSceneEndpoint? source, out float phase))
        {
            if (current.LastDisplayPhase is not { } visible || visible.Position.CompareTo((previous.Source.Callback, phase)) < 0)
            {
                current.FallbackSample = new(previous, source, phase);
                return null;
            }
            return false;
        }
        if (current.LastDrawn is null && current.Recorder.RejectedByDisplayFloor && now - current.LastActualPresent < current.PresentationRetryInterval)
        {
            return false;
        }
        return null;
    }

    private bool DrawRecordedBattle(GameTime gameTime)
    {
        if (recordedBattle is not { ReadyToDraw: true } current)
        {
            return false;
        }
        using DiagnosticHostPhaseTiming.Scope drawTiming = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.Draw);
        BattleSceneRecordedFrame frame;
        GpuTriangleRenderer gpu = battleGpu!;
        BattleRenderTraceTiming? renderTrace = performanceTrace.IsRecording ? performanceTrace.BattleRender : null;
        bool observeBatches = gpu.ObserveTriangleBatches;
        GpuTriangleBatchMetrics initialBatches = renderTrace is not null ? gpu.TriangleBatchMetrics : default;
        if (renderTrace is not null)
        {
            gpu.BattleTrace = renderTrace;
            gpu.ObserveTriangleBatches = true;
        }
        try
        {
            using DiagnosticHostPhaseTiming.Scope renderTiming = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.BattleSceneRender);
            using BattleRenderTraceTiming.Scope replayTiming = renderTrace?.Measure(BattleRenderTracePhase.Replay) ?? default;
            frame = current.Recorder.Replay(gpu) ?? throw new InvalidOperationException("The selected battle recording expired before drawing.");
        }
        finally
        {
            if (renderTrace is not null)
            {
                gpu.BattleTrace = null;
                gpu.ObserveTriangleBatches = observeBatches;
                renderTrace.Frame.Batches = gpu.TriangleBatchMetrics.Since(initialBatches);
            }
        }
        if (renderTrace is not null)
        {
            ref BattleRenderTraceFrame trace = ref renderTrace.Frame;
            trace.Path = BattleRenderTracePath.Recorded;
            trace.StageId = current.Stage;
            trace.Width = battleGpu!.Target.Width;
            trace.Height = battleGpu.Target.Height;
            trace.Samples = battleGpu.Target.MultiSampleCount;
            trace.SampleRequest = battleGpu.TargetSampleRequest;
            trace.TextureCacheBytes = battleGpu.CachedTextureBytes;
            trace.TextureCacheBudget = battleGpu.TextureCacheBudget;
        }
        current.ReadyToDraw = false;
        current.PresentedRecording = true;
        current.LastDrawn = frame;
        current.LastPresent = Stopwatch.GetTimestamp();
        uiCanvas!.BeginFrame(gameTime.TotalGameTime);
        BeginMeasuredFrame();
        GraphicsDevice.Clear(Color.Black);
        text.BeginFrame();
        batch.Begin(samplerState: SamplerState.LinearClamp);
        batch.Draw(battleGpu!.Target, current.Bounds, Color.White);
        frame.DrawDamage(uiCanvas);
        current.Hud.Replay(uiCanvas, uiTheme, frame);
        if (current.Timer is { } timer)
        {
            DrawTimerUi(current.Bounds, timer);
        }
        DrawFps(current.Bounds);
        batch.End();
        base.Draw(gameTime);
        metrics.Draw();
        return true;
    }

    private void SuspendRecordedBattle()
    {
        if (recordedBattle is not { } current)
        {
            return;
        }
        if (!ReferenceEquals(world?.Battle, current.Battle) || resourceHost?.Resources.CatalogGeneration != current.CatalogGeneration ||
            current.Bounds != GraphicsDevice.Viewport.Bounds || current.FramesPerSecond != (appliedFrameLimit ?? uiPreferences.BattleFps) ||
            current.TextureFiltering != uiPreferences.Graphics.TextureFiltering)
        {
            RetireRecordedBattle();
            return;
        }
        current.Suspend();
        CompletePendingBattleNative(publish: false);
    }

    private void RetireRecordedBattle()
    {
        RecordedBattlePresentation? retired = recordedBattle;
        if (retired is null)
        {
            return;
        }
        recordedBattle = null;
        retiringBattleRecorder = retired.Recorder.CloseAsync();
        CompletePendingBattleNative(publish: false);
    }

    private void CloseRecordedBattle()
    {
        RetireRecordedBattle();
        retiringBattleRecorder?.GetAwaiter().GetResult();
        retiringBattleRecorder = null;
    }

    private sealed class RecordedBattlePresentation
    {
        private BattleSceneFrameWindow? window;
        private long updates;

        private static readonly long InterpolationBuffer = Stopwatch.Frequency / 25;

        internal RecordedBattlePresentation(BattleSession battle, Func<BattleSceneRecordingResources> openResources, Rectangle bounds, PixelBounds size, int fps, long catalogGeneration, bool textureFiltering, int? stage, SceneKind sourceScene, int sourceField, bool supportsAlternatePalette)
        {
            Battle = battle;
            Bounds = bounds;
            FramesPerSecond = fps;
            CatalogGeneration = catalogGeneration;
            TextureFiltering = textureFiltering;
            Encounter = battle.EncounterId;
            Stage = stage;
            SourceScene = sourceScene;
            SourceField = sourceField;
            Viewport = new(bounds.X, bounds.Y, bounds.Width, bounds.Height);
            PixelBounds projection = ViewportLayout.Fit(320, 240, size.Width, size.Height);
            VisibleArea = BattleSceneVisibleArea.FromViewport(size.Width, size.Height, projection.X, projection.Y, projection.Width, projection.Height);
            Recorder = new(() => Window, openResources, size.Width, size.Height, Viewport, fps, supportsAlternatePalette, InterpolationBuffer);
        }

        internal BattleSession Battle { get; }
        internal Rectangle Bounds { get; }
        internal object Generation { get; private set; } = new();
        internal bool Suspended { get; private set; }
        internal bool DisplayAdmitted { get; set; }
        internal BattleHudController? HudOwner { get; set; }
        private long openingWarmupStarted;
        internal UiRect Viewport { get; }
        internal BattleSceneVisibleArea VisibleArea { get; }
        internal int FramesPerSecond { get; }
        internal long CatalogGeneration { get; }
        internal bool TextureFiltering { get; }
        internal int? Encounter { get; }
        internal BattleTraceContext TraceContext { get; set; }
        internal int? Stage { get; }
        internal SceneKind SourceScene { get; }
        internal int SourceField { get; }
        internal BattleHudDrawBuffer Hud { get; } = new();
        internal BattleSceneFrameRecorder Recorder { get; }
        internal BattleSceneFrameWindow? Window => Volatile.Read(ref window);
        internal BattleSceneRecordedFrame? LastDrawn { get; set; }
        internal long LastPresent { get; set; }
        internal long LastActualPresent { get; set; }
        internal int SourceClockAlignments { get; private set; }
        internal long PresentationRetryInterval => (2 * Stopwatch.Frequency + FramesPerSecond - 1) / FramesPerSecond;
        internal CanonicalBattleSample? FallbackSample { get; set; }
        internal BattleSceneRecordedPhase? LastDisplayPhase { get; set; }
        internal BattleSceneRecordedPhase? CanonicalDrawPhase { get; set; }
        internal long? HandBackThroughCallback { get; set; }
        internal bool PresentedRecording { get; set; }
        internal NativeExamTimerState? Timer { get; set; }
        internal bool ReadyToDraw { get; set; }

        internal void Suspend()
        {
            if (Suspended)
            {
                return;
            }
            Suspended = true;
            LastDrawn = null;
            HudOwner = null;
            LastPresent = 0;
            FallbackSample = null;
            ReadyToDraw = false;
            PresentedRecording = false;
            Volatile.Write(ref window, null);
            Recorder.Suspend();
        }

        internal void Resume()
        {
            if (Suspended)
            {
                Generation = new();
                Suspended = false;
                Recorder.Resume();
            }
        }

        internal bool AllowOpeningWarmup()
        {
            long now = Stopwatch.GetTimestamp();
            if (openingWarmupStarted == 0)
            {
                openingWarmupStarted = now;
            }
            return CanContinueOpeningRecording(Recorder.HasPreparedFrame, Stopwatch.GetElapsedTime(openingWarmupStarted, now));
        }

        internal void AlignSourceClock()
        {
            if (Window is not { } retained ||
                !retained.TryGetInterval(retained.Current.Source.Callback, out BattleSceneEndpoint? earlier, out BattleSceneEndpoint? latest))
            {
                return;
            }
            Recorder.Suspend();
            Generation = new();
            long now = Stopwatch.GetTimestamp();
            BattleSceneEndpoint endpoint = latest with
            {
                Source = latest.Source with { Generation = Generation },
                NativeDue = now,
                StartingPhase = BattleFrameTimeline.ReadStartingPhase(latest.Source.Callback, LastDisplayPhase)
            };
            BattleSceneEndpoint previous = earlier with { Source = earlier.Source with { Generation = Generation } };
            Volatile.Write(ref window, new(null, previous, endpoint));
            SourceClockAlignments++;
            Recorder.Resume();
        }

        internal void Publish(BattleScenePresentation.FrameSource source)
        {
            BattleSceneFrameWindow? previous = Window;
            bool sameCallback = previous?.Current.Source.Callback == source.Callback;
            long started = sameCallback ? previous!.Current.NativeDue : Stopwatch.GetTimestamp();
            float? startingPhase = sameCallback ? previous!.Current.StartingPhase : BattleFrameTimeline.ReadStartingPhase(source.Callback, LastDisplayPhase);
            BattleSceneEndpoint endpoint = new(source, started, ++updates) { StartingPhase = startingPhase };
            Volatile.Write(ref window, new(sameCallback ? previous!.Oldest : previous?.Previous, sameCallback ? previous!.Previous : previous?.Current, endpoint));
        }

        internal UiRect? CaptureTargetBounds(string actor)
        {
            Hud.AddTargetAnchor(actor, Viewport, new BattleHudLayout(Viewport).Scale);
            return null;
        }

    }
}
