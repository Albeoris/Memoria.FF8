using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

internal interface INativeBattleViewportRenderer
{
    bool UseFullViewport { set; }
    bool SkipUnsupportedVisualOperations { get; }
    bool IsUnavailableMaterial(INativeBattleForeignMaterial material);
}

public sealed record CrossoverNativeStageColor(NativeBattleSummonColors Colors, short Depth, uint TargetRgb = 0)
{
    public uint Apply(uint argb)
    {
        uint native = SwapRedBlue(argb);
        return SwapRedBlue(Colors.Interpolate(native, Depth, TargetRgb));
    }

    private static uint SwapRedBlue(uint color) => (color & 0xFF00FF00u) | ((color & 0x00FF0000u) >> 16) | ((color & 0x000000FFu) << 16);
}

public sealed record CrossoverNativeEffectVisual(CrossoverNativeSpriteRenderer Renderer, ImmutableArray<NativeBattleModuleDraw> Draws, NativeBattleEffectTextureState Textures, Matrix4x4 OriginToHost, float Scale)
{
    public CrossoverNativeStageColor? StageColor { get; init; }
    public NativeBattleLogicalOrdering? Ordering { get; init; }
    public NativeBattleEffectMemory? Memory { get; init; }
    public NativeBattlePrimitiveFrame? PublishedFrame { get; init; }
    public NativeBattlePreparedPrimitiveFrame? CompletedOverlay { get; init; }
    public bool HideArena { get; init; }
    public bool NativeSceneProjection { get; init; }
    public bool SkipUnsupportedVisualOperations { get; init; }
    internal HashSet<INativeBattleForeignMaterial>? UnavailableMaterials { get; set; }
    internal NativeBattlePreparedPresentation? EarlierMotion { get; init; }
    internal NativeBattlePreparedPresentation? LaterMotion { get; init; }
    internal NativeBattleCameraProjection? MotionProjection { get; init; }
    internal float MotionAlpha { get; init; }

    public int Draw(ITriangleRenderer renderer, SceneCameraPlacement camera, int width, int height)
    {
        if (EarlierMotion is { } earlier && LaterMotion is { } later && MotionProjection is { } projection)
        {
            return Renderer.DrawPilotOrdering(renderer, earlier, later, projection, MotionAlpha, width, height, Scale, this);
        }
        int triangles = 0;
        if (Ordering is { } ordering && Memory is { } memory)
        {
            triangles += Renderer.DrawEffectOrdering(renderer, ordering, memory, PublishedFrame, width, height, Scale, this);
        }
        if (Draws.IsDefaultOrEmpty)
        {
            return triangles;
        }
        return triangles + Renderer.Draw(renderer, Draws, Textures, Renderer.ModuleCamera(camera, OriginToHost), width, height, Scale, this);
    }
}

/// <summary>Original module sprite packets composed with the encounter camera and depth buffer.</summary>
public sealed class CrossoverNativeSpriteRenderer(NativeBattlePrimitiveTables tables, ImmutableArray<NativeBattleStaticMeshResource> meshes, NativeBattleSummonColors colors, Func<ImmutableArray<NativeBattleDefensiveResource>>? readDefensiveResources = null, Func<NativeSoftwarePrimitiveTable>? readSoftwareTable = null)
{
    private const int CameraWidth = 320;
    private const int CameraHeight = 240;
    public const int NativeDrawHeight = 216;
    private readonly WeakReference<NativeBattlePrimitiveFrame> orderingPublication = new(null!);
    private readonly WeakReference<NativeBattleEffectMemory> orderingMemory = new(null!);
    private (NativeBattlePreparedPrimitiveFrame Frame, NativeBattlePcTextureWindowCache? Windows, NativeBattleEffectTextureState Textures) preparedOrdering;
    private bool preparedModelMaterials;
    private (SceneCameraPlacement? Host, Matrix4x4 Origin, NativeBattleCameraProjection? Projection) moduleCamera;
    private ImmutableArray<NativeBattleModuleDraw> moduleDraws;
    private NativeBattleCameraProjection? moduleProjection;
    private BattleSceneVisibleArea moduleVisibleArea;
    private bool moduleSkipsUnsupportedOperations;
    private (NativeBattlePreparedPrimitiveFrame Frame, NativeBattlePcTextureWindowCache? Windows)? preparedModule;
    private BattleRenderer? native;
    public Func<INativeBattleForeignMaterial, NativeBattleForeignRenderMaterial>? ForeignMaterialResolver { get; set; }

