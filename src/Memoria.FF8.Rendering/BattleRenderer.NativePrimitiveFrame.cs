using System.Collections.Immutable;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

[Flags]
public enum NativeBattleTexturePrefixBlockers
{
    None = 0,
    Window = 1,
    Affine = 2,
    ModelReplacement = 4,
    EffectReplacement = 8,
    Format = 16,
    NoReduction = 32,
    RetainedPixels = 64
}

/// <summary>Last-render counters; previous hits include older resident assets. Promotions do not require a new final material.</summary>
public readonly record struct NativeBattleTextureDecodingObservation(long RenderOrdinal, long FullFinalCurrentHits, long FullFinalPreviousHits, long RawCurrentHits, long RawPreviousHits, long RawPromotions, long DecodeCount, long DecodedPixels, long RawNoCandidate, long RawWordMismatches, long RawPaletteMismatches, long RawBudgetSkips, int CurrentCandidates, int CurrentBytes)
{
    public long RawEvictions { get; init; }
    public long PrefixEligibleCommands { get; init; }
    public long PrefixDecodedImages { get; init; }
    public long PrefixFullPixels { get; init; }
    public long PrefixCroppedPixels { get; init; }
    public long PrefixBlockedCommands { get; init; }
    public NativeBattleTexturePrefixBlockers PrefixBlockers { get; init; }
}

public readonly record struct NativeBattleRawTextureContentSummary(long RenderOrdinal, int RawEntries, int ReferenceUniqueImages, int ContentUniqueImages, long ReferenceUniqueImageBytes, long ContentUniqueImageBytes, long DuplicateImageBytes, int EntriesUsedInLastRender)
{
    public string Scope => "RetainedRawCacheAfterFinalPresent";
    public string Coverage => "Retained raw decoded images only. Evicted and oversized candidates, final replacements, captures and foreign outputs are excluded. Last-render usage refers to the last renderer call, which can precede the final Present.";
}

public sealed partial class BattleRenderer
{
    public BattleTextureTrace? TextureTrace { get; set; }
    private readonly record struct PrimitiveVertex(float X, float Y, float Z, float ReciprocalW, Vector2 Uv, Vector3 Color, float Alpha);
    internal readonly record struct NativeTextureKey(ushort Page, ushort Clut, byte? AlternateShift, int X, int Y, int Width, int Height, NativeBattlePcTextureWindowPixels? Pixels, string? TextureSourceOwner, int SampleKey, int PrefixWidth = 0, int PrefixHeight = 0, string? ModelTextureActorId = null, bool PrimaryOnly = false, bool DevicePalette = false);
    private readonly record struct NativeTextureImage(PixelImage Image, bool Composed, byte? DevicePaletteShift = null);
    private readonly record struct TextureReplacementReuse(IReadOnlyList<NativeBattleTextureReplacement>? Previous, bool SameModels, bool SameEffectSource)
    {
        internal bool Matches(NativeTextureKey key, int decodeWidth, int decodeHeight, IReadOnlyList<NativeBattleTextureReplacement>? current)
        {
            return SameEffectSource && (SameModels || key.AlternateShift is not null ||
                NativeBattleEffectTextureReader.HasSameModelReplacementCandidates(key.Page, key.Clut, key.X, key.Y, decodeWidth, decodeHeight, Previous, current, key.TextureSourceOwner));
        }
    }
    private Dictionary<NativeTextureKey, NativeTextureImage> nativeTexturePages = [];
    private Dictionary<NativeTextureKey, NativeTextureImage> previousNativeTexturePages = [];
    private readonly Dictionary<NativeTextureKey, NativeTextureImage> concurrentNativeTexturePages = [];
    private readonly Dictionary<string, (NativeBattlePresentationTextureBank Current, NativeBattleEffectTextureState? Previous, bool SameOrigins)> nativeActorTextureViews = new(StringComparer.Ordinal);
    private const int MaximumRawTextureCandidates = 256;
    private const int MaximumRawTextureBytes = 64 * 1024 * 1024;
    // Provenance affects replacements, but the bounded native image cache retains only exact sampling inputs.
    private readonly record struct NativeRawTextureKey(ushort Page, ushort Clut, byte? AlternateShift, int X, int Y, int Width, int Height, NativeBattlePcDirectTextureFormat? DirectFormat);
    private sealed class NativeRawTextureCandidate
    {
        internal readonly NativeRawTextureKey Key;
        internal readonly PixelImage Image;
        internal readonly int X;
        internal readonly int Y;
        internal readonly int Width;
        internal readonly int Height;
        internal readonly ImmutableArray<byte> Data;
        internal readonly int WordHash;
        internal readonly NativeBattlePcPaletteReceipt? Palette;
        internal readonly int Bytes;
        internal long LastRender;

        internal NativeRawTextureCandidate(NativeRawTextureKey key, PixelImage image, NativeBattlePcTextureWindowPixels pixels, int wordHash, NativeBattlePcPaletteReceipt? palette, int bytes, long render)
        {
            Key = key;
            Image = image;
            X = pixels.X;
            Y = pixels.Y;
            Width = pixels.Width;
            Height = pixels.Height;
            Data = pixels.Data;
            WordHash = wordHash;
            Palette = palette;
            Bytes = bytes;
            LastRender = render;
        }
    }

    private sealed class NativeRawTextureVariants
    {
        internal readonly List<LinkedListNode<NativeRawTextureCandidate>> Candidates = [];
        internal NativeBattleTextureUploadSlot? UploadSlot;
    }

    private sealed record NativeRawTextureWordHash(int Value);
    private readonly Dictionary<NativeRawTextureKey, NativeRawTextureVariants> nativeRawTexturePages = [];
    private Dictionary<NativeRawTextureKey, PreparedBattleRawTexture>? preparedBattleRawTextures;

    public sealed class PreparedBattleRawTexture
    {
        internal PreparedBattleRawTexture(ushort page, ushort clut, NativeBattlePcTextureWindowPixels pixels, NativeBattlePcPaletteReceipt palette, PixelImage image)
        {
            Page = page;
            Clut = clut;
            Pixels = pixels;
            Palette = palette;
            Image = image;
        }

        internal ushort Page { get; }
        internal ushort Clut { get; }
        internal NativeBattlePcTextureWindowPixels Pixels { get; }
        internal NativeBattlePcPaletteReceipt Palette { get; }
        public PixelImage Image { get; }

        public static PreparedBattleRawTexture FromIndexedPage(NativeBattleEffectTextureState textures, ushort page, ushort clut, NativeBattlePcTextureWindowPixels pixels)
        {
            PixelImage image = NativeBattleEffectTextureReader.DecodePcRegion(textures, page, clut, 0, 0, 256, 256, out NativeBattlePcPaletteReceipt? palette, pixelWords: pixels);
            return new(page, clut, pixels, palette ?? throw new InvalidDataException("A prepared indexed battle page requires its original exact palette."), image);
        }
    }

    public void SetPreparedBattleRawTextures(IReadOnlyList<PreparedBattleRawTexture> textures)
    {
        preparedBattleRawTextures = textures.Count == 0 ? null : textures.ToDictionary(texture => new NativeRawTextureKey((ushort)(texture.Page & 0x19F), (ushort)(texture.Clut & 0x7FFF), null, 0, 0, texture.Image.Width, texture.Image.Height, null));
    }
    private readonly LinkedList<NativeRawTextureCandidate> nativeRawTextureRecent = [];
    private readonly ConditionalWeakTable<byte[], NativeRawTextureWordHash> nativeRawTextureWordHashes = new();
    private object nativeTextureUploadOwner = new();
    private int nativeRawTextureBytes;
    private long textureDiagnosticRender;
    private long textureDiagnosticFinalCurrent;
    private long textureDiagnosticFinalPrevious;
    private long textureDiagnosticRawCurrent;
    private long textureDiagnosticRawPrevious;
    private long textureDiagnosticPromotions;
    private long textureDiagnosticDecodes;
    private long textureDiagnosticPixels;
    private long textureDiagnosticNoCandidate;
    private long textureDiagnosticWordMismatch;
    private long textureDiagnosticPaletteMismatch;
    private long textureDiagnosticBudgetSkip;
    private long textureDiagnosticEvictions;
    private long textureDiagnosticPrefixEligible;
    private long textureDiagnosticPrefixImages;
    private long textureDiagnosticPrefixFullPixels;
    private long textureDiagnosticPrefixCroppedPixels;
    private long textureDiagnosticPrefixBlocked;
    private NativeBattleTexturePrefixBlockers textureDiagnosticPrefixBlockers;
    public NativeBattleTextureDecodingObservation? TextureDecoding => PilotDiagnosticsEnabled ? new NativeBattleTextureDecodingObservation(textureDiagnosticRender, textureDiagnosticFinalCurrent, textureDiagnosticFinalPrevious, textureDiagnosticRawCurrent, textureDiagnosticRawPrevious, textureDiagnosticPromotions, textureDiagnosticDecodes, textureDiagnosticPixels, textureDiagnosticNoCandidate, textureDiagnosticWordMismatch, textureDiagnosticPaletteMismatch, textureDiagnosticBudgetSkip, nativeRawTextureRecent.Count, nativeRawTextureBytes) { RawEvictions = textureDiagnosticEvictions, PrefixEligibleCommands = textureDiagnosticPrefixEligible, PrefixDecodedImages = textureDiagnosticPrefixImages, PrefixFullPixels = textureDiagnosticPrefixFullPixels, PrefixCroppedPixels = textureDiagnosticPrefixCroppedPixels, PrefixBlockedCommands = textureDiagnosticPrefixBlocked, PrefixBlockers = textureDiagnosticPrefixBlockers } : null;
    private NativeBattleEffectTextureState? nativeTextureOwner;
    private NativeBattlePcDirectTextureFormat? nativeDirectTextureFormat;
    private IReadOnlyList<NativeBattleTextureReplacement>? nativeModelReplacements;
    private readonly NativeBattleStageCompositionMemo stageCompositionMemo = new();
    private INativeBattleEffectTextureSource? nativeEffectTextureSource;
    private long effectTextureGeneration;
    private bool sameNativeTextureOrigins;
    public SceneColorGrade ColorGrade { get; set; }
    public SceneDirectionalLighting SceneSun { get; set; }
    public float FighterSunShare { get; set; }
    public bool TextureFiltering { get; set; }
    internal bool AllowLinearModelCrops { get; init; } = true;

    private readonly record struct NativeTextureSampling(TriangleSampler Sampler, Vector2 Scale, Vector2 Offset)
    {
        internal static NativeTextureSampling PointWrap => new(TriangleSampler.PointWrap, Vector2.One, Vector2.Zero);
        internal byte? DevicePaletteShift { get; init; }
        internal bool CoveredModelCrop { get; init; }
    }

    private readonly List<NativeRasterTriangle> nativeTriangles;
    private readonly record struct NativeRasterTriangle(PrimitiveVertex A, PrimitiveVertex B, PrimitiveVertex C, PixelImage? Texture, int Blend, byte Pass, float Area, int Left, int Right, int Top, int Bottom, bool Line = false, float ActorOpacity = 1, SceneColorGrade Grade = default, TriangleSampler Sampler = TriangleSampler.PointWrap, float? AuthoredCutoff = null);

