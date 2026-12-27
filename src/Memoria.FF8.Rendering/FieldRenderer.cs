using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF8.Resources;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Map;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

/// <param name="Direction">FF8 direction units, one turn is 256.</param>
/// <param name="RootTranslationZ">Separate native SETROOTTRANS elevation word; never the SETGETA byte.</param>
public readonly record struct ActorVisual(int ObjectId, int ModelId, float X, float Y, float Z, float Direction, int AnimationId, float AnimationFrame, bool Visible, Vector3? FirstControlRotation = null, float RootTranslationZ = 0, bool AdditionalControlDisabled = false, Vector3? PolygonColor = null, byte? GroundShadowRadius601To608 = null, byte? GroundShadowLevel609 = null, Vector3? GroundShadowCentre = null, IReadOnlyList<byte>? GroundShadowRadii601To608 = null, IReadOnlyDictionary<int, Vector3>? SkinTranslations = null, bool PrimitiveTransparencyEnabled = false, IReadOnlyList<PixelImage>? RegisteredTextures = null, FieldAnimationBlend? AnimationBlend = null, bool GroundShadowEnabled = true, Vector3? PresentationPolygonColor = null)
{
    public FieldSpringBoneVisual? SpringBones { get; init; }
    public float PresentationScale { get; init; } = 1;

    public Matrix4x4 ModelToField()
    {
        // The native field-to-model bridge adds a quarter turn before converting DIR.
        Matrix4x4 rotation = Matrix4x4.CreateRotationZ((Direction + 64) * MathF.Tau / 256);
        if (PresentationScale != 1)
        {
            rotation = Matrix4x4.CreateScale(PresentationScale) * rotation;
        }
        return rotation * Matrix4x4.CreateTranslation(X, Y, Z);
    }
}

public sealed record FieldSpringBoneVisual(FieldSpringBoneSimulation Simulation, FieldSpringBoneSimulation.FieldSpringBonePose Current, FieldSpringBoneSimulation.FieldSpringBonePose? Previous = null, float Fraction = 1);

public enum ModelTextureSampling
{
    Nearest,
    Bilinear
}

/// <summary>Rasterizes original tiles and animated model meshes into an RGBA field framebuffer.</summary>
public sealed partial class FieldRenderer
{
    internal ICrossoverAppearance? AppearanceProvider { get; set; }
    private readonly Dictionary<int, float> characterHeights = [];
    private static readonly PixelImage UntexturedSurface = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
    private static readonly IReadOnlyDictionary<int, Vector2> EmptyScrollOffsets = new Dictionary<int, Vector2>();
    public const int Width = 320;
    public const int Height = 240;
    private const int NativeDrawingHeight = 224;
    private readonly FieldAssets field;
    private readonly byte[] pixels;
    private readonly float[] depth;
    private readonly float scale;
    private readonly float verticalScale;
    private readonly float offsetX;
    private readonly float offsetY;
    private readonly Vector2 drawingOrigin;
    private int clipLeft;
    private readonly int clipTop;
    private int clipRight;
    private readonly int clipBottom;
    private Vector3 backgroundColor = new(128);
    private IReadOnlyDictionary<int, Vector3>? moduleColors;
    private FieldCamera camera;
    public FieldCamera? InspectionCamera { get; set; }
    private readonly ModelTextureSampling modelTextureSampling;
    private readonly TileRaster[] background;
    private readonly Memoria.FF8.Resources.AssetHandle<Memoria.FF8.Resources.TextureValue>? backgroundPublication;
    private long backgroundTextureGeneration;
    private readonly FieldBackgroundIndex backgroundIndex;
    private readonly int[] backgroundFileOrder;
    private readonly List<TileRaster> renderBackground = [];
    private readonly int[] backgroundLayers;
    private readonly Dictionary<int, int> backgroundDepthSlots;
    private readonly int[] backgroundDepthHeads;
    private readonly List<TileRaster> visibleBackground = [];
    private readonly Dictionary<ushort, int> layoutPalettes = [];
    private Dictionary<int, Vector2> backgroundScrollOffsets = [];
    private Dictionary<int, Vector2> pendingBackgroundScrollOffsets = [];
    private FieldNativeBackgroundWrapFrame? backgroundWrapFrame;
    private int backgroundCameraIndex;
    private Vector2 backgroundJitter;
    private Vector2 backgroundActorOffset;
    private bool backgroundHardwareLayout;
    private bool backgroundLayoutValid;
    private Vector2 actorScrollOffset;
    private ProjectedPoint[] projected = [];

    public FieldRenderer(FieldAssets field, int outputWidth = Width, int outputHeight = Height, ModelTextureSampling modelTextureSampling = ModelTextureSampling.Bilinear, bool nativeMovieViewport = false)
        : this(field, outputWidth, outputHeight, allocateSoftwareFramebuffer: true, modelTextureSampling, nativeMovieViewport)
    {
    }