    internal static PixelBounds NativeProjectionBounds(int width, int height) => ViewportLayout.Fit(CameraWidth, CameraHeight, width, height);

    public static BattleSceneVisibleArea VisibleArea(int width, int height, bool nativeDrawArea = false)
    {
        if (nativeDrawArea)
        {
            PixelBounds bounds = NativeProjectionBounds(width, height);
            return BattleSceneVisibleArea.FromViewport(width, height, bounds.X, bounds.Y, bounds.Width, bounds.Height);
        }
        double scale = height / (double)CameraHeight;
        double projectionWidth = CameraWidth * scale;
        return BattleSceneVisibleArea.FromViewport(width, height, (width - projectionWidth) / 2, 0, projectionWidth, NativeDrawHeight * scale);
    }

    public static NativeBattleCameraProjection Camera(SceneCameraPlacement host, Matrix4x4 originToHost)
    {
        if (!Matrix4x4.Invert(originToHost, out Matrix4x4 inverse))
        {
            throw new InvalidDataException("Mixed module projection requires an invertible origin placement.");
        }
        BattleCameraBasis basis = BattleCameraBasis.Create(host);
        Vector3 eye = Vector3.Transform(basis.Position, inverse);
        Vector3 forward = Vector3.Normalize(Vector3.TransformNormal(basis.Forward, inverse));
        Vector3 right = Vector3.Normalize(Vector3.TransformNormal(basis.Right, inverse));
        Vector3 down = -Vector3.Normalize(Vector3.TransformNormal(basis.Up, inverse));
        ImmutableArray<short> words = [Q(right.X), Q(right.Y), Q(right.Z), Q(down.X), Q(down.Y), Q(down.Z), Q(forward.X), Q(forward.Y), Q(forward.Z)];
        NativeBattleActionMatrix view = new(words, NativePrecision53.RoundInteger(-Vector3.Dot(right, eye)), NativePrecision53.RoundInteger(-Vector3.Dot(down, eye)), NativePrecision53.RoundInteger(-Vector3.Dot(forward, eye)), 4096);
        int centerY = (host.NativeDrawArea ? NativeDrawHeight : CameraHeight) / 2;
        return new(view, host.FocalLength ?? 512, checked((short)(CameraWidth / 2 + host.ScreenOffset.X)), checked((short)(centerY + host.ScreenOffset.Y)));

        static short Q(float value) => checked((short)NativePrecision53.RoundInteger(value * 4096d));
    }

    internal NativeBattleCameraProjection ModuleCamera(SceneCameraPlacement host, Matrix4x4 origin)
    {
        if (moduleCamera.Projection is null || moduleCamera.Host != host || moduleCamera.Origin != origin)
        {
            moduleCamera = (host, origin, Camera(host, origin));
        }
        return moduleCamera.Projection;
    }

    public int Draw(ITriangleRenderer renderer, ImmutableArray<NativeBattleModuleDraw> draws, NativeBattleEffectTextureState source, NativeBattleCameraProjection camera, int width, int height, float originToHostScale)
    {
        return Draw(renderer, draws, source, camera, width, height, originToHostScale, null);
    }

    internal int Draw(ITriangleRenderer renderer, ImmutableArray<NativeBattleModuleDraw> draws, NativeBattleEffectTextureState source, NativeBattleCameraProjection camera, int width, int height, float originToHostScale, CrossoverNativeEffectVisual? effect)
    {
        ValidateDimensions(width, height, originToHostScale);
        if (draws.IsDefaultOrEmpty)
        {
            return 0;
        }
        bool skipUnsupported = effect?.SkipUnsupportedVisualOperations == true;
        BattleSceneVisibleArea visibleArea = VisibleArea(width, height, effect?.NativeSceneProjection == true);
        if (moduleDraws != draws || !ReferenceEquals(moduleProjection, camera) || moduleSkipsUnsupportedOperations != skipUnsupported || moduleVisibleArea != visibleArea)
        {
            using IDisposable scope = BattleSceneVisibleArea.Begin(visibleArea);
            preparedModule = PrepareModule(draws, camera, skipUnsupported);
            moduleDraws = draws;
            moduleProjection = camera;
            moduleSkipsUnsupportedOperations = skipUnsupported;
            moduleVisibleArea = visibleArea;
        }
        return preparedModule is { } prepared ? RenderOrdering(renderer, prepared, source, width, height, originToHostScale, effect) : 0;
    }

