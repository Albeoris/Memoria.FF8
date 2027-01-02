using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

/// <summary>The live host and GPU-independent diagnostic preview render the same installed scene and actor presentation.</summary>
internal sealed partial class BattleScenePresentation
{
    private readonly BattleAssets? assets;
    private readonly CrossoverFf8Motions motions;
    private readonly NativeBattleCommandVariant[] variants = [];
    private readonly ConditionalWeakTable<NativeBattleGraphicsResource, Dictionary<CrossoverMotion, (byte? Pose, int? Contact)>> guestClips = new();
    private readonly NativeBattleEffectTextureSource? recordingEffectTextures;
    private readonly Func<NativeBattlePcUiIconResources>? recordingIcons;
    private BattleRenderer.NativeModelTexturePublication? modelTexturePublication;
    private readonly Dictionary<string, BattleCombatantDefinition> definitions;
    private readonly Dictionary<string, BattleModel> models = [];
    private readonly Dictionary<string, BattleResourceLease<BattleModel>> enemyModelLeases = [];
    private readonly Dictionary<string, int?> activeVisualModels = [];
    private readonly Dictionary<string, BattleModel?> weapons = [];
    private BattleCamera? renderedCamera;
    private NativeBattlePreparedPresentation? renderedEarlier;
    private NativeBattlePreparedPresentation? renderedLater;
    private NativeBattleCameraProjection? renderedProjection;
    private float renderedPhase;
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
    internal ICrossoverAppearance? AppearanceProvider { get; set; }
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
        variants = definition.NativeCommandVariants ?? [];
        if (!definition.NativeCommandSequences.IsDefaultOrEmpty)
        {
            motions = new CrossoverFf8Motions(definition.NativeCommandSequences);
        }
        definitions = definition.Combatants.ToDictionary(actor => actor.Id);
        try
        {
            foreach (BattleCombatantDefinition actor in definition.Combatants.Where(actor => actor.InitialActive))
            {
                EnsureActorResources(actor.Id);
            }
        }
        catch
        {
            ReleaseBattleContent();
            throw;
        }
    }

    internal BattleScenePresentation(NativeBattleEffectTextureSource effectTextures, Func<NativeBattlePcUiIconResources> readIcons)
    {
        definitions = [];
        recordingEffectTextures = effectTextures;
        recordingIcons = readIcons;
    }

    private BattleAssets LiveAssets => assets ?? throw new BattleFrameRecordingUnavailableException("The scene has no published battle texture bindings.");

    private static BattleCamera ReadCamera(NativeBattleCameraPose pose, NativeBattleCameraProjection projection)
    {
        int focal = projection.FocalLength ?? throw new InvalidDataException("Battle camera requires its published focal length.");
        short centerX = projection.OffsetX ?? throw new InvalidDataException("Battle camera requires its published horizontal center.");
        short centerY = projection.OffsetY ?? throw new InvalidDataException("Battle camera requires its published vertical center.");
        return BattleCamera.FromNative(new(pose.Eye.X, pose.Eye.Y, pose.Eye.Z), new(pose.Target.X, pose.Target.Y, pose.Target.Z), focal, pose.Roll)
            with { VerticalCenter = centerY / 240f, HorizontalCenter = centerX / 320f };
    }

    internal BattleCamera Camera => renderedCamera ?? throw new InvalidOperationException("The original camera has not published its first pose.");

    internal Ff7BattleActorGeometry CaptureScanGeometry(NativeBattlePreparedScanActor actor)
    {
        string id = actor.ActorId ?? throw new InvalidOperationException("Scan geometry requires its selected actor identity.");
        NativeBattleGraphicsModel model = actor.Model ?? throw new InvalidOperationException("Scan geometry requires its selected actor pose.");
        NativeBattlePreparedActor? prepared = PresentedNativeFrame?.Actors.FirstOrDefault(candidate => candidate.Id == id);
        EnsureActorResources(id, prepared?.GuardianFormVisual);
        // The fitted viewer retains the native camera's direction and roll. Its fixed camera uses negative X/Y axes and looks down negative Z.
        Matrix4x4 view = Camera.NativeViewMatrix * Matrix4x4.CreateScale(-1, -1, 1);
        CrossoverFf8BattleActorVisual visual = new(models[id], weapons[id], model, view);
        return CrossoverFf8BattleActorRenderer.CaptureActorGeometry(visual);
    }

    private void EnsureActorResources(string actorId, int? visualModelId = null)
    {
        if (models.ContainsKey(actorId) && activeVisualModels.GetValueOrDefault(actorId) == visualModelId)
        {
            return;
        }
        BattleCombatantDefinition actor = definitions[actorId];
        bool playerResource = actor.IsPlayer && visualModelId is null;
        BattleAssets battleAssets = LiveAssets;
        BattleResourceLease<BattleModel>? next = null;
        try
        {
            if (!playerResource)
            {
                next = battleAssets.AcquireEnemy(visualModelId ?? actor.ModelId);
            }
            BattleModel model = next?.Value ?? battleAssets.LoadPlayerForWeapon(actor.ModelId, actor.Costume, actor.WeaponId);
            if (!actor.IsPlayer && actor.WeaponId is not null)
            {
                throw new NotSupportedException("Enemy weapon replacement requires its own battle model attachment contract.");
            }
            BattleModel? weapon = playerResource && actor.WeaponId is int weaponId ? battleAssets.ResolveWeaponModel(actor.ModelId, weaponId, model) : null;
            enemyModelLeases.Remove(actorId, out BattleResourceLease<BattleModel>? previous);
            previous?.Dispose();
            if (next is not null)
            {
                enemyModelLeases.Add(actorId, next);
            }
            models[actor.Id] = model;
            weapons[actor.Id] = weapon;
            activeVisualModels[actorId] = visualModelId;
        }
        catch
        {
            next?.Dispose();
            throw;
        }
    }

    public byte[] Render(BattleSession session, int width, int height, ITriangleRenderer? triangleRenderer = null)
    {
        return RenderCore(CaptureLiveFrame(session, session, default), width, height, triangleRenderer, null);
    }

    public byte[] Render(BattleSession session, int width, int height, ITriangleRenderer? triangleRenderer, float presentationPhase, BattleRenderTraceTiming? trace = null)
    {
        return RenderCore(CaptureLiveFrame(session, session, default), width, height, triangleRenderer, presentationPhase, trace);
    }

    internal readonly record struct FrameStyle(SceneColorGrade ColorGrade, SceneDirectionalLighting SceneSun, float FighterSunShare);

    internal readonly record struct FrameSource(object Generation, long Callback, NativeBattlePreparedPresentation? Prepared, NativeBattleCameraProjection? Projection, FrameStyle Style)
    {
        internal IReadOnlyList<NativeBattleTextureReplacement>? Replacements { get; init; }
        internal BattleRenderer.NativeModelTexturePublication? ModelTextures { get; init; }
        internal IReadOnlyDictionary<string, CrossoverBattleBody>? AppearanceBodies { get; init; }
    }

    internal static FrameSource CaptureFrame(BattleSession session, object generation, FrameStyle style)
    {
        BattlePresentationProcess process = session.Presentation ?? throw new InvalidOperationException("Battle rendering requires its presentation process.");
        return new(generation, process.Graphics.Callback, session.PreparedPresentation, process.Camera.Projection, style);
    }

    private FrameSource CaptureLiveFrame(BattleSession session, object generation, FrameStyle style)
    {
        FrameSource source = CaptureFrame(session, generation, style);
        if (AppearanceProvider is not { } provider || source.Prepared is not { } prepared)
        {
            return source;
        }
        Dictionary<string, CrossoverBattleBody> mapped = [];
        BattlePresentationProcess presentation = session.Presentation!;
        BattleActorModels actorModels = presentation.Graphics.ActorModels;
        foreach (NativeBattlePreparedActor actor in prepared.Actors)
        {
            if (!actor.IsPlayer || actor.GuardianFormVisual.HasValue || !provider.HasCharacter(actor.ModelId))
            {
                continue;
            }
            BattlePartyActorModel owner = new(new(actor.Id));
            if (actorModels.TryGet(owner, out NativeBattleGraphicsModel? model) && model.GeometryWorldMatrix is { } world && model.GeometryBounds52 is { } bounds && bounds.Maximum.Y > bounds.Minimum.Y)
            {
                BattleCombatant combatant = session.Combatants.Single(item => item.Id == actor.Id);
                CrossoverMotion motion = combatant.IsAlive && session.Outcome == BattleOutcome.Victory && NativeBattleVictoryResources.IsVictoryPose(model) ? CrossoverMotion.Victory : motions.Motion(model.Sequence, !combatant.IsAlive);
                CrossoverPose pose = GuestPose(presentation, owner, model, motion, prepared.Frame);
                if (pose.Motion is CrossoverMotion.Attack or CrossoverMotion.Cast or CrossoverMotion.Item && session.ActiveAction is { } action && action.ActorId == actor.Id)
                {
                    CrossoverMotion gesture = action switch
                    {
                        { Ability: BattleAbility.Technique } => CrossoverMotions.Technique(combatant.Technique(action.ActionId)),
                        { NativeQueuedCommand: CrossoverFf8Motions.MugCommand } => CrossoverMotion.Mug,
                        { NativeQueuedCommand: byte command } when variants.Any(rule => rule.Kind == NativeBattleCommandVariantKind.Theft && rule.Command == command) => CrossoverMotion.Steal,
                        _ => pose.Motion
                    };
                    pose = pose with { Motion = gesture };
                }
                CrossoverActorMesh mesh = provider.Sample(actor.ModelId, pose with { Trance = combatant.Gauge?.Active == true });
                mapped.Add(actor.Id, CrossoverBattleBody.Capture(mesh, world, bounds));
            }
        }
        return source with { AppearanceBodies = mapped };
    }

    private CrossoverPose GuestPose(BattlePresentationProcess presentation, BattlePartyActorModel owner, NativeBattleGraphicsModel model, CrossoverMotion motion, long frame)
    {
        if (motion.Loops() || motion == CrossoverMotion.Victory || model.SequenceState is not { PoseFrame114: byte current, PoseLimit115: byte count } state || count == 0)
        {
            return new(motion, motion.Loops() ? frame : model.SequenceFrame);
        }
        NativeBattleGraphicsResource resource = presentation.ReadPartyMotionResource(owner);
        var clips = guestClips.GetOrCreateValue(resource);
        if (!clips.TryGetValue(motion, out var clip))
        {
            clip = motions.Clip(resource, motion);
            clips.Add(motion, clip);
        }
        // The script can select separate approach and retreat clips. Only the delivery clip owns the strike.
        if (state.Pose != clip.Pose)
        {
            return motion == CrossoverMotion.Knockout ? new(motion, model.SequenceFrame) : new(CrossoverMotion.Battle, frame);
        }
        return new(motion, Math.Max(0, current - 1), count, clip.Contact);
    }

    internal FrameSource CaptureRecordingFrame(BattleSession session, object generation, FrameStyle style)
    {
        FrameSource source = CaptureLiveFrame(session, generation, style);
        if (source.Prepared is not { } prepared)
        {
            return source;
        }
        // Model and animated stage bindings publish a replacement array without changing any prior array.
        IReadOnlyList<NativeBattleTextureReplacement> replacements = NativeModelReplacements(prepared);
        var publication = modelTexturePublication ??= new();
        publication.PublishFrom(renderer);
        return source with { Replacements = replacements, ModelTextures = publication };
    }

    internal void RecordFrame(FrameSource source, FrameSource previous, int width, int height, BattleFrameRecorder target, float phase)
    {
        ApplyFrameStyle(source);
        RenderCore(source, width, height, target, phase, previousSource: previous);
    }

    internal void RenderRecordingFallback(FrameSource source, FrameSource previous, int width, int height, GpuTriangleRenderer target, float phase, BattleRenderTraceTiming? trace)
    {
        ApplyFrameStyle(source);
        PrimeFrame(previous);
        RenderCore(source, width, height, target, phase, trace, previous);
    }

    private void ApplyFrameStyle(FrameSource source)
    {
        ColorGrade = source.Style.ColorGrade;
        SceneSun = source.Style.SceneSun;
        FighterSunShare = source.Style.FighterSunShare;
    }

    internal void PrimeFrame(FrameSource previous)
    {
        if (previous.Prepared is { } prepared)
        {
            pilotTimeline.Select(prepared, SmoothCompatibleMotion, 0, previous.Generation);
        }
    }

    private byte[] RenderCore(FrameSource source, int width, int height, ITriangleRenderer? triangleRenderer, float? presentationPhase, BattleRenderTraceTiming? trace = null, FrameSource? previousSource = null)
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
        source.ModelTextures?.ReadInto(renderer);
        renderer.TriangleRenderer = triangleRenderer;
        renderer.ColorGrade = ColorGrade;
        renderer.SceneSun = SceneSun;
        renderer.FighterSunShare = FighterSunShare;
        renderer.TextureTrace = trace?.Textures;
        renderer.PilotDiagnosticsEnabled = PilotDiagnosticsEnabled;
        NativeBattlePreparedPresentation? prepared = source.Prepared;
        NativeBattlePreparedPresentation? pilotNext = null;
        float pilotAlpha = 0;
        bool pilotInterval = false;
        if (prepared is not null)
        {
            (prepared, pilotNext, pilotAlpha) = pilotTimeline.Select(prepared, SmoothCompatibleMotion && presentationPhase.HasValue, presentationPhase ?? 0, source.Generation);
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
        if (prepared is null && source.Callback == 0)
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
        // The same completed interval can be presented repeatedly while the display clock is held.
        bool sameSample = ReferenceEquals(renderedLater, pilotNext) && (pilotNext is null ||
            !PilotDiagnosticsEnabled && ReferenceEquals(renderedEarlier, prepared) && renderedPhase == pilotAlpha && ReferenceEquals(renderedProjection, source.Projection));
        BattleCamera? selectedCamera = null;
        if (pilotNext is not null && sameSample)
        {
            selectedCamera = renderedCamera;
        }
        else if ((pilotInterval ? prepared.PilotCamera : prepared.Camera) is { FocalLength: > 0 } nativeCamera)
        {
            if (pilotNext?.PilotCamera is { } nextCamera)
            {
                nativeCamera = NativeBattlePilotVisualGeometry.SampleCamera(nativeCamera, nextCamera, pilotAlpha);
            }
            NativeBattleCameraProjection? projection = pilotInterval && pilotNext is null && prepared.PilotProjection is { FocalLength: not null, OffsetX: not null, OffsetY: not null } endpointProjection ? endpointProjection : source.Projection;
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
            if (previousSource is { } previous)
            {
                FrameSource bound = ReferenceEquals(prepared, source.Prepared) ? source : previous;
                replacements = ReferenceEquals(prepared, bound.Prepared) && bound.Replacements is { } ready ? ready : throw new BattleFrameRecordingUnavailableException("The chosen native frame has no published texture bindings.");
            }
            else
            {
                replacements = NativeModelReplacements(prepared);
            }
        }
        bool unchanged = renderedColorGrade == ColorGrade && renderedSun == SceneSun && renderedFighterSunShare == FighterSunShare && sameSample && ReferenceEquals(renderedPrimitiveFrame, frame) && renderedPrimitiveCapabilities == primitiveCapabilities && ReferenceEquals(renderedPcRenderTail, frame.LastPcRenderTail) && ReferenceEquals(renderedPcUiFrame, uiFrame) && ReferenceEquals(renderedTextures, textures) && ReferenceEquals(renderedTextureWindows, windows) && renderedConcurrentEffects == prepared.ConcurrentEffects && renderedCamera == selectedCamera && (ReferenceEquals(renderedModelReplacements, replacements) || renderedModelReplacements is not null && renderedModelReplacements.SequenceEqual(replacements)) && renderedEffectTextureGeneration == effectTextures.Generation;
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
        renderedPixels = null;
        renderedGpu = null;
        byte[] result = RenderNative();
        renderedEarlier = pilotNext is null ? null : prepared;
        renderedLater = pilotNext;
        renderedProjection = pilotNext is null ? null : source.Projection;
        renderedPhase = pilotAlpha;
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
        renderedPixels = triangleRenderer is null ? result : null;
        return result;

        IDisposable BeginProjection()
        {
            PixelBounds bounds = renderer.ProjectionBounds;
            return BattleSceneVisibleArea.Begin(BattleSceneVisibleArea.FromViewport(width, height, bounds.X, bounds.Y, bounds.Width, bounds.Height));
        }

        byte[] RenderNative()
        {
            using IDisposable visibleArea = BeginProjection();
            RecordPath(pilotNext is null ? BattleRenderTracePath.Replay : BattleRenderTracePath.Interpolated);
            using BattleRenderTraceTiming.Scope timing = trace?.Measure(BattleRenderTracePhase.Replay) ?? default;
            NativeBattlePcUiIconResources? icons = uiFrame is null ? null : recordingIcons?.Invoke() ?? LiveAssets.ReadNativePcUiIcons();
            FrameSource selected = previousSource is { } previous && ReferenceEquals(previous.Prepared, prepared) ? previous : source;
            renderer.AppearanceBodies = selected.AppearanceBodies;
            renderer.AppearanceProjection = prepared.PilotProjection ?? selected.Projection;
            return pilotNext is null
                ? renderer.RenderNativePrimitiveFrame(frame, textures, selectedCamera, primitiveCapabilities, windows, replacements.Count == 0 ? null : replacements, uiFrame, icons is null ? null : icons.Resolve, effectTextures, concurrentEffects: prepared.ConcurrentEffects)
                : renderer.RenderNativePilotPrimitiveFrame(prepared, pilotNext, pilotAlpha, selectedCamera, primitiveCapabilities, replacements.Count == 0 ? null : replacements, icons is null ? null : icons.Resolve, effectTextures);
        }

        byte[] RenderBlank()
        {
            using IDisposable visibleArea = BeginProjection();
            renderedPrimitiveFrame = null;
            renderedEarlier = null;
            renderedLater = null;
            renderedProjection = null;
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