    public FieldRenderer(FieldAssets field, int outputWidth, int outputHeight, bool allocateSoftwareFramebuffer, ModelTextureSampling modelTextureSampling = ModelTextureSampling.Bilinear, bool nativeMovieViewport = false)
    {
        if (outputWidth < 1 || outputHeight < 1 || outputWidth > 8192 || outputHeight > 8192)
        {
            throw new ArgumentOutOfRangeException(nameof(outputWidth), "Render dimensions must be within 1..8192.");
        }
        this.field = field;
        if (!Enum.IsDefined(modelTextureSampling))
        {
            throw new ArgumentOutOfRangeException(nameof(modelTextureSampling));
        }
        this.modelTextureSampling = modelTextureSampling;
        camera = field.Camera;
        OutputWidth = outputWidth;
        OutputHeight = outputHeight;
        pixels = allocateSoftwareFramebuffer ? new byte[checked(outputWidth * outputHeight * 4)] : [];
        depth = allocateSoftwareFramebuffer ? new float[outputWidth * outputHeight] : [];
        int presentationHeight = nativeMovieViewport ? NativeDrawingHeight : Height;
        scale = Math.Min(outputWidth / (float)Width, outputHeight / (float)presentationHeight);
        // Native 471F70 installs a 320x224 DRAWENV. 45B6F0 scales that
        // rectangle independently into the PC driver's 4:3 viewport.
        verticalScale = presentationHeight * scale / NativeDrawingHeight;
        offsetX = (outputWidth - Width * scale) / 2;
        offsetY = (outputHeight - presentationHeight * scale) / 2;
        FieldBounds screen = field.Information is { ScreenBounds.Count: > 0 } information ? information.ScreenBounds[0] : new FieldBounds(0, NativeDrawingHeight, Width, 0);
        drawingOrigin = new Vector2(screen.Left + (screen.Right - screen.Left) / 2, screen.Top + (screen.Bottom - screen.Top) / 2);
        clipLeft = Math.Clamp((int)MathF.Ceiling(offsetX - 0.5f), 0, outputWidth);
        clipTop = Math.Clamp((int)MathF.Ceiling(offsetY - 0.5f), 0, outputHeight);
        clipRight = Math.Clamp((int)MathF.Ceiling(offsetX + Width * scale - 0.5f), 0, outputWidth);
        clipBottom = Math.Clamp((int)MathF.Ceiling(offsetY + presentationHeight * scale - 0.5f), 0, outputHeight);
        WorldClip = new(clipLeft, clipTop, clipRight, clipBottom);
        widescreen = !nativeMovieViewport;
        originalClipLeft = clipLeft;
        originalClipRight = clipRight;
        background = field.Background.Select(tile => CreateTileRaster(tile, Vector2.Zero, prepareSoftware: allocateSoftwareFramebuffer)).ToArray();
        backgroundPublication = field.Background.Select(tile => tile.Texture).FirstOrDefault(texture => texture is not null);
        backgroundTextureGeneration = backgroundPublication?.Generation ?? 0;
        backgroundSources = background.Select(raster => raster.Tile.ResolvedImage).ToArray();
        backgroundIndex = new(field.Background);
        backgroundFileOrder = Enumerable.Range(0, background.Length).ToArray();
        backgroundLayers = field.Background.Select(tile => tile.Layer).Distinct().ToArray();
        backgroundDepthSlots = field.Background.Select(tile => tile.Z).Distinct().OrderDescending().Select((depth, slot) => (depth, slot)).ToDictionary(entry => entry.depth, entry => entry.slot);
        backgroundDepthHeads = new int[backgroundDepthSlots.Count];
        PrepareBackgroundRasters(EmptyScrollOffsets, null, Vector2.Zero);
    }

    public ITriangleRenderer? TriangleRenderer { get; set; }
    public Rgba32 ClearColor { get; init; } = new(0, 0, 0, 255);

    public int OutputWidth { get; }
    public int OutputHeight { get; }

