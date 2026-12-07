using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

/// <summary>The live host and GPU-independent diagnostic preview render the same installed scene and actor presentation.</summary>
internal sealed partial class BattleScenePresentation
{
    private readonly BattleAssets assets;
    private readonly Dictionary<string, BattleCombatantDefinition> definitions;
    private readonly Dictionary<string, BattleModel> models = [];
    private readonly Dictionary<string, int?> activeVisualModels = [];
    private readonly Dictionary<string, BattleModel?> weapons = [];
    private BattleCamera? renderedCamera;
    private BattleRenderer? renderer;
    private NativeBattlePreparedPrimitiveFrame? renderedPrimitiveFrame;
    private NativeBattlePrimitiveCapabilities? renderedPrimitiveCapabilities;
    internal NativeBattlePreparedPresentation? PresentedNativeFrame { get; private set; }
    internal long? PresentedNextNativeCallback { get; private set; }
    internal float PresentedInterpolationAlpha { get; private set; }
    private NativeBattlePcRenderTailReceipt? renderedPcRenderTail;
    private NativeBattlePcUiFrame? renderedPcUiFrame;
    private NativeBattleEffectTextureState? renderedTextures;
    private NativeBattlePcTextureWindowCache? renderedTextureWindows;
    private ImmutableArray<NativeBattleConcurrentEffectVisual> renderedConcurrentEffects;
    private byte[]? renderedPixels;
    private SceneColorGrade renderedColorGrade;
    public SceneColorGrade ColorGrade { get; set; }
    public bool TextureFiltering { get; set; }
    public SceneDirectionalLighting SceneSun { get; set; }
    public float FighterSunShare { get; set; }
    private SceneDirectionalLighting renderedSun;
    private float renderedFighterSunShare;
    private GpuTriangleRenderer? renderedGpu;
    private long renderedGpuVersion;
    private readonly Dictionary<(string Actor, BattleModel Model, NativeBattleModelTextureBinding Binding, bool Weapon), (object[] Materials, IReadOnlyList<NativeBattleTextureReplacement> Replacements)> replacementBindings = [];
    private IReadOnlyList<NativeBattleTextureReplacement>? renderedModelReplacements;
    private long renderedEffectTextureGeneration;
    private readonly BattlePilotPresentationTimeline pilotTimeline = new();
    internal bool SmoothCompatibleMotion { get; set; }
    internal string? LastPilotFallbackReason => renderer?.LastPilotFallbackReason;
    internal int LastPilotFallbackCount => renderer?.LastPilotFallbackCount ?? 0;
    internal bool PilotDiagnosticsEnabled { get; set; }
    internal NativeBattlePilotSubmission PilotSubmission => renderer?.PilotSubmission ?? default;
    internal NativeBattleTextureDecodingObservation? TextureDecoding => renderer?.TextureDecoding;
    internal void ClearNativeRawTextureCache() => renderer?.ClearNativeRawTextureCache();
    internal NativeBattleRawTextureContentSummary? InspectNativeRawTextureContent() => renderer?.InspectNativeRawTextureContent();

    public BattleScenePresentation(BattleAssets assets, BattleDefinition definition)
    {
        if (definition.StageId is null)
        {
            throw new NotSupportedException("A battle scene requires its installed stage identity.");
        }
        this.assets = assets;
        definitions = definition.Combatants.ToDictionary(actor => actor.Id);
        foreach (BattleCombatantDefinition actor in definition.Combatants.Where(actor => actor.InitialActive))
        {
            EnsureActorResources(actor.Id);
        }
    }

    private static BattleCamera ReadCamera(NativeBattleCameraPose pose, NativeBattleCameraProjection projection)
    {
        int focal = projection.FocalLength ?? throw new InvalidDataException("Battle camera requires its published focal length.");
        short centerX = projection.OffsetX ?? throw new InvalidDataException("Battle camera requires its published horizontal center.");
        short centerY = projection.OffsetY ?? throw new InvalidDataException("Battle camera requires its published vertical center.");
        return BattleCamera.FromNative(new(new(pose.Eye.X, pose.Eye.Y, pose.Eye.Z), new(pose.Target.X, pose.Target.Y, pose.Target.Z), focal), pose.Roll)
            with { VerticalCenter = centerY / 240f, HorizontalCenter = centerX / 320f };
    }

    internal BattleCamera Camera => renderedCamera ?? throw new InvalidOperationException("The original camera has not published its first pose.");