    /// <summary>Render the executed original battle OT into a viewport representing its320x216 draw environment.</summary>
    public byte[] RenderNativePrimitiveFrame(NativeBattlePrimitiveFrame frame, NativeBattleEffectTextureState? textures, BattleCamera? overlayCamera = null, NativeBattlePrimitiveCapabilities? capabilities = null, NativeBattlePcTextureWindowCache? textureWindowCache = null, IReadOnlyList<NativeBattleTextureReplacement>? replacements = null, NativeBattlePcUiFrame? uiFrame = null, Func<int, int, bool, PixelImage>? uiTexture = null, INativeBattleEffectTextureSource? effectTextureSource = null)
        => RenderNativePrimitiveFrame(NativeBattlePreparedPrimitiveFrame.From(frame), textures, overlayCamera, capabilities, textureWindowCache, replacements, uiFrame, uiTexture, effectTextureSource);

    public byte[] RenderNativePrimitiveFrame(NativeBattlePreparedPrimitiveFrame frame, NativeBattleEffectTextureState? textures, BattleCamera? overlayCamera = null, NativeBattlePrimitiveCapabilities? capabilities = null, NativeBattlePcTextureWindowCache? textureWindowCache = null, IReadOnlyList<NativeBattleTextureReplacement>? replacements = null, NativeBattlePcUiFrame? uiFrame = null, Func<int, int, bool, PixelImage>? uiTexture = null, INativeBattleEffectTextureSource? effectTextureSource = null, bool overlay = false, ImmutableArray<NativeBattleConcurrentEffectVisual> concurrentEffects = default)
    {
        nativeActorTextureViews.Clear();
        //The executed OT already owns projected XY/depth; a native WAIT can legitimately publish coincident eye and target.
        if (!overlay)
        {
            sceneProjectionReady = false;
            actorBounds.Clear();
        }
        textureDiagnosticRender++;
        if (PilotDiagnosticsEnabled)
        {
            textureDiagnosticFinalCurrent = 0;
            textureDiagnosticFinalPrevious = 0;
            textureDiagnosticRawCurrent = 0;
            textureDiagnosticRawPrevious = 0;
            textureDiagnosticPromotions = 0;
            textureDiagnosticDecodes = 0;
            textureDiagnosticPixels = 0;
            textureDiagnosticNoCandidate = 0;
            textureDiagnosticWordMismatch = 0;
            textureDiagnosticPaletteMismatch = 0;
            textureDiagnosticBudgetSkip = 0;
            textureDiagnosticEvictions = 0;
            textureDiagnosticPrefixEligible = 0;
            textureDiagnosticPrefixImages = 0;
            textureDiagnosticPrefixFullPixels = 0;
            textureDiagnosticPrefixCroppedPixels = 0;
            textureDiagnosticPrefixBlocked = 0;
            textureDiagnosticPrefixBlockers = NativeBattleTexturePrefixBlockers.None;
        }
        BeginPilotSubmission();
        TriangleRenderer?.Begin(Width, Height, new Vector4(0, 0, 0, 1));
        if (TriangleRenderer is null)
        {
            EnsureSoftwareBuffers();
            if (!overlay)
            {
                Array.Clear(pixels);
            }
            Array.Fill(depth, float.PositiveInfinity);
        }
        DrawnTriangles = 0;
        nativeTriangles.Clear();
        sceneCopyImages.Clear();
        sceneCopyImageBytes = 0;
        sceneCopyUiTexture = uiTexture;
        if (!isSceneReplay)
        {
            BeginSceneReplay(frame, capabilities, replacements, effectTextureSource, textures);
        }
        for (int index = 3; TriangleRenderer is null && index < pixels.Length; index += 4)
        {
            pixels[index] = 255;
        }
        (nativeTexturePages, previousNativeTexturePages) = (previousNativeTexturePages, nativeTexturePages);
        nativeTexturePages.Clear();
        NativeBattleEffectTextureState? previousTextureOwner = nativeTextureOwner;
        bool sameModels = ReferenceEquals(nativeModelReplacements, replacements) || nativeModelReplacements is not null && replacements is not null && nativeModelReplacements.SequenceEqual(replacements);
        bool sameEffectSource = ReferenceEquals(nativeEffectTextureSource, effectTextureSource) && effectTextureGeneration == (effectTextureSource?.Generation ?? 0);
        TextureReplacementReuse replacementReuse = new(nativeModelReplacements, sameModels, sameEffectSource);
        sameNativeTextureOrigins = SameTextureOrigins(previousTextureOwner, textures);
        nativeEffectTextureSource = effectTextureSource;
        if (!sameModels)
        {
            RemoveChangedNativeModelTextureVariants(nativeModelReplacements, replacements);
            nativeModelReplacements = replacements?.ToArray();
        }
        if (nativeDirectTextureFormat != capabilities?.DirectTextureFormat)
        {
            previousNativeTexturePages.Clear();
            ClearNativeRawTextureCache();
        }
        nativeTextureOwner = textures;
        nativeDirectTextureFormat = capabilities?.DirectTextureFormat;
        DrawNativePcUi(uiFrame, uiTexture, false);
        SubmitNativePrimitives(frame, textures, overlayCamera, capabilities, textureWindowCache, replacements, previousTextureOwner, replacementReuse);
        if (!concurrentEffects.IsDefaultOrEmpty)
        {
            SubmitConcurrentEffects(concurrentEffects, overlayCamera, capabilities, replacements, effectTextureSource);
        }
        if (!isSceneReplay)
        {
            sceneReplayContext.DemandFrame = null;
            sceneReplayContext.DemandTextures = null;
        }
        nativeActorTextureViews.Clear();
        if (TriangleRenderer is not null)
        {
            DrawNativePcRenderTail(frame.LastPcRenderTail, capabilities);
            DrawNativePcUi(uiFrame, uiTexture, true, true);
            TriangleRenderer.End();
            return RenderOutput();
        }
        int stripes = Math.Min(8, Math.Min(Environment.ProcessorCount, Math.Max(1, Height / 90)));
        if (stripes == 1)
        {
            RasterStripe(0);
        }
        else
        {
            Parallel.For(0, stripes, new ParallelOptions { MaxDegreeOfParallelism = stripes }, RasterStripe);
        }
        DrawNativePcRenderTail(frame.LastPcRenderTail, capabilities);
        DrawNativePcUi(uiFrame, uiTexture, true, true);
        return pixels;

        void RasterStripe(int stripe)
        {
            int top = Height * stripe / stripes;
            int bottom = Height * (stripe + 1) / stripes - 1;
            // Every stripe executes the original submission order, with exclusive color/depth rows.
            foreach (NativeRasterTriangle triangle in nativeTriangles)
            {
                if (triangle.Line)
                {
                    RasterNativeLine(triangle, top, bottom);
                }
                else
                {
                    RasterNativePrimitive(triangle, top, bottom);
                }
            }
        }
    }

    private void SubmitConcurrentEffects(ImmutableArray<NativeBattleConcurrentEffectVisual> layers, BattleCamera? camera, NativeBattlePrimitiveCapabilities? capabilities, IReadOnlyList<NativeBattleTextureReplacement>? replacements, INativeBattleEffectTextureSource? textureSource)
    {
        // Each effect owns its VRAM and ordered texture receipts. All layers draw into the same color and depth targets.
        Dictionary<NativeTextureKey, NativeTextureImage> mainPages = nativeTexturePages;
        Dictionary<NativeTextureKey, NativeTextureImage> previousMainPages = previousNativeTexturePages;
        bool mainTextureOrigins = sameNativeTextureOrigins;
        var mainSceneReplayContext = sceneReplayContext;
        var mainSceneReplayMemo = sceneReplayMemo;
        try
        {
            nativeTexturePages = concurrentNativeTexturePages;
            previousNativeTexturePages = [];
            sameNativeTextureOrigins = false;
            foreach (NativeBattleConcurrentEffectVisual layer in layers)
            {
                nativeTexturePages.Clear();
                nativeActorTextureViews.Clear();
                sceneCopyImages.Clear();
                sceneCopyImageBytes = 0;
                if (!isSceneReplay)
                {
                    BeginSceneReplay(layer.Primitives, capabilities, replacements, textureSource, layer.Textures);
                }
                SubmitNativePrimitives(layer.Primitives, layer.Textures, camera, capabilities, layer.TextureWindows, replacements, null, default);
            }
        }
        finally
        {
            concurrentNativeTexturePages.Clear();
            nativeTexturePages = mainPages;
            previousNativeTexturePages = previousMainPages;
            sameNativeTextureOrigins = mainTextureOrigins;
            sceneReplayContext = mainSceneReplayContext;
            sceneReplayMemo = mainSceneReplayMemo;
        }
    }