    /// <summary>The returned reusable software framebuffer is valid until the next render and is empty when omitted at construction.</summary>
    public byte[] Render(IReadOnlyDictionary<int, int> backgroundStates, IEnumerable<ActorVisual> actors, TimeSpan elapsed, Vector3? backgroundShade = null, int cameraIndex = 0, IReadOnlyDictionary<int, Vector3>? backgroundModuleShades = null, bool backgroundVisible = true, IReadOnlySet<int>? hiddenBackgroundModules = null, IReadOnlyDictionary<int, Vector2>? backgroundScrollOffsets = null, Vector2 actorScrollOffset = default, FieldNativeBackgroundWrapFrame? nativeWrapFrame = null, sbyte drawingJitterX = 0, sbyte drawingJitterY = 0, IReadOnlyList<CardMarkerVisual>? cardMarkers = null, NativeDrawPointParticles? drawPointParticles = null, NativeDrawPointParticleTables? drawPointParticleTables = null, ushort? drawPointDisplayMask = null, NativeFadeDraw? fade = null, IReadOnlyDictionary<FieldBackgroundKey, bool>? backgroundVisibility = null, FieldBackgroundBlend? backgroundBlend = null, IReadOnlyDictionary<int, short>? backgroundLayerScales = null, IReadOnlyDictionary<BackgroundTile, bool>? backgroundTileVisibility = null, bool revealHiddenDrawPoint = false, IReadOnlyList<NativeFieldParticleSprite>? fieldParticles = null, PixelImage? fieldParticleTexture = null, DrawPointParticleBlend? drawPointBlend = null, FieldParticleBlend? fieldParticleBlend = null, FieldFadeSample? presentationFade = null)
    {
        editorActorFaces.Clear();
        RequireRenderTarget();
        presentationFade?.Validate();
        ActorVisual[] preparedActors = actors is ImmutableArray<ActorVisual> frozen && !frozen.IsDefault ? ImmutableCollectionsMarshal.AsArray(frozen)! : actors.ToArray();
        foreach (ActorVisual actor in preparedActors)
        {
            if (actor.Visible && (uint)actor.ModelId < field.Models.Count && field.Models[actor.ModelId] is { Bones.Count: > 0, Faces.Count: > 0 } && (actor.PolygonColor is not Vector3 color || !ValidRgb(color, whole: true)))
            {
                throw new NotSupportedException("Model drawing requires explicit primitive RGB bytes; shadow level or neutral defaults cannot replace them.");
            }
        }
        foreach (ActorVisual actor in preparedActors)
        {
            if (actor.PresentationPolygonColor is Vector3 color && !ValidRgb(color, whole: false))
            {
                throw new ArgumentOutOfRangeException(nameof(actors), "Presentation RGB must contain finite color channels.");
            }
        }
        IReadOnlyDictionary<int, Vector2> sourceOffsets = backgroundScrollOffsets ?? EmptyScrollOffsets;
        ValidateNativeWrapFrame(nativeWrapFrame, cameraIndex, actorScrollOffset, sourceOffsets);
        ValidateBackgroundBlend(backgroundBlend, cameraIndex);
        FieldBackgroundBlend? nextPresentationBlend = backgroundBlend is { Fraction: > 0 and < 1, Current.NativeWrap: not null } && !SameWrapFrame(backgroundBlend.Previous.NativeWrap, backgroundBlend.Current.NativeWrap) ? backgroundBlend : null;
        bool interpolationChanged = !SamePresentationBlend(presentationBackgroundBlend, nextPresentationBlend);
        Vector2 jitter = new(drawingJitterX, drawingJitterY);
        if (jitter != Vector2.Zero)
        {
            Vector2 nativeOrigin = drawingOrigin + field.GetCamera(cameraIndex).Pan + actorScrollOffset + jitter;
            if (!float.IsFinite(nativeOrigin.X) || !float.IsFinite(nativeOrigin.Y) || nativeOrigin.X != MathF.Truncate(nativeOrigin.X) || nativeOrigin.Y != MathF.Truncate(nativeOrigin.Y) || nativeOrigin.X is < -1024 or > 1023 || nativeOrigin.Y is < -1024 or > 1023)
            {
                throw new NotSupportedException("Native shaken drawing origin exceeds the proved signed11-bit E5 domain.");
            }
        }
        PrepareViewportSamples(new FieldBackgroundSample(sourceOffsets, actorScrollOffset, nativeWrapFrame, backgroundLayerScales), backgroundBlend, cameraIndex);
        PrepareBackgroundOffsets(sourceOffsets, backgroundBlend, ref actorScrollOffset, ref nativeWrapFrame, jitter);
        presentationBackgroundBlend = nextPresentationBlend;
        camera = field.GetCamera(cameraIndex);
        backgroundColor = backgroundShade ?? new Vector3(128);
        moduleColors = backgroundModuleShades;
        this.actorScrollOffset = actorScrollOffset + jitter;
        bool layoutChanged = UpdateHorizontalViewport(cameraIndex, actorScrollOffset) || backgroundHardwareLayout != (TriangleRenderer is not null);
        layoutChanged |= RefreshBackgroundTextures();
        if (!backgroundLayoutValid || interpolationChanged || layoutChanged || !SameBackgroundOffsets() || !SameWrapFrame(backgroundWrapFrame, nativeWrapFrame) || backgroundCameraIndex != cameraIndex || backgroundJitter != jitter || backgroundActorOffset != this.actorScrollOffset)
        {
            PrepareBackgroundRasters(pendingBackgroundScrollOffsets, nativeWrapFrame, jitter, cameraIndex);
            (this.backgroundScrollOffsets, pendingBackgroundScrollOffsets) = (pendingBackgroundScrollOffsets, this.backgroundScrollOffsets);
            backgroundWrapFrame = nativeWrapFrame;
            backgroundCameraIndex = cameraIndex;
            backgroundJitter = jitter;
            backgroundActorOffset = this.actorScrollOffset;
            backgroundHardwareLayout = TriangleRenderer is not null;
        }
        PrepareInspectionBackdrop(camera);
        if (CollectVisibleBackground())
        {
            RefreshBackgroundTextures(force: true);
            PrepareBackgroundRasters(this.backgroundScrollOffsets, nativeWrapFrame, jitter, cameraIndex);
            CollectVisibleBackground();
        }
        PrepareSceneView(camera, backgroundVisible);
        camera = InspectionCamera ?? camera;
        PrepareCustomScene();
        if (TriangleRenderer is not null)
        {
            TriangleRenderer.Begin(OutputWidth, OutputHeight, new Vector4(ClearColor.R, ClearColor.G, ClearColor.B, ClearColor.A) / 255);
        }
        else
        {
            MemoryMarshal.Cast<byte, Rgba32>(pixels.AsSpan()).Fill(ClearColor);
            Array.Fill(depth, float.PositiveInfinity);
        }
        try
        {
            PrepareLighting(preparedActors);
            DrawCustomScene(backdrop: true);
            FlushDeferredDraws();
            QueueLightingReceivers();
            PrepareSubtractivePalettes(visibleBackground);
            foreach (TileRaster raster in visibleBackground)
            {
                BackgroundTile tile = raster.Tile;
                if (InspectionCamera is not null)
                {
                    DrawInspectionBackdropTile(raster);
                    continue;
                }
                DrawTile(raster);
                if (tile.Blend && tile.BlendMode != MapBlendMode.None)
                {
                    QueueDraw(deferredTiles, tile.Z * 4f, raster);
                }
            }
            DrawCustomScene(backdrop: false);
            foreach (ActorVisual actor in preparedActors)
            {
                if (actor.Visible && (uint)actor.ModelId < field.Models.Count)
                {
                    DrawActorShadow(actor);
                    DrawActor(actor);
                }
            }
            if (cardMarkers is { Count: > 0 })
            {
                DrawCardMarkers(preparedActors, cardMarkers, elapsed);
            }
            PrepareFieldParticles(fieldParticles, fieldParticleTexture, fieldParticleBlend);
            PrepareDrawPointParticles(drawPointParticles, drawPointParticleTables, drawPointDisplayMask, revealHiddenDrawPoint, drawPointBlend);
            // Native45D080 draws opaque primitives before the translucent pass.
            // STP texels test the completed opaque/model depth without writing it.
            FlushDeferredDraws();
            foreach (DeferredSpark spark in revealedSparks)
            {
                DrawSpark(spark, revealed: true);
            }
            if (TriangleRenderer is not null)
            {
                SceneFadeComposite.Draw(TriangleRenderer, presentationFade ?? (fade is null ? null : FieldFadeSample.FromNative(fade)), OutputWidth, OutputHeight, WorldClip);
                TriangleRenderer.End();
            }
        }
        finally
        {
            ClearDeferredDraws();
            revealedSparks.Clear();
        }
        return pixels;

        bool CollectVisibleBackground()
        {
            bool paletteImagesChanged = false;
            visibleBackground.Clear();
            foreach (int head in backgroundDepthHeads)
            {
                for (int index = head; index >= 0; index = renderBackground[index].PreviousAtDepth)
                {
                    TileRaster raster = renderBackground[index];
                    BackgroundTile tile = raster.Tile;
                    int state = backgroundStates.GetValueOrDefault(tile.AnimationId, -1);
                    bool selected = tile.Draw && (tile.AnimationId == 255 || tile.AnimationState == state);
                    if (backgroundTileVisibility?.TryGetValue(tile, out bool tileVisible) == true)
                    {
                        selected = tileVisible;
                    }
                    if (backgroundVisibility?.TryGetValue(new(tile.Layer, tile.AnimationId, tile.AnimationState), out bool overrideVisible) == true)
                    {
                        selected = overrideVisible;
                    }
                    if (!ShouldDrawBackgroundTiles || !backgroundVisible || hiddenBackgroundModules?.Contains(tile.AnimationId) == true || !selected)
                    {
                        continue;
                    }
                    paletteImagesChanged |= SelectNativePaletteImage(tile);
                    visibleBackground.Add(raster);
                }
            }
            return paletteImagesChanged;
        }
    }

