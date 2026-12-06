using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private const long SceneCopyImageBudget = 64L * 1024 * 1024;
    private const int SceneReplayRetainedTriangleLimit = 65536;

    /// <summary>Allows replay caching for model images published immutably by the battle resource catalog.</summary>
    public bool RetainPublishedSceneModelReplacements { get; set; }
    private sealed record SceneReplayBuffer(byte[] Pixels, float[] Depth)
    {
        internal readonly List<NativeRasterTriangle> Triangles = [];
    }

    private sealed class SceneReplayContext
    {
        internal readonly Dictionary<long, ReadOnlyMemory<ushort>> Words = [];
        internal readonly Dictionary<long, PixelBounds> ClippedWords = [];
        internal readonly HashSet<long> Active = [];
        internal readonly HashSet<long> Requested = [];
        internal SceneReplayMemo? Memo;
        internal List<SceneReplayBuffer> Buffers = [];
        internal NativeBattlePreparedPrimitiveFrame? DemandFrame;
        internal NativeBattleEffectTextureState? DemandTextures;
        internal Dictionary<long, PixelBounds>? Demand;
        internal bool HasNestedReplay;
    }

    private sealed class SceneReplayMemo
    {
        internal required WeakReference<ImmutableDictionary<long, NativeBattleSceneReplaySource>> Sources;
        internal required NativeBattlePrimitiveCapabilities? Capabilities;
        internal required INativeBattleEffectTextureSource? TextureSource;
        internal required IReadOnlyList<NativeBattleTextureReplacement>? ModelReplacements;
        internal required long TextureGeneration;
        internal required bool TextureFiltering;
        internal required long[] Dependencies;
        internal readonly Dictionary<long, (ushort[] Words, long[] Dependencies, PixelBounds? Clipped, WeakReference<NativeBattleSceneReplaySource>? IndependentSource)> Roots = [];
        internal readonly Queue<long> Order = [];
        internal readonly Dictionary<SceneCopyTextureKey, PixelImage> Images = [];
        private readonly Queue<(SceneCopyTextureKey Key, long Bytes)> imageOrder = [];
        private long imageBytes;

        internal void AddImage(SceneCopyTextureKey key, PixelImage image, long bytes)
        {
            long retained = checked(bytes * 2);
            if (retained > SceneCopyImageBudget || Images.ContainsKey(key))
            {
                return;
            }
            while (Images.Count >= 64 || imageBytes > SceneCopyImageBudget - retained)
            {
                var oldest = imageOrder.Dequeue();
                Images.Remove(oldest.Key);
                imageBytes -= oldest.Bytes;
            }
            Images.Add(key, image);
            imageOrder.Enqueue((key, retained));
            imageBytes += retained;
        }

        internal void Add(long id, ushort[] words, PixelBounds? clipped, WeakReference<NativeBattleSceneReplaySource>? independentSource)
        {
            var entry = (words, Dependencies, clipped, independentSource);
            if (Roots.ContainsKey(id))
            {
                Roots[id] = entry;
                return;
            }
            while (Roots.Count >= 64)
            {
                Roots.Remove(Order.Dequeue());
            }
            Roots.Add(id, entry);
            Order.Enqueue(id);
        }

        internal void KeepIndependentRoots(SceneReplayMemo previous, ImmutableDictionary<long, NativeBattleSceneReplaySource> sources)
        {
            foreach (long id in previous.Order)
            {
                var entry = previous.Roots[id];
                if (entry.IndependentSource is { } source && source.TryGetTarget(out var original) && sources.TryGetValue(id, out var current) && ReferenceEquals(original, current))
                {
                    Add(id, entry.Words, entry.Clipped, source);
                }
            }
        }
    }

    private SceneReplayContext sceneReplayContext = new();
    private SceneReplayMemo? sceneReplayMemo;
    private BattleRenderer? sceneReplayRootRenderer;
    private bool[]? sceneReplaySampleColumns;
    private bool[]? sceneReplaySampleRows;
    private PixelBounds? sceneReplayPixelBounds;
    private bool isSceneReplay;
    private Func<int, int, bool, PixelImage>? sceneCopyUiTexture;
    private readonly record struct SceneCopyTextureKey(PixelImage Image, ImmutableArray<NativeBattleSceneCopyRegion> Regions, NativeBattlePcTextureWindowSelection Window, ushort Page, ImmutableArray<ushort> Palette, int? Blend, NativeBattlePcDirectTextureFormat? Format, byte? PaletteShift, bool SubtractUsesNormalizedColor);
    private readonly Dictionary<SceneCopyTextureKey, PixelImage> sceneCopyImages = [];
    private long sceneCopyImageBytes;

    private void ConfigureSceneReplaySampling(NativeBattlePreparedPrimitiveFrame frame)
    {
        if (!isSceneReplay || frame.LastPcRenderTail is not null)
        {
            sceneReplaySampleColumns = null;
            sceneReplaySampleRows = null;
            return;
        }
        foreach (ref readonly NativeBattleLogicalResolvedCommand command in frame.LastCommands)
        {
            if (HasUnprovedReplayMaterial(command))
            {
                sceneReplaySampleColumns = null;
                sceneReplaySampleRows = null;
                return;
            }
        }
        if (sceneReplaySampleColumns is not null)
        {
            return;
        }
        sceneReplaySampleColumns = new bool[Width];
        sceneReplaySampleRows = new bool[Height];
        for (int x = 0; x < 320; x++)
        {
            int px = Math.Min(Width - 1, (int)(((long)x * 2 + 1) * Width / (320 * 2L)));
            sceneReplaySampleColumns[px] = true;
        }
        for (int y = 0; y < 216; y++)
        {
            int py = Math.Min(Height - 1, (int)(((long)y * 2 + 1) * Height / (216 * 2L)));
            sceneReplaySampleRows[py] = true;
        }
    }

    private static bool HasUnprovedReplayMaterial(in NativeBattleLogicalResolvedCommand resolved)
    {
        byte opcode = resolved.Command.Opcode;
        bool drawable = (opcode & 0xE0) == 0x20 || opcode is 0x40 or 0x42 or 0x50 or 0x52 or 0x64 or 0x66 || (opcode & 0xFC) is 0x60 or 0x68;
        bool semi = (opcode & 2) != 0;
        if (!drawable || resolved.Pass == 0 || resolved.Pass == 1 && semi || resolved.Pass == 2 && !semi)
        {
            return false;
        }
        return resolved.DrawMode.BlendMode is not (>= 0 and <= 3);
    }

    private void BeginSceneReplay(NativeBattlePreparedPrimitiveFrame frame, NativeBattlePrimitiveCapabilities? capabilities, IReadOnlyList<NativeBattleTextureReplacement>? replacements, INativeBattleEffectTextureSource? textureSource, NativeBattleEffectTextureState? textures)
    {
        sceneReplayContext = new() { Buffers = sceneReplayContext.Buffers };
        ImmutableDictionary<long, NativeBattleSceneReplaySource>? sources = frame.SceneReplaySources;
        if (sources is null || sources.Count > 64)
        {
            sceneReplayMemo = null;
            return;
        }
        bool replacedModels = replacements is { Count: > 0 };
        bool populatedUi = sources.Values.Any(source => source.UiFrame is { } ui && (!ui.Opaque.IsEmpty || ui.Semi.Any(batch => !batch.Quads.IsEmpty)));
        if (sources.Count > 0 && (replacedModels || populatedUi))
        {
            sceneReplayContext.DemandFrame = frame;
            sceneReplayContext.DemandTextures = textures;
        }
        if (populatedUi || replacedModels && !RetainPublishedSceneModelReplacements)
        {
            sceneReplayMemo = null;
            return;
        }
        long generation = textureSource?.Generation ?? 0;
        IReadOnlyList<NativeBattleTextureReplacement>? publication = replacedModels ? replacements : null;
        SceneReplayMemo? previousMemo = sceneReplayMemo;
        bool sameMaterials = previousMemo is not null && previousMemo.Capabilities == capabilities && ReferenceEquals(previousMemo.ModelReplacements, publication) &&
            ReferenceEquals(previousMemo.TextureSource, textureSource) && previousMemo.TextureGeneration == generation && previousMemo.TextureFiltering == TextureFiltering;
        if (!sameMaterials || !previousMemo!.Sources.TryGetTarget(out var previous) || !ReferenceEquals(previous, sources))
        {
            SceneReplayMemo memo = new()
            {
                Sources = new(sources),
                Capabilities = capabilities,
                TextureSource = textureSource,
                ModelReplacements = publication,
                TextureGeneration = generation,
                TextureFiltering = TextureFiltering,
                // With at most64 pool IDs this conservative footprint cannot exceed a valid render's source bound.
                Dependencies = sources.Keys.ToArray()
            };
            // The next completed draw can replace an unrelated bank while a published scene copy still reads the same root.
            if (sameMaterials && RetainPublishedSceneModelReplacements)
            {
                memo.KeepIndependentRoots(previousMemo!, sources);
            }
            sceneReplayMemo = memo;
        }
        sceneReplayContext.Memo = sceneReplayMemo;
    }

    private static Dictionary<long, PixelBounds> CollectSceneReplayDemand(NativeBattlePreparedPrimitiveFrame frame, NativeBattleEffectTextureState? textures)
    {
        Dictionary<long, PixelBounds> demand = [];
        Visit(frame, textures);
        foreach (NativeBattleSceneReplaySource source in frame.SceneReplaySources!.Values)
        {
            Visit(source.Frame, source.Textures);
        }
        return demand;

        void Visit(NativeBattlePreparedPrimitiveFrame prepared, NativeBattleEffectTextureState? state)
        {
            Add(state?.SceneCopies);
            if (state?.PresentationTextures is { } actorBanks)
            {
                foreach (NativeBattlePresentationTextureBank actor in actorBanks.Values)
                {
                    Add(actor.Textures.SceneCopies);
                }
            }
            foreach (NativeBattlePcTextureWindowPixels ordered in prepared.LastTextureSnapshots ?? [])
            {
                Add(ordered.SceneCopies);
            }
            foreach (ref readonly NativeBattleLogicalResolvedCommand command in prepared.LastCommands)
            {
                Add(command.DrawMode.SampledStagePixels?.SceneCopies);
            }
        }

        void Add(ImmutableArray<NativeBattleSceneCopyRegion>? regions)
        {
            if (regions is not { IsDefaultOrEmpty: false } retained)
            {
                return;
            }
            foreach (NativeBattleSceneCopyRegion region in retained)
            {
                if (region.Capture.ReplaySourceId is not long id || SceneReplayWordBounds(region) is not { } words)
                {
                    continue;
                }
                if (demand.TryGetValue(id, out PixelBounds previous))
                {
                    int left = Math.Min(previous.X, words.X);
                    int top = Math.Min(previous.Y, words.Y);
                    int right = Math.Max(previous.X + previous.Width, words.X + words.Width);
                    int bottom = Math.Max(previous.Y + previous.Height, words.Y + words.Height);
                    words = new(left, top, right - left, bottom - top);
                }
                demand[id] = words;
            }
        }
    }

    private static PixelBounds? SceneReplayWordBounds(NativeBattleSceneCopyRegion region)
    {
        long firstY = Math.Max(region.SourceY, region.Capture.PaddingTop);
        long lastY = Math.Min((long)region.SourceY + region.Height - 1, (long)region.Capture.Height - region.Capture.PaddingBottom - 1);
        if (region.Width <= 0 || lastY < firstY)
        {
            return null;
        }
        int left = Math.Clamp(region.SourceX, 0, NativeBattleSceneReplaySource.WordWidth - 1);
        int right = (int)Math.Clamp((long)region.SourceX + region.Width - 1, 0, NativeBattleSceneReplaySource.WordWidth - 1);
        int top = (int)Math.Clamp(firstY - region.Capture.PaddingTop, 0, NativeBattleSceneReplaySource.WordHeight - 1);
        int bottom = (int)Math.Clamp(lastY - region.Capture.PaddingTop, 0, NativeBattleSceneReplaySource.WordHeight - 1);
        return new(left, top, right - left + 1, bottom - top + 1);
    }

    private static bool ContainsSceneReplayWords(PixelBounds outer, PixelBounds inner)
    {
        return inner.X >= outer.X && inner.Y >= outer.Y && inner.X + inner.Width <= outer.X + outer.Width && inner.Y + inner.Height <= outer.Y + outer.Height;
    }

    private PixelImage ApplySceneCopyTexture(NativeBattlePreparedPrimitiveFrame frame, NativeBattlePrimitiveDrawMode drawMode, NativeBattleEffectTextureState? textures, NativeBattlePrimitiveCapabilities? capabilities, NativeBattlePrimitiveColorState colors, PixelImage image)
    {
        NativeBattlePcTextureWindowSelection window = drawMode.TextureSelection ?? throw new InvalidDataException("Scene texture sampling requires its selected native window.");
        NativeBattlePcTextureWindowPixels? retained = drawMode.SampledStagePixels ?? (drawMode.TexturePixelSnapshot is int index
            ? (frame.LastTextureSnapshots ?? throw new InvalidDataException("Scene texture sampling requires its ordered pixels."))[index]
            : null);
        ImmutableArray<NativeBattleSceneCopyRegion>? regions = retained?.SceneCopies ?? (retained is null ? textures?.SceneCopies : null);
        if (regions is null)
        {
            return image;
        }
        ushort page = drawMode.TexturePage ?? throw new InvalidDataException("Scene texture sampling requires its texture page.");
        int depth = page >> 7 & 3;
        int pixelsPerWord = depth == 0 ? 4 : depth == 1 ? 2 : depth == 2 ? 1 : throw new NotSupportedException("Scene texture sampling requires a supported pixel depth.");
        int bits = 16 / pixelsPerWord;
        int mask = (1 << bits) - 1;
        ImmutableArray<ushort> palette = drawMode.SceneCopyPalette ?? throw new InvalidDataException("Scene texture sampling requires its ordered native palette receipt.");
        SceneCopyTextureKey key = new(image, regions.Value, window, page, palette, drawMode.BlendMode, capabilities?.DirectTextureFormat, colors.AlternatePaletteShift, colors.SubtractUsesNormalizedColor);
        if (sceneCopyImages.TryGetValue(key, out PixelImage? cached))
        {
            return cached;
        }
        if (palette.IsDefault || palette.Length != (depth == 0 ? 16 : depth == 1 ? 256 : 0))
        {
            throw new InvalidDataException("Scene texture sampling requires a complete palette for its native depth.");
        }
        long imageBytes = checked((long)image.Width * image.Height * 4);
        if (sceneCopyImageBytes > SceneCopyImageBudget - imageBytes)
        {
            throw new NotSupportedException("Scene texture sampling exceeds its bounded decoded image budget.");
        }
        SceneReplayMemo? imageMemo = sceneReplayContext.Active.Count == 0 ? sceneReplayContext.Memo : null;
        if (imageMemo is { } memo && memo.Images.TryGetValue(key, out PixelImage? retainedImage))
        {
            sceneReplayContext.Requested.UnionWith(memo.Dependencies);
            if (sceneReplayContext.Requested.Count > 64)
            {
                throw new InvalidDataException("Scene replay requires an acyclic bounded source graph.");
            }
            sceneCopyImages.Add(key, retainedImage);
            sceneCopyImageBytes += imageBytes;
            return retainedImage;
        }
        Rgba32[] pixels = Bc7TextureLevel.Find(image) is { } blocks ? blocks.CopyPixelsForEditing() : image.Pixels.ToArray();
        NativeBattleSceneCopyRegion? validatedRegion = null;
        ReadOnlySpan<ushort> source = default;
        for (int y = 0; y < image.Height; y++)
        {
            int physicalY = (page & 16) * 16 + ((window.Y + y) & 255);
            for (int x = 0; x < image.Width; x++)
            {
                int u = (window.X + x) & 255;
                int physicalX = (page & 15) * 64 + u / pixelsPerWord;
                NativeBattleSceneCopyRegion? selected = null;
                foreach (NativeBattleSceneCopyRegion region in regions.Value)
                {
                    if (physicalX >= region.X && physicalX < region.X + region.Width && physicalY >= region.Y && physicalY < region.Y + region.Height)
                    {
                        selected = region;
                        break;
                    }
                }
                if (selected is null)
                {
                    continue;
                }
                if (!ReferenceEquals(selected, validatedRegion))
                {
                    selected.Validate();
                    validatedRegion = selected;
                    source = default;
                }
                int sourceX = selected.SourceX + physicalX - selected.X;
                int sourceY = selected.SourceY + physicalY - selected.Y;
                // The extra copied rows outside the native scene retain their canonical VRAM words.
                if (sourceY < selected.Capture.PaddingTop || sourceY >= selected.Capture.Height - selected.Capture.PaddingBottom)
                {
                    continue;
                }
                if (source.IsEmpty)
                {
                    source = ReplaySceneWords(frame, selected.Capture.ReplaySourceId!.Value, capabilities, selected).Span;
                }
                int sampleX = Math.Clamp(sourceX, 0, 319);
                int sampleY = Math.Clamp(sourceY - selected.Capture.PaddingTop, 0, 215);
                ushort word = source[sampleY * 320 + sampleX];
                ushort color = depth == 2 ? word : palette[word >> ((u % pixelsPerWord) * bits) & mask];
                uint argb;
                if (depth == 2)
                {
                    argb = NativeBattlePcDirectTexture.DecodeArgb(color, capabilities?.DirectTextureFormat ?? throw new NotSupportedException("Scene texture sampling requires its direct device format."));
                }
                else if (drawMode.BlendMode == 2)
                {
                    if (colors.SubtractUsesNormalizedColor)
                    {
                        throw new NotSupportedException("Scene texture sampling requires the selected native alpha-palette profile.");
                    }
                    argb = NativeBattlePcPalette.Decode467470(color, colors.AlternatePaletteShift ?? throw new NotSupportedException("Scene texture sampling requires its native palette shift."));
                }
                else
                {
                    argb = NativeBattlePcPalette.Decode467370(color);
                }
                pixels[y * image.Width + x] = new((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
            }
        }
        PixelImage result = new(image.Width, image.Height, pixels);
        sceneCopyImages.Add(key, result);
        sceneCopyImageBytes += imageBytes;
        imageMemo?.AddImage(key, result, imageBytes);
        return result;
    }

    private ReadOnlyMemory<ushort> ReplaySceneWords(NativeBattlePreparedPrimitiveFrame frame, long id, NativeBattlePrimitiveCapabilities? capabilities, NativeBattleSceneCopyRegion? region)
    {
        bool root = sceneReplayContext.Active.Count == 0;
        if (!root)
        {
            sceneReplayContext.HasNestedReplay = true;
        }
        PixelBounds? requested = region is null ? null : SceneReplayWordBounds(region);
        PixelBounds? clipped = null;
        if (sceneReplayContext.Words.TryGetValue(id, out ReadOnlyMemory<ushort> cached))
        {
            if (!sceneReplayContext.ClippedWords.TryGetValue(id, out PixelBounds previous) || requested is { } required && ContainsSceneReplayWords(previous, required))
            {
                return cached;
            }
            sceneReplayContext.Words.Remove(id);
            sceneReplayContext.ClippedWords.Remove(id);
        }
        else if (requested is { } required && sceneReplayContext.DemandFrame is { } demandFrame)
        {
            sceneReplayContext.Demand ??= CollectSceneReplayDemand(demandFrame, sceneReplayContext.DemandTextures);
            if (sceneReplayContext.Demand.TryGetValue(id, out PixelBounds demand) && ContainsSceneReplayWords(demand, required))
            {
                clipped = demand;
            }
        }
        ImmutableDictionary<long, NativeBattleSceneReplaySource> sources = frame.SceneReplaySources ?? throw new InvalidDataException("Scene texture sampling requires its retained source pool.");
        if (!sources.TryGetValue(id, out NativeBattleSceneReplaySource? source))
        {
            throw new InvalidDataException("Scene texture sampling refers to a missing retained source.");
        }
        if (source.CapturedWords is { } captured)
        {
            if (captured.IsDefault || captured.Length != NativeBattleSceneReplaySource.WordWidth * NativeBattleSceneReplaySource.WordHeight)
            {
                throw new InvalidDataException("A captured host draw has an invalid native scene extent.");
            }
            ReadOnlyMemory<ushort> words = captured.AsMemory();
            sceneReplayContext.Words.Add(id, words);
            return words;
        }
        if (root && sceneReplayContext.Memo is { } memo && memo.Roots.TryGetValue(id, out var retained) &&
            (retained.Clipped is not { } savedBounds || requested is { } requestedBounds && ContainsSceneReplayWords(savedBounds, requestedBounds)))
        {
            sceneReplayContext.Requested.UnionWith(retained.Dependencies);
            if (sceneReplayContext.Requested.Count > 64)
            {
                throw new InvalidDataException("Scene replay requires an acyclic bounded source graph.");
            }
            sceneReplayContext.Words.Add(id, retained.Words);
            if (retained.Clipped is { } replayBounds)
            {
                sceneReplayContext.ClippedWords.Add(id, replayBounds);
            }
            return retained.Words;
        }
        sceneReplayContext.Requested.Add(id);
        if (!sceneReplayContext.Active.Add(id) || sceneReplayContext.Requested.Count > 64 || (long)sceneReplayContext.Active.Count * Width * Height * 8 > 256L * 1024 * 1024)
        {
            throw new InvalidDataException("Scene replay requires an acyclic bounded source graph.");
        }
        if (root)
        {
            sceneReplayContext.HasNestedReplay = false;
        }
        SceneReplayBuffer? buffer = null;
        BattleRenderer? renderer = null;
        SceneReplayContext? idleContext = null;
        try
        {
            BattleSceneVisibleArea area = source.VisibleArea;
            if (!double.IsFinite(area.Left) || !double.IsFinite(area.Top) || !double.IsFinite(area.Right) || !double.IsFinite(area.Bottom) || area.Right <= area.Left || area.Bottom <= area.Top)
            {
                throw new InvalidDataException("Scene replay requires its finite capture-time projection domain.");
            }
            int projectionWidth = Math.Clamp((int)Math.Round(Width * 2560 / (area.Right - area.Left)), 1, Width);
            int projectionHeight = Math.Clamp((int)Math.Round(Height * 1728 / (area.Bottom - area.Top)), 1, Height);
            int projectionX = Math.Clamp((int)Math.Round(-area.Left * projectionWidth / 2560), 0, Width - projectionWidth);
            int projectionY = Math.Clamp((int)Math.Round(-area.Top * projectionHeight / 1728), 0, Height - projectionHeight);
            int bufferIndex = sceneReplayContext.Active.Count - 1;
            if (bufferIndex == sceneReplayContext.Buffers.Count)
            {
                sceneReplayContext.Buffers.Add(new(new byte[checked(Width * Height * 4)], new float[checked(Width * Height)]));
            }
            buffer = sceneReplayContext.Buffers[bufferIndex];
            PixelBounds projection = new(projectionX, projectionY, projectionWidth, projectionHeight);
            renderer = root ? sceneReplayRootRenderer : null;
            if (renderer is null || renderer.ProjectionBounds != projection)
            {
                renderer = new(Width, Height, projection, buffer.Pixels, buffer.Depth, replayTriangles: buffer.Triangles) { isSceneReplay = true };
                if (root)
                {
                    sceneReplayRootRenderer = renderer;
                }
            }
            idleContext = renderer.sceneReplayContext;
            renderer.sceneReplayContext = sceneReplayContext;
            renderer.TextureFiltering = TextureFiltering;
            NativeBattlePreparedPrimitiveFrame sourceFrame = source.Frame with { SceneReplaySources = sources };
            renderer.ConfigureSceneReplaySampling(sourceFrame);
            PixelBounds export = clipped ?? new(0, 0, NativeBattleSceneReplaySource.WordWidth, NativeBattleSceneReplaySource.WordHeight);
            int left = SceneReplaySamplePixel(export.X, Width, NativeBattleSceneReplaySource.WordWidth);
            int right = SceneReplaySamplePixel(export.X + export.Width - 1, Width, NativeBattleSceneReplaySource.WordWidth);
            int top = SceneReplaySamplePixel(export.Y, Height, NativeBattleSceneReplaySource.WordHeight);
            int bottom = SceneReplaySamplePixel(export.Y + export.Height - 1, Height, NativeBattleSceneReplaySource.WordHeight);
            renderer.sceneReplayPixelBounds = clipped is not null ? new(left, top, right - left + 1, bottom - top + 1) : null;
            byte[] rgba = renderer.RenderNativePrimitiveFrame(sourceFrame, source.Textures, capabilities: capabilities, replacements: nativeModelReplacements, uiFrame: source.UiFrame, uiTexture: sceneCopyUiTexture, effectTextureSource: nativeEffectTextureSource);
            ushort[] words = new ushort[NativeBattleSceneReplaySource.WordWidth * NativeBattleSceneReplaySource.WordHeight];
            for (int y = export.Y; y < export.Y + export.Height; y++)
            {
                int py = SceneReplaySamplePixel(y, Height, NativeBattleSceneReplaySource.WordHeight);
                for (int x = export.X; x < export.X + export.Width; x++)
                {
                    int px = SceneReplaySamplePixel(x, Width, NativeBattleSceneReplaySource.WordWidth);
                    int offset = (py * Width + px) * 4;
                    words[y * NativeBattleSceneReplaySource.WordWidth + x] = (ushort)((rgba[offset] >> 3) | (rgba[offset + 1] >> 3) << 5 | (rgba[offset + 2] >> 3) << 10);
                }
            }
            sceneReplayContext.Words.Add(id, words);
            if (clipped is { } bound)
            {
                sceneReplayContext.ClippedWords.Add(id, bound);
            }
            if (root && sceneReplayContext.Memo is { } resultMemo)
            {
                WeakReference<NativeBattleSceneReplaySource>? independentSource = RetainPublishedSceneModelReplacements && !sceneReplayContext.HasNestedReplay && sourceFrame.LastPcRenderTail is null ? new(source) : null;
                resultMemo.Add(id, words, clipped, independentSource);
            }
            return words;
        }
        finally
        {
            if (renderer is not null && root && idleContext is not null)
            {
                renderer.sceneReplayContext = idleContext;
                renderer.sceneCopyUiTexture = null;
                renderer.sceneCopyImages.Clear();
                // Final materials can depend on mutable replacement input. Keep only the raw word- and palette-checked images.
                renderer.nativeTextureOwner = null;
                renderer.nativeEffectTextureSource = null;
                renderer.nativeTexturePages.Clear();
                renderer.previousNativeTexturePages.Clear();
                renderer.nativeModelReplacements = null;
                renderer.BeginNativeSamplerSubmission(null);
                renderer.ClearNativeModelTextureVariants();
                renderer.stageCompositionMemo.Clear();
            }
            if (buffer is not null)
            {
                buffer.Triangles.Clear();
                if (sceneReplayContext.Buffers.Sum(item => item.Triangles.Capacity) > SceneReplayRetainedTriangleLimit)
                {
                    buffer.Triangles.Capacity = 0;
                }
            }
            sceneReplayContext.Active.Remove(id);
        }
    }

    private static int SceneReplaySamplePixel(int coordinate, int extent, int nativeExtent)
    {
        return Math.Min(extent - 1, (int)(((long)coordinate * 2 + 1) * extent / (nativeExtent * 2L)));
    }
}