    private void SubmitNativePrimitives(NativeBattlePreparedPrimitiveFrame frame, NativeBattleEffectTextureState? textures, BattleCamera? overlayCamera, NativeBattlePrimitiveCapabilities? capabilities, NativeBattlePcTextureWindowCache? textureWindowCache, IReadOnlyList<NativeBattleTextureReplacement>? replacements, NativeBattleEffectTextureState? previousTextureOwner, TextureReplacementReuse replacementReuse)
    {
        // Offscreen source packets have already populated VRAM and do not cover the visible framebuffer.
        Span<NativeBattlePrimitiveDepthVertex> projected = stackalloc NativeBattlePrimitiveDepthVertex[4];
        INativeBattleViewportRenderer? viewportRenderer = TriangleRenderer as INativeBattleViewportRenderer;
        NativeBattleSamplerState samplerState = default;
        NativeBattlePilotInterval? selectedPilot = activePilotInterval is { } interval && ReferenceEquals(frame, interval.Earlier.Primitives) ? interval : null;
        NativeBattlePilotStageCommands? stage = selectedPilot?.SampledStage;
        int firstSourceIndex = selectedPilot?.PrepareVisibleRows() ?? 0;
        NativeBattlePilotTextureMaterial[]? pilotMaterials = selectedPilot?.PrepareMaterials(capabilities, replacements, nativeEffectTextureSource, replacementReuse.SameModels, TextureFiltering, TriangleRenderer?.SupportsNativePointAlternatePalette == true, PilotDiagnosticsEnabled);
        NativeBattlePilotActorMaterials? actorMaterials = null;
        NativeBattlePreparedPresentation? materialFrame = selectedPilot?.Earlier;
        if (materialFrame is null && pilotInterval is { FallbackCount: 0 } endpointInterval)
        {
            materialFrame = ReferenceEquals(frame, endpointInterval.Earlier.Primitives) ? endpointInterval.Earlier :
                ReferenceEquals(frame, endpointInterval.Later.Primitives) ? endpointInterval.Later : null;
        }
        if (materialFrame is { SceneMotion: true } && textures is { PresentationTextures: not null, SceneCopies: null } &&
            nativeEffectTextureSource is null or NativeBattleEffectTextureSource && !PilotDiagnosticsEnabled)
        {
            actorMaterials = pilotActorMaterials ??= new();
            actorMaterials.Begin(materialFrame.Callback, textures, replacements, nativeEffectTextureSource, capabilities, frame.LastColorState, TextureFiltering, TriangleRenderer?.SupportsNativePointAlternatePalette == true);
        }
        // Each selection still uses its ordered texture window and UV coverage as the lookup key.
        BeginNativeSamplerSubmission(replacements, pilotMaterials is not null ? textures : null, capabilities, replacementReuse.SameModels, replacementReuse.SameEffectSource);
        bool exactActorDraw = actorMaterials is not null && activePilotInterval is null && materialFrame is not null && ReferenceEquals(materialFrame, pilotInterval?.Earlier);
        HashSet<string>? drawnAppearances = AppearanceBodies is { Count: > 0 } ? [] : null;
        NativeBattlePilotActorDrawPlan? actorDrawPlan = drawnAppearances is null ? PreparePilotActorDraws(exactActorDraw ? pilotInterval : selectedPilot, pilotMaterials, exactActorDraw) : null;
        ReadOnlySpan<NativeBattlePilotActorDraw> actorDraws = actorDrawPlan is null ? default : actorDrawPlan.Rows;
        bool firstActorDraw = actorMaterials is not null && selectedPilot is { HasPreparedPolygonRows: false };
        int nextActorDraw = 0;
        NativeBattlePilotStageCommands.Enumerator commands = new(frame.LastCommands, stage, firstSourceIndex);
        NativeBattleLogicalCommandView command = default;
        NativeBattlePilotPrimitiveSample pilot = default;
        while (commands.MoveNext())
        {
            int commandIndex = commands.SourceIndex;
            if (nextActorDraw < actorDraws.Length && actorDraws[nextActorDraw].SourceIndex == commandIndex)
            {
                int rowIndex = nextActorDraw++;
                ref readonly NativeBattlePilotActorDraw row = ref actorDraws[rowIndex];
                bool submittedActor = exactActorDraw
                    ? SubmitExactPilotActorDraw(actorDrawPlan!, rowIndex, row, actorMaterials!, viewportRenderer, overlayCamera, ref samplerState)
                    : firstActorDraw ? SubmitFirstPilotActorDraw(actorDrawPlan!, rowIndex, row, selectedPilot!, pilotMaterials!, actorMaterials!, viewportRenderer, overlayCamera, ref samplerState)
                    : SubmitPilotActorDraw(actorDrawPlan!, row, selectedPilot!, pilotMaterials!, viewportRenderer, overlayCamera, ref samplerState);
                if (submittedActor)
                {
                    continue;
                }
            }
            NativeBattleLogicalResolvedCommand resolved = commands.Current;
            if (resolved.Pass == 0)
            {
                continue;
            }
            resolved.Command.Resolve(ref command);
            NativeBattlePrimitiveDrawMode drawMode = resolved.DrawMode;
            NativeBattleSamplerState sampledStageSampler = samplerState;
            if (TextureFiltering && command.Pilot.ForeignSurface is null)
            {
                if (commandIndex < 0)
                {
                    sampledStageSampler.ApplyDraw(resolved.Pass, command.Opcode, drawMode);
                }
                else
                {
                    samplerState.ApplyDraw(resolved.Pass, command.Opcode, drawMode);
                }
            }
            if (commands.ExcludeStagePolygon(resolved.Command))
            {
                continue;
            }
            if (command.Opcode is >= 0xE1 and <= 0xE6 || command.SceneCapture is { Kind: NativeBattleSceneCaptureKind.Source } capture && (capture.X >= 320 || capture.Y >= 216))
            {
                continue;
            }
            if (command.ModelTextureOwner is not null && (command.SceneCapture is { Kind: NativeBattleSceneCaptureKind.ScreenSample } || drawMode.SceneCaptureSample is not null))
            {
                throw new NotSupportedException("A model texture command cannot also sample the global screen capture.");
            }
            float actorOpacity = frame.ActorOpacity(command.PresentationActorId);
            if (actorOpacity == 0)
            {
                continue;
            }
            if (viewportRenderer is not null)
            {
                viewportRenderer.UseFullViewport = command.ScreenCoverage is not null || command.SceneCapture?.Kind == NativeBattleSceneCaptureKind.Image;
            }
            ReadOnlySpan<uint> words = command.WordSpan;
            if (command.Opcode == 0x80)
            {
                if (resolved.Pass != 1 || words.Length != 4)
                {
                    throw new InvalidDataException("Native VRAM transfer presentation requires its executed first-pass command and four payload DWORDs.");
                }
                //The shared software handler has already copied the absolute VRAM words and invalidated their texture cache.
                continue;
            }
            if (command.Opcode == 0x02)
            {
                if (resolved.Pass != 1 || words.Length != 3)
                {
                    throw new InvalidDataException("Native VRAM fill presentation requires its executed first-pass command and three payload DWORDs.");
                }
                //The absolute VRAM fill has already executed through NativeBattleSoftwarePrimitiveExecution and emits no viewport primitive.
                continue;
            }
            if (command.Opcode is 0x40 or 0x42 or 0x50 or 0x52)
            {
                DrawNativePrimitiveLine(frame, command, drawMode, resolved.Pass);
                continue;
            }
            if ((command.Opcode & 0xFC) is 0x60 or 0x68)
            {
                DrawNativePrimitiveTile(frame, command, drawMode, resolved.Pass);
                continue;
            }
            if (command.Opcode is 0x64 or 0x66)
            {
                DrawNativePrimitiveSprite(frame, command, drawMode, resolved.Pass, textures, capabilities, textureWindowCache, replacements, previousTextureOwner, replacementReuse, samplerState);
                continue;
            }
            if ((command.Opcode & 0xE0) != 0x20)
            {
                if (viewportRenderer?.SkipUnsupportedVisualOperations == true)
                {
                    continue;
                }
                throw new NotSupportedException($"Native battle opcode{command.Opcode:X2} requires its original CPU rasterizer.");
            }
            bool textured = (command.Opcode & 4) != 0;
            bool gouraud = (command.Opcode & 16) != 0;
            bool quad = (command.Opcode & 8) != 0;
            bool semi = (command.Opcode & 2) != 0;
            NativeBattleForeignSurface? foreignSurface = command.Pilot.ForeignSurface;
            NativeBattleForeignSurface? capturedSurface = foreignSurface?.Material is NativeBattleArenaCaptureMaterial ? foreignSurface : null;
            if ((foreignSurface is null || capturedSurface is not null) && (resolved.Pass == 2 && !semi || resolved.Pass == 1 && semi))
            {
                continue;
            }
            int corners = quad ? 4 : 3;
            if (command.SceneCapture?.SampleCoordinates is { } sampleCoordinates && (sampleCoordinates.IsDefault || sampleCoordinates.Length != corners))
            {
                throw new InvalidDataException("Scene sampling requires one retained coordinate per original corner.");
            }
            ReadOnlySpan<BattleSceneScreenPoint> projectedPoints = command.ProjectedCoordinateSpan;
            if (command.HasProjectedCoordinates && projectedPoints.Length != corners)
            {
                throw new InvalidDataException("Expanded polygon coordinates require one point per original corner.");
            }
            int stride = (gouraud ? 1 : 0) + 1 + (textured ? 1 : 0);
            int expectedWords = corners * stride + (gouraud ? 0 : 1);
            if (words.Length != expectedWords)
            {
                throw new InvalidDataException("Native polygon command does not contain its original packed corner fields.");
            }
            ReadOnlySpan<int> depths = command.VertexPayloadSpan;
            bool perspective = !depths.IsEmpty && depths[0] != 0 && (frame.LastDescriptorPerspective ?? throw new NotSupportedException("Native polygon rendering requires the executed OT descriptor DWORD8; migrate the named snapshot explicitly."));
            NativeBattleScreenCoverage? coverage = command.ScreenCoverage;
            if (coverage is not null && (!quad || textured))
            {
                throw new InvalidDataException("Screen coverage requires an untextured overlay quad.");
            }
            NativeBattlePrimitiveDepthState state = frame.LastDepthState ?? throw new NotSupportedException("Native polygon rendering requires its retained460B60 depth owner.");
            if (drawnAppearances is not null && command.PresentationActorId is { } mapped && AppearanceBodies!.TryGetValue(mapped, out CrossoverBattleBody? body))
            {
                if (drawnAppearances.Add(mapped))
                {
                    DrawAppearanceBody(mapped, body, state, command, drawMode, actorOpacity);
                }
                continue;
            }
            NativeBattlePrimitiveColorState colorState = frame.LastColorState ?? throw new NotSupportedException("Native polygon rendering requires its retained PC diffuse-color dispatch owner.");
            state.Project461220(command.OrderingBucket ?? throw new InvalidDataException("Native polygon lacks its original OT bucket."), perspective, command.Flags20, depths, projected);
            int pilotRow = selectedPilot?.GetPolygonRow(commandIndex) ?? -1;
            PixelImage? texture = null;
            NativeTextureSampling textureSampling = NativeTextureSampling.PointWrap;
            if (capturedSurface is not null)
            {
                if (capturedSurface.Uv.Length != corners || capturedSurface.Colors.Length != corners)
                {
                    throw new InvalidDataException("Arena image sampling requires complete native primitive corner attributes.");
                }
                if (viewportRenderer?.IsUnavailableMaterial(capturedSurface.Material) == true)
                {
                    continue;
                }
                texture = ForeignMaterialResolver?.Invoke(capturedSurface.Material).Material.Texture ?? throw new NotSupportedException("Arena image sampling requires its resolved captured framebuffer.");
            }
            if (textured && foreignSurface is null)
            {
                bool cacheMaterial = pilotMaterials is not null && (uint)pilotRow < (uint)pilotMaterials.Length && drawMode.SceneCopyPalette is null;
                if (drawMode.SceneCaptureSample is not null)
                {
                    texture = ResolveSceneCaptureTexture(frame, drawMode, capabilities, colorState);
                }
                else if (cacheMaterial && pilotMaterials![pilotRow] is { Image: { } image } material)
                {
                    texture = image;
                    textureSampling = material.Sampling;
                }
                else
                {
                    bool affine = activePilotInterval is null || !perspective;
                    for (int corner = 0; affine && corner < corners; corner++)
                    {
                        affine &= projected[corner].ReciprocalW == 1;
                    }
                    bool petrified = command.PresentationActorId is { } actorId && frame.PetrifiedEnemyActors?.Contains(actorId) == true;
                    NativeBattlePilotActorMaterials.Request? request = actorMaterials?.ReadRequest(command, drawMode, frame, samplerState.PassLinear, stride, corners, affine, petrified);
                    if (request is { } lookup && lookup.Bank.Materials.TryGetValue(lookup.Identity, out NativeBattlePilotActorMaterials.Entry cached) && cached.Inputs == lookup.Inputs)
                    {
                        texture = cached.Material.Image;
                        textureSampling = cached.Material.Sampling;
                    }
                    else
                    {
                        texture = ResolveNativePrimitiveTexture(frame, command, drawMode, textures, capabilities, commandIndex < 0 ? null : textureWindowCache, replacements, colorState, previousTextureOwner, replacementReuse, commandIndex < 0 ? sampledStageSampler : samplerState, corners, affine, out textureSampling, permitCoveredCrop: !petrified);
                        if (petrified)
                        {
                            texture = PetrifiedActorTextures.GetValue(texture, CreatePetrifiedActorTexture);
                        }
                        if (request is { } resolvedMaterial)
                        {
                            actorMaterials!.Remember(resolvedMaterial, new(texture, textureSampling));
                        }
                    }
                    if (cacheMaterial)
                    {
                        pilotMaterials![pilotRow] = new(texture, textureSampling);
                    }
                }
            }
            if (commandIndex < 0 || command.SceneCapture?.Kind == NativeBattleSceneCaptureKind.Image)
            {
                pilot.IsActive = false;
            }
            else
            {
                PreparePilotPrimitiveSample(command, state, perspective, ref pilot, pilotRow);
            }
            NativeBattlePrimitiveViewportProjector viewport = default;
            int blend = (foreignSurface is null || capturedSurface is not null) && semi && resolved.Pass == 2 ? drawMode.BlendMode ?? throw new NotSupportedException("Native semi-transparent polygon requires its inherited ABR.") : -1;
            bool foreignMaterial = foreignSurface is not null && capturedSurface is null;
            int diffuseBlend = foreignMaterial && !semi ? 0 : drawMode.BlendMode ?? throw new NotSupportedException("Native polygon diffuse color requires its executed ABR.");
            bool rawTexture = (command.Opcode & 1) != 0;
            NativeBattlePrimitiveColor flatDiffuse = gouraud ? default : ShadePolygonDiffuse(words[0]);

            NativeBattlePrimitiveColor ShadePolygonDiffuse(uint color)
            {
                return foreignMaterial ? colorState.Textured(color, semi, diffuseBlend, false) : textured ? colorState.Textured(color, semi, diffuseBlend, rawTexture) : colorState.Untextured(color, semi, diffuseBlend);
            }

            PrimitiveVertex At(in NativeBattleLogicalCommandView command, in NativeBattlePilotPrimitiveSample pilot, int corner, NativeBattlePrimitiveDepthVertex selectedDepth, ReadOnlySpan<uint> words, ReadOnlySpan<BattleSceneScreenPoint> points)
            {
                int coordinateWord = 1 + corner * stride;
                uint coordinate = words[coordinateWord];
                NativeBattlePrimitiveColor diffuse = gouraud ? ShadePolygonDiffuse(words[corner * stride]) : flatDiffuse;
                uint uv = textured ? words[coordinateWord + 1] : 0;
                Vector2 coordinates = new((byte)uv, (byte)(uv >> 8));
                if (capturedSurface is not null)
                {
                    coordinates = capturedSurface.Uv[corner];
                }
                else if (textured && drawMode.SceneCaptureSample is { } sceneSample)
                {
                    coordinates = SceneCaptureUv(sceneSample, drawMode.TexturePage!.Value, uv, command.SceneCapture?.SampleCoordinates is { } samples ? samples[corner] : null);
                }
                else if (textured && foreignSurface is null)
                {
                    NativeBattlePcTextureWindowSelection window = drawMode.TextureSelection!;
                    coordinates *= new Vector2(window.ScaleU, window.ScaleV);
                    coordinates = coordinates * textureSampling.Scale + textureSampling.Offset;
                }
                BattleSceneScreenPoint point = !points.IsEmpty ? points[corner] : new(unchecked((short)coordinate), unchecked((short)(coordinate >> 16)));
                if (!viewport.IsPrepared)
                {
                    viewport = new(ProjectionBounds, command.Flags20, drawMode);
                }
                if (TrySamplePilotCorner(pilot, viewport, corner, out Vector2 position, out NativeBattlePrimitiveDepthVertex sampledDepth))
                {
                    selectedDepth = sampledDepth;
                }
                else
                {
                    position = viewport.Project(point.X, point.Y);
                }
                if (command.SceneCapture?.Kind == NativeBattleSceneCaptureKind.Image)
                {
                    position = NativeSceneCaptureImagePosition(point.X, point.Y, command.Flags20);
                }
                if (coverage is not null)
                {
                    position = NativeScreenCoveragePosition(coverage, corner);
                }
                return new(position.X, position.Y, selectedDepth.Depth, selectedDepth.ReciprocalW, coordinates, diffuse.Rgb, diffuse.Alpha);
            }
            PrimitiveVertex a = At(command, pilot, 0, projected[0], words, projectedPoints);
            PrimitiveVertex b = At(command, pilot, 1, projected[1], words, projectedPoints);
            PrimitiveVertex c = At(command, pilot, 2, projected[2], words, projectedPoints);
            PrimitiveVertex d = quad ? At(command, pilot, 3, projected[3], words, projectedPoints) : default;
            if (textureSampling.CoveredModelCrop && (TriangleRenderer is null || !HasPositiveModelCropWeights(a.ReciprocalW, b.ReciprocalW, c.ReciprocalW, quad ? d.ReciprocalW : 1)))
            {
                texture = ResolveNativePrimitiveTexture(frame, command, drawMode, textures, capabilities, textureWindowCache, replacements, colorState, previousTextureOwner, replacementReuse, samplerState, corners, false, out textureSampling);
                a = At(command, pilot, 0, projected[0], words, projectedPoints);
                b = At(command, pilot, 1, projected[1], words, projectedPoints);
                c = At(command, pilot, 2, projected[2], words, projectedPoints);
                d = quad ? At(command, pilot, 3, projected[3], words, projectedPoints) : default;
            }
            if (capturedSurface is null && foreignSurface is { } foreign)
            {
                if (foreign.Uv.Length != corners || foreign.Colors.Length != corners)
                {
                    throw new InvalidDataException("A foreign primitive requires complete original corner attributes.");
                }
                if (viewportRenderer?.IsUnavailableMaterial(foreign.Material) == true)
                {
                    continue;
                }
                if (foreign.Material is BattleVisualMaterial visual)
                {
                    PrimitiveVertex Corner(PrimitiveVertex vertex, int index)
                    {
                        Vector4 tint = foreign.Colors[index];
                        return vertex with { Uv = foreign.Uv[index], Color = vertex.Color * new Vector3(tint.X, tint.Y, tint.Z), Alpha = vertex.Alpha * tint.W };
                    }
                    QueueNativePrimitive(Corner(a, 0), Corner(b, 1), Corner(c, 2), visual.Texture, resolved.Pass == 2 ? 0 : -1, resolved.Pass, actorOpacity: actorOpacity, authoredCutoff: visual.AlphaCutoff ?? 1f / 255);
                    ObserveActorTriangle(command.PresentationActorId, a, b, c);
                    continue;
                }
                NativeBattleForeignRenderMaterial hostMaterial = foreign.Material as NativeBattleForeignRenderMaterial ?? ForeignMaterialResolver?.Invoke(foreign.Material)
                    ?? throw new NotSupportedException("A foreign primitive requires its original host material or captured surface.");
                ITriangleRenderer target = TriangleRenderer ?? throw new NotSupportedException("Foreign actor materials require the host triangle renderer.");
                TriangleMaterial original = hostMaterial.Material with { ActorOpacity = actorOpacity };
                if (semi)
                {
                    int nativeBlend = drawMode.BlendMode ?? throw new NotSupportedException("Native host-material overlays require their original blend equation.");
                    original = WithNativeActorOpacity(NativePrimitiveMaterial(original.Texture, nativeBlend, resolved.Pass, original.CentroidTextureSampling) with { Sampler = original.Sampler }, nativeBlend, actorOpacity);
                }
                TriangleVertex Vertex(PrimitiveVertex vertex, int corner) => new(new(vertex.X, vertex.Y), vertex.Z, vertex.ReciprocalW, foreign.Uv[corner], new Vector4(vertex.Color / 255, vertex.Alpha / 255) * foreign.Colors[corner]);
                float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (!hostMaterial.Cull || area >= 0)
                {
                    target.Draw(Vertex(a, 0), Vertex(b, 1), Vertex(c, 2), original);
                    DrawnTriangles++;
                }
                if (quad)
                {
                    float secondArea = (d.X - b.X) * (c.Y - b.Y) - (d.Y - b.Y) * (c.X - b.X);
                    if (!hostMaterial.Cull || secondArea >= 0)
                    {
                        target.Draw(Vertex(b, 1), Vertex(d, 3), Vertex(c, 2), original);
                        DrawnTriangles++;
                    }
                }
                continue;
            }
            SceneColorGrade grade = default;
            if (ColorGrade.Enabled && textured && blend is not (1 or 3) && command.SceneCapture is null
                && (command.TextureSourceOwner?.StartsWith("battle/a0stg", StringComparison.OrdinalIgnoreCase) == true
                    || command.PresentationActorId is not null && !command.Pilot.IsEmpty && command.Pilot.Identity.Bank is 0x502D40 or 0x507BF0))
            {
                bool fighter = command.PresentationActorId is not null;
                grade = fighter ? ColorGrade with { LinearTint = null } : ColorGrade;
                if (!command.Pilot.IsEmpty && !command.Pilot.ScreenSpace && overlayCamera is { } camera)
                {
                    Vector3 first = command.Pilot.Corner(0);
                    Vector3 second = command.Pilot.Corner(1);
                    Vector3 third = command.Pilot.Corner(2);
                    Vector3 normal = Vector3.Cross(second - first, third - first);
                    Vector3 nativeEye = camera.Eye * new Vector3(100, -100, -100);
                    if (Vector3.Dot(normal, nativeEye - first) < 0)
                    {
                        normal = -normal;
                    }
                    SceneDirectionalLighting sun = fighter ? SceneSun with { Strength = SceneSun.Strength * FighterSunShare } : SceneSun;
                    float multiplier = sun.Multiplier(normal);
                    if (multiplier != 1)
                    {
                        grade = grade with { LinearTint = (grade.LinearTint ?? Vector3.One) * multiplier };
                    }
                }
            }
            int submitted = DrawnTriangles;
            QueueNativePrimitive(a, b, c, texture, blend, resolved.Pass, centroidTextureSampling: textured, actorOpacity: actorOpacity, grade: grade, sampler: textureSampling.Sampler, devicePaletteShift: textureSampling.DevicePaletteShift);
            if (DrawnTriangles > submitted)
            {
                ObserveActorTriangle(command.PresentationActorId, a, b, c);
            }
            if (PilotDiagnosticsEnabled && DrawnTriangles > submitted)
            {
                ObservePilotSubmittedTriangle(command, drawMode, resolved.Pass, a, b, c, 0, 1, 2);
            }
            if (quad)
            {
                submitted = DrawnTriangles;
                QueueNativePrimitive(b, d, c, texture, blend, resolved.Pass, centroidTextureSampling: textured, actorOpacity: actorOpacity, grade: grade, sampler: textureSampling.Sampler, devicePaletteShift: textureSampling.DevicePaletteShift);
                if (DrawnTriangles > submitted)
                {
                    ObserveActorTriangle(command.PresentationActorId, b, d, c);
                }
                if (PilotDiagnosticsEnabled && DrawnTriangles > submitted)
                {
                    ObservePilotSubmittedTriangle(command, drawMode, resolved.Pass, b, d, c, 1, 3, 2);
                }
            }
        }
    }