    private static bool ValidRgb(Vector3 color, bool whole)
    {
        return Channel(color.X, whole) && Channel(color.Y, whole) && Channel(color.Z, whole);

        static bool Channel(float value, bool integral) => value is >= 0 and <= 255 && (!integral || value == MathF.Truncate(value));
    }

    private void RequireRenderTarget()
    {
        if (pixels.Length == 0 && TriangleRenderer is null)
        {
            throw new InvalidOperationException("Rendering without a software framebuffer requires a triangle renderer.");
        }
    }

    private long? wrapResourceRevision;
    private ValidatedWrapFrame currentWrapValidation;
    private ValidatedWrapFrame previousWrapValidation;

    // Only the owning GameWorld binds a pinned resource and its catalog revision.
    // Standalone rendering callers still validate their independently supplied assets.
    internal void UsePinnedBackgroundRevision(long revision)
    {
        if (wrapResourceRevision != revision)
        {
            wrapResourceRevision = revision;
            currentWrapValidation = default;
            previousWrapValidation = default;
        }
    }

    private readonly record struct ValidatedWrapFrame(FieldNativeBackgroundWrapFrame? Frame, int CameraIndex, Vector2 ActorOffset)
    {
        public bool Matches(FieldNativeBackgroundWrapFrame frame, int cameraIndex, Vector2 actorOffset) =>
            ReferenceEquals(Frame, frame) && CameraIndex == cameraIndex && ActorOffset == actorOffset;
    }

    private bool WrapOffsetsMatch(IReadOnlyDictionary<int, Vector2> offsets, Vector2 actorOffset)
    {
        int entries = 0;
        foreach (int layer in backgroundLayers)
        {
            if (offsets.TryGetValue(layer, out Vector2 offset))
            {
                entries++;
            }
            if (offset != actorOffset)
            {
                return false;
            }
        }
        return entries == offsets.Count;
    }

    private void ValidateNativeWrapFrame(FieldNativeBackgroundWrapFrame? frame, int cameraIndex, Vector2 actorOffset, IReadOnlyDictionary<int, Vector2> offsets)
    {
        if (frame is null)
        {
            return;
        }
        if (wrapResourceRevision.HasValue && (currentWrapValidation.Matches(frame, cameraIndex, actorOffset) || previousWrapValidation.Matches(frame, cameraIndex, actorOffset)) && WrapOffsetsMatch(offsets, actorOffset))
        {
            return;
        }
        if (frame.NativeNormalVersion is not (1 or 2) || !FieldNativeNormalBackgroundWrap.Validate(field, cameraIndex, actorOffset, offsets, frame))
        {
            throw new NotSupportedException("Native tile wrapping requires the current normal or linear contract, original periods, camera center and shared drawing offset.");
        }
        if (wrapResourceRevision.HasValue)
        {
            previousWrapValidation = currentWrapValidation;
            currentWrapValidation = new(frame, cameraIndex, actorOffset);
        }
    }

    private static bool SameWrapFrame(FieldNativeBackgroundWrapFrame? first, FieldNativeBackgroundWrapFrame? second)
    {
        if (first is null || second is null)
        {
            return first is null && second is null;
        }
        return first.NativeNormalVersion == second.NativeNormalVersion && first.FieldId == second.FieldId && first.ProgramHash == second.ProgramHash && first.Left == second.Left && first.Right == second.Right && first.Top == second.Top && first.Bottom == second.Bottom && first.Layers.SequenceEqual(second.Layers) && (first.LayerCurrents.IsDefault == second.LayerCurrents.IsDefault && (first.LayerCurrents.IsDefault || first.LayerCurrents.SequenceEqual(second.LayerCurrents)));
    }

    private void PrepareBackgroundRasters(IReadOnlyDictionary<int, Vector2> offsets, FieldNativeBackgroundWrapFrame? frame, Vector2 jitter, int cameraIndex = 0)
    {
        backgroundLayoutValid = false;
        renderBackground.Clear();
        Array.Fill(backgroundDepthHeads, -1);
        FieldBounds screen = field.Information is { ScreenBounds.Count: > 0 } information ? information.ScreenBounds[0] : new FieldBounds(0, NativeDrawingHeight, Width, 0);
        int halfWidth = (screen.Right - screen.Left) / 2;
        int halfHeight = (screen.Bottom - screen.Top) / 2;
        int previousDepth = BeginBackgroundDepth();
        IReadOnlyList<int> candidates = BackgroundCandidates(offsets, frame, 0, halfWidth, halfHeight, jitter);
        for (int candidate = 0; candidate < candidates.Count; candidate++)
        {
            BackgroundTile tile = background[candidates[candidate]].Tile;
            Vector2 scrollOffset = offsets.GetValueOrDefault(tile.Layer);
            if (TryPresentationPlacement(tile, out Vector2 presentationOrigin))
            {
                scrollOffset += presentationOrigin - new Vector2(tile.X, tile.Y);
            }
            else if (frame is not null && FindWrapLayer(frame, tile.Layer) is { } layer)
            {
                if (tile.X is < short.MinValue or > short.MaxValue || tile.Y is < short.MinValue or > short.MaxValue)
                {
                    throw new NotSupportedException("Native wrapped tile origin exceeds its original signed-word coordinates.");
                }
                FieldNativeBackgroundTileOrigin? origin = FieldNativeBackgroundTileProbe.Relocate((short)tile.X, (short)tile.Y, layer, frame);
                if (origin is not FieldNativeBackgroundTileOrigin placed)
                {
                    continue;
                }
                scrollOffset += new Vector2(placed.X - tile.X, placed.Y - tile.Y);
            }
            // 475480 culls raw origins against C-PAN+[-192,176] / [-144,128]
            // before assigning CLUT depths. C and PAN cancel against the
            // common DRAWENV displacement; shake never enters this window.
            Vector2 originInWindow = new Vector2(tile.X, tile.Y) + scrollOffset - jitter;
            if (originInWindow.X <= -halfWidth - 32 || originInWindow.X >= halfWidth + 16 || originInWindow.Y <= -halfHeight - 32 || originInWindow.Y >= halfHeight + 16)
            {
                continue;
            }
            AddBackgroundRaster(tile, scrollOffset, BackgroundDepth(tile, ref previousDepth));
        }
        AddWidescreenBackgroundRasters(offsets, frame, jitter, cameraIndex);
        backgroundLayoutValid = true;
    }

