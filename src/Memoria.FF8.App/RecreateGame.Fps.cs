using System.Diagnostics;
using System.Reflection;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly DiagnosticHostPhaseTiming diagnosticHostPhaseTiming = new(Environment.GetEnvironmentVariable("MEMORIA_DIAGNOSTIC_PACING") == "1", Environment.GetEnvironmentVariable("MEMORIA_DIAGNOSTIC_NATIVE_CPU_CYCLES") == "1");
    private readonly PerformanceTrace performanceTrace = new();
    private readonly FpsOverlayLayout fpsOverlayLayout = new();
    private readonly FrameCostSummary? frameCosts = FrameCostSummary.FromEnvironment();
    private string? traceStartContext;
    private VisualFrameRate? visualFrameRate;
    private readonly long presentationClockStarted = Stopwatch.GetTimestamp();
    private TimeSpan nextFpsLabelUpdate;
    private string fpsLabel = "FPS: --";
    internal Action<long, long, PresentationPacerObservation, DiagnosticHostFramePhases?>? PresentedFrameObserver { get; set; }

    private void BeginMeasuredFrame()
    {
        if (!uiPreferences.ShowFps || diagnosticDriver is { Finished: false })
        {
            DisposeFrameRate();
            return;
        }
        visualFrameRate ??= GraphicsHostReadiness.Initialize(() => new VisualFrameRate(GraphicsDevice));
        visualFrameRate.BeginFrame();
    }

    protected override bool ObservePresentTiming => diagnosticHostPhaseTiming.Enabled || PresentedFrameObserver is not null;

    protected override void OnFramePresented(long presentBegin, long presentEnd)
    {
        if (recordedBattle is { } current)
        {
            current.LastActualPresent = presentEnd == 0 ? Stopwatch.GetTimestamp() : presentEnd;
            if (current.PresentedRecording && current.LastDrawn is { } replayed)
            {
                current.LastDisplayPhase = replayed.Phase;
            }
            else if (current.CanonicalDrawPhase is { } canonical)
            {
                current.LastDisplayPhase = canonical;
            }
            current.CanonicalDrawPhase = null;
        }
        if (recordedBattle is { PresentedRecording: true, LastDrawn: { } frame } recorded)
        {
            bool observe = ObservePresentTiming;
            var pacing = observe ? presentationPacer.TimingObservation : default;
            DiagnosticHostFramePhases? sampled = diagnosticHostPhaseTiming.Enabled ? CompleteHostPresentationPhases() : null;
            if (sampled is { } recordedPhases)
            {
                performanceTrace.Presented("Battle", recorded.SourceField, recorded.Encounter, presentBegin, presentEnd, pacing, recordedPhases, recorded.TraceContext);
                frameCosts?.Presented(presentEnd, recordedPhases, recorded.SourceScene, recorded.SourceField, null, recorded.Encounter, frame.Phase.Earlier);
            }
            PresentedFrameObserver?.Invoke(presentBegin, presentEnd, pacing, sampled);
            UpdateFpsAfterPresent();
            return;
        }
        playerLoadTransition.Presented();
        bool observePacing = ObservePresentTiming;
        DiagnosticHostFramePhases? phases = diagnosticHostPhaseTiming.Enabled ? CompleteHostPresentationPhases() : null;
        using DiagnosticHostPhaseTiming.Scope postPresentTiming = diagnosticHostPhaseTiming.Measure(DiagnosticHostPhase.PostPresent);
        long visualTimestamp = diagnosticTelemetry?.VisualChangesEnabled == true ? Stopwatch.GetTimestamp() : 0;
        PresentationPacerObservation pacer = observePacing ? presentationPacer.TimingObservation : default;
        if (frameCosts is not null && phases is { } costs)
        {
            SceneKind scene = session.State.Scene;
            frameCosts.Presented(presentEnd, costs, scene, scene == SceneKind.Field ? session.State.FieldId : null, InFf7 ? null : ActiveBattle);
        }
        if (performanceTrace.IsRecording && phases is { } framePhases)
        {
            BattleSession? battle = InFf7 ? null : ActiveBattle;
            string scene = PerformanceTraceScene();
            int? fieldId = scene == "Field" ? session.State.FieldId : null;
            performanceTrace.Presented(scene, fieldId, battle?.EncounterId, presentBegin, presentEnd, pacer, framePhases, BattleTraceContext.Capture(battle));
        }
        CollectAfterBattleEntryPresent();
        PresentedFrameObserver?.Invoke(presentBegin, presentEnd, pacer, phases);
        if (observePacing)
        {
            diagnosticTelemetry?.ObservePresentationPacing(presentBegin, presentEnd, pacer, phases);
        }
        if (visualTimestamp != 0)
        {
            diagnosticTelemetry!.ObserveBattleImagePresented(diagnosticPresentedFrames + 1, visualTimestamp);
            PublishDiagnosticBattleImage(Stopwatch.GetElapsedTime(presentationClockStarted, visualTimestamp));
        }
        TimeSpan now = Stopwatch.GetElapsedTime(presentationClockStarted);
        visualFrameRate?.Presented(now);
        AdvanceDiagnosticDriver(now);
        ObserveDiagnosticIdlePresent(presentBegin, presentEnd, pacer, phases);
        if (effectPreview is not null)
        {
            diagnosticPresentedFrames++;
            if ((effectPreviewDispatch is not null || effectPreviewSourceAdmission is not null) && !effectPreviewCompleted && !effectPreviewFailed)
            {
                effectComponentMeasurements?.Presented(Stopwatch.GetTimestamp(), presentBegin, presentEnd, pacer, phases);
                if (effectComponentMeasurements is not null && !IsActive)
                {
                    effectComponentInactivePresentedFrames++;
                }
            }
        }
        AdvanceEffectPreview();
        presentationPacer.ObserveTiming(observePacing);
        UpdateFpsLabel(now);
    }

    private void UpdateFpsAfterPresent()
    {
        TimeSpan now = Stopwatch.GetElapsedTime(presentationClockStarted);
        visualFrameRate?.Presented(now);
        presentationPacer.ObserveTiming(ObservePresentTiming);
        UpdateFpsLabel(now);
    }

    private void UpdateFpsLabel(TimeSpan now)
    {
        if (now >= nextFpsLabelUpdate)
        {
            double? fps = visualFrameRate?.PresentationsPerSecond;
            double? changes = visualFrameRate?.FramesPerSecond;
            string changesLabel = changes is double visual ? FormattableString.Invariant($"Changes/s: {visual:F1}") : "Changes/s: --";
            fpsLabel = fps is double value ? FormattableString.Invariant($"FPS: {value:F1} | {changesLabel}") : $"FPS: -- | {changesLabel}";
            nextFpsLabelUpdate = now + TimeSpan.FromSeconds(0.25);
        }
    }

    private string PerformanceTraceScene()
    {
        if (gameMenus?.IsOpen == true)
        {
            return InFf7 ? "FFVII Menu" : "Menu";
        }
        if (InFf7)
        {
            return ff7Scene?.Session switch
            {
                null => "FFVII Title",
                { Battle: not null } => "FFVII Battle",
                { World: not null } => "FFVII WorldMap",
                { Condor: not null } => "FFVII Fort Condor",
                { Submarine: not null } => "FFVII Submarine",
                { ChocoboRace: not null } => "FFVII Chocobo Race",
                _ => "FFVII Field"
            };
        }
        if (ActiveBattle is not null)
        {
            return "Battle";
        }
        if (world?.ActiveTripleTriad is not null)
        {
            return "Triple Triad";
        }
        return session.State.Scene.ToString();
    }

    private string PerformanceTraceContext()
    {
        var assembly = typeof(RecreateGame).Assembly;
        var presentation = GraphicsDevice.PresentationParameters;
        string? build = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString();
        string activeMods = string.Join(", ", resourceHost?.Mods.Catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).Select(package => FormattableString.Invariant($"{package.Id} ({package.Format}, priority {package.Priority})")) ?? []);
        var adapter = RenderAdapter;
        return $"""
            Build: {build}
            Runtime: .NET {Environment.Version} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture})
            Operating system: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}
            Logical processors available: {Environment.ProcessorCount}
            Server garbage collection: {System.Runtime.GCSettings.IsServerGC}
            Game edition: {resourceHost?.Resources.Source.Edition}
            Resource language: {resourceHost?.Resources.ResourceLanguage}
            Active mods: {activeMods}
            Graphics backend: {GraphicsHostReadiness.Backend}
            Graphics adapter: {adapter.Device} ({adapter.VendorId:X4}:{adapter.DeviceId:X4})
            Graphics profile: {GraphicsDevice.GraphicsProfile}
            FFVIII scene renderer: {(options.SoftwareRenderer ? "software" : "GPU")}
            Show FPS: {uiPreferences.ShowFps}
            Viewport: {GraphicsDevice.Viewport.Width} x {GraphicsDevice.Viewport.Height}
            Back buffer: {presentation.BackBufferWidth} x {presentation.BackBufferHeight}, format: {presentation.BackBufferFormat}, MSAA samples: {presentation.MultiSampleCount}
            Configured scene MSAA samples: {uiPreferences.Graphics.MsaaSamples}
            VSync: {uiPreferences.VSync}, present interval: {presentation.PresentationInterval}
            Configured frame limits (FPS): field {uiPreferences.FieldFps}, world {uiPreferences.WorldFps}, battle {uiPreferences.BattleFps}, menu {uiPreferences.MenuFps}
            """;
    }

    private void StartPerformanceTraceDiagnostics()
    {
        traceStartContext = PerformanceTraceContext();
    }

    private string FinishPerformanceTraceDiagnostics()
    {
        string endContext = PerformanceTraceContext();
        string context = traceStartContext is { } start && start != endContext
            ? $"Recording start:\n{start}\n\nRecording end:\n{endContext}"
            : endContext;
        traceStartContext = null;
        return context;
    }

    private void DrawFps(Rectangle bounds)
    {
        if (visualFrameRate is not null)
        {
            batch.End();
            visualFrameRate.CompleteFrame();
            batch.Begin(samplerState: SamplerState.LinearClamp);
        }
        if (!uiPreferences.ShowFps)
        {
            return;
        }
        FpsLabelPlacement placement = fpsOverlayLayout.Resolve(fpsLabel, bounds, text);
        batch.Draw(pixel, placement.Background, Color.Black * 0.75f);
        text.Draw(batch, fpsLabel, placement.FontSize, placement.Position, Color.White);
    }

    private void DisposeFrameRate()
    {
        visualFrameRate?.Dispose();
        visualFrameRate = null;
        fpsLabel = "FPS: --";
        nextFpsLabelUpdate = TimeSpan.Zero;
    }
}