    private (NativeBattlePreparedPrimitiveFrame Frame, NativeBattlePcTextureWindowCache? Windows)? PrepareModule(ImmutableArray<NativeBattleModuleDraw> draws, NativeBattleCameraProjection camera, bool skipUnsupported)
    {
        NativeBattleLogicalOrdering ordering = NativeBattleLogicalOrdering.Clear();
        int cursor = 0;
        foreach (NativeBattleModuleDraw draw in draws)
        {
            if (draw.Kind == NativeBattleModuleDrawKind.Sound || skipUnsupported && draw.Kind == NativeBattleModuleDrawKind.Impact570860)
            {
                continue;
            }
            NativeBattleDefensiveResource? defensive = null;
            if (skipUnsupported && draw.Kind == NativeBattleModuleDrawKind.Defensive)
            {
                defensive = readDefensiveResources?.Invoke().SingleOrDefault(resource => resource.Variant == draw.Variant);
                if (defensive is null)
                {
                    continue;
                }
            }
            NativeBattleModulePacketBatch packets = draw.Kind switch
            {
                NativeBattleModuleDrawKind.Flash => NativeBattleFlashPackets.Emit(draw),
                NativeBattleModuleDrawKind.Sprite => NativeBattleModulePackets.EmitSprite571DC0(draw, camera, 0, 17, 2),
                NativeBattleModuleDrawKind.Defensive when defensive is not null => NativeBattleDefensivePackets.Emit570650(draw, defensive, camera, colors),
                NativeBattleModuleDrawKind.Mesh => NativeBattleModulePackets.EmitMesh572200(draw, meshes.Single(mesh => mesh.Id == draw.MeshId), camera, 17, 2, colors),
                _ => throw new NotSupportedException("Mixed module composition requires an admitted original sprite or mesh producer.")
            };
            foreach (NativeBattleAllocatedPrimitive allocated in packets.Primitives)
            {
                NativeBattleGeometryPrimitive primitive = allocated.Primitive;
                ordering = ordering.Prepend(primitive.Bucket, new("off_B6D070", 0, cursor + allocated.ByteOffset), primitive.Words, allocated.Flags20, primitive.VertexPayload4, screenCoverage: primitive.ScreenCoverage);
            }
            cursor += packets.AllocationBytes;
        }
        if (ordering.Packets.Count == 0)
        {
            return null;
        }
        return PrepareOrdering(ordering, null);
    }

    public int DrawOrdering(ITriangleRenderer renderer, NativeBattleLogicalOrdering ordering, NativeBattleEffectTextureState source, int width, int height, float originToHostScale, Func<NativeBattlePrimitiveReference, int, byte[]>? readPhysical = null)
    {
        ValidateDimensions(width, height, originToHostScale);
        return RenderOrdering(renderer, PrepareOrdering(ordering, readPhysical), source, width, height, originToHostScale);
    }

    public NativeBattlePreparedPresentation? PrepareGuardianMotion(CrossoverNativeEffectVisual visual, long callback, ushort effect, NativeBattleCameraPose camera, NativeBattleCameraProjection projection)
    {
        if (visual.CompletedOverlay is not null || !visual.Draws.IsDefaultOrEmpty || visual.Ordering is not { } ordering || visual.Memory is not { Textures: not null } memory || visual.PublishedFrame is not { } publication || !NativeBattleSmoothPresentation.Supports(effect))
        {
            return null;
        }
        var (frame, windows, textures) = PrepareEffectOrdering(ordering, memory, publication, visual.SkipUnsupportedVisualOperations);
        foreach (ref readonly NativeBattleLogicalResolvedCommand resolved in frame.LastCommands)
        {
            if (resolved.Command.SceneCapture is not null || resolved.Command.Pilot.ForeignSurface?.Material is NativeBattleArenaCaptureMaterial)
            {
                return null;
            }
        }
        return new(callback, callback, callback, false, frame, textures, windows, null, camera, [], null, null, [], null) { PilotCamera = camera, PilotProjection = projection, PilotEffect = effect };
    }

