using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Vector4N = System.Numerics.Vector4;

namespace Memoria.FF8;

internal readonly record struct GpuTriangleBatchMetrics(long Draws, long Vertices, long VertexUploads, long TextureCapacity, long MaterialChanges, long PrimitiveKindChanges, long Capacity, long Capture, long End, long Other)
{
    internal GpuTriangleBatchMetrics Since(GpuTriangleBatchMetrics start)
    {
        return new(Draws - start.Draws, Vertices - start.Vertices, VertexUploads - start.VertexUploads, TextureCapacity - start.TextureCapacity, MaterialChanges - start.MaterialChanges, PrimitiveKindChanges - start.PrimitiveKindChanges, Capacity - start.Capacity, Capture - start.Capture, End - start.End, Other - start.Other);
    }
}

/// <summary>Ordered hardware triangle rasterizer; scene decoding remains in the shared rendering library.</summary>
public sealed partial class GpuTriangleRenderer : ITriangleRenderer, ILineRenderer, IFramebufferCaptureRenderer, IFramebufferTextureRenderer, IBattlePcFramebufferCaptureRenderer, IBattlePcFramebufferTailRenderer, IWorldTerrainRenderer, IFieldLightingRenderer, IDisposable
{
    internal enum FlushReason { Other, TextureCapacity, MaterialChange, PrimitiveKindChange, Capacity, Capture, End }

    internal readonly record struct GpuTriangleBatch(int First, int Count, PrimitiveType Kind, TriangleMaterial Material, int BindingStart, int BindingCount, FlushReason Reason);

    private readonly HashSet<PixelImage> presentedTextureImages = new(ReferenceEqualityComparer.Instance);
    internal IReadOnlyCollection<PixelImage> PresentedTextureImages => presentedTextureImages;
    private readonly GraphicsDevice device;
    private readonly Effect effect;
    private readonly ConditionalWeakTable<PixelImage, LinkedListNode<CachedTexture>> textures = new();
    private readonly Dictionary<VersionedBlockKey, LinkedListNode<CachedTexture>> versionedBlockTextures = [];
    private readonly LinkedList<CachedTexture> recentTextures = new();
    private readonly int maximumCachedTextures;
    private readonly long maximumCachedTextureBytes;
    private readonly bool retainVersionedBlocks;
    private long cachedTextureBytes;
    private long cachedVersionedBlockBytes;
    private Texture2D? transientTexture;
    private Rgba32[] textureUploadPixels = [];
    private Color[] captureColors = [];
    private RenderTarget2D? centreCaptureTarget;
    private Effect? centreCaptureEffect;
    private SpriteBatch? centreCaptureBatch;
    private readonly record struct CachedTexture(WeakReference<PixelImage> Image, Texture2D Texture, long Bytes, bool Orphaned = false, TextureRegionUpdates? Updates = null, long Revision = 0, bool BlockCompressed = false, VersionedBlockKey? BlockKey = null);
    private readonly record struct VersionedBlockKey(object FileVersion, int MipIndex);
    private readonly Dictionary<(TriangleBlend, bool, bool, bool), BlendState> blends = [];
    private readonly Dictionary<(TriangleDepthComparison, bool), DepthStencilState> depths = [];
    private const int MaximumStreamVertices = 32768;
    private const int MaximumStreamBatches = 2048;
    private const int MaximumBatchTextures = 8;
    private const int DetailSlot = MaximumBatchTextures - 1;
    private const int FieldShadowTextureSlot = 8;
    private const int TouchedTextureSlots = 11;
    private static readonly string[] TextureNames = ["SourceTexture", "SourceTexture1", "SourceTexture2", "SourceTexture3", "SourceTexture4", "SourceTexture5", "SourceTexture6", "SourceTexture7"];
    private static readonly string[] TextureSizeNames = ["TextureSize", "TextureSize1", "TextureSize2", "TextureSize3", "TextureSize4", "TextureSize5", "TextureSize6", "TextureSize7"];
    private GpuVertex[] vertices;
    private readonly GpuScreenVertex[]? screenVertices;
    private bool streamNeedsExtendedVertices;
    private readonly GpuTriangleBatch[] batches = new GpuTriangleBatch[MaximumStreamBatches];
    private readonly PixelImage?[] bindings = new PixelImage?[MaximumStreamBatches * MaximumBatchTextures];
    private readonly TriangleSampler[] bindingSamplers = new TriangleSampler[MaximumStreamBatches * MaximumBatchTextures];
    private readonly Texture?[] previousTextures = new Texture?[TouchedTextureSlots];
    private readonly SamplerState?[] previousSamplers = new SamplerState?[TouchedTextureSlots];
    private readonly Texture?[] captureTextures = new Texture?[TouchedTextureSlots];
    private readonly SamplerState?[] captureSamplers = new SamplerState?[TouchedTextureSlots];
    private int bindingCount;
    private int firstPendingBinding;
    private long pendingTextureBytes;
    private DynamicVertexBuffer? streamBuffer;
    private DynamicVertexBuffer? screenStreamBuffer;
    private readonly HashSet<PixelImage> dynamicUploads = new(ReferenceEqualityComparer.Instance);
    private TriangleMaterial pendingMaterial;
    private PrimitiveType pendingPrimitiveType;
    private int vertexCount;
    private int firstPendingVertex;
    private int batchCount;
    private RenderTargetBinding[] previousTargets = [];
    private Viewport previousViewport;
    private RenderTarget2D? target;
    private RenderTarget2D? workingTarget;
    private int targetSampleRequest;
    private int workingTargetSampleRequest;
    private bool active;
    private int width;
    private int height;
    private const int MaximumCachedTextures = 512;
    private const long MaximumCachedTextureBytes = 256L * 1024 * 1024;
    private const long MaximumBattleCachedTextureBytes = 1024L * 1024 * 1024;

    public GpuTriangleRenderer(GraphicsDevice device) : this(device, MaximumCachedTextures, MaximumCachedTextureBytes)
    {
    }

    internal static GpuTriangleRenderer CreateBattleRenderer(GraphicsDevice device)
    {
        return new GpuTriangleRenderer(device, MaximumCachedTextures, MaximumBattleCachedTextureBytes, compactScreenGeometry: true, retainVersionedBlocks: true);
    }

    internal GpuTriangleRenderer(GraphicsDevice device, int maximumCachedTextures, long maximumCachedTextureBytes, TimeProvider? terrainClock = null, bool compactScreenGeometry = false, bool retainVersionedBlocks = false)
    {
        if (maximumCachedTextures < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumCachedTextures));
        }
        if (maximumCachedTextureBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumCachedTextureBytes));
        }
        this.device = device;
        this.maximumCachedTextures = maximumCachedTextures;
        this.maximumCachedTextureBytes = maximumCachedTextureBytes;
        this.retainVersionedBlocks = retainVersionedBlocks;
        this.terrainClock = terrainClock ?? TimeProvider.System;
        screenVertices = compactScreenGeometry ? new GpuScreenVertex[MaximumStreamVertices] : null;
        vertices = compactScreenGeometry ? [] : new GpuVertex[MaximumStreamVertices];
        effect = EmbeddedEffect.Load(device, "Triangles");
        device.DeviceReset += ResetDeviceResources;
        device.DeviceResetting += ResetNativePcTail;
    }

    public RenderTarget2D Target => target ?? throw new InvalidOperationException("No scene has been rendered.");
    internal Guid TelemetryOwnerId { get; } = Guid.NewGuid();
    internal long PresentationVersion { get; private set; }
    internal bool IsCurrentPresentation(long version) => PresentationVersion == version && target is { IsDisposed: false };
    internal int FrameDrawCalls { get; private set; }
    internal int FrameReadbacks { get; private set; }
    internal int FrameTextureUploads { get; private set; }
    internal long FrameTextureUploadBytes { get; private set; }
    internal bool ObserveTriangleBatches { get; set; }
    internal GpuTriangleBatchMetrics TriangleBatchMetrics { get; private set; }
    internal BattleRenderTraceTiming? BattleTrace { get; set; }
    internal long CachedTextureBytes => cachedTextureBytes;
    internal long TextureCacheBudget => maximumCachedTextureBytes;
    internal int? RequestedMsaaSamples { get; set; }
    internal int TargetSampleRequest => target is null ? 0 : targetSampleRequest;
    internal bool ReuseResolvedTarget { get; init; }