    private IReadOnlyList<int> BackgroundCandidates(IReadOnlyDictionary<int, Vector2> offsets, FieldNativeBackgroundWrapFrame? frame, float center, int halfWidth, int halfHeight, Vector2 jitter)
    {
        // Wrapped and interpolated origins can move across spatial buckets or have several copies.
        // Keep their MAP order and authoritative relocation path.
        return frame is not null || viewportCurrent?.NativeWrap is not null ? backgroundFileOrder : backgroundIndex.Find(offsets, center - halfWidth - 32, center + halfWidth + 16, -halfHeight - 32, halfHeight + 16, jitter);
    }

    private int BeginBackgroundDepth()
    {
        layoutPalettes.Clear();
        if (background.Length == 0)
        {
            return 0;
        }
        // 475480 seeds the first MAP depth/CLUT before scanning, even if its origin is culled.
        BackgroundTile first = background[0].Tile;
        layoutPalettes.Add(first.PackedPalette, 0);
        return first.Z;
    }

    private float BackgroundDepth(BackgroundTile tile, ref int previousDepth)
    {
        if (tile.Z != previousDepth)
        {
            layoutPalettes.Clear();
            previousDepth = tile.Z;
        }
        if (!layoutPalettes.TryGetValue(tile.PackedPalette, out int order))
        {
            order = layoutPalettes.Count;
            if (order >= 16)
            {
                throw new NotSupportedException("Native MAP depth group exceeds its sixteen CLUT slots.");
            }
            layoutPalettes.Add(tile.PackedPalette, order);
        }
        // Original PC quad depth is proportional to 16*MAPZ+CLUT ordinal.
        // Model camera Z uses four units per MAP ordering-table slot.
        return tile.Z * 4f + order / 4f;
    }

    private void AddBackgroundRaster(BackgroundTile tile, Vector2 offset, float depth, int? left = null, int? right = null)
    {
        int slot = backgroundDepthSlots[tile.Z];
        // 45C870 prepends to the OT slot; 45D310 traverses that chain.
        int previous = backgroundDepthHeads[slot];
        backgroundDepthHeads[slot] = renderBackground.Count;
        renderBackground.Add(CreateTileRaster(tile, offset, left: left, right: right, depth: depth) with { PreviousAtDepth = previous });
    }

    private TileRaster CreateTileRaster(BackgroundTile tile, Vector2 scrollOffset, bool prepareSoftware = false, int? left = null, int? right = null, float depth = 0)
    {
        int rasterLeft = left ?? originalClipLeft;
        int rasterRight = right ?? originalClipRight;
        Vector4 clip = new(rasterLeft, clipTop, rasterRight, clipBottom);
        // Transform both MAP corners so adjacent tiles submit exactly the same shared edge.
        Vector2 origin = new(ProjectBackgroundX(tile.X, scrollOffset.X), offsetY + (tile.Y + drawingOrigin.Y + scrollOffset.Y) * verticalScale);
        Vector2 end = new(ProjectBackgroundX(tile.X + 16, scrollOffset.X), offsetY + (tile.Y + 16 + drawingOrigin.Y + scrollOffset.Y) * verticalScale);
        Vector2 samplingSize = new(16 * scale, 16 * verticalScale);
        TileRaster raster = new(tile, [], []) { Origin = origin, End = end, SamplingSize = samplingSize, Clip = clip, Depth = depth, SourceWidth = ResolveBackgroundImage(tile).Width, SourceHeight = ResolveBackgroundImage(tile).Height };
        return pixels.Length > 0 && (TriangleRenderer is null || prepareSoftware) ? PrepareSoftwareTileRaster(raster, scrollOffset, rasterLeft, rasterRight) : raster;
    }

    private float ProjectBackgroundX(int x, float scrollOffset)
    {
        return HorizontalOrigin + (x + drawingOrigin.X + scrollOffset) * scale;
    }

    private TileRaster PrepareSoftwareTileRaster(TileRaster raster, Vector2 scrollOffset, int rasterLeft, int rasterRight)
    {
        BackgroundTile tile = raster.Tile;
        // Cover sample centers in [origin, origin + 16). Adjacent MAP tiles
        // share an edge, so fractional scaling must not blend that row twice.
        int startX = Math.Clamp((int)MathF.Ceiling(raster.Origin.X - 0.5f), rasterLeft, rasterRight);
        int startY = Math.Clamp((int)MathF.Ceiling(raster.Origin.Y - 0.5f), clipTop, clipBottom);
        int endX = Math.Clamp((int)MathF.Ceiling(raster.End.X - 0.5f), rasterLeft, rasterRight);
        int endY = Math.Clamp((int)MathF.Ceiling(raster.End.Y - 0.5f), clipTop, clipBottom);
        RasterRun[] columns = CreateRuns(startX, endX, destinationX =>
        {
            float logicalX = (destinationX + 0.5f - HorizontalOrigin) / scale - tile.X - drawingOrigin.X - scrollOffset.X;
            return Math.Clamp((int)(logicalX * raster.SourceWidth / 16), 0, raster.SourceWidth - 1);
        });
        RasterRun[] rows = CreateRuns(startY, endY, destinationY =>
        {
            float logicalY = (destinationY + 0.5f - offsetY) / verticalScale - tile.Y - drawingOrigin.Y - scrollOffset.Y;
            return Math.Clamp((int)(logicalY * raster.SourceHeight / 16), 0, raster.SourceHeight - 1);
        });
        return raster with { Columns = columns, Rows = rows };
    }

    private static RasterRun[] CreateRuns(int start, int end, Func<int, int> sourceIndex)
    {
        List<RasterRun> runs = [];
        while (start < end)
        {
            int source = sourceIndex(start);
            int next = start + 1;
            while (next < end && sourceIndex(next) == source)
            {
                next++;
            }
            runs.Add(new RasterRun(start, next, source));
            start = next;
        }
        return runs.ToArray();
    }

    public SceneColorGrade ColorGrade { get; set; }