    public CrossoverNativeEffectVisual? BindGuardianMotion(CrossoverNativeEffectVisual visual, NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later, NativeBattleCameraProjection projection, float alpha)
    {
        return CanSampleGuardianMotion(earlier, later) ? visual with { EarlierMotion = earlier, LaterMotion = later, MotionProjection = projection, MotionAlpha = alpha } : null;
    }

    public bool CanSampleGuardianMotion(NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later)
    {
        return NativeRenderer.CanSampleNativePilotInterval(earlier, later);
    }

    public void ClearGuardianMotion()
    {
        native?.ClearNativePilotInterval();
    }

    internal int DrawPilotOrdering(ITriangleRenderer renderer, NativeBattlePreparedPresentation earlier, NativeBattlePreparedPresentation later, NativeBattleCameraProjection projection, float alpha, int width, int height, float originToHostScale, CrossoverNativeEffectVisual? effect = null)
    {
        ValidateDimensions(width, height, originToHostScale);
        BattleRenderer target = BindHostRenderer(renderer, width, height, originToHostScale, effect);
        target.RenderNativePilotPrimitiveFrame(earlier, later, alpha, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), sampledProjection: projection);
        return target.DrawnTriangles;
    }

    internal int DrawEffectOrdering(ITriangleRenderer renderer, NativeBattleLogicalOrdering ordering, NativeBattleEffectMemory memory, NativeBattlePrimitiveFrame? publication, int width, int height, float originToHostScale, CrossoverNativeEffectVisual? effect = null)
    {
        ValidateDimensions(width, height, originToHostScale);
        if (effect?.CompletedOverlay is { } completed)
        {
            return RenderOrdering(renderer, (completed, memory.PrimitiveProcess?.TextureWindowCache), memory.Textures!, width, height, originToHostScale, effect);
        }
        var (frame, windows, textures) = PrepareEffectOrdering(ordering, memory, publication, effect?.SkipUnsupportedVisualOperations == true);
        return RenderOrdering(renderer, (frame, windows), textures, width, height, originToHostScale, effect);
    }

    private (NativeBattlePreparedPrimitiveFrame Frame, NativeBattlePcTextureWindowCache? Windows, NativeBattleEffectTextureState Textures) PrepareEffectOrdering(NativeBattleLogicalOrdering ordering, NativeBattleEffectMemory memory, NativeBattlePrimitiveFrame? publication, bool supportModelMaterials)
    {
        // A working ordering can change in place. Reuse it only within the producer's published frame and memory.
        if (publication is null || !ReferenceEquals(publication.Pending, ordering))
        {
            return PrepareOrderingWithMemory(ordering, memory, supportModelMaterials);
        }
        if (!orderingPublication.TryGetTarget(out NativeBattlePrimitiveFrame? cachedFrame) || !ReferenceEquals(cachedFrame, publication) || !orderingMemory.TryGetTarget(out NativeBattleEffectMemory? cachedMemory) || !ReferenceEquals(cachedMemory, memory) || preparedModelMaterials != supportModelMaterials)
        {
            preparedOrdering = PrepareOrderingWithMemory(ordering, memory, supportModelMaterials);
            preparedModelMaterials = supportModelMaterials;
            orderingPublication.SetTarget(publication);
            orderingMemory.SetTarget(memory);
        }
        return preparedOrdering;
    }

    private (NativeBattlePreparedPrimitiveFrame Frame, NativeBattlePcTextureWindowCache? Windows, NativeBattleEffectTextureState Textures) PrepareOrderingWithMemory(NativeBattleLogicalOrdering ordering, NativeBattleEffectMemory memory, bool supportModelMaterials)
    {
        NativeBattleEffectTextureState textures = memory.Textures ?? throw new InvalidDataException("Mixed effects require their published texture state.");
        if (!supportModelMaterials || textures.PresentationTextures is null || !ordering.Packets.Any(packet => packet.ModelTextureOwner is not null))
        {
            var (frame, windows) = PrepareOrdering(ordering, ReadPhysical, memory.PrimitiveProcess);
            return (frame, windows, textures);
        }

        NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new InvalidDataException("Mixed model materials require their published primitive process.");
        NativeBattleSoftwarePrimitiveState software = process.Software ?? throw new InvalidDataException("Mixed model materials require their published software draw state.");
        NativeBattlePcTextureWindowCache cache = process.TextureWindowCache ?? throw new InvalidDataException("Mixed model materials require their published texture window cache.");
        byte buffer = process.Buffer80 ?? throw new InvalidDataException("Mixed model materials require their published draw buffer.");
        NativeSoftwarePrimitiveTable softwareTable = readSoftwareTable?.Invoke() ?? throw new NotSupportedException("Mixed model materials require the original software dispatch table.");
        NativeBattleSoftwarePrimitiveExecution execution = new(software, textures, softwareTable, true, cache, isolateVramWrites: true);
        execution.ApplyEnvironment45B660(buffer ^ 1);
        NativeBattlePrimitiveDrawMode initial = new(process.TexturePage) { TextureWindowBits = process.TextureWindowBits };
        var executed = NativeBattleLogicalPasses.Execute(ordering, tables, initial, execution, ReadPhysical);
        NativeBattlePreparedPrimitiveFrame prepared = new(executed.Commands, [])
        {
            LastDescriptorPerspective = true,
            LastDepthState = process.Depth,
            LastColorState = process.Color,
            LastTextureSnapshots = execution.TextureSnapshots
        };
        return (prepared, executed.Cache, execution.Textures);

        byte[] ReadPhysical(NativeBattlePrimitiveReference reference, int count) => reference.Bank == "20DFAB8"
            ? memory.Arena!.Read(reference.ByteOffset, count)
            : (memory.PrimitiveProcess! with { PacketBank = reference.Bank, PacketBuffer = reference.Buffer }).ReadCommonPacket(reference.ByteOffset, count);
    }

    private static void ValidateDimensions(int width, int height, float originToHostScale)
    {
        if (width <= 0 || height <= 0 || !float.IsFinite(originToHostScale) || originToHostScale <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(originToHostScale), "Mixed primitive composition requires positive render dimensions and a finite positive origin scale.");
        }
    }

    private (NativeBattlePreparedPrimitiveFrame Frame, NativeBattlePcTextureWindowCache? Windows) PrepareOrdering(NativeBattleLogicalOrdering ordering, Func<NativeBattlePrimitiveReference, int, byte[]>? readPhysical, NativeBattlePrimitiveProcess? process = null)
    {
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null) with { ScaleU = 0, ScaleV = 0, SpriteTileCacheControl1CCFD90 = 0 };
        var executed = NativeBattleLogicalPasses.Execute(ordering, tables, new(0) { TextureWindowBits = 0 }, 1, cache, readPhysical);
        NativeBattlePreparedPrimitiveFrame frame = new(executed.Commands, [])
        {
            LastDescriptorPerspective = true,
            LastDepthState = process?.Depth ?? NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = process?.Color ?? NativeBattlePrimitiveColorState.FromColdProcess()
        };
        return (frame, executed.Cache);
    }

    private int RenderOrdering(ITriangleRenderer renderer, (NativeBattlePreparedPrimitiveFrame Frame, NativeBattlePcTextureWindowCache? Windows) prepared, NativeBattleEffectTextureState source, int width, int height, float originToHostScale, CrossoverNativeEffectVisual? effect = null)
    {
        if (prepared.Frame.LastCommands.Count == 0)
        {
            return 0;
        }
        BattleRenderer target = BindHostRenderer(renderer, width, height, originToHostScale, effect);
        target.RenderNativePrimitiveFrame(prepared.Frame, source, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), textureWindowCache: prepared.Windows);
        return target.DrawnTriangles;
    }

    private BattleRenderer NativeRenderer => native ??= new(CameraWidth, CameraHeight, new(0, 0, CameraWidth, NativeDrawHeight));

    private BattleRenderer BindHostRenderer(ITriangleRenderer renderer, int width, int height, float originToHostScale, CrossoverNativeEffectVisual? effect)
    {
        BattleRenderer target = NativeRenderer;
        target.ForeignMaterialResolver = ForeignMaterialResolver;
        target.TriangleRenderer = new HostPass(renderer, width, height, originToHostScale, effect);
        return target;
    }

    internal sealed class HostPass(ITriangleRenderer host, int width, int height, float originToHostScale, CrossoverNativeEffectVisual? effect) : ITriangleRenderer, ILineRenderer, INativeBattleViewportRenderer
    {
        private readonly PixelBounds nativeProjection = effect?.NativeSceneProjection == true ? NativeProjectionBounds(width, height) : default;
        public bool UseFullViewport { get; set; }
        public bool SkipUnsupportedVisualOperations => effect?.SkipUnsupportedVisualOperations == true;

        public bool IsUnavailableMaterial(INativeBattleForeignMaterial material) => SkipUnsupportedVisualOperations && effect?.UnavailableMaterials?.Contains(material) == true;

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void End()
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            TriangleVertex first = Map(a);
            TriangleVertex second = Map(b);
            TriangleVertex third = Map(c);
            if (Math.Max(first.Position.X, Math.Max(second.Position.X, third.Position.X)) < 0 || Math.Min(first.Position.X, Math.Min(second.Position.X, third.Position.X)) >= width || Math.Max(first.Position.Y, Math.Max(second.Position.Y, third.Position.Y)) < 0 || Math.Min(first.Position.Y, Math.Min(second.Position.Y, third.Position.Y)) >= height)
            {
                return;
            }
            TriangleMaterial mapped = material with { DepthComparison = material.DepthComparison == TriangleDepthComparison.Always ? TriangleDepthComparison.Always : TriangleDepthComparison.GreaterEqual };
            host.Draw(first, second, third, mapped);
        }

        public void DrawLine(in TriangleVertex a, in TriangleVertex b, in TriangleMaterial material)
        {
            TriangleVertex first = Map(a);
            TriangleVertex second = Map(b);
            if (Math.Max(first.Position.X, second.Position.X) < 0 || Math.Min(first.Position.X, second.Position.X) >= width || Math.Max(first.Position.Y, second.Position.Y) < 0 || Math.Min(first.Position.Y, second.Position.Y) >= height)
            {
                return;
            }
            if (host is not ILineRenderer lines)
            {
                if (SkipUnsupportedVisualOperations)
                {
                    return;
                }
                throw new NotSupportedException("Mixed native lines require an ordered line-capable host renderer.");
            }
            TriangleMaterial mapped = material with { DepthComparison = material.DepthComparison == TriangleDepthComparison.Always ? TriangleDepthComparison.Always : TriangleDepthComparison.GreaterEqual };
            lines.DrawLine(first, second, mapped);
        }

        private TriangleVertex Map(TriangleVertex source)
        {
            // A later zero proxy depth can produce an infinite reciprocal after XY has already been projected.
            // Keep those projected coordinates and use the FFVII near plane for that vertex's depth and UV weight.
            float reciprocal = float.IsPositiveInfinity(source.ReciprocalW) ? originToHostScale : source.ReciprocalW;
            Vector2 position;
            if (UseFullViewport)
            {
                position = source.Position * new Vector2(width / (float)CameraWidth, height / (float)CameraHeight);
            }
            else if (nativeProjection.Width > 0)
            {
                position = new(nativeProjection.X + source.Position.X * nativeProjection.Width / CameraWidth, nativeProjection.Y + source.Position.Y * nativeProjection.Height / NativeDrawHeight);
            }
            else
            {
                position = (source.Position - new Vector2(CameraWidth / 2f, CameraHeight / 2f)) * (height / (float)CameraHeight) + new Vector2(width / 2f, height / 2f);
            }
            float depth = nativeProjection.Width > 0 ? 1 - source.Depth : reciprocal / originToHostScale;
            return source with { Position = position, Depth = depth, ReciprocalW = reciprocal };
        }
    }
}