    private static bool HasPositiveModelCropWeights(float a, float b, float c, float d)
    {
        return a > 0 && b > 0 && c > 0 && d > 0 && float.IsFinite(a) && float.IsFinite(b) && float.IsFinite(c) && float.IsFinite(d);
    }

    private PixelImage ResolveNativePrimitiveTexture(NativeBattlePreparedPrimitiveFrame frame, in NativeBattleLogicalCommandView command, NativeBattlePrimitiveDrawMode drawMode, NativeBattleEffectTextureState? textures, NativeBattlePrimitiveCapabilities? capabilities, NativeBattlePcTextureWindowCache? textureWindowCache, IReadOnlyList<NativeBattleTextureReplacement>? replacements, NativeBattlePrimitiveColorState colorState, NativeBattleEffectTextureState? previousTextureOwner, TextureReplacementReuse replacementReuse, NativeBattleSamplerState samplerState, int prefixCorners, bool affine, out NativeTextureSampling sampling, TexturePrimitiveSample? firstSample = null, bool permitCoveredCrop = false)
    {
        string? modelTextureActorId = null;
        bool sameTextureOrigins = sameNativeTextureOrigins;
        if (command.ModelTextureOwner is { } owner)
        {
            modelTextureActorId = owner.RequireActorId();
            if (!nativeActorTextureViews.TryGetValue(modelTextureActorId, out var view))
            {
                NativeBattlePresentationTextureBank bank = (textures ?? throw new InvalidDataException("The actor has no bound presentation texture bank.")).RequirePresentationTexture(modelTextureActorId);
                NativeBattleEffectTextureState? previous = previousTextureOwner is not null && previousTextureOwner.PresentationTextures?.ContainsKey(modelTextureActorId) == true
                    ? previousTextureOwner.RequirePresentationTexture(modelTextureActorId).Textures
                    : null;
                view = (bank, previous, previous is not null && SameTextureOrigins(previous, bank.Textures));
                nativeActorTextureViews.Add(modelTextureActorId, view);
            }
            textures = view.Current.Textures;
            textureWindowCache = view.Current.Cache;
            previousTextureOwner = view.Previous;
            sameTextureOrigins = view.SameOrigins;
        }
        PixelImage image = ResolveNativePrimitiveTextureCore(frame, command, drawMode, textures, capabilities, textureWindowCache, replacements, colorState, previousTextureOwner, replacementReuse, sameTextureOrigins, modelTextureActorId, samplerState, prefixCorners, affine, out sampling, firstSample, permitCoveredCrop);
        return ApplySceneCopyTexture(frame, drawMode, textures, capabilities, colorState, image);
    }