    private void EnsureActorResources(string actorId, int? visualModelId = null)
    {
        if (models.ContainsKey(actorId) && activeVisualModels.GetValueOrDefault(actorId) == visualModelId)
        {
            return;
        }
        models.Remove(actorId);
        weapons.Remove(actorId);
        activeVisualModels[actorId] = visualModelId;
        BattleCombatantDefinition actor = definitions[actorId];
        bool playerResource = actor.IsPlayer && visualModelId is null;
        BattleModel model = visualModelId is int formModel ? assets.LoadEnemy(formModel) : playerResource ? assets.LoadPlayerForWeapon(actor.ModelId, actor.Costume, actor.WeaponId) : assets.LoadEnemy(actor.ModelId);
        if (!actor.IsPlayer && actor.WeaponId is not null)
        {
            throw new NotSupportedException("Enemy weapon replacement requires its own battle model attachment contract.");
        }
        BattleModel? weapon = playerResource && actor.WeaponId is int weaponId ? assets.ResolveWeaponModel(actor.ModelId, weaponId, model) : null;
        models.Add(actor.Id, model);
        weapons.Add(actor.Id, weapon);
    }

    public byte[] Render(BattleSession session, int width, int height, ITriangleRenderer? triangleRenderer = null)
    {
        return RenderCore(session, width, height, triangleRenderer, null);
    }

    public byte[] Render(BattleSession session, int width, int height, ITriangleRenderer? triangleRenderer, float presentationPhase, BattleRenderTraceTiming? trace = null)
    {
        return RenderCore(session, width, height, triangleRenderer, presentationPhase, trace);
    }