    private void DrawTile(TileRaster raster, bool translucentPass = false)
    {
        BackgroundTile tile = raster.Tile;
        PixelImage image = ResolveBackgroundImage(tile);
        bool subtractive = UsesSubtractivePalette(tile);
        if (subtractive && !translucentPass)
        {
            return;
        }
        // Native MAP byte 14 indexes the module RGB/frame array directly; 255 has no module.
        Vector3 shade = BackgroundTileShade(tile);
        float tileDepth = raster.Depth;
        if (TriangleRenderer is not null)
        {
            DrawGpuTile(raster, shade, translucentPass);
            return;
        }
        if (tile.PreparedColorLayer && tile.BlendMode == MapBlendMode.None)
        {
            if (!translucentPass)
            {
                DrawPreparedColorLayer(raster, shade);
            }
            return;
        }
        Span<uint> packedPixels = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
        foreach (RasterRun row in raster.Rows)
        {
            int sourceRow = row.Source * image.Width;
            foreach (RasterRun column in raster.Columns)
            {
                Rgba32 color = subtractive ? SubtractiveColor(tile, image, sourceRow + column.Source) : Shade(image.Pixels[sourceRow + column.Source], shade);
                if (color.A == 0)
                {
                    continue;
                }
                MapBlendMode blend = subtractive || tile.Blend && color.A == 128 ? tile.BlendMode : MapBlendMode.None;
                if (translucentPass != (blend != MapBlendMode.None))
                {
                    continue;
                }
                if (blend is MapBlendMode.None or MapBlendMode.Average)
                {
                    color = ColorGrade.Apply(color);
                }
                uint packed = BitConverter.IsLittleEndian ? (uint)(color.R | color.G << 8 | color.B << 16 | 255 << 24) : (uint)(color.R << 24 | color.G << 16 | color.B << 8 | 255);
                for (int y = row.Start; y < row.End; y++)
                {
                    int index = y * OutputWidth + column.Start;
                    int length = column.End - column.Start;
                    if (!translucentPass)
                    {
                        if (tileDepth == tile.Z * 4f)
                        {
                            // The nearest CLUT ordinal cannot fail against
                            // any earlier far-to-near background primitive.
                            packedPixels.Slice(index, length).Fill(packed);
                            depth.AsSpan(index, length).Fill(tileDepth);
                            continue;
                        }
                        for (int x = 0; x < length; x++)
                        {
                            // Native PC ZFUNC is LESSEQUAL. A later palette
                            // group must not overwrite an earlier group's Z.
                            if (tileDepth <= depth[index + x])
                            {
                                packedPixels[index + x] = packed;
                                depth[index + x] = tileDepth;
                            }
                        }
                    }
                    else
                    {
                        for (int x = 0; x < length; x++)
                        {
                            if (tileDepth <= depth[index + x])
                            {
                                if (subtractive)
                                {
                                    WriteSubtractivePixel(index + x, color.A);
                                }
                                else
                                {
                                    WritePixel(index + x, color, blend);
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    private readonly record struct RasterRun(int Start, int End, int Source);
    private readonly record struct TileRaster(BackgroundTile Tile, RasterRun[] Columns, RasterRun[] Rows)
    {
        public int SourceWidth { get; init; } = Tile.ResolvedImage.Width;
        public int SourceHeight { get; init; } = Tile.ResolvedImage.Height;
        public float Depth { get; init; }
        public int PreviousAtDepth { get; init; }
        public Vector2 Origin { get; init; }
        public Vector2 End { get; init; }
        public Vector2 SamplingSize { get; init; }
        public Vector4 Clip { get; init; }
    }

    private void DrawActor(ActorVisual actor)
    {
        FieldModel model = field.Models[actor.ModelId];
        if (model.Bones.Count == 0)
        {
            return;
        }
        if (AppearanceProvider is { } provider)
        {
            int character = provider.FieldCharacter(model.MainCharacterSourceId);
            if (provider.HasCharacter(character))
            {
                DrawAppearance(actor, model, provider, character);
                return;
            }
        }
        LitActorPose? preparedPose = effectiveLighting is not null ? litActorPoses.GetValueOrDefault(actor.ObjectId) : null;
        ReadOnlySpan<Vector3> pose = preparedPose is not null ? preparedPose.World : ActorPose(model, actor, ActorSpringBoneTransforms(model, actor)).Span;
        Matrix4x4 modelToField = actor.ModelToField();
        if (projected.Length < pose.Length)
        {
            projected = new ProjectedPoint[pose.Length];
        }
        for (int i = 0; i < pose.Length; i++)
        {
            if (actor.AdditionalControlDisabled && model.IsAdditionalControlVertex(i))
            {
                // Native model flag0x20 clears the declared additional group's projection and depth.
                projected[i] = default;
                continue;
            }
            Vector3 native = pose[i];
            Vector3 world = preparedPose is not null ? native : Vector3.Transform(native, modelToField);
            projected[i] = ProjectFieldWorld(world);
        }
        int faceIndex = -1;
        foreach (ModelFace face in model.Faces)
        {
            faceIndex++;
            // Native 533920/533A90 reject the back face using the first three projected vertices, before splitting a quad.
            if (Edge(projected[face.Vertices[0]], projected[face.Vertices[1]], projected[face.Vertices[2]].X, projected[face.Vertices[2]].Y) > 0)
            {
                continue;
            }
            (PixelImage texture, Vector2 textureScale) = model.ResolveFaceTexture(face, actor.RegisteredTextures);
            if (CaptureEditorPicking)
            {
                RecordEditorActorFace(actor.ObjectId, face, 0, 1, 2, texture, textureScale);
                if (face.Quad)
                {
                    RecordEditorActorFace(actor.ObjectId, face, 1, 3, 2, texture, textureScale);
                }
            }
            bool transparent = face.SemiTransparent || actor.PrimitiveTransparencyEnabled;
            if (!transparent && effectiveLighting is not null && litActorPoses.TryGetValue(actor.ObjectId, out LitActorPose? lit))
            {
                DrawLitModelTriangle(actor, face, lit, faceIndex, 0, 1, 2, texture, textureScale);
                if (face.Quad)
                {
                    DrawLitModelTriangle(actor, face, lit, faceIndex, 1, 3, 2, texture, textureScale);
                }
                continue;
            }
            DrawModelTriangle(projected[face.Vertices[0]], projected[face.Vertices[1]], projected[face.Vertices[2]], face.TextureCoordinates[0] * textureScale, face.TextureCoordinates[1] * textureScale, face.TextureCoordinates[2] * textureScale, texture, actor.PresentationPolygonColor ?? actor.PolygonColor!.Value, transparent, projected[face.Vertices[0]].Depth, face.VertexColors?[0], face.VertexColors?[1], face.VertexColors?[2]);
            if (face.Quad)
            {
                DrawModelTriangle(projected[face.Vertices[1]], projected[face.Vertices[3]], projected[face.Vertices[2]], face.TextureCoordinates[1] * textureScale, face.TextureCoordinates[3] * textureScale, face.TextureCoordinates[2] * textureScale, texture, actor.PresentationPolygonColor ?? actor.PolygonColor!.Value, transparent, projected[face.Vertices[0]].Depth, face.VertexColors?[1], face.VertexColors?[3], face.VertexColors?[2]);
            }
        }
    }

    private void DrawAppearance(ActorVisual actor, FieldModel model, ICrossoverAppearance provider, int character)
    {
        if (!characterHeights.TryGetValue(actor.ModelId, out float height))
        {
            Vector3[] neutral = model.Pose(0, 0);
            height = neutral.Max(point => point.Z) - neutral.Min(point => point.Z);
            characterHeights.Add(actor.ModelId, height);
        }
        CrossoverMotion motion = actor.AnimationId switch
        {
            1 => CrossoverMotion.Walking,
            2 => CrossoverMotion.Running,
            _ => CrossoverMotion.Standing
        };
        CrossoverActorMesh mesh = provider.Sample(character, motion, (long)actor.AnimationFrame);
        Matrix4x4 toField = mesh.Fit(height) * Matrix4x4.CreateRotationX(-MathF.PI / 2) * Matrix4x4.CreateRotationZ(-MathF.PI / 2) * Matrix4x4.CreateTranslation(0, 0, actor.RootTranslationZ) * actor.ModelToField();
        foreach (CrossoverActorPart part in mesh.Parts)
        {
            PixelImage texture = part.Material.Texture ?? UntexturedSurface;
            Vector2 size = new(texture.Width, texture.Height);
            if (projected.Length < part.Positions.Length)
            {
                projected = new ProjectedPoint[part.Positions.Length];
            }
            for (int i = 0; i < part.Positions.Length; i++)
            {
                projected[i] = ProjectFieldWorld(Vector3.Transform(part.Positions[i], toField));
            }
            for (int i = 0; i < part.Indices.Length; i += 3)
            {
                int a = part.Indices[i];
                int b = part.Indices[i + 1];
                int c = part.Indices[i + 2];
                DrawModelTriangle(projected[a], projected[b], projected[c], part.Uvs[a] * size, part.Uvs[b] * size, part.Uvs[c] * size, texture, actor.PresentationPolygonColor ?? actor.PolygonColor!.Value, actor.PrimitiveTransparencyEnabled || part.Material.Blend != TriangleBlend.Replace, projected[a].Depth, part.Color(a), part.Color(b), part.Color(c));
            }
        }
    }

    private void DrawModelTriangle(ProjectedPoint a, ProjectedPoint b, ProjectedPoint c, Vector2 uvA, Vector2 uvB, Vector2 uvC, PixelImage texture, Vector3 polygonColor, bool transparent, float orderingDepth, Vector4? colorA = null, Vector4? colorB = null, Vector4? colorC = null)
    {
        if (transparent)
        {
            QueueTranslucentModelTriangle(a, b, c, uvA, uvB, uvC, texture, polygonColor, orderingDepth, colorA, colorB, colorC);
        }
        else
        {
            Triangle(a, b, c, uvA, uvB, uvC, texture, polygonColor, false, colorA, colorB, colorC);
        }
    }

    private void QueueTranslucentModelTriangle(ProjectedPoint a, ProjectedPoint b, ProjectedPoint c, Vector2 uvA, Vector2 uvB, Vector2 uvC, PixelImage texture, Vector3 polygonColor, float orderingDepth, Vector4? colorA, Vector4? colorB, Vector4? colorC)
    {
        // Native 532A40 selects ABR1 and sets STP on every nonzero model CLUT entry.
        // 45D080 traverses the shared ordering table again after all opaque drawing.
        QueueDraw(deferredModelTriangles, MathF.Floor(orderingDepth / 4) * 4, new(a, b, c, uvA, uvB, uvC, texture, polygonColor, colorA, colorB, colorC));
    }

    private ProjectedPoint ToViewport(ProjectedPoint point)
    {
        // FieldCamera.Project retains its 320x240 diagnostic canvas origin.
        // Remove that origin before applying the native shared DRAWENV origin.
        return new ProjectedPoint(HorizontalOrigin + (point.X - 160 + drawingOrigin.X + actorScrollOffset.X) * scale, offsetY + (point.Y - 120 + drawingOrigin.Y + actorScrollOffset.Y) * verticalScale, point.Depth);
    }

    private void Triangle(ProjectedPoint a, ProjectedPoint b, ProjectedPoint c, Vector2 uvA, Vector2 uvB, Vector2 uvC, PixelImage texture, Vector3 polygonColor, bool primitiveTransparencyEnabled, Vector4? colorA = null, Vector4? colorB = null, Vector4? colorC = null)
    {
        if (OutsideWorldDepth(a.Depth) || OutsideWorldDepth(b.Depth) || OutsideWorldDepth(c.Depth))
        {
            return;
        }
        float area = Edge(a, b, c.X, c.Y);
        if (Math.Abs(area) < 0.001f)
        {
            return;
        }
        if (TriangleRenderer is not null)
        {
            TriangleMaterial material = GpuMaterial(texture, primitiveTransparencyEnabled ? TriangleBlend.Add : TriangleBlend.Replace, !primitiveTransparencyEnabled, ModelSampling) with
            {
                DepthComparison = primitiveTransparencyEnabled ? TriangleDepthComparison.LessEqual : TriangleDepthComparison.Less,
                PerspectiveDepth = !OrthographicScene,
                ClipRectangle = WorldClip,
                ColorGrade = primitiveTransparencyEnabled ? default : ColorGrade
            };
            Vector4 color = new(polygonColor / 128, 1);
            Vector2 size = new(texture.Width, texture.Height);
            TriangleRenderer.Draw(GpuVertex(a, uvA / size, color * (colorA ?? Vector4.One), perspective: !OrthographicScene), GpuVertex(b, uvB / size, color * (colorB ?? Vector4.One), perspective: !OrthographicScene), GpuVertex(c, uvC / size, color * (colorC ?? Vector4.One), perspective: !OrthographicScene), material);
            return;
        }
        int minX = Math.Max((int)MathF.Floor(Math.Min(a.X, Math.Min(b.X, c.X))), clipLeft);
        int maxX = Math.Min((int)MathF.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))), clipRight - 1);
        int minY = Math.Max((int)MathF.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))), clipTop);
        int maxY = Math.Min((int)MathF.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))), clipBottom - 1);
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                float wA = Edge(b, c, x + 0.5f, y + 0.5f) / area;
                float wB = Edge(c, a, x + 0.5f, y + 0.5f) / area;
                float wC = primitiveTransparencyEnabled ? Edge(a, b, x + 0.5f, y + 0.5f) / area : 1 - wA - wB;
                if (wA < 0 || wB < 0 || wC < 0)
                {
                    continue;
                }
                if (primitiveTransparencyEnabled && ((wA == 0 && !OwnsRasterEdge(b, c, area)) || (wB == 0 && !OwnsRasterEdge(c, a, area)) || (wC == 0 && !OwnsRasterEdge(a, b, area))))
                {
                    continue;
                }
                float depthA = wA / a.Depth;
                float depthB = wB / b.Depth;
                float depthC = wC / c.Depth;
                float inverseDepth = depthA + depthB + depthC;
                float z = 1 / inverseDepth;
                int index = y * OutputWidth + x;
                if (primitiveTransparencyEnabled ? z > depth[index] : z >= depth[index])
                {
                    continue;
                }
                Vector2 uv = (uvA * depthA + uvB * depthB + uvC * depthC) / inverseDepth;
                Rgba32 color = Shade(SampleTexture(texture, uv), polygonColor);
                if (colorA is { } first && colorB is { } second && colorC is { } third)
                {
                    Vector4 tint = first * wA + second * wB + third * wC;
                    color = new Rgba32((byte)Math.Clamp(color.R * tint.X, 0, 255), (byte)Math.Clamp(color.G * tint.Y, 0, 255), (byte)Math.Clamp(color.B * tint.Z, 0, 255), (byte)Math.Clamp(color.A * tint.W, 0, 255));
                }
                if (color.A == 0)
                {
                    continue;
                }
                WritePixel(index, primitiveTransparencyEnabled ? color : ColorGrade.Apply(color), primitiveTransparencyEnabled ? MapBlendMode.Add : MapBlendMode.None);
                if (!primitiveTransparencyEnabled)
                {
                    depth[index] = z;
                }
            }
        }
    }

    private static bool OwnsRasterEdge(ProjectedPoint start, ProjectedPoint end, float area)
    {
        if (area < 0)
        {
            (start, end) = (end, start);
        }
        return end.Y > start.Y || (end.Y == start.Y && end.X < start.X);
    }

    private Rgba32 SampleTexture(PixelImage texture, Vector2 uv)
    {
        int u = Math.Clamp((int)MathF.Floor(uv.X), 0, texture.Width - 1);
        int v = Math.Clamp((int)MathF.Floor(uv.Y), 0, texture.Height - 1);
        Rgba32[] texels = texture.Pixels;
        Rgba32 coverage = texels[v * texture.Width + u];
        if (modelTextureSampling == ModelTextureSampling.Nearest || coverage.A == 0)
        {
            return coverage;
        }
        // Smooth RGB treats integer source UVs as texel centers; cutout coverage stays at the original point sample.
        float x = Math.Clamp(uv.X, 0, texture.Width - 1);
        float y = Math.Clamp(uv.Y, 0, texture.Height - 1);
        int left = (int)x;
        int top = (int)y;
        int right = Math.Min(left + 1, texture.Width - 1);
        int bottom = Math.Min(top + 1, texture.Height - 1);
        float horizontal = x - left;
        float vertical = y - top;
        int topRow = top * texture.Width;
        int bottomRow = bottom * texture.Width;
        Vector4 first = Premultiplied(texels[topRow + left]);
        Vector4 second = Premultiplied(texels[topRow + right]);
        Vector4 third = Premultiplied(texels[bottomRow + left]);
        Vector4 fourth = Premultiplied(texels[bottomRow + right]);
        Vector4 color = Vector4.Lerp(Vector4.Lerp(first, second, horizontal), Vector4.Lerp(third, fourth, horizontal), vertical);
        // Keep the original cutout coverage and exclude transparent texel RGB from interpolation.
        return new Rgba32((byte)Math.Clamp(MathF.Round(color.X / color.W), 0, 255), (byte)Math.Clamp(MathF.Round(color.Y / color.W), 0, 255), (byte)Math.Clamp(MathF.Round(color.Z / color.W), 0, 255), coverage.A);
    }

    private static Vector4 Premultiplied(Rgba32 color)
    {
        float alpha = color.A / 255f;
        return new Vector4(color.R * alpha, color.G * alpha, color.B * alpha, alpha);
    }

    private static float Edge(ProjectedPoint a, ProjectedPoint b, float x, float y) => (x - a.X) * (b.Y - a.Y) - (y - a.Y) * (b.X - a.X);

    private static Rgba32 Shade(Rgba32 color, Vector3 level)
    {
        if (level == new Vector3(128))
        {
            return color;
        }
        return new Rgba32((byte)Math.Clamp(color.R * level.X / 128, 0, 255), (byte)Math.Clamp(color.G * level.Y / 128, 0, 255), (byte)Math.Clamp(color.B * level.Z / 128, 0, 255), color.A);
    }

    private void WritePixel(int index, Rgba32 color, MapBlendMode blend)
    {
        int destination = index * 4;
        if (blend == MapBlendMode.None)
        {
            pixels[destination] = color.R;
            pixels[destination + 1] = color.G;
            pixels[destination + 2] = color.B;
            pixels[destination + 3] = 255;
            return;
        }
        pixels[destination] = Blend(pixels[destination], color.R, blend);
        pixels[destination + 1] = Blend(pixels[destination + 1], color.G, blend);
        pixels[destination + 2] = Blend(pixels[destination + 2], color.B, blend);
        pixels[destination + 3] = 255;
    }

    private static byte Blend(byte destination, byte source, MapBlendMode mode)
    {
        int value = mode switch
        {
            MapBlendMode.Average => (destination + source) / 2,
            MapBlendMode.Add => destination + source,
            MapBlendMode.Subtract => destination - source,
            MapBlendMode.QuarterAdd => destination + source / 4,
            _ => source
        };
        return (byte)Math.Clamp(value, 0, 255);
    }
}