    private PixelImage ResolveNativePrimitiveTextureCore(NativeBattlePreparedPrimitiveFrame frame, in NativeBattleLogicalCommandView command, NativeBattlePrimitiveDrawMode drawMode, NativeBattleEffectTextureState? textures, NativeBattlePrimitiveCapabilities? capabilities, NativeBattlePcTextureWindowCache? textureWindowCache, IReadOnlyList<NativeBattleTextureReplacement>? replacements, NativeBattlePrimitiveColorState colorState, NativeBattleEffectTextureState? previousTextureOwner, TextureReplacementReuse replacementReuse, bool sameTextureOrigins, string? modelTextureActorId, NativeBattleSamplerState samplerState, int prefixCorners, bool affine, out NativeTextureSampling sampling, TexturePrimitiveSample? firstSample, bool permitCoveredCrop)
    {
        sampling = NativeTextureSampling.PointWrap;
        ushort page = drawMode.TexturePage ?? throw new NotSupportedException("Native textured polygon requires its executed texture page.");
        _ = drawMode.TextureWindowBits ?? throw new NotSupportedException("Native465CE0 requires its retained45BC60 texture-window owner; explicitly migrate the named snapshot.");
        NativeBattlePcTextureWindowSelection window = drawMode.TextureSelection ?? throw new NotSupportedException("Native465CE0 requires its executed PC window-cache selection; explicitly migrate the named snapshot.");
        window.Validate();
        NativeBattlePcTextureWindowPixels? retainedPixels;
        if (drawMode.SampledStagePixels is { } stagePixels)
        {
            retainedPixels = stagePixels;
            retainedPixels.ValidateMapping(window.Row, new(window.X, window.Y, window.Width, window.Height));
        }
        else if (drawMode.TexturePixelSnapshot is int snapshot)
        {
            ImmutableArray<NativeBattlePcTextureWindowPixels> snapshots = frame.LastTextureSnapshots ?? throw new NotSupportedException("Native texture draw requires its executed resource pixel snapshots.");
            if ((uint)snapshot >= snapshots.Length)
            {
                throw new InvalidDataException("Native texture draw refers outside its retained resource pixel snapshots.");
            }
            retainedPixels = snapshots[snapshot];
            retainedPixels.ValidateMapping(window.Row, new(window.X, window.Y, window.Width, window.Height));
        }
        else
        {
            retainedPixels = textureWindowCache is not null ? textureWindowCache.PixelWords(window) : window.UsesRetainedPixelWords == false ? null : throw new NotSupportedException("Native texture selection requires its retained cache pixel owner.");
        }
        ushort clut = (ushort)(command.WordSpan[2] >> 16);
        byte? alternateShift = null;
        if (drawMode.BlendMode == 2)
        {
            if (colorState.SubtractUsesNormalizedColor)
            {
                throw new NotSupportedException("Native PC ABR2 requires the selected alpha-palette device profile.");
            }
            alternateShift = colorState.AlternatePaletteShift ?? throw new NotSupportedException("Native PC ABR2 requires its retained45B540 alternate-palette shift.");
        }
        TexturePrimitiveSample primitiveSample = firstSample ?? new((byte)command.WordSpan[2] * window.ScaleU, (byte)(command.WordSpan[2] >> 8) * window.ScaleV);
        int sampleKey = nativeEffectTextureSource?.GetPrimitiveSampleKey(primitiveSample) ?? 0;
        bool devicePalette = alternateShift is <= 1 && !TextureFiltering && prefixCorners != 0 && TriangleRenderer?.SupportsNativePointAlternatePalette == true &&
            (command.PresentationActorId is not { } visualActor || frame.PetrifiedEnemyActors?.Contains(visualActor) != true);
        NativeTextureKey fullKey = new(page, clut, alternateShift, window.X, window.Y, window.Width, window.Height, retainedPixels, command.TextureSourceOwner, sampleKey, ModelTextureActorId: modelTextureActorId, DevicePalette: devicePalette);
        bool primaryOnly = false;
        bool sampleBinding = TextureFiltering && drawMode.SceneCopyPalette is null && textures is not null;
        TriangleSampler composedSampler = TriangleSampler.PointWrap;
        if (!TextureFiltering && drawMode.SceneCopyPalette is null && modelTextureActorId is not null && textures is not null &&
            SelectCoveredPointModel(fullKey, command, window, textures, capabilities, primitiveSample, prefixCorners, out NativeTextureSampling pointModelSampling) is { } pointModelImage)
        {
            effectTextureGeneration = nativeEffectTextureSource?.Generation ?? 0;
            sampling = pointModelSampling;
            return pointModelImage;
        }
        if (sampleBinding)
        {
            NativeSamplerMaterial resolved = SelectNativeSamplerMaterial(fullKey, command, window, textures!, capabilities, primitiveSample, prefixCorners);
            NativeBattleSamplerDecision decision = samplerState.Resolve(resolved.Binding, primitiveSample.FirstV);
            primaryOnly = decision.RebindPrimary == true;
            TriangleSampler sampler = BattleTextureSampling.Select(decision, resolved.Binding.Allocation);
            if (!primaryOnly && resolved.Texture is { } bound)
            {
                effectTextureGeneration = nativeEffectTextureSource?.Generation ?? 0;
                sampling = new(sampler, new(bound.ScaleU, bound.ScaleV), new(bound.OffsetU, bound.OffsetV));
                return bound.Image;
            }
            sampling = sampling with { Sampler = sampler };
            composedSampler = BattleTextureSampling.Select(samplerState.PassLinear == true);
        }
        if (!primaryOnly && alternateShift is null && drawMode.SceneCopyPalette is null && command.SceneCapture is null && textures is not null &&
            SelectCoveredStagePage(fullKey, command, window, textures, capabilities, primitiveSample, prefixCorners, composedSampler) is { } stageImage)
        {
            effectTextureGeneration = nativeEffectTextureSource?.Generation ?? 0;
            sampling = sampling with { Sampler = composedSampler };
            return stageImage;
        }
        if (AllowLinearModelCrops && TriangleRenderer is not null && permitCoveredCrop && !primaryOnly && composedSampler == TriangleSampler.LinearWrap && sampleBinding && command.SceneCapture is null && drawMode.SceneCaptureSample is null &&
            SelectCoveredLinearModelCrop(fullKey, command, window, textures!, capabilities, primitiveSample, prefixCorners, out NativeTextureSampling cropSampling) is { } cropImage)
        {
            effectTextureGeneration = nativeEffectTextureSource?.Generation ?? 0;
            sampling = cropSampling;
            return cropImage;
        }
        if (primaryOnly)
        {
            fullKey = fullKey with { PrimaryOnly = true };
        }
        if (nativeTexturePages.TryGetValue(fullKey, out NativeTextureImage cached))
        {
            if (PilotDiagnosticsEnabled)
            {
                textureDiagnosticFinalCurrent++;
            }
            if (sampleBinding && cached.Composed)
            {
                sampling = sampling with { Sampler = composedSampler };
            }
            sampling = sampling with { DevicePaletteShift = cached.DevicePaletteShift };
            return cached.Image;
        }
        int decodeWidth = window.Width;
        int decodeHeight = window.Height;
        long prefixSourceGeneration = nativeEffectTextureSource?.Generation ?? 0;
        bool prefix = prefixCorners > 0 && sampling.Sampler == TriangleSampler.PointWrap && composedSampler == TriangleSampler.PointWrap && TryPlanNativePrefix(command, prefixCorners, affine, page, clut, alternateShift, window, retainedPixels, textures, capabilities, replacements, out decodeWidth, out decodeHeight);
        if (prefix)
        {
            NativeTextureKey candidate = fullKey with { PrefixWidth = decodeWidth, PrefixHeight = decodeHeight };
            if (nativeTexturePages.TryGetValue(candidate, out cached))
            {
                sampling = sampling with { Scale = new(256f / decodeWidth, 256f / decodeHeight) };
                if (PilotDiagnosticsEnabled)
                {
                    textureDiagnosticPrefixEligible++;
                    textureDiagnosticFinalCurrent++;
                }
                return cached.Image;
            }
            if (nativeEffectTextureSource is not null && (nativeEffectTextureSource is not NativeBattleEffectTextureSource source || !source.TryProveNoReplacement(textures!, page, clut, window.X, window.Y, window.Width, window.Height, retainedPixels, alternateShift, capabilities?.DirectTextureFormat, primitiveSample)))
            {
                BlockNativePrefix(NativeBattleTexturePrefixBlockers.EffectReplacement);
                prefix = false;
                decodeWidth = window.Width;
                decodeHeight = window.Height;
            }
        }
        if (prefix)
        {
            sampling = sampling with { Scale = new(256f / decodeWidth, 256f / decodeHeight) };
            effectTextureGeneration = prefixSourceGeneration;
            if (PilotDiagnosticsEnabled)
            {
                textureDiagnosticPrefixEligible++;
            }
        }
        NativeTextureKey key = prefix ? fullKey with { PrefixWidth = decodeWidth, PrefixHeight = decodeHeight } : fullKey;
        if (!nativeTexturePages.TryGetValue(key, out cached))
        {
            int depth = (page >> 7) & 3;
            // Raw sampling excludes blend bits; replacement selection still uses the complete key above.
            NativeRawTextureKey rawKey = new((ushort)(page & 0x19F), depth == 2 ? (ushort)0 : (ushort)(clut & 0x7FFF), depth == 2 ? null : alternateShift, window.X, window.Y, decodeWidth, decodeHeight, depth == 2 ? capabilities?.DirectTextureFormat : null);
            bool reusableOrigins = sameTextureOrigins || modelTextureActorId is null && retainedPixels is not null;
            bool reusable = reusableOrigins && previousNativeTexturePages.TryGetValue(key, out cached) &&
                replacementReuse.Matches(key, decodeWidth, decodeHeight, replacements) &&
                (ReferenceEquals(previousTextureOwner, textures) || previousTextureOwner is not null && textures is not null && NativeBattleEffectTextureReader.HasSamePcRegionSource(previousTextureOwner, textures, page, clut, window.X, window.Y, window.Width, window.Height, retainedPixels));
            if (!reusable)
            {
                NativeBattleEffectTextureState textureState = textures ?? throw new NotSupportedException("Native polygon texture sampling requires its retained VRAM owner.");
                // A whole authored effect can replace a complete point-sampled page without creating its native RGBA image.
                if (!TextureFiltering && !prefix && !primaryOnly && depth < 2 && (alternateShift is null || devicePalette) && window is { X: 0, Y: 0, Width: 256, Height: 256 } &&
                    modelTextureActorId is null && command.TextureSourceOwner is null && drawMode.SceneCopyPalette is null && command.SceneCapture is null && retainedPixels is not null &&
                    window.Row == (page & 31) + depth * 32 &&
                    (replacements is null || !NativeBattleEffectTextureReader.HasModelReplacementCandidate(page, clut, 0, 0, 256, 256, replacements)) &&
                    nativeEffectTextureSource is NativeBattleEffectTextureSource source &&
                    source.TryApplyFullPageReplacement(textureState, page, clut, retainedPixels, primitiveSample, alternateShift) is { } direct)
                {
                    effectTextureGeneration = source.Generation;
                    source.ObservePresented(direct, textureState, page, clut, window.X, window.Y, window.Width, window.Height, retainedPixels, alternateShift);
                    sampling = sampling with { DevicePaletteShift = alternateShift };
                    nativeTexturePages.Add(key, new(direct, true, alternateShift));
                    return direct;
                }
                NativeBattlePcTextureWindowPixels? cachePixels = retainedPixels;
                if (cachePixels is null && modelTextureActorId is not null && depth < 2 && window.Row == (page & 31) + depth * 32 &&
                    window.X + decodeWidth <= 256 && window.Y + decodeHeight <= 256)
                {
                    // A current-pixel selection has no retained snapshot. Capture only the
                    // bounded words it reads so the same exact caches can compare its variants.
                    cachePixels = NativeBattlePcTextureWindowPixels.Capture(window.Row, new(window.X, window.Y, decodeWidth, decodeHeight), textureState);
                }
                // This cache stores only the indexed model composition, before effect and scene-copy selection.
                // Equal window words and live palette bytes produce the same composition across actor banks.
                NativeTextureKey modelKey = key with { Page = rawKey.Page, Clut = rawKey.Clut, Pixels = null, SampleKey = 0, ModelTextureActorId = null };
                Span<byte> modelPalette = stackalloc byte[512];
                int paletteByteOffset = 2 * ((((clut & 0x7FFF) >> 6) * 1024) + (clut & 63) * 16);
                int paletteBytes = depth == 0 ? 32 : 512;
                bool cacheModel = !primaryOnly && modelTextureActorId is not null && cachePixels is not null && alternateShift is null && !prefix && depth < 2 &&
                    paletteByteOffset + paletteBytes <= 2 * 1024 * 512 && replacements is not null &&
                    NativeBattleEffectTextureReader.HasModelReplacementCandidate(page, clut, window.X, window.Y, decodeWidth, decodeHeight, replacements, command.TextureSourceOwner);
                NativeModelTextureVariant? modelVariant = null;
                PixelImage? texture;
                if (cacheModel)
                {
                    // Replacement matching can inspect palette words absent from the decoded image.
                    modelPalette = modelPalette[..paletteBytes];
                    textureState.ReadVramInto(paletteByteOffset, modelPalette);
                    TryReuseNativeModelTexture(modelKey, cachePixels!, modelPalette, replacements!, out modelVariant);
                }
                if (modelVariant is not null)
                {
                    texture = modelVariant.Native;
                }
                else if (!TryReuseNativeRawTexture(rawKey, cachePixels, textureState, out texture))
                {
                    NativeBattlePcPaletteReceipt? palette = null;
                    BattleTextureTrace? trace = TextureTrace;
                    long started = trace is null ? 0 : Stopwatch.GetTimestamp();
                    texture = cachePixels is null
                        ? NativeBattleEffectTextureReader.DecodePcRegion(textureState, page, clut, window.X, window.Y, decodeWidth, decodeHeight, alternateShift, capabilities?.DirectTextureFormat)
                        : NativeBattleEffectTextureReader.DecodePcRegion(textureState, page, clut, window.X, window.Y, decodeWidth, decodeHeight, out palette, alternateShift, capabilities?.DirectTextureFormat, cachePixels);
                    if (PilotDiagnosticsEnabled)
                    {
                        textureDiagnosticDecodes++;
                        textureDiagnosticPixels += texture.Pixels.Length;
                        if (prefix)
                        {
                            textureDiagnosticPrefixImages++;
                            textureDiagnosticPrefixFullPixels += window.Width * window.Height;
                            textureDiagnosticPrefixCroppedPixels += decodeWidth * decodeHeight;
                        }
                    }
                    RetainNativeRawTexture(rawKey, texture, cachePixels, palette);
                    if (trace is not null)
                    {
                        trace.DecodeTicks += Stopwatch.GetTimestamp() - started;
                        trace.Decodes++;
                        trace.DecodedPixels += texture.Pixels.Length;
                    }
                }
                PixelImage raw = texture;
                PixelImage? decodedNative = alternateShift is null ? raw : null;
                if (modelVariant is not null)
                {
                    texture = modelVariant.Model;
                }
                else if (!primaryOnly && replacements is not null && alternateShift is null)
                {
                    BattleTextureTrace? trace = TextureTrace;
                    PixelImage original = texture;
                    long started = trace is null ? 0 : Stopwatch.GetTimestamp();
                    texture = NativeBattleEffectTextureReader.ApplyModelReplacements(texture, textureState, page, clut, window.X, window.Y, retainedPixels, replacements, command.TextureSourceOwner, stageCompositionMemo);
                    if (trace is not null)
                    {
                        trace.ModelReplacementTicks += Stopwatch.GetTimestamp() - started;
                        trace.ModelReplacementCalls++;
                        if (!ReferenceEquals(texture, original))
                        {
                            trace.ModelReplacementImages++;
                            trace.ModelReplacementPixels += texture.Pixels.Length;
                        }
                    }
                }
                if (cacheModel && modelVariant is null)
                {
                    texture = RetainNativeModelTexture(modelKey, modelTextureActorId!, cachePixels!, modelPalette, raw, texture, replacements!);
                }
                if (!primaryOnly && nativeEffectTextureSource is not null && !prefix)
                {
                    BattleTextureTrace? trace = TextureTrace;
                    long started = trace is null ? 0 : Stopwatch.GetTimestamp();
                    texture = nativeEffectTextureSource.ApplyDecoded(texture, decodedNative, textures!, page, clut, window.X, window.Y, window.Width, window.Height, retainedPixels, alternateShift, capabilities?.DirectTextureFormat, primitiveSample);
                    effectTextureGeneration = nativeEffectTextureSource.Generation;
                    if (trace is not null)
                    {
                        trace.EffectReplacementTicks += Stopwatch.GetTimestamp() - started;
                    }
                }
                nativeEffectTextureSource?.ObservePresented(texture, textureState, page, clut, window.X, window.Y, decodeWidth, decodeHeight, retainedPixels);
                cached = new(texture, !ReferenceEquals(texture, raw));
            }
            else
            {
                if (PilotDiagnosticsEnabled)
                {
                    textureDiagnosticFinalPrevious++;
                }
                if (textures is not null)
                {
                    TryReuseNativeRawTexture(rawKey, retainedPixels, textures, out _, promotion: true);
                }
            }
            nativeTexturePages.Add(key, cached);
        }
        else if (PilotDiagnosticsEnabled)
        {
            textureDiagnosticFinalCurrent++;
        }
        if (sampleBinding && cached.Composed)
        {
            sampling = sampling with { Sampler = composedSampler };
        }
        sampling = sampling with { DevicePaletteShift = cached.DevicePaletteShift };
        return cached.Image;
    }