    private byte[] RenderCore(BattleSession session, int width, int height, ITriangleRenderer? triangleRenderer, float? presentationPhase, BattleRenderTraceTiming? trace = null)
    {
        if (renderer?.Width != width || renderer.Height != height)
        {
            renderer?.ClearNativeRawTextureCache();
            renderer?.ClearNativePilotInterval();
            renderer = new BattleRenderer(width, height, ViewportLayout.Fit(320, 240, width, height)) { RetainPublishedSceneModelReplacements = true, ExternalTargetOwnsOutput = true };
            renderer.SetPreparedBattleRawTextures(preparedEntryStatusTextures);
            renderedPixels = null;
            renderedGpu = null;
        }
        renderer.TriangleRenderer = triangleRenderer;
        renderer.ColorGrade = ColorGrade;
        renderer.SceneSun = SceneSun;
        renderer.FighterSunShare = FighterSunShare;
        renderer.TextureTrace = trace?.Textures;
        using IDisposable visibleArea = BattleSceneVisibleArea.Begin(BattleSceneVisibleArea.FromViewport(width, height, renderer.ProjectionBounds.X, renderer.ProjectionBounds.Y, renderer.ProjectionBounds.Width, renderer.ProjectionBounds.Height));
        renderer.PilotDiagnosticsEnabled = PilotDiagnosticsEnabled;
        BattlePresentationProcess process = session.Presentation ?? throw new InvalidOperationException("Battle rendering requires its presentation process.");
        NativeBattlePreparedPresentation? prepared = session.PreparedPresentation;
        NativeBattlePreparedPresentation? pilotNext = null;
        float pilotAlpha = 0;
        bool pilotInterval = false;
        if (prepared is not null)
        {
            (prepared, pilotNext, pilotAlpha) = pilotTimeline.Select(prepared, SmoothCompatibleMotion && presentationPhase.HasValue, presentationPhase ?? 0, session);
            pilotInterval = pilotNext is not null;
            if (pilotNext is null)
            {
                renderer.ClearNativePilotInterval();
            }
            else if (!renderer.CanSampleNativePilotInterval(prepared, pilotNext))
            {
                if (pilotAlpha == 1)
                {
                    prepared = pilotNext;
                }
                pilotNext = null;
            }
        }
        else
        {
            renderer.ClearNativePilotInterval();
        }
        if (prepared is null && process.Graphics.Callback == 0)
        {
            PresentedNativeFrame = null;
            PresentedNextNativeCallback = null;
            PresentedInterpolationAlpha = 0;
            byte[] blank = RenderBlank();
            renderedGpu = triangleRenderer as GpuTriangleRenderer;
            renderedGpuVersion = renderedGpu?.PresentationVersion ?? 0;
            renderedPixels = triangleRenderer is null ? blank : null;
            return blank;
        }
        if (prepared is null)
        {
            throw new InvalidOperationException("Battle rendering requires a completed prepared presentation.");
        }
        PresentedNativeFrame = prepared;
        if (trace is not null)
        {
            trace.Frame.StageId = prepared.StageResourceId;
        }
        PresentedNextNativeCallback = pilotNext?.Callback;
        PresentedInterpolationAlpha = pilotNext is null ? 0 : pilotAlpha;
        renderer.ObservePilotSource(prepared, pilotNext, pilotAlpha, pilotInterval);
        if (prepared.GuardianAnimationSkipPending)
        {
            if (triangleRenderer is null && renderedPixels is not null)
            {
                RecordPath(BattleRenderTracePath.Reused);
                return renderedPixels;
            }
            if (triangleRenderer is GpuTriangleRenderer heldGpu && ReferenceEquals(renderedGpu, heldGpu) && heldGpu.IsCurrentPresentation(renderedGpuVersion))
            {
                RecordPath(BattleRenderTracePath.Reused);
                return [];
            }
            byte[] blank = RenderBlank();
            renderedGpu = triangleRenderer as GpuTriangleRenderer;
            renderedGpuVersion = renderedGpu?.PresentationVersion ?? 0;
            renderedPixels = triangleRenderer is null ? blank : null;
            return blank;
        }
        if (renderer.TextureFiltering != TextureFiltering)
        {
            renderer.TextureFiltering = TextureFiltering;
            renderedPixels = null;
            renderedGpu = null;
        }
        BattleCamera? selectedCamera = null;
        if ((pilotInterval ? prepared.PilotCamera : prepared.Camera) is { FocalLength: > 0 } nativeCamera)
        {
            if (pilotNext?.PilotCamera is { } nextCamera)
            {
                nativeCamera = NativeBattlePilotVisualGeometry.SampleCamera(nativeCamera, nextCamera, pilotAlpha);
            }
            NativeBattleCameraProjection? projection = pilotInterval && pilotNext is null && prepared.PilotProjection is { FocalLength: not null, OffsetX: not null, OffsetY: not null } endpointProjection ? endpointProjection : process.Camera.Projection;
            selectedCamera = ReadCamera(nativeCamera, projection ?? throw new InvalidOperationException("Battle rendering requires its published camera projection."));
        }
        NativeBattlePreparedPrimitiveFrame frame = prepared.Primitives;
        NativeBattlePrimitiveCapabilities? primitiveCapabilities = prepared.PrimitiveCapabilities;
        NativeBattleEffectTextureState? textures = prepared.Textures;
        NativeBattlePcUiFrame? uiFrame = prepared.UiFrame;
        NativeBattlePcTextureWindowCache? windows = prepared.TextureWindows;
        INativeBattleEffectTextureSource effectTextures = CurrentEffectTextureSource();
        IReadOnlyList<NativeBattleTextureReplacement> replacements;
        using (trace?.Measure(BattleRenderTracePhase.Resources) ?? default)
        {
            replacements = NativeModelReplacements(prepared);
        }
        bool unchanged = renderedColorGrade == ColorGrade && renderedSun == SceneSun && renderedFighterSunShare == FighterSunShare && pilotNext is null && ReferenceEquals(renderedPrimitiveFrame, frame) && renderedPrimitiveCapabilities == primitiveCapabilities && ReferenceEquals(renderedPcRenderTail, frame.LastPcRenderTail) && ReferenceEquals(renderedPcUiFrame, uiFrame) && ReferenceEquals(renderedTextures, textures) && ReferenceEquals(renderedTextureWindows, windows) && renderedConcurrentEffects == prepared.ConcurrentEffects && renderedCamera == selectedCamera && (ReferenceEquals(renderedModelReplacements, replacements) || renderedModelReplacements is not null && renderedModelReplacements.SequenceEqual(replacements)) && renderedEffectTextureGeneration == effectTextures.Generation;
        if (triangleRenderer is null && renderedPixels is not null && unchanged)
        {
            RecordPath(BattleRenderTracePath.Reused);
            return renderedPixels;
        }
        if (triangleRenderer is GpuTriangleRenderer gpu && ReferenceEquals(renderedGpu, gpu) && gpu.IsCurrentPresentation(renderedGpuVersion) && unchanged)
        {
            RecordPath(BattleRenderTracePath.Reused);
            return [];
        }
        if (triangleRenderer is not null)
        {
            renderedPixels = null;
            byte[] result = RenderNative();
            renderedColorGrade = ColorGrade;
            renderedSun = SceneSun;
            renderedFighterSunShare = FighterSunShare;
            renderedPrimitiveFrame = frame;
            renderedPrimitiveCapabilities = primitiveCapabilities;
            renderedPcRenderTail = frame.LastPcRenderTail;
            renderedPcUiFrame = uiFrame;
            renderedTextures = textures;
            renderedTextureWindows = windows;
            renderedConcurrentEffects = prepared.ConcurrentEffects;
            renderedModelReplacements = replacements;
            renderedEffectTextureGeneration = effectTextures.Generation;
            renderedCamera = selectedCamera;
            renderedGpu = triangleRenderer as GpuTriangleRenderer;
            renderedGpuVersion = renderedGpu?.PresentationVersion ?? 0;
            return result;
        }
        renderedGpu = null;
        renderedPixels = RenderNative();
        renderedColorGrade = ColorGrade;
        renderedSun = SceneSun;
        renderedFighterSunShare = FighterSunShare;
        renderedPrimitiveFrame = frame;
        renderedPrimitiveCapabilities = primitiveCapabilities;
        renderedPcRenderTail = frame.LastPcRenderTail;
        renderedPcUiFrame = uiFrame;
        renderedTextures = textures;
        renderedTextureWindows = windows;
        renderedConcurrentEffects = prepared.ConcurrentEffects;
        renderedModelReplacements = replacements;
        renderedEffectTextureGeneration = effectTextures.Generation;
        renderedCamera = selectedCamera;
        return renderedPixels;

        byte[] RenderNative()
        {
            RecordPath(pilotNext is null ? BattleRenderTracePath.Replay : BattleRenderTracePath.Interpolated);
            using BattleRenderTraceTiming.Scope timing = trace?.Measure(BattleRenderTracePhase.Replay) ?? default;
            return pilotNext is null
                ? renderer.RenderNativePrimitiveFrame(frame, textures, selectedCamera, primitiveCapabilities, windows, replacements.Count == 0 ? null : replacements, uiFrame, uiFrame is null ? null : assets.ReadNativePcUiIcons().Resolve, effectTextures, concurrentEffects: prepared.ConcurrentEffects)
                : renderer.RenderNativePilotPrimitiveFrame(prepared, pilotNext, pilotAlpha, selectedCamera, primitiveCapabilities, replacements.Count == 0 ? null : replacements, uiFrame is null ? null : assets.ReadNativePcUiIcons().Resolve, effectTextures);
        }

        byte[] RenderBlank()
        {
            RecordPath(BattleRenderTracePath.Blank);
            using BattleRenderTraceTiming.Scope timing = trace?.Measure(BattleRenderTracePhase.Replay) ?? default;
            return renderer.RenderNativePrimitiveFrame(new NativeBattlePreparedPrimitiveFrame([], []), null);
        }

        void RecordPath(BattleRenderTracePath path)
        {
            if (trace is not null)
            {
                trace.Frame.Path = path;
            }
        }
    }

