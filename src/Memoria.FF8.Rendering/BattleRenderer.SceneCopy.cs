using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private const long SceneCopyImageBudget = 64L * 1024 * 1024;
    private const int SceneReplayRetainedTriangleLimit = 65536;
    private sealed record SceneReplayBuffer(byte[] Pixels, float[] Depth)
    {
        internal readonly List<NativeRasterTriangle> Triangles = [];
    }

    private sealed class SceneReplayContext
    {
        internal readonly Dictionary<long, ReadOnlyMemory<ushort>> Words = [];
        internal readonly HashSet<long> Active = [];
        internal readonly HashSet<long> Requested = [];
        internal SceneReplayMemo? Memo;
        internal List<SceneReplayBuffer> Buffers = [];
    }

    private sealed class SceneReplayMemo
    {
        internal required WeakReference<ImmutableDictionary<long, NativeBattleSceneReplaySource>> Sources;
        internal required NativeBattlePrimitiveCapabilities? Capabilities;
        internal required INativeBattleEffectTextureSource? TextureSource;
        internal required long TextureGeneration;
        internal required bool TextureFiltering;
        internal required long[] Dependencies;
        internal readonly Dictionary<long, (ushort[] Words, long[] Dependencies)> Roots = [];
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

        internal void Add(long id, ushort[] words)
        {
            if (Roots.ContainsKey(id))
            {
                return;
            }
            while (Roots.Count >= 64)
            {
                Roots.Remove(Order.Dequeue());
            }
            Roots.Add(id, (words, Dependencies));
            Order.Enqueue(id);
        }
    }

    private SceneReplayContext sceneReplayContext = new();
    private SceneReplayMemo? sceneReplayMemo;
    private BattleRenderer? sceneReplayRootRenderer;
    private bool[]? sceneReplaySampleColumns;
    private bool[]? sceneReplaySampleRows;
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

    private void BeginSceneReplay(NativeBattlePreparedPrimitiveFrame frame, NativeBattlePrimitiveCapabilities? capabilities, IReadOnlyList<NativeBattleTextureReplacement>? replacements, INativeBattleEffectTextureSource? textureSource)
    {
        sceneReplayContext = new() { Buffers = sceneReplayContext.Buffers };
        ImmutableDictionary<long, NativeBattleSceneReplaySource>? sources = frame.SceneReplaySources;
        bool populatedUi = sources?.Values.Any(source => source.UiFrame is { } ui && (!ui.Opaque.IsEmpty || ui.Semi.Any(batch => !batch.Quads.IsEmpty))) == true;
        if (sources is null || sources.Count > 64 || replacements is { Count: > 0 } || populatedUi)
        {
            sceneReplayMemo = null;
            return;
        }
        long generation = textureSource?.Generation ?? 0;
        if (sceneReplayMemo is not { } memo || !memo.Sources.TryGetTarget(out var previous) || !ReferenceEquals(previous, sources) || memo.Capabilities != capabilities || !ReferenceEquals(memo.TextureSource, textureSource) || memo.TextureGeneration != generation || memo.TextureFiltering != TextureFiltering)
        {
            sceneReplayMemo = new()
            {
                Sources = new(sources),
                Capabilities = capabilities,
                TextureSource = textureSource,
                TextureGeneration = generation,
                TextureFiltering = TextureFiltering,
                // With at most64 pool IDs this conservative footprint cannot exceed a valid render's source bound.
                Dependencies = sources.Keys.ToArray()
            };
        }
        sceneReplayContext.Memo = sceneReplayMemo;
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
        Rgba32[] pixels = image.Pixels.ToArray();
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
                    source = ReplaySceneWords(frame, selected.Capture.ReplaySourceId!.Value, capabilities).Span;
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

    private ReadOnlyMemory<ushort> ReplaySceneWords(NativeBattlePreparedPrimitiveFrame frame, long id, NativeBattlePrimitiveCapabilities? capabilities)
    {
        if (sceneReplayContext.Words.TryGetValue(id, out ReadOnlyMemory<ushort> cached))
        {
            return cached;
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
        bool root = sceneReplayContext.Active.Count == 0;
        if (root && sceneReplayContext.Memo is { } memo && memo.Roots.TryGetValue(id, out var retained))
        {
            sceneReplayContext.Requested.UnionWith(retained.Dependencies);
            if (sceneReplayContext.Requested.Count > 64)
            {
                throw new InvalidDataException("Scene replay requires an acyclic bounded source graph.");
            }
            sceneReplayContext.Words.Add(id, retained.Words);
            return retained.Words;
        }
        sceneReplayContext.Requested.Add(id);
        if (!sceneReplayContext.Active.Add(id) || sceneReplayContext.Requested.Count > 64 || (long)sceneReplayContext.Active.Count * Width * Height * 8 > 256L * 1024 * 1024)
        {
            throw new InvalidDataException("Scene replay requires an acyclic bounded source graph.");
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
            byte[] rgba = renderer.RenderNativePrimitiveFrame(sourceFrame, source.Textures, capabilities: capabilities, replacements: nativeModelReplacements, uiFrame: source.UiFrame, uiTexture: sceneCopyUiTexture, effectTextureSource: nativeEffectTextureSource);
            ushort[] words = new ushort[320 * 216];
            for (int y = 0; y < 216; y++)
            {
                int py = Math.Min(Height - 1, (int)(((long)y * 2 + 1) * Height / (216 * 2L)));
                for (int x = 0; x < 320; x++)
                {
                    int px = Math.Min(Width - 1, (int)(((long)x * 2 + 1) * Width / (320 * 2L)));
                    int offset = (py * Width + px) * 4;
                    words[y * 320 + x] = (ushort)((rgba[offset] >> 3) | (rgba[offset + 1] >> 3) << 5 | (rgba[offset + 2] >> 3) << 10);
                }
            }
            sceneReplayContext.Words.Add(id, words);
            if (root)
            {
                sceneReplayContext.Memo?.Add(id, words);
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
}