    private bool TryPlanNativePrefix(in NativeBattleLogicalCommandView command, int corners, bool affine, ushort page, ushort clut, byte? alternateShift, NativeBattlePcTextureWindowSelection window, NativeBattlePcTextureWindowPixels? retainedPixels, NativeBattleEffectTextureState? textures, NativeBattlePrimitiveCapabilities? capabilities, IReadOnlyList<NativeBattleTextureReplacement>? replacements, out int width, out int height)
    {
        width = window.Width;
        height = window.Height;
        if (!affine)
        {
            return BlockNativePrefix(NativeBattleTexturePrefixBlockers.Affine);
        }
        if (window.X != 0 || window.Y != 0 || window.Width != 256 || window.Height != 256 || window.ScaleU != 1f / 256 || window.ScaleV != 1f / 256)
        {
            return BlockNativePrefix(NativeBattleTexturePrefixBlockers.Window);
        }
        if (retainedPixels is null || textures is null)
        {
            return BlockNativePrefix(NativeBattleTexturePrefixBlockers.RetainedPixels);
        }
        int depth = (page >> 7) & 3;
        if (depth == 3 || alternateShift > 1 || depth == 1 && (clut & 63) * 16 + 256 > 1024 || depth == 2 && capabilities?.DirectTextureFormat is not (NativeBattlePcDirectTextureFormat.Rgb555 or NativeBattlePcDirectTextureFormat.Rgb565))
        {
            return BlockNativePrefix(NativeBattleTexturePrefixBlockers.Format);
        }
        retainedPixels.ValidateMapping(window.Row, new(0, 0, 256, 256));
        int pixelsPerWord = 4 >> depth;
        if (retainedPixels.X != (page & 15) * 64 || retainedPixels.Y != (page & 16) * 16 || retainedPixels.Width != 256 / pixelsPerWord || retainedPixels.Height != 256)
        {
            return BlockNativePrefix(NativeBattleTexturePrefixBlockers.RetainedPixels);
        }
        int maximumU = 0;
        int maximumV = 0;
        int stride = (command.Opcode & 16) != 0 ? 3 : 2;
        for (int corner = 0; corner < corners; corner++)
        {
            uint uv = command.WordSpan[2 + corner * stride];
            maximumU = Math.Max(maximumU, (byte)uv);
            maximumV = Math.Max(maximumV, (byte)(uv >> 8));
        }
        int prefixWidth = 1;
        int prefixHeight = 1;
        while (prefixWidth <= maximumU)
        {
            prefixWidth *= 2;
        }
        while (prefixHeight <= maximumV)
        {
            prefixHeight *= 2;
        }
        if (prefixWidth == 256 && prefixHeight == 256)
        {
            return BlockNativePrefix(NativeBattleTexturePrefixBlockers.NoReduction);
        }
        textures.Validate();
        if (alternateShift is null && replacements is not null && NativeBattleEffectTextureReader.HasModelReplacementCandidate(page, clut, window.X, window.Y, window.Width, window.Height, replacements, command.TextureSourceOwner))
        {
            return BlockNativePrefix(NativeBattleTexturePrefixBlockers.ModelReplacement);
        }
        width = prefixWidth;
        height = prefixHeight;
        return true;
    }