    internal UiRect? GetActorBounds(string actorId, UiRect viewport)
    {
        if (renderer is null || !renderer.TryGetActorBounds(actorId, out Vector4 bounds))
        {
            return null;
        }
        return new UiRect(viewport.X + bounds.X * viewport.Width / renderer.Width, viewport.Y + bounds.Y * viewport.Height / renderer.Height, (bounds.Z - bounds.X) * viewport.Width / renderer.Width, (bounds.W - bounds.Y) * viewport.Height / renderer.Height);
    }

    public void DrawEffects(BattleSession session, IUiCanvas canvas, UiRect viewport)
    {
        if (session.GuardianAnimationSkipPending || PresentedNativeFrame is not { } prepared)
        {
            return;
        }
        if (renderer is null)
        {
            throw new InvalidOperationException("Render the battle scene before projecting its effects.");
        }
        PixelBounds native = renderer.ProjectionBounds;
        UiRect nativeViewport = new(viewport.X + native.X * viewport.Width / renderer.Width, viewport.Y + native.Y * viewport.Height / renderer.Height, native.Width * viewport.Width / renderer.Width, native.Height * viewport.Height / renderer.Height);
        canvas.PushClip(viewport);
        try
        {
            BattleDamageTextPresentation.Draw(prepared.DamageText, canvas, nativeViewport);
        }
        finally
        {
            canvas.PopClip();
        }
    }
}