#if MEMORIA_VULKAN
    public bool SupportsNativePointAlternatePalette => false;
#else
    public bool SupportsNativePointAlternatePalette => true;
#endif

    internal void InvalidatePresentation()
    {
        PresentationVersion++;
    }

    public void Begin(int width, int height, Vector4N clearColor, float clearDepth = 1)
    {
        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.RasterBegin) ?? default;
        DrainDiscardedPublicationTextures();
        if (active)
        {
            throw new InvalidOperationException("A triangle scene is already active.");
        }
        if (width < 1 || height < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }
        int multiSampleCount = GraphicsDeviceSettings.EffectiveSceneMsaaSamples(device, RequestedMsaaSamples ?? GraphicsDeviceSettings.SceneMsaaSamples(device));
        if (ReuseResolvedTarget && workingTarget is null)
        {
            // The caller has submitted its previous presentation before drawing the next one.
            (workingTarget, target) = (target, null);
            workingTargetSampleRequest = targetSampleRequest;
        }
        // Native Direct3D 12 can allocate eight samples while MonoGame's wrapper reports four.
        // Reuse a target by the sample count passed to its constructor.
        if (workingTarget is null || workingTarget.Width != width || workingTarget.Height != height || workingTargetSampleRequest != multiSampleCount)
        {
            InvalidateFieldShadow();
            workingTarget?.Dispose();
            workingTarget = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24, multiSampleCount, RenderTargetUsage.PreserveContents);
            workingTargetSampleRequest = multiSampleCount;
        }
        if (this.width != width || this.height != height)
        {
            captureColors = [];
        }
        this.width = width;
        this.height = height;
        dynamicUploads.Clear();
        presentedTextureImages.Clear();
        nativePageUploadFrame++;
        ClearStream();
        FrameDrawCalls = 0;
        FrameReadbacks = 0;
        FrameTextureUploads = 0;
        FrameTextureUploadBytes = 0;
        FrameTerrainUploads = 0;
        terrainTimestamp = terrainClock.GetTimestamp();
        TrimTerrainBuffers();
        terrainView = null;
        previousTargets = device.GetRenderTargets();
        previousViewport = device.Viewport;
        for (int slot = 0; slot < TouchedTextureSlots; slot++)
        {
            previousTextures[slot] = device.Textures[slot];
            previousSamplers[slot] = device.SamplerStates[slot];
        }
        active = true;
        try
        {
            device.SetRenderTarget(workingTarget);
            device.Clear(ClearOptions.Target | ClearOptions.DepthBuffer, new Color(clearColor.X, clearColor.Y, clearColor.Z, clearColor.W), clearDepth, 0);
            device.RasterizerState = RasterizerState.CullNone;
            effect.Parameters["ViewportSize"].SetValue(new Vector2(width, height));
        }
        catch
        {
            Abort();
            throw;
        }
    }

    public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
    {
        if (!active)
        {
            throw new InvalidOperationException("Begin must precede Draw.");
        }
        int slot = PrepareBatch(PrimitiveType.TriangleList, material, 3, out Vector4 linearTint);
        if (screenVertices is not null && !streamNeedsExtendedVertices && !fieldShadowPass && material.FieldLighting == FieldLightingPass.None && IsScreenVertex(a) && IsScreenVertex(b) && IsScreenVertex(c))
        {
            screenVertices[vertexCount++] = new(a, slot, linearTint);
            screenVertices[vertexCount++] = new(b, slot, linearTint);
            screenVertices[vertexCount++] = new(c, slot, linearTint);
        }
        else
        {
            RequireExtendedVertices();
            vertices[vertexCount++] = new(a, slot, linearTint);
            vertices[vertexCount++] = new(b, slot, linearTint);
            vertices[vertexCount++] = new(c, slot, linearTint);
        }
    }

    public void DrawLine(in TriangleVertex a, in TriangleVertex b, in TriangleMaterial material)
    {
        if (!active)
        {
            throw new InvalidOperationException("Begin must precede DrawLine.");
        }
        int slot = PrepareBatch(PrimitiveType.LineList, material, 2, out Vector4 linearTint);
        if (screenVertices is not null && !streamNeedsExtendedVertices && !fieldShadowPass && material.FieldLighting == FieldLightingPass.None && IsScreenVertex(a) && IsScreenVertex(b))
        {
            screenVertices[vertexCount++] = new(a, slot, linearTint);
            screenVertices[vertexCount++] = new(b, slot, linearTint);
        }
        else
        {
            RequireExtendedVertices();
            vertices[vertexCount++] = new(a, slot, linearTint);
            vertices[vertexCount++] = new(b, slot, linearTint);
        }
    }

    private static bool IsScreenVertex(in TriangleVertex vertex)
    {
        return vertex.TextureScreenRectangle == System.Numerics.Vector4.Zero && vertex.TextureTexelRectangle == System.Numerics.Vector4.Zero
            && vertex.WorldPosition == System.Numerics.Vector3.Zero && vertex.WorldNormal == System.Numerics.Vector3.Zero;
    }

    private void RequireExtendedVertices()
    {
        if (screenVertices is null || streamNeedsExtendedVertices)
        {
            return;
        }
        // Keep the existing stream and material boundaries when an extended draw follows screen geometry.
        if (vertices.Length == 0)
        {
            vertices = new GpuVertex[MaximumStreamVertices];
        }
        for (int index = 0; index < vertexCount; index++)
        {
            vertices[index] = new(screenVertices[index]);
        }
        streamNeedsExtendedVertices = true;
    }

    public bool TryCaptureArgb(out uint[] pixels)
    {
        if (!active || workingTarget is null)
        {
            throw new InvalidOperationException("Active framebuffer capture requires a current triangle scene.");
        }
        Flush(FlushReason.Capture);
        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.Readback) ?? default;
        int pixelCount = checked(width * height);
        if (captureColors.Length != pixelCount)
        {
            captureColors = new Color[pixelCount];
        }
        Color[] colors = captureColors;
        Viewport viewport = device.Viewport;
        try
        {
            // Unbinding resolves multisampled color before readback. PreserveContents keeps the scene available for subsequent draws.
            device.SetRenderTarget(null);
            workingTarget.GetData(colors);
            RecordReadback(colors.Length);
        }
        catch (InvalidOperationException)
        {
            pixels = [];
            return false;
        }
        finally
        {
            device.SetRenderTarget(workingTarget);
            device.Viewport = viewport;
        }
        pixels = ConvertCaptureArgb(colors);
        return true;
    }

    public bool TryCaptureArgb(int sourceWidth, int sourceHeight, PixelBounds sourceBounds, int destinationWidth, int destinationHeight, out uint[] pixels)
    {
        bool succeeded = TryCaptureCentreColors(sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight, null, out Color[] colors);
        pixels = succeeded ? ConvertCaptureArgb(colors) : [];
        return succeeded;
    }

    public NativeBattlePcFramebufferCaptureState CaptureBattlePcFramebuffer(NativeBattlePcFramebufferCaptureState previous, NativeBattlePcFramebufferCaptureProfile profile, NativeBattlePcRenderViewport viewport)
    {
        profile.Validate();
        PixelBounds source = new(0, 0, width, height);
        if (viewport.X >= 0 && viewport.Y >= 0 && viewport.Width > 0 && viewport.Height > 0 && viewport.X <= profile.SurfaceWidth - viewport.Width && viewport.Y <= profile.SurfaceHeight - viewport.Height)
        {
            int size = NativeBattlePcFramebufferCaptureState.Size;
            Vector4 sampling = new(viewport.X << 16, viewport.Y << 16, (viewport.Width << 16) / size, (viewport.Height << 16) / size);
            if (!TryCaptureCentreColors(width, height, source, profile.SurfaceWidth, profile.SurfaceHeight, sampling, out Color[] sampled))
            {
                return previous;
            }
            return previous.CaptureSampledArgb<Color>(sampled, profile.Format, static color => (uint)(color.A << 24 | color.R << 16 | color.G << 8 | color.B));
        }
        // Signed and wrapping DWORD viewports retain the native linear surface semantics.
        if (!TryCaptureArgb(width, height, source, profile.SurfaceWidth, profile.SurfaceHeight, out uint[] surface))
        {
            return previous;
        }
        byte[] words = NativeBattlePcFramebufferCaptureState.EncodeArgbSurface(surface, profile);
        return previous.Capture56D530(words, profile.SurfaceWidth * 2, viewport, true);
    }

    private bool TryCaptureCentreColors(int sourceWidth, int sourceHeight, PixelBounds sourceBounds, int destinationWidth, int destinationHeight, Vector4? nativeSampling, out Color[] colors)
    {
        ValidateCentreCapture(sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight);
        int outputWidth = nativeSampling.HasValue ? NativeBattlePcFramebufferCaptureState.Size : destinationWidth;
        int outputHeight = nativeSampling.HasValue ? NativeBattlePcFramebufferCaptureState.Size : destinationHeight;
        PrepareCentreCapture(outputWidth, outputHeight);
        if (!TryRenderCentreCapture(sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight, nativeSampling, centreCaptureTarget!, readback: true))
        {
            colors = [];
            return false;
        }
        colors = captureColors;
        return true;
    }

    private Color[] ReadCentreCapture(RenderTarget2D captureTarget)
    {
        int pixelCount = checked(captureTarget.Width * captureTarget.Height);
        if (captureColors.Length != pixelCount)
        {
            captureColors = new Color[pixelCount];
        }
        captureTarget.GetData(captureColors);
        RecordReadback(pixelCount);
        return captureColors;
    }

    private void ValidateCentreCapture(int sourceWidth, int sourceHeight, PixelBounds sourceBounds, int destinationWidth, int destinationHeight)
    {
        if (!active || workingTarget is null)
        {
            throw new InvalidOperationException("Active framebuffer capture requires a current triangle scene.");
        }
        IFramebufferCaptureRenderer.ValidateCaptureBounds(sourceWidth, sourceHeight, sourceBounds, destinationWidth, destinationHeight);
        if (sourceWidth != width || sourceHeight != height)
        {
            throw new InvalidDataException("Framebuffer centre capture dimensions must identify the active raster target.");
        }
    }

    private bool TryRenderCentreCapture(int sourceWidth, int sourceHeight, PixelBounds sourceBounds, int destinationWidth, int destinationHeight, Vector4? nativeSampling, RenderTarget2D captureTarget, bool readback = false, FramebufferFormat format = FramebufferFormat.Rgba32, bool flipY = false)
    {
        ObjectDisposedException.ThrowIf(captureTarget.IsDisposed, captureTarget);
        Flush(FlushReason.Capture);
        UnbindTerrain();
        int outputWidth = captureTarget.Width;
        int outputHeight = captureTarget.Height;
        RenderTargetBinding[] savedTargets = device.GetRenderTargets();
        Viewport savedViewport = device.Viewport;
        Rectangle savedScissor = device.ScissorRectangle;
        BlendState savedBlend = device.BlendState;
        DepthStencilState savedDepth = device.DepthStencilState;
        RasterizerState savedRasterizer = device.RasterizerState;
        for (int slot = 0; slot < TouchedTextureSlots; slot++)
        {
            captureSamplers[slot] = device.SamplerStates[slot];
            captureTextures[slot] = device.Textures[slot];
        }
        IndexBuffer? savedIndices = device.Indices;
        try
        {
            // Unbinding resolves the same MSAA surface used by the full-size capture.
            device.SetRenderTarget(null);
            device.SetRenderTarget(captureTarget);
            device.Viewport = new(0, 0, outputWidth, outputHeight);
            device.ScissorRectangle = new(0, 0, outputWidth, outputHeight);
            centreCaptureEffect!.CurrentTechnique = centreCaptureEffect.Techniques[nativeSampling.HasValue ? "NativePcCapture" : "CentreCapture"];
            if (nativeSampling is { } sampling)
            {
                centreCaptureEffect.Parameters["CentreNativeViewport"].SetValue(sampling);
            }
            centreCaptureEffect.Parameters["CurrentTexture"].SetValue(workingTarget);
            centreCaptureEffect.Parameters["InverseSize"].SetValue(new Vector2(1f / sourceWidth, 1f / sourceHeight));
            centreCaptureEffect.Parameters["CentreBounds"].SetValue(new Vector4(sourceBounds.X, sourceBounds.Y, sourceBounds.Width, sourceBounds.Height));
            centreCaptureEffect.Parameters["CentreDestinationSize"].SetValue(new Vector2(destinationWidth, destinationHeight));
            centreCaptureEffect.Parameters["CentreOutput"].SetValue(new Vector2((int)format, flipY ? 1 : 0));
            centreCaptureBatch!.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.PointClamp, DepthStencilState.None, RasterizerState.CullNone, centreCaptureEffect);
            try
            {
                centreCaptureBatch.Draw(workingTarget!, new Rectangle(0, 0, outputWidth, outputHeight), Color.White);
            }
            finally
            {
                centreCaptureBatch.End();
            }
            device.Textures[0] = null;
            centreCaptureEffect.Parameters["CurrentTexture"].SetValue((Texture2D?)null);
            device.SetRenderTarget(null);
            if (readback)
            {
                // Native readback can end the graphics command list. Restore the scene bindings only after it finishes.
                using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.Readback) ?? default;
                ReadCentreCapture(captureTarget);
            }
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        finally
        {
            device.Textures[0] = null;
            centreCaptureEffect!.Parameters["CurrentTexture"].SetValue((Texture2D?)null);
            device.SetRenderTargets(savedTargets);
            device.Viewport = savedViewport;
            device.ScissorRectangle = savedScissor;
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
            }
            device.BlendState = savedBlend;
            device.DepthStencilState = savedDepth;
            device.RasterizerState = savedRasterizer;
            for (int slot = 0; slot < TouchedTextureSlots; slot++)
            {
                device.SamplerStates[slot] = captureSamplers[slot]!;
                device.Textures[slot] = captureTextures[slot];
            }
            Array.Clear(captureSamplers);
            Array.Clear(captureTextures);
            device.Indices = savedIndices;
            // SpriteBatch replaces the vertex stream. The next retained draw must bind it again.
            device.SetVertexBuffer(null);
        }
        return true;
    }

    private void PrepareCentreCapture(int width, int height)
    {
        PrepareCentreCaptureEffect();
        if (centreCaptureTarget is null || centreCaptureTarget.Width != width || centreCaptureTarget.Height != height)
        {
            centreCaptureTarget?.Dispose();
            centreCaptureTarget = new RenderTarget2D(device, width, height, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }
    }

    private void PrepareCentreCaptureEffect()
    {
        if (centreCaptureEffect is null)
        {
            centreCaptureEffect = EmbeddedEffect.Load(device, "FrameDifference");
            centreCaptureEffect.CurrentTechnique = centreCaptureEffect.Techniques["CentreCapture"];
        }
        centreCaptureBatch ??= new SpriteBatch(device);
    }

    private static uint[] ConvertCaptureArgb(Color[] colors)
    {
        uint[] pixels = new uint[colors.Length];
        NativeBattleTelemetry.Record(2004, NativeBattleTrafficKind.CpuCopyPayload, checked((long)colors.Length * 4));
        for (int index = 0; index < colors.Length; index++)
        {
            Color color = colors[index];
            pixels[index] = (uint)(color.A << 24 | color.R << 16 | color.G << 8 | color.B);
        }
        return pixels;
    }

    private int PrepareBatch(PrimitiveType kind, in TriangleMaterial source, int addedVertices, out Vector4 linearTint)
    {
        if (source.Framebuffer != null && source.Texture != null)
        {
            throw new ArgumentException("Only one base texture may be supplied.", nameof(source));
        }
        // The streamed vertex carries the exact flat tint, so adjacent lit faces can share their pipeline state.
        linearTint = source.ColorGrade.LinearTint is { } tint ? new Vector4(tint.X, tint.Y, tint.Z, 1) : Vector4.Zero;
        TriangleMaterial material = source with { ColorGrade = source.ColorGrade with { LinearTint = null } };
        bool full = vertexCount + addedVertices > MaximumStreamVertices;
        int slot = FindPendingTexture(material.Texture, material.Sampler);
        bool dynamicBoundary = pendingMaterial.DynamicTexture || material.DynamicTexture;
        bool perSlotSampler = screenVertices is not null && kind == PrimitiveType.TriangleList && !fieldShadowPass && !dynamicBoundary &&
            material.Texture is not null && material.FieldLighting == FieldLightingPass.None && material.SceneCoverage == SceneAlphaCoverage.Legacy &&
            material.NativeAlternatePaletteShift is null;
        bool compatible = dynamicBoundary ? pendingMaterial == material :
            (pendingMaterial with { Texture = material.Texture, Sampler = perSlotSampler ? material.Sampler : pendingMaterial.Sampler }) == material &&
            (pendingMaterial.Texture is null) == (material.Texture is null);
        // A compatible binding has already reserved its entire mip chain.
        // Avoid resolving texture metadata for every face in the same mesh.
        if (slot >= 0 && compatible && pendingPrimitiveType == kind && !full)
        {
            pendingMaterial = material;
            return slot;
        }

        long baseBytes = material.Texture is { } image ? RgbaTextureBytes(image) : 0;
        long bytes = baseBytes;
        int reserved = material.Detail == null ? 0 : 1;
        if (material.Detail is { } detail)
        {
            long auxiliary = RgbaTextureBytes(detail.Texture);
            if (material.Texture == null || material.SceneCoverage != SceneAlphaCoverage.Legacy || screenVertices != null || fieldShadowPass || material.FieldLighting != FieldLightingPass.None)
            {
                throw new NotSupportedException("Detail textures require the full unlit triangle stream and a base image.");
            }
            if (maximumCachedTextures < 2 || bytes + auxiliary > maximumCachedTextureBytes)
            {
                throw new InvalidOperationException("The base and detail textures exceed the texture cache budget.");
            }
            bytes += auxiliary;
        }
        int pendingBindings = bindingCount - firstPendingBinding;
        bool textureCapacity = material.Texture is not null && slot < 0 && pendingBindings > 0 &&
            (pendingBindings + reserved >= MaximumBatchTextures || pendingBindings + reserved >= maximumCachedTextures || bytes > maximumCachedTextureBytes - pendingTextureBytes);
        if (vertexCount > firstPendingVertex && (pendingPrimitiveType != kind || !compatible || full || textureCapacity))
        {
            FlushReason reason = pendingPrimitiveType != kind ? FlushReason.PrimitiveKindChange :
                !compatible ? FlushReason.MaterialChange : textureCapacity ? FlushReason.TextureCapacity : FlushReason.Capacity;
            CloseBatch(reason);
            if (full || dynamicBoundary || batchCount == batches.Length)
            {
                SubmitStream();
            }
            slot = -1;
        }
        pendingMaterial = material;
        pendingPrimitiveType = kind;
        if (material.Texture is not null && slot < 0)
        {
            slot = bindingCount - firstPendingBinding;
            bindings[bindingCount] = material.Texture;
            bindingSamplers[bindingCount++] = material.Sampler;
            pendingTextureBytes += baseBytes;
        }
        return Math.Max(0, slot);
    }

    private int FindPendingTexture(PixelImage? image, TriangleSampler sampler)
    {
        for (int index = firstPendingBinding; index < bindingCount; index++)
        {
            if (ReferenceEquals(bindings[index], image) && bindingSamplers[index] == sampler)
            {
                return index - firstPendingBinding;
            }
        }
        return -1;
    }

    private void Flush(FlushReason reason = FlushReason.Other)
    {
        CloseBatch(reason);
        SubmitStream();
    }

    private void CloseBatch(FlushReason reason)
    {
        if (vertexCount > firstPendingVertex)
        {
            batches[batchCount++] = new(firstPendingVertex, vertexCount - firstPendingVertex, pendingPrimitiveType, pendingMaterial, firstPendingBinding, bindingCount - firstPendingBinding, reason);
            firstPendingVertex = vertexCount;
            firstPendingBinding = bindingCount;
            pendingTextureBytes = 0;
        }
    }

    private void SubmitStream(GpuPcTailTexture? pcTail = null)
    {
        if (vertexCount == 0)
        {
            return;
        }
        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.RasterSubmit) ?? default;
        try
        {
            UnbindTerrain();
            bool compact = screenVertices is not null && !streamNeedsExtendedVertices;
            DynamicVertexBuffer buffer;
            if (compact)
            {
                screenStreamBuffer ??= new(device, screenVertices![0].VertexDeclaration, screenVertices.Length, BufferUsage.WriteOnly);
                screenStreamBuffer.SetData(screenVertices, 0, vertexCount, SetDataOptions.Discard);
                buffer = screenStreamBuffer;
            }
            else
            {
                streamBuffer ??= new(device, vertices[0].VertexDeclaration, vertices.Length, BufferUsage.WriteOnly);
                streamBuffer.SetData(vertices, 0, vertexCount, SetDataOptions.Discard);
                buffer = streamBuffer;
            }
            long bytes = checked((long)vertexCount * buffer.VertexDeclaration.VertexStride);
            NativeBattleTelemetry.Record(2001, NativeBattleTrafficKind.GpuUpload, bytes);
            if (BattleTrace is { } trace)
            {
                trace.Frame.VertexUploadBytes += bytes;
            }
            if (ObserveTriangleBatches)
            {
                TriangleBatchMetrics = TriangleBatchMetrics with { VertexUploads = TriangleBatchMetrics.VertexUploads + 1 };
            }
            device.SetVertexBuffer(buffer);
            for (int index = 0; index < batchCount; index++)
            {
                SubmitBatch(batches[index], compact, pcTail);
            }
        }
        finally
        {
            ClearStream();
            device.SetVertexBuffer(null);
        }
    }

    private void SubmitBatch(in GpuTriangleBatch batch, bool compact, GpuPcTailTexture? pcTail)
    {
        try
        {
            effect.CurrentTechnique = effect.Techniques[pcTail.HasValue ? compact ? "ScreenNativePcTailTechnique" : "NativePcTailTechnique" : fieldShadowPass ? "FieldShadowTechnique" : batch.Material.FieldLighting != FieldLightingPass.None ? "FieldLightingTechnique" : compact ? "ScreenTriangleTechnique" : "TriangleTechnique"];
            ReadOnlySpan<TriangleSampler> samplers = bindingSamplers.AsSpan(batch.BindingStart, batch.BindingCount);
            SamplerState sampler = ApplyMaterialState(batch.Material, pcTail.HasValue || batch.Material.Framebuffer != null, samplers);
            if (batch.Material.Detail is { } detail)
            {
                effect.CurrentTechnique = effect.Techniques["DetailTriangleTechnique"];
                effect.Parameters["DetailUv"].SetValue(new Vector4(detail.Scale.X, detail.Scale.Y, detail.Offset.X, detail.Offset.Y));
                effect.Parameters["DetailParameters"].SetValue(new Vector4(detail.Range, detail.Strength, detail.Brightness, detail.Luminance ? 1 : detail.ProjectedDepth ? -1 : 0));
                BindTexture(DetailSlot, detail.Texture, false);
            }
            if (pcTail is { } captured)
            {
                effect.Parameters["NativePcCaptureMaximum"].SetValue(captured.ChannelMaximum);
                effect.Parameters["NativePcCaptureDiffuse"].SetValue(captured.Diffuse);
                BindFramebuffer(captured.Texture);
            }
            else if (batch.Material.Framebuffer is { } framebuffer)
            {
                BindFramebuffer(GetTarget(framebuffer));
            }
            for (int slot = 0; slot < batch.BindingCount; slot++)
            {
                BindTexture(slot, bindings[batch.BindingStart + slot]!, batch.Material.DynamicTexture);
            }
            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                for (int slot = 0; slot < MaximumBatchTextures; slot++)
                {
                    device.SamplerStates[slot] = slot < samplers.Length && samplers[slot] != batch.Material.Sampler ? HardwareSampler(samplers[slot]) : sampler;
                }
                if (batch.Material.Detail != null)
                {
                    device.SamplerStates[DetailSlot] = HardwareSampler(batch.Material.Detail.Sampler);
                }
                if (!fieldShadowPass && fieldShadowTarget is not null)
                {
                    device.SamplerStates[FieldShadowTextureSlot] = SamplerState.PointClamp;
                }
                device.DrawPrimitives(batch.Kind, batch.First, batch.Count / (batch.Kind == PrimitiveType.LineList ? 2 : 3));
                FrameDrawCalls++;
                if (ObserveTriangleBatches)
                {
                    GpuTriangleBatchMetrics metrics = TriangleBatchMetrics;
                    TriangleBatchMetrics = metrics with
                    {
                        Draws = metrics.Draws + 1,
                        Vertices = metrics.Vertices + batch.Count,
                        TextureCapacity = metrics.TextureCapacity + (batch.Reason == FlushReason.TextureCapacity ? 1 : 0),
                        MaterialChanges = metrics.MaterialChanges + (batch.Reason == FlushReason.MaterialChange ? 1 : 0),
                        PrimitiveKindChanges = metrics.PrimitiveKindChanges + (batch.Reason == FlushReason.PrimitiveKindChange ? 1 : 0),
                        Capacity = metrics.Capacity + (batch.Reason == FlushReason.Capacity ? 1 : 0),
                        Capture = metrics.Capture + (batch.Reason == FlushReason.Capture ? 1 : 0),
                        End = metrics.End + (batch.Reason == FlushReason.End ? 1 : 0),
                        Other = metrics.Other + (batch.Reason == FlushReason.Other ? 1 : 0)
                    };
                }
            }
        }
        finally
        {
            ClearTextureBindings();
            // An image larger than the cache budget remains valid for its submitted batch.
            ReleaseTransientTexture();
        }
    }

    private void ClearStream()
    {
        Array.Clear(batches, 0, batchCount);
        Array.Clear(bindings, 0, bindingCount);
        batchCount = 0;
        bindingCount = 0;
        firstPendingBinding = 0;
        pendingTextureBytes = 0;
        vertexCount = 0;
        streamNeedsExtendedVertices = false;
        firstPendingVertex = 0;
        pendingMaterial = default;
    }

    private void ReleaseTransientTexture()
    {
        if (transientTexture is not { } oversized)
        {
            return;
        }
        transientTexture = null;
        try
        {
            UnbindTexture(oversized);
        }
        finally
        {
            oversized.Dispose();
        }
    }

    private void UnbindTexture(Texture2D texture)
    {
        for (int slot = 0; slot < MaximumBatchTextures; slot++)
        {
            if (ReferenceEquals(device.Textures[slot], texture))
            {
                device.Textures[slot] = null;
            }
            if (ReferenceEquals(effect.Parameters[TextureNames[slot]].GetValueTexture2D(), texture))
            {
                effect.Parameters[TextureNames[slot]].SetValue((Texture2D?)null);
            }
        }
    }

    private void ClearTextureBindings()
    {
        for (int slot = 0; slot < MaximumBatchTextures; slot++)
        {
            device.Textures[slot] = null;
            effect.Parameters[TextureNames[slot]].SetValue((Texture2D?)null);
        }
    }

    private SamplerState ApplyMaterial(in TriangleMaterial material)
    {
        SamplerState sampler = ApplyMaterialState(material);
        if (material.Texture is { } image)
        {
            BindTexture(0, image, material.DynamicTexture);
        }
        return sampler;
    }

    private void BindTexture(int slot, PixelImage image, bool dynamicTexture)
    {
        effect.Parameters[TextureNames[slot]].SetValue(Texture(image, dynamicTexture));
        effect.Parameters[TextureSizeNames[slot]].SetValue(new Vector2(image.Width, image.Height));
    }

    private SamplerState? bilinearClamp;
    private SamplerState? bilinearWrap;

    private SamplerState HardwareSampler(TriangleSampler sampler)
    {
        return sampler switch
        {
            TriangleSampler.CutoutLinearClamp or TriangleSampler.AlphaWeightedLinearClamp or TriangleSampler.PointClamp => SamplerState.PointClamp,
            TriangleSampler.PointWrap => SamplerState.PointWrap,
            TriangleSampler.LinearClamp or TriangleSampler.LinearLegacyClamp => SamplerState.LinearClamp,
            TriangleSampler.LinearWrap => SamplerState.LinearWrap,
            TriangleSampler.BilinearClamp => bilinearClamp ??= BilinearSampler(TextureAddressMode.Clamp),
            TriangleSampler.BilinearWrap => bilinearWrap ??= BilinearSampler(TextureAddressMode.Wrap),
            _ => throw new NotSupportedException("Unsupported triangle sampler.")
        };
    }

    private static SamplerState BilinearSampler(TextureAddressMode mode)
    {
        return new SamplerState
        {
            AddressU = mode,
            AddressV = mode,
            AddressW = mode,
            Filter = Microsoft.Xna.Framework.Graphics.TextureFilter.LinearMipPoint
        };
    }

    private static float TextureFilter(TriangleSampler sampler)
    {
        return sampler switch
        {
            TriangleSampler.CutoutLinearClamp => 1,
            TriangleSampler.AlphaWeightedLinearClamp => 2,
            TriangleSampler.LinearLegacyClamp => 3,
            _ => 0
        };
    }

    private SamplerState ApplyMaterialState(in TriangleMaterial material, bool hasDeviceTexture = false, ReadOnlySpan<TriangleSampler> samplers = default)
    {
        ApplyColorGradeState(material.ColorGrade);
        effect.Parameters["SceneSun"].SetValue(new Vector4(material.SceneSun.Direction.X, material.SceneSun.Direction.Y, material.SceneSun.Direction.Z, material.SceneSun.Strength));
        device.BlendState = Blend(material.Blend, material.ColorWrite, material.PreserveTargetAlpha, material.CompositeTargetAlpha);
        device.DepthStencilState = Depth(material.DepthComparison, material.DepthWrite);
        SamplerState sampler = HardwareSampler(material.Sampler);
        float multiplier = material.Blend == TriangleBlend.HalfAdd ? -1f : material.Blend == TriangleBlend.QuarterAdd ? 0.25f : 1;
        effect.Parameters["MaterialParameters"].SetValue(new Vector4(material.Texture is not null || hasDeviceTexture ? 1 : 0, material.TextureSelectsAlpha ? 1 : 0, material.AlphaMultiplier, material.DepthMapping == TriangleDepthMapping.Positive ? 1 : 0));
        effect.Parameters["ActorOpacityParameters"].SetValue(new Vector2(material.ActorOpacity, material.ActorOpacityReplacesAlpha ? 1 : 0));
        effect.Parameters["CoverageParameters"].SetValue(new Vector3(material.PremultiplyAlpha ? 1 : 0, material.MinimumCoveredColor, material.SignedAdd ? 1 : 0));
        effect.Parameters["AlphaParameters"].SetValue(new Vector4(material.MinimumAlpha, material.MaximumAlpha, material.MinimumReciprocalW, multiplier));
        float alternatePaletteScale = 0;
        if (material.NativeAlternatePaletteShift is byte paletteShift)
        {
            if (!SupportsNativePointAlternatePalette || paletteShift > 1 || material.Texture is null ||
                material.Sampler is not (TriangleSampler.PointClamp or TriangleSampler.PointWrap) || material.SceneCoverage != SceneAlphaCoverage.Legacy)
            {
                throw new NotSupportedException("The native alternate palette requires a supported point-sampled battle texture.");
            }
            alternatePaletteScale = 2 - paletteShift;
        }
        effect.Parameters["NativeAlternatePaletteScale"].SetValue(alternatePaletteScale);
        Span<float> textureFilters = stackalloc float[MaximumBatchTextures];
        textureFilters.Fill(TextureFilter(material.Sampler));
        for (int slot = 0; slot < samplers.Length; slot++)
        {
            textureFilters[slot] = TextureFilter(samplers[slot]);
        }
        effect.Parameters["TextureFilters0"].SetValue(new Vector4(textureFilters[0], textureFilters[1], textureFilters[2], textureFilters[3]));
        effect.Parameters["TextureFilters4"].SetValue(new Vector4(textureFilters[4], textureFilters[5], textureFilters[6], textureFilters[7]));
        TriangleFogProfile? fog = material.FogProfile;
        effect.Parameters["FogParameters"].SetValue(new Vector4(material.FogStart, material.FogEnd, material.PerspectiveDepth ? 1 : 0, fog == null ? 0 : 1 / fog.FocalLength));
        if (fog != null)
        {
            effect.Parameters["FogHeight"].SetValue(new Vector4(fog.VerticalAxis.X, fog.VerticalAxis.Y, fog.VerticalAxis.Z, fog.CameraHeight));
            effect.Parameters["FogRadial"].SetValue(new Vector3(fog.RadialRange.X, fog.RadialRange.Y, fog.HeightDensity * 0.5f));
        }
        effect.Parameters["DepthScale"].SetValue(material.DepthScale);
        effect.Parameters["CentroidTextureSampling"].SetValue(material.CentroidTextureSampling);
        effect.Parameters["FieldLightingPass"].SetValue((float)material.FieldLighting);
        effect.Parameters["SceneAlphaCoverage"].SetValue((float)material.SceneCoverage);
        effect.Parameters["SceneSampler"].SetValue(new Vector4(material.SceneSampler.WrapS, material.SceneSampler.WrapT, material.SceneSampler.MinFilter, material.SceneSampler.MagFilter));
        effect.Parameters["FogColor"].SetValue(new Vector3(material.FogColor.X, material.FogColor.Y, material.FogColor.Z));
        Vector4N clip = material.ClipRectangle ?? new Vector4N(0, 0, width, height);
        effect.Parameters["ClipRectangle"].SetValue(new Vector4(clip.X, clip.Y, clip.Z, clip.W));
        return sampler;
    }

    public void End()
    {
        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.RasterEnd) ?? default;
        if (!active)
        {
            throw new InvalidOperationException("No triangle scene is active.");
        }
        try
        {
            Flush(FlushReason.End);
        }
        finally
        {
            ClearStream();
            dynamicUploads.Clear();
            RestoreDevice();
        }
        (target, workingTarget) = (workingTarget, target);
        (targetSampleRequest, workingTargetSampleRequest) = (workingTargetSampleRequest, targetSampleRequest);
        PresentationVersion++;
        for (LinkedListNode<CachedTexture>? node = recentTextures.First; node is not null;)
        {
            LinkedListNode<CachedTexture>? next = node.Next;
            if (node.Value.BlockKey is null && !node.Value.Orphaned && !node.Value.Image.TryGetTarget(out _))
            {
                UnbindTexture(node.Value.Texture);
                node.Value = node.Value with { Orphaned = true };
            }
            node = next;
        }
    }

    /// <summary>Invalidate mutable source pixels explicitly before their next use.</summary>
    public void InvalidateTexture(PixelImage image)
    {
        Flush();
        PresentationVersion++;
        InvalidateNativePageUpload(image);
        if (textures.TryGetValue(image, out LinkedListNode<CachedTexture>? node))
        {
            RemoveCachedTexture(node);
        }
        else if (FindVersionedBlockTexture(ImageBlocks(image)) is { } compressed)
        {
            RemoveCachedTexture(compressed);
        }
    }

    private void RemoveCachedTexture(LinkedListNode<CachedTexture> node)
    {
        if (node.Value.BlockKey is { } key)
        {
            versionedBlockTextures.Remove(key);
            cachedVersionedBlockBytes -= node.Value.Bytes;
        }
        else if (node.Value.Image.TryGetTarget(out PixelImage? image))
        {
            textures.Remove(image);
        }
        recentTextures.Remove(node);
        cachedTextureBytes -= node.Value.Bytes;
        try
        {
            UnbindTexture(node.Value.Texture);
        }
        finally
        {
            node.Value.Texture.Dispose();
        }
    }

    private Texture2D Texture(PixelImage image, bool dynamicTexture)
    {
        presentedTextureImages.Add(image);
        if (retainVersionedBlocks && !dynamicTexture)
        {
            image = NativePageImage(image);
        }
        bool refresh = dynamicTexture && dynamicUploads.Add(image);
        if (battlePreloadTexture is not null && ReferenceEquals(battlePreloadImages[battlePreloadIndex], image))
        {
            // A draw arriving before preparation completes follows the normal upload path.
            SkipBattlePreloadImage();
        }
        if (textures.TryGetValue(image, out LinkedListNode<CachedTexture>? node) && node.Value.BlockCompressed && (refresh || image.HasExposedPixels || TextureRegionUpdates.Find(image) is not null))
        {
            RemoveCachedTexture(node);
            node = null;
        }
        TextureRegionUpdates? changes = null;
        Bc7TextureLevel? source = null;
        if (node is null)
        {
            changes = TextureRegionUpdates.Find(image);
            if (!refresh && changes is null)
            {
                source = Bc7TextureLevel.Find(image);
                node = FindVersionedBlockTexture(source);
            }
        }
        if (node is not null)
        {
            recentTextures.Remove(node);
            recentTextures.AddLast(node);
            CachedTexture cached = node.Value;
            long revision = cached.Updates?.Revision ?? 0;
            if (refresh || cached.Revision != revision)
            {
                if (!refresh && cached.Updates is { } updates && cached.Revision + 1 == revision)
                {
                    UploadTextureRegions(cached.Texture, image, updates.Regions);
                }
                else
                {
                    UploadTexture(cached.Texture, image);
                }
                node.Value = cached with { Revision = revision };
            }
            return cached.Texture;
        }
        Texture2D? texture = source is null ? null : CreateBlockTexture(image, source);
        bool blockCompressed = texture is not null;
        Bc7TextureLevel? retainedBlocks = blockCompressed ? source : null;
        long bytes = blockCompressed ? source!.Blocks.Length : RgbaTextureBytes(image);
        bool cacheable = bytes <= maximumCachedTextureBytes;
        Rgba32[]? decodedPixels = null;
        if (!blockCompressed && !dynamicTexture && cacheable && source is not null && GetVersionedBlockKey(source).HasValue)
        {
            // An RGBA upload can still own the exact immutable file level. Keep the writable image closed.
            decodedPixels = source.DecodePixels();
            if (ReferenceEquals(ImageBlocks(image), source))
            {
                retainedBlocks = source;
            }
            else
            {
                decodedPixels = null;
            }
        }
        if (retainedBlocks is null && cacheable && FindOrphanedTexture(image.Width, image.Height) is { } reusable && reusable.Value.Bytes == bytes)
        {
            Texture2D retained = reusable.Value.Texture;
            try
            {
                WeakReference<PixelImage> owner = new(image);
                UnbindTexture(retained);
                UploadTexture(retained, image);
                textures.Add(image, reusable);
                reusable.Value = new(owner, retained, bytes, Updates: changes, Revision: changes?.Revision ?? 0);
                recentTextures.Remove(reusable);
                recentTextures.AddLast(reusable);
                return retained;
            }
            catch
            {
                textures.Remove(image);
                RemoveCachedTexture(reusable);
                throw;
            }
        }
        if (cacheable)
        {
            if (BattlePreloadPendingBytes > maximumCachedTextureBytes - bytes)
            {
                SkipBattlePreloadImage();
            }
            MakeTextureCacheRoom(bytes + BattlePreloadPendingBytes, GetVersionedBlockKey(retainedBlocks) is null ? 0 : bytes);
        }
        if (texture is null)
        {
            texture = CreateRgbaTexture(image);
            try
            {
                UploadTexture(texture, image, decodedPixels);
            }
            catch
            {
                texture.Dispose();
                throw;
            }
        }
        if (cacheable)
        {
            RememberTexture(image, texture, bytes, retainedBlocks, changes, blockCompressed);
        }
        else
        {
            // Oversized images bypass retention instead of changing accepted rendering inputs.
            transientTexture = texture;
        }
        return texture;
    }

    private void MakeTextureCacheRoom(long bytes, long incomingVersionedBlockBytes = 0)
    {
        while (recentTextures.Count >= maximumCachedTextures || cachedTextureBytes > maximumCachedTextureBytes - bytes)
        {
            RemoveCachedTexture(FindTextureCacheVictim(incomingVersionedBlockBytes));
        }
    }

    private Texture2D CreateRgbaTexture(PixelImage image)
    {
        return new Texture2D(device, image.Width, image.Height, TextureMipmaps.Get(image).Count != 0, SurfaceFormat.Color);
    }

    private static void UploadMipmaps(Texture2D texture, PixelImage image)
    {
        if (texture.LevelCount == 1)
        {
            return;
        }

        IReadOnlyList<PixelImage> levels = TextureMipmaps.Get(image);
        for (int i = 0; i < levels.Count; i++)
        {
            Rgba32[] pixels = levels[i].Pixels;
            texture.SetData(i + 1, null, pixels, 0, pixels.Length);
        }
    }

    private int PreloadTextureRows(Texture2D texture, PixelImage image, int budget, ref int level, ref int row, Rgba32[]? decodedPixels = null)
    {
        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.TextureUpload) ?? default;
        if (previousShadowTextures.ContainsKey(image))
        {
            InvalidateFieldShadow();
        }

        int uploaded = 0;
        while (level < texture.LevelCount)
        {
            PixelImage source = level == 0 ? image : TextureMipmaps.Get(image)[level - 1];
            int rowBytes = source.Width * 4;
            int rows = Math.Min(source.Height - row, (budget - uploaded) / rowBytes);
            if (rows == 0)
            {
                break;
            }

            Rgba32[] pixels = level == 0 && decodedPixels != null ? decodedPixels : source.Pixels;
            texture.SetData(level, new Rectangle(0, row, source.Width, rows), pixels, row * source.Width, rows * source.Width);
            RecordTextureUpload(rows * rowBytes);
            uploaded += rows * rowBytes;
            row += rows;
            if (row == source.Height)
            {
                level++;
                row = 0;
            }
        }
        return uploaded;
    }

    private void UploadTexture(Texture2D texture, PixelImage image, Rgba32[]? decodedPixels = null)
    {
        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.TextureUpload) ?? default;
        if (previousShadowTextures.ContainsKey(image))
        {
            InvalidateFieldShadow();
        }
        if (!image.HasExposedPixels && BattlePositionedTexture.Find(image) is { } positioned)
        {
            PixelImage source = positioned.Source;
            int count = source.Width * source.Height;
            texture.SetData(0, new Rectangle(positioned.X, positioned.Y, source.Width, source.Height), source.Pixels, 0, count);
            RecordTextureUpload((long)count * 4);
            return;
        }
        if (decodedPixels is null && BattleSceneCaptureTexture.TryPrepareUpload(image, ref textureUploadPixels, out int pixelCount))
        {
            texture.SetData(0, null, textureUploadPixels, 0, pixelCount);
            RecordTextureUpload((long)pixelCount * 4);
            return;
        }
        Rgba32[] pixels = decodedPixels ?? image.Pixels;
        texture.SetData(pixels);
        UploadMipmaps(texture, image);
        RecordTextureUpload(RgbaTextureBytes(image));
    }

    private void UploadTextureRegions(Texture2D texture, PixelImage image, ReadOnlySpan<TexturePixelRegion> regions)
    {
        using BattleRenderTraceTiming.Scope timing = BattleTrace?.Measure(BattleRenderTracePhase.TextureUpload) ?? default;
        if (previousShadowTextures.ContainsKey(image))
        {
            InvalidateFieldShadow();
        }
        foreach (TexturePixelRegion region in regions)
        {
            int length = region.Width * region.Height;
            Rectangle bounds = new(region.X, region.Y, region.Width, region.Height);
            int offset = region.Y * image.Width + region.X;
            if (region.Width == image.Width || region.Height == 1)
            {
                texture.SetData(0, bounds, image.Pixels, offset, length);
            }
            else
            {
                if (textureUploadPixels.Length < length)
                {
                    textureUploadPixels = new Rgba32[length];
                }
                for (int row = 0; row < region.Height; row++)
                {
                    image.Pixels.AsSpan(offset + row * image.Width, region.Width).CopyTo(textureUploadPixels.AsSpan(row * region.Width, region.Width));
                }
                texture.SetData(0, bounds, textureUploadPixels, 0, length);
            }
            RecordTextureUpload(checked((long)length * 4));
        }
    }

    private void RecordTextureUpload(long bytes)
    {
        NativeBattleTelemetry.Record(2002, NativeBattleTrafficKind.GpuUpload, bytes);
        FrameTextureUploads++;
        FrameTextureUploadBytes += bytes;
        if (BattleTrace is { } trace)
        {
            trace.Frame.TextureUploadCount++;
            trace.Frame.TextureUploadBytes += bytes;
        }
    }

    private void RecordReadback(int pixelCount)
    {
        FrameReadbacks++;
        long bytes = checked((long)pixelCount * 4);
        NativeBattleTelemetry.Record(2003, NativeBattleTrafficKind.GpuReadback, bytes);
        if (BattleTrace is { } trace)
        {
            trace.Frame.ReadbackCount++;
            trace.Frame.ReadbackBytes += bytes;
        }
    }

    private LinkedListNode<CachedTexture>? FindOrphanedTexture(int width, int height)
    {
        for (LinkedListNode<CachedTexture>? node = recentTextures.First; node is not null; node = node.Next)
        {
            if (!node.Value.BlockCompressed && !node.Value.BlockKey.HasValue && !node.Value.Image.TryGetTarget(out _) && !node.Value.Texture.IsDisposed && node.Value.Texture.Width == width && node.Value.Texture.Height == height && node.Value.Texture.Format == SurfaceFormat.Color)
            {
                return node;
            }
        }
        return null;
    }

    private BlendState Blend(TriangleBlend blend, bool colorWrite, bool preserveTargetAlpha, bool compositeTargetAlpha)
    {
        if (!Enum.IsDefined(blend))
        {
            throw new NotSupportedException("Unsupported triangle blend equation.");
        }
        if (blends.TryGetValue((blend, colorWrite, preserveTargetAlpha, compositeTargetAlpha), out BlendState? state))
        {
            return state;
        }
        state = new BlendState
        {
            ColorSourceBlend = blend is TriangleBlend.Alpha or TriangleBlend.AlphaAdd or TriangleBlend.AlphaSubtract or TriangleBlend.HalfAdd or TriangleBlend.SourceAlphaBoth ? Microsoft.Xna.Framework.Graphics.Blend.SourceAlpha : Microsoft.Xna.Framework.Graphics.Blend.One,
            ColorDestinationBlend = blend switch
            {
                TriangleBlend.Replace => Microsoft.Xna.Framework.Graphics.Blend.Zero,
                TriangleBlend.SourceAlphaBoth or TriangleBlend.OneSourceAlpha => Microsoft.Xna.Framework.Graphics.Blend.SourceAlpha,
                TriangleBlend.Alpha or TriangleBlend.HalfAdd or TriangleBlend.PremultipliedAlpha => Microsoft.Xna.Framework.Graphics.Blend.InverseSourceAlpha,
                TriangleBlend.Screen => Microsoft.Xna.Framework.Graphics.Blend.InverseSourceColor,
                _ => Microsoft.Xna.Framework.Graphics.Blend.One
            },
            ColorBlendFunction = blend is TriangleBlend.Subtract or TriangleBlend.AlphaSubtract ? BlendFunction.ReverseSubtract : BlendFunction.Add,
            AlphaSourceBlend = preserveTargetAlpha ? Microsoft.Xna.Framework.Graphics.Blend.Zero : Microsoft.Xna.Framework.Graphics.Blend.One,
            AlphaDestinationBlend = preserveTargetAlpha ? Microsoft.Xna.Framework.Graphics.Blend.One : compositeTargetAlpha ? Microsoft.Xna.Framework.Graphics.Blend.InverseSourceAlpha : Microsoft.Xna.Framework.Graphics.Blend.Zero,
            ColorWriteChannels = colorWrite ? ColorWriteChannels.All : ColorWriteChannels.None
        };
        blends.Add((blend, colorWrite, preserveTargetAlpha, compositeTargetAlpha), state);
        return state;
    }

    private DepthStencilState Depth(TriangleDepthComparison comparison, bool write)
    {
        if (depths.TryGetValue((comparison, write), out DepthStencilState? state))
        {
            return state;
        }
        state = new DepthStencilState
        {
            DepthBufferEnable = true,
            DepthBufferWriteEnable = write,
            DepthBufferFunction = comparison switch
            {
                TriangleDepthComparison.Always => CompareFunction.Always,
                TriangleDepthComparison.Less => CompareFunction.Less,
                TriangleDepthComparison.LessEqual => CompareFunction.LessEqual,
                TriangleDepthComparison.Greater => CompareFunction.Greater,
                TriangleDepthComparison.GreaterEqual => CompareFunction.GreaterEqual,
                TriangleDepthComparison.Equal => CompareFunction.Equal,
                _ => throw new NotSupportedException("Unsupported triangle depth comparison.")
            }
        };
        depths.Add((comparison, write), state);
        return state;
    }

    public void Abort()
    {
        ClearStream();
        dynamicUploads.Clear();
        try
        {
            if (active)
            {
                ClearTextureBindings();
            }
            ReleaseTransientTexture();
        }
        finally
        {
            if (active)
            {
                RestoreDevice();
            }
        }
    }

    private void RestoreDevice()
    {
        try
        {
            UnbindTerrain();
            effect.Parameters["FieldShadowTexture"].SetValue((Texture2D?)null);
            device.Textures[FieldShadowTextureSlot] = null;
            device.SetRenderTargets(previousTargets);
            device.Viewport = previousViewport;
            for (int slot = 0; slot < TouchedTextureSlots; slot++)
            {
                device.Textures[slot] = previousTextures[slot] is { IsDisposed: false } texture ? texture : null;
                device.SamplerStates[slot] = previousSamplers[slot] ?? SamplerState.PointWrap;
            }
        }
        finally
        {
            active = false;
            Array.Clear(previousTextures);
            Array.Clear(previousSamplers);
        }
    }

    public void Dispose()
    {
        CancelBattleTexturePreload();
        CancelFieldBackgroundPreload();
        ClearNativePageUploads();
        DrainDiscardedPublicationTextures();
        Abort();
        DisposeNativePcTail();
        ReleaseRenderTargets();
        centreCaptureTarget?.Dispose();
        centreCaptureEffect?.Dispose();
        centreCaptureBatch?.Dispose();
        bilinearClamp?.Dispose();
        bilinearWrap?.Dispose();
        streamBuffer?.Dispose();
        screenStreamBuffer?.Dispose();
        DisposeTerrainBuffers();
        foreach (CachedTexture cached in recentTextures)
        {
            UnbindTexture(cached.Texture);
            cached.Texture.Dispose();
        }
        DisposeColorGrade();
        effect.Dispose();
        device.DeviceReset -= ResetDeviceResources;
        device.DeviceResetting -= ResetNativePcTail;
        ReleaseFieldShadowTarget();
        foreach (BlendState blend in blends.Values)
        {
            blend.Dispose();
        }
        foreach (DepthStencilState depth in depths.Values)
        {
            depth.Dispose();
        }
        textures.Clear();
        versionedBlockTextures.Clear();
        recentTextures.Clear();
        cachedTextureBytes = 0;
        cachedVersionedBlockBytes = 0;
        captureColors = [];
        active = false;
    }

    private readonly struct GpuScreenVertex : IVertexType
    {
        private static readonly VertexDeclaration Declaration = new(new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0), new VertexElement(12, VertexElementFormat.Vector4, VertexElementUsage.Color, 0), new VertexElement(28, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 0), new VertexElement(40, VertexElementFormat.Single, VertexElementUsage.TextureCoordinate, 7), new VertexElement(44, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 8));

        internal readonly Vector3 Position;
        internal readonly Vector4 Color;
        internal readonly Vector3 Uv;
        internal readonly float TextureSlot;
        internal readonly Vector4 LinearTint;

        public VertexDeclaration VertexDeclaration => Declaration;

        public GpuScreenVertex(in TriangleVertex vertex, int slot, Vector4 linearTint)
        {
            Position = new(vertex.Position.X, vertex.Position.Y, vertex.Depth);
            Color = new(vertex.Color.X, vertex.Color.Y, vertex.Color.Z, vertex.Color.W);
            Uv = new(vertex.Uv.X * vertex.ReciprocalW, vertex.Uv.Y * vertex.ReciprocalW, vertex.ReciprocalW);
            TextureSlot = slot;
            LinearTint = linearTint;
        }
    }

    private readonly struct GpuVertex : IVertexType
    {
        private static readonly VertexDeclaration Declaration = new(new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0), new VertexElement(12, VertexElementFormat.Vector4, VertexElementUsage.Color, 0), new VertexElement(28, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 0), new VertexElement(40, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 2), new VertexElement(56, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 3), new VertexElement(72, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 5), new VertexElement(84, VertexElementFormat.Vector3, VertexElementUsage.TextureCoordinate, 6), new VertexElement(96, VertexElementFormat.Single, VertexElementUsage.TextureCoordinate, 7), new VertexElement(100, VertexElementFormat.Vector4, VertexElementUsage.TextureCoordinate, 8));
        private readonly Vector3 position;
        private readonly Vector4 color;
        private readonly Vector3 uv;
        private readonly Vector4 textureScreenRectangle;
        private readonly Vector4 textureTexelRectangle;
        private readonly Vector3 worldPosition;
        private readonly Vector3 worldNormal;
        private readonly float textureSlot;
        private readonly Vector4 linearTint;
        public VertexDeclaration VertexDeclaration => Declaration;
        public GpuVertex(in GpuScreenVertex vertex)
        {
            position = vertex.Position;
            color = vertex.Color;
            uv = vertex.Uv;
            textureScreenRectangle = Vector4.Zero;
            textureTexelRectangle = Vector4.Zero;
            worldPosition = Vector3.Zero;
            worldNormal = Vector3.Zero;
            textureSlot = vertex.TextureSlot;
            linearTint = vertex.LinearTint;
        }

        public GpuVertex(in TriangleVertex vertex, int slot, Vector4 linearTint)
        {
            this.linearTint = linearTint;
            textureSlot = slot;
            position = new Vector3(vertex.Position.X, vertex.Position.Y, vertex.Depth);
            if (vertex.TextureScreenRectangle.Z > 0)
            {
                // Point-sampled rectangles cover whole destination pixels. Keep every
                // MSAA sample on the pixel-center-selected side of each tile edge.
                // The original rectangle below still owns source texel selection.
                position.X = MathF.Ceiling(position.X - 0.5f);
                position.Y = MathF.Ceiling(position.Y - 0.5f);
            }
            color = new Vector4(vertex.Color.X, vertex.Color.Y, vertex.Color.Z, vertex.Color.W);
            textureScreenRectangle = new Vector4(vertex.TextureScreenRectangle.X, vertex.TextureScreenRectangle.Y, vertex.TextureScreenRectangle.Z, vertex.TextureScreenRectangle.W);
            textureTexelRectangle = new Vector4(vertex.TextureTexelRectangle.X, vertex.TextureTexelRectangle.Y, vertex.TextureTexelRectangle.Z, vertex.TextureTexelRectangle.W);
            uv = new Vector3(vertex.Uv.X * vertex.ReciprocalW, vertex.Uv.Y * vertex.ReciprocalW, vertex.ReciprocalW);
            worldPosition = new Vector3(vertex.WorldPosition.X, vertex.WorldPosition.Y, vertex.WorldPosition.Z) * vertex.ReciprocalW;
            worldNormal = new Vector3(vertex.WorldNormal.X, vertex.WorldNormal.Y, vertex.WorldNormal.Z) * vertex.ReciprocalW;
        }
    }
}