    private bool BlockNativePrefix(NativeBattleTexturePrefixBlockers reason)
    {
        if (PilotDiagnosticsEnabled)
        {
            textureDiagnosticPrefixBlocked++;
            textureDiagnosticPrefixBlockers |= reason;
        }
        return false;
    }

    private bool TryReuseNativeRawTexture(NativeRawTextureKey key, NativeBattlePcTextureWindowPixels? pixels, NativeBattleEffectTextureState textures, [NotNullWhen(true)] out PixelImage? image, bool promotion = false)
    {
        image = null;
        if (pixels is not null && preparedBattleRawTextures is { } prepared && prepared.Remove(key, out PreparedBattleRawTexture? texture))
        {
            RetainNativeRawTexture(key, texture.Image, texture.Pixels, texture.Palette);
            if (prepared.Count == 0)
            {
                preparedBattleRawTextures = null;
            }
        }
        if (pixels is null || !nativeRawTexturePages.TryGetValue(key, out NativeRawTextureVariants? variants))
        {
            if (PilotDiagnosticsEnabled && !promotion)
            {
                textureDiagnosticNoCandidate++;
            }
            return false;
        }
        pixels.Validate();
        int wordHash = RawTextureWordHash(pixels.Data);
        bool matchingWords = false;
        for (int index = variants.Candidates.Count - 1; index >= 0; index--)
        {
            LinkedListNode<NativeRawTextureCandidate> node = variants.Candidates[index];
            NativeRawTextureCandidate candidate = node.Value;
            if (candidate.WordHash != wordHash || candidate.X != pixels.X || candidate.Y != pixels.Y || candidate.Width != pixels.Width || candidate.Height != pixels.Height ||
                candidate.Data != pixels.Data && !candidate.Data.AsSpan().SequenceEqual(pixels.Data.AsSpan()))
            {
                continue;
            }
            matchingWords = true;
            if (candidate.Palette is { } palette)
            {
                if (!palette.Matches(textures))
                {
                    continue;
                }
            }
            else
            {
                textures.Validate();
            }
            if (PilotDiagnosticsEnabled)
            {
                if (promotion)
                {
                    textureDiagnosticPromotions++;
                }
                else if (candidate.LastRender == textureDiagnosticRender)
                {
                    textureDiagnosticRawCurrent++;
                }
                else
                {
                    textureDiagnosticRawPrevious++;
                }
            }
            candidate.LastRender = textureDiagnosticRender;
            nativeRawTextureRecent.Remove(node);
            nativeRawTextureRecent.AddLast(node);
            image = candidate.Image;
            return true;
        }
        if (PilotDiagnosticsEnabled && !promotion)
        {
            if (matchingWords)
            {
                textureDiagnosticPaletteMismatch++;
            }
            else
            {
                textureDiagnosticWordMismatch++;
            }
        }
        return false;
    }

    private void RetainNativeRawTexture(NativeRawTextureKey key, PixelImage image, NativeBattlePcTextureWindowPixels? pixels, NativeBattlePcPaletteReceipt? palette)
    {
        if (pixels is null)
        {
            return;
        }
        if (((key.Page >> 7) & 3) < 2 && (palette is null || (palette.Clut & 0x7FFF) != key.Clut))
        {
            throw new InvalidDataException("An indexed native image cache entry requires its decoder's exact CLUT receipt.");
        }
        int bytes = checked(image.Width * image.Height * 4 + pixels.Data.Length + (palette?.RetainedBytes ?? 0));
        if (bytes > MaximumRawTextureBytes)
        {
            if (PilotDiagnosticsEnabled)
            {
                textureDiagnosticBudgetSkip++;
            }
            return;
        }
        nativeRawTexturePages.TryGetValue(key, out NativeRawTextureVariants? variants);
        while (nativeRawTextureRecent.Count >= MaximumRawTextureCandidates || nativeRawTextureBytes > MaximumRawTextureBytes - bytes)
        {
            LinkedListNode<NativeRawTextureCandidate> oldest = nativeRawTextureRecent.First!;
            nativeRawTextureRecent.RemoveFirst();
            NativeRawTextureVariants owner = nativeRawTexturePages[oldest.Value.Key];
            owner.Candidates.Remove(oldest);
            if (owner.Candidates.Count == 0)
            {
                nativeRawTexturePages.Remove(oldest.Value.Key);
            }
            nativeRawTextureBytes -= oldest.Value.Bytes;
            if (PilotDiagnosticsEnabled)
            {
                textureDiagnosticEvictions++;
            }
        }
        if (variants is null || variants.Candidates.Count == 0)
        {
            nativeRawTexturePages.Add(key, variants ??= new());
        }
        if (image.Width == NativeBattleTextureUploadSlot.PageSize && image.Height == NativeBattleTextureUploadSlot.PageSize)
        {
            variants.UploadSlot ??= new(nativeTextureUploadOwner);
            variants.UploadSlot.Register(image);
        }
        NativeRawTextureCandidate candidate = new(key, image, pixels, RawTextureWordHash(pixels.Data), palette, bytes, textureDiagnosticRender);
        variants.Candidates.Add(nativeRawTextureRecent.AddLast(candidate));
        nativeRawTextureBytes += bytes;
    }

    private int RawTextureWordHash(ImmutableArray<byte> data)
    {
        // A hash only filters candidates. The original words and used palette still determine equality.
        return nativeRawTextureWordHashes.GetValue(ImmutableCollectionsMarshal.AsArray(data)!, static bytes =>
        {
            HashCode hash = new();
            hash.AddBytes(bytes);
            return new(hash.ToHashCode());
        }).Value;
    }

    public void ClearNativeRawTextureCache()
    {
        nativeRawTexturePages.Clear();
        nativeRawTextureRecent.Clear();
        nativeRawTextureWordHashes.Clear();
        nativeTextureUploadOwner = new();
        nativeRawTextureBytes = 0;
        sceneReplayRootRenderer = null;
        pilotInterval?.ClearMaterials();
        pilotActorMaterials?.Clear();
        BeginNativeSamplerSubmission(null);
        ClearNativeModelTextureVariants();
        stageCompositionMemo.Clear();
        nativeSamplerModelProofs.Clear();
    }

    public NativeBattleRawTextureContentSummary InspectNativeRawTextureContent()
    {
        HashSet<PixelImage> references = new(ReferenceEqualityComparer.Instance);
        Dictionary<int, List<PixelImage>> contents = [];
        int uniqueContents = 0;
        int lastRenderEntries = 0;
        long referenceBytes = 0;
        long contentBytes = 0;
        foreach (NativeRawTextureCandidate candidate in nativeRawTextureRecent)
        {
            if (candidate.LastRender == textureDiagnosticRender)
            {
                lastRenderEntries++;
            }
            PixelImage image = candidate.Image;
            if (!references.Add(image))
            {
                continue;
            }
            long bytes = checked((long)image.Pixels.Length * 4);
            referenceBytes += bytes;
            HashCode hash = new();
            hash.Add(image.Width);
            hash.Add(image.Height);
            foreach (Rgba32 pixel in image.Pixels)
            {
                hash.Add(pixel);
            }
            int key = hash.ToHashCode();
            if (!contents.TryGetValue(key, out List<PixelImage>? matches))
            {
                matches = [];
                contents.Add(key, matches);
            }
            bool duplicate = false;
            foreach (PixelImage prior in matches)
            {
                if (prior.Width == image.Width && prior.Height == image.Height && prior.Pixels.AsSpan().SequenceEqual(image.Pixels))
                {
                    duplicate = true;
                    break;
                }
            }
            if (!duplicate)
            {
                matches.Add(image);
                uniqueContents++;
                contentBytes += bytes;
            }
        }
        return new(textureDiagnosticRender, nativeRawTextureRecent.Count, references.Count, uniqueContents, referenceBytes, contentBytes, referenceBytes - contentBytes, lastRenderEntries);
    }

    private static bool SameTextureOrigins(NativeBattleEffectTextureState? previous, NativeBattleEffectTextureState? current)
    {
        if (ReferenceEquals(previous, current))
        {
            return true;
        }
        bool samePixels = previous?.LiveTextureSources is { } before && current?.LiveTextureSources is { } after ? before.SequenceEqual(after) : previous?.LiveTextureSources is null && current?.LiveTextureSources is null;
        bool sameRegistrations = previous?.TextureRegistrations is { } previousRegistrations && current?.TextureRegistrations is { } currentRegistrations ? previousRegistrations.SequenceEqual(currentRegistrations) : previous?.TextureRegistrations is null && current?.TextureRegistrations is null;
        return samePixels && sameRegistrations;
    }

    private Vector2 NativeSceneCaptureImagePosition(int x, int y, uint flags)
    {
        float unit = (flags & 1) != 0 ? 1 : 0.125f;
        return new(x * unit * Width / 320, y * unit * Height / 216);
    }

    private Vector2 NativeScreenCoveragePosition(NativeBattleScreenCoverage coverage, int corner)
    {
        return new(((corner & 1) == 0 ? coverage.Left : coverage.Right) * Width, (corner < 2 ? coverage.Top : coverage.Bottom) * Height);
    }

    private void DrawNativePrimitiveTile(NativeBattlePreparedPrimitiveFrame frame, in NativeBattleLogicalCommandView command, NativeBattlePrimitiveDrawMode drawMode, byte pass)
    {
        bool semi = (command.Opcode & 2) != 0;
        if (pass == 1 && semi || pass == 2 && !semi)
        {
            return;
        }
        bool point = (command.Opcode & 0xFC) == 0x68;
        if (command.WordSpan.Length != (point ? 2 : 3))
        {
            throw new InvalidDataException("Native TILE requires its original RGB, XY and selected size fields.");
        }
        int blend = drawMode.BlendMode ?? throw new NotSupportedException("Native TILE requires its executed ABR.");
        NativeBattlePrimitiveColor diffuse = (frame.LastColorState ?? throw new NotSupportedException("Native TILE requires its retained PC color owner.")).Untextured(command.WordSpan[0], semi, blend);
        ReadOnlySpan<int> sourceDepths = command.VertexPayloadSpan;
        bool perspective = !sourceDepths.IsEmpty && sourceDepths[0] != 0 && (frame.LastDescriptorPerspective ?? throw new NotSupportedException("Native TILE requires its executed descriptor depth mode."));
        ImmutableArray<int> depths = sourceDepths.IsEmpty ? [] : Enumerable.Repeat(sourceDepths[0], 4).ToImmutableArray();
        ImmutableArray<NativeBattlePrimitiveDepthVertex> vertices = (frame.LastDepthState ?? throw new NotSupportedException("Native TILE requires its retained depth dispatch owner.")).Project461220(command.OrderingBucket ?? throw new InvalidDataException("Native TILE lacks its original bucket."), perspective, command.Flags20, depths);
        int x = unchecked((short)command.WordSpan[1]);
        int y = unchecked((short)(command.WordSpan[1] >> 16));
        int width = point ? (command.Flags20 & 1) != 0 ? 1 : 8 : (ushort)command.WordSpan[2];
        int height = point ? width : (ushort)(command.WordSpan[2] >> 16);
        NativeBattlePilotPrimitiveSample pilot = default;
        if (command.SceneCapture?.Kind != NativeBattleSceneCaptureKind.Image)
        {
            PreparePilotPrimitiveSample(command, frame.LastDepthState!, perspective, ref pilot);
        }
        NativeBattlePrimitiveViewportProjector viewport = default;
        PrimitiveVertex At(in NativeBattleLogicalCommandView command, in NativeBattlePilotPrimitiveSample pilot, int px, int py, int corner)
        {
            if (!viewport.IsPrepared)
            {
                viewport = new(ProjectionBounds, command.Flags20, drawMode);
            }
            NativeBattlePrimitiveDepthVertex depth = vertices[0];
            if (TrySamplePilotCorner(pilot, viewport, corner, out Vector2 position, out NativeBattlePrimitiveDepthVertex sampledDepth))
            {
                depth = sampledDepth;
            }
            else
            {
                position = viewport.Project(px, py);
            }
            if (command.SceneCapture?.Kind == NativeBattleSceneCaptureKind.Image)
            {
                position = NativeSceneCaptureImagePosition(px, py, command.Flags20);
            }
            if (command.ScreenCoverage is { } coverage)
            {
                position = NativeScreenCoveragePosition(coverage, corner);
            }
            return new(position.X, position.Y, depth.Depth, depth.ReciprocalW, Vector2.Zero, diffuse.Rgb, diffuse.Alpha);
        }
        PrimitiveVertex a = At(command, pilot, x, y, 0);
        PrimitiveVertex b = At(command, pilot, x + width, y, 1);
        PrimitiveVertex c = At(command, pilot, x, y + height, 2);
        PrimitiveVertex d = At(command, pilot, x + width, y + height, 3);
        int submitted = DrawnTriangles;
        QueueNativePrimitive(a, b, c, null, semi ? blend : -1, pass, actorOpacity: frame.ActorOpacity(command.PresentationActorId));
        if (PilotDiagnosticsEnabled && DrawnTriangles > submitted)
        {
            ObservePilotSubmittedTriangle(command, drawMode, pass, a, b, c, 0, 1, 2);
        }
        submitted = DrawnTriangles;
        QueueNativePrimitive(b, d, c, null, semi ? blend : -1, pass, actorOpacity: frame.ActorOpacity(command.PresentationActorId));
        if (PilotDiagnosticsEnabled && DrawnTriangles > submitted)
        {
            ObservePilotSubmittedTriangle(command, drawMode, pass, b, d, c, 1, 3, 2);
        }
    }

    private void QueueNativePrimitive(PrimitiveVertex a, PrimitiveVertex b, PrimitiveVertex c, PixelImage? texture, int blend, byte pass, bool centroidTextureSampling = false, float actorOpacity = 1, SceneColorGrade grade = default, TriangleSampler sampler = TriangleSampler.PointWrap, byte? devicePaletteShift = null, float? authoredCutoff = null)
    {
        static float Edge(in PrimitiveVertex first, in PrimitiveVertex second, float x, float y) => (second.X - first.X) * (y - first.Y) - (second.Y - first.Y) * (x - first.X);
        float area = Edge(a, b, c.X, c.Y);
        if (!float.IsFinite(area) || area == 0)
        {
            return;
        }
        if (area < 0)
        {
            (b, c) = (c, b);
            area = -area;
        }
        DrawnTriangles++;
        if (TriangleRenderer is { } renderer)
        {
            static TriangleVertex Convert(in PrimitiveVertex vertex) => new(new Vector2(vertex.X, vertex.Y), vertex.Z, vertex.ReciprocalW, vertex.Uv, new Vector4(vertex.Color / 255f, vertex.Alpha / 255f));
            TriangleMaterial material = NativePrimitiveMaterial(texture, blend, pass, centroidTextureSampling, sampler);
            if (authoredCutoff is float cutoff)
            {
                material = new(texture, pass == 2 ? TriangleBlend.Alpha : TriangleBlend.Replace, TriangleDepthComparison.LessEqual, pass == 1, cutoff, sampler);
            }
            material = WithNativeActorOpacity(material, blend, actorOpacity) with { ColorGrade = grade, NativeAlternatePaletteShift = devicePaletteShift };
            renderer.Draw(Convert(a), Convert(b), Convert(c), material);
            return;
        }
        int left = Math.Clamp((int)MathF.Floor(Math.Min(a.X, Math.Min(b.X, c.X))), 0, Width - 1);
        int right = Math.Clamp((int)MathF.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X))), 0, Width - 1);
        int top = Math.Clamp((int)MathF.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y))), 0, Height - 1);
        int bottom = Math.Clamp((int)MathF.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y))), 0, Height - 1);
        nativeTriangles.Add(new(a, b, c, texture, blend, pass, area, left, right, top, bottom, ActorOpacity: actorOpacity, Grade: grade, Sampler: sampler, AuthoredCutoff: authoredCutoff));
    }

    private static TriangleMaterial NativePrimitiveMaterial(PixelImage? texture, int blend, byte pass, bool centroidTextureSampling, TriangleSampler sampler = TriangleSampler.PointWrap)
    {
        TriangleBlend equation = blend switch
        {
            -1 => TriangleBlend.Replace,
            0 or 2 => TriangleBlend.Alpha,
            1 => TriangleBlend.Add,
            3 => TriangleBlend.AlphaAdd,
            _ => throw new NotSupportedException("Unsupported native blend equation.")
        };
        float minimumAlpha = texture is null ? 0 : pass == 1 ? 112f / 255 : pass == 2 && blend == 0 ? 122f / 255 : 1f / 255;
        return new(texture, equation, TriangleDepthComparison.LessEqual, pass == 1, minimumAlpha, sampler)
        {
            CentroidTextureSampling = centroidTextureSampling && texture is not null
        };
    }

    private static TriangleMaterial WithNativeActorOpacity(TriangleMaterial material, int nativeBlend, float opacity)
    {
        if (opacity == 1)
        {
            return material;
        }
        return material with
        {
            Blend = nativeBlend == -1 ? TriangleBlend.Alpha : nativeBlend == 1 ? TriangleBlend.AlphaAdd : material.Blend,
            ActorOpacity = opacity,
            ActorOpacityReplacesAlpha = nativeBlend is -1 or 1,
            DepthWrite = false
        };
    }

    private void RasterNativePrimitive(NativeRasterTriangle triangle, int stripeTop, int stripeBottom)
    {
        static float Edge(PrimitiveVertex first, PrimitiveVertex second, float x, float y) => (second.X - first.X) * (y - first.Y) - (second.Y - first.Y) * (x - first.X);
        static bool Inside(float value, PrimitiveVertex first, PrimitiveVertex second) => value > 0 || value == 0 && (second.Y < first.Y || second.Y == first.Y && second.X > first.X);
        PrimitiveVertex a = triangle.A;
        PrimitiveVertex b = triangle.B;
        PrimitiveVertex c = triangle.C;
        PixelImage? texture = triangle.Texture;
        Bc7TextureLevel? blocks = isSceneReplay && texture is not null ? Bc7TextureLevel.Find(texture) : null;
        int blend = triangle.Blend;
        byte pass = triangle.Pass;
        float area = triangle.Area;
        int left = triangle.Left;
        int right = triangle.Right;
        int top = Math.Max(triangle.Top, stripeTop);
        int bottom = Math.Min(triangle.Bottom, stripeBottom);
        if (sceneReplaySampleColumns is not null && sceneReplayPixelBounds is { } clipped)
        {
            left = Math.Max(left, clipped.X);
            right = Math.Min(right, clipped.X + clipped.Width - 1);
            top = Math.Max(top, clipped.Y);
            bottom = Math.Min(bottom, clipped.Y + clipped.Height - 1);
            if (left > right || top > bottom)
            {
                return;
            }
        }
        for (int y = top; y <= bottom; y++)
        {
            if (sceneReplaySampleRows is { } sampleRows && !sampleRows[y])
            {
                continue;
            }
            for (int x = left; x <= right; x++)
            {
                if (sceneReplaySampleColumns is { } sampleColumns && !sampleColumns[x])
                {
                    continue;
                }
                //The PC's -.5 transformed-vertex bias and integer pixel centers are equivalent to these half-pixel samples.
                float ea = Edge(b, c, x + 0.5f, y + 0.5f);
                float eb = Edge(c, a, x + 0.5f, y + 0.5f);
                float ec = Edge(a, b, x + 0.5f, y + 0.5f);
                if (!Inside(ea, b, c) || !Inside(eb, c, a) || !Inside(ec, a, b))
                {
                    continue;
                }
                float wa = ea / area;
                float wb = eb / area;
                float wc = ec / area;
                float z = a.Z + (b.Z - a.Z) * wb + (c.Z - a.Z) * wc;
                int index = y * Width + x;
                if (!float.IsFinite(z) || z < 0 || z > 1 || z > depth[index])
                {
                    continue;
                }
                Vector3 color = a.Color + (b.Color - a.Color) * wb + (c.Color - a.Color) * wc;
                float alpha = (a.Alpha + (b.Alpha - a.Alpha) * wb + (c.Alpha - a.Alpha) * wc) / 255;
                if (texture is not null)
                {
                    float rhw = a.ReciprocalW * wa + b.ReciprocalW * wb + c.ReciprocalW * wc;
                    if (!float.IsFinite(rhw) || rhw <= 0)
                    {
                        continue;
                    }
                    Vector2 uv = (a.Uv * (a.ReciprocalW * wa) + b.Uv * (b.ReciprocalW * wb) + c.Uv * (c.ReciprocalW * wc)) / rhw;
                    Vector4 texel = BattleTextureSampling.Sample(texture, uv, triangle.Sampler, blocks);
                    if (texel.W < (triangle.AuthoredCutoff ?? (pass == 1 ? 112f / 255 : pass == 2 && blend == 0 ? 122f / 255 : 1f / 255)))
                    {
                        continue;
                    }
                    color *= new Vector3(texel.X, texel.Y, texel.Z);
                    //D3DTBLEND_MODULATE selects texture alpha when the texture has an alpha channel.
                    alpha = triangle.AuthoredCutoff.HasValue ? alpha * texel.W : texel.W;
                }
                if (triangle.Grade.Enabled)
                {
                    color = triangle.Grade.Apply(color / 255) * 255;
                }
                BlendNativePcPrimitive(index * 4, color, alpha, blend, triangle.ActorOpacity);
                if (pass == 1 && triangle.ActorOpacity == 1)
                {
                    depth[index] = z;
                }
            }
        }
    }

    private void BlendNativePcPrimitive(int pixel, Vector3 color, float alpha, int blend, float actorOpacity = 1)
    {
        for (int component = 0; component < 3; component++)
        {
            float source = Math.Clamp(color[component], 0, 255);
            float destination = pixels[pixel + component];
            float result = blend switch
            {
                -1 => source,
                0 or 2 => source * alpha + destination * (1 - alpha),
                1 => source + destination,
                3 => source * alpha + destination,
                _ => throw new NotSupportedException("Native PC primitive has no supported device blend equation.")
            };
            result = destination + (result - destination) * actorOpacity;
            pixels[pixel + component] = (byte)Math.Clamp((int)result, 0, 255);
        }
        pixels[pixel + 3] = 255;
    }
}
