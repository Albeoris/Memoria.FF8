using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleModelMaterialRenderingTests
{
    private const ushort Clut = 0x4000;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WholeEffectPageAvoidsAnUnusedNativeImageAndRestoresItWhenUnpublished(bool publish, bool hasModelCandidate)
    {
        using InMemoryResourceSource original = new(new("fixture", GameDataEdition.Remastered, ["demaster-content-upload"]));
        ResourceService resources = new(original);
        PixelImage authored = new(512, 512);
        Array.Fill(authored.Pixels, new Rgba32(12, 72, 196, 255));
        if (publish)
        {
            resources.Prepare(new EffectPage(authored)).Commit();
        }
        using NativeBattleEffectTextureSource effect = new(resources);
        NativeBattleEffectTextureState textures = Texture(0x001F);
        NativeBattlePrimitiveDrawMode mode = FullWindowMode() with { TexturePixelSnapshot = 0 };
        NativeBattlePrimitiveFrame frame = Frame([Quad(10, null, mode)]) with
        {
            LastTextureSnapshots = [NativeBattlePcTextureWindowPixels.Capture(mode.TextureSelection!.Row, new(0, 0, 256, 256), textures)]
        };
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        var words = Enumerable.Repeat((byte)0x11, 32).ToImmutableArray();
        NativeBattleTextureReplacement[]? replacements = hasModelCandidate ? [new(0, Clut, 0, 0, 8, 8, new(8, 8), 2, words, palette.ToImmutableArray())] : null;
        BattleRenderer renderer = new(320, 216) { TextureTrace = new() };

        byte[] current = renderer.RenderNativePrimitiveFrame(frame, textures, replacements: replacements, effectTextureSource: effect);
        if (publish)
        {
            AssertPixel(current, 20, 12, 72, 196);
        }
        else
        {
            AssertPixel(current, 20, 255, 0, 0);
        }
        Assert.Equal(publish && !hasModelCandidate ? 0 : 1, renderer.TextureTrace.Decodes);

        resources.Prepare(null).Commit();
        AssertPixel(renderer.RenderNativePrimitiveFrame(frame, textures, effectTextureSource: effect), 20, 255, 0, 0);
    }

    private sealed class EffectPage(PixelImage image) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            return context.NativeUpload is not null ? new(image, "fixture:effect-page", context.LogicalWidth, context.LogicalHeight) : null;
        }
    }

    [Theory]
    [InlineData(18, true, true, false)]
    [InlineData(18, false, true, false)]
    [InlineData(26, true, false, false)]
    [InlineData(26, false, false, false)]
    [InlineData(0, true, false, false)]
    [InlineData(0, false, false, false)]
    [InlineData(0, true, true, true)]
    [InlineData(0, false, true, true)]
    public void StagePolygonUsesTheSameAuthoredPixelsWithoutCopyingUnseenNativeArea(byte u, bool retained, bool insideReplacement, bool completePage)
    {
        const string owner = "battle/stage";
        PixelImage authored = new(512, 512);
        for (int x = 0; x < authored.Width; x++)
        {
            for (int y = 0; y < authored.Height; y++)
            {
                authored[x, y] = new((byte)x, (byte)y, 0, 255);
            }
        }
        int left = completePage ? 0 : 16;
        int width = completePage ? 256 : 16;
        NativeBattleTextureReplacement replacement = new(0, Clut, left, 0, width, 256, authored, 4, [], [])
        {
            SourceOwner = owner,
            ImageSourceX = left,
            ImageCanvasWidth = 256,
            ImageCanvasHeight = 256
        };
        NativeBattleEffectTextureState textures = Texture(0x001F);
        NativeBattlePrimitiveDrawMode mode = FullWindowMode() with { TexturePixelSnapshot = retained ? 0 : null };
        NativeBattleLogicalResolvedCommand quad = Quad(10, null, mode, u);
        NativeBattlePrimitiveFrame frame = Frame([quad with { Command = quad.Command.ToCommand() with { TextureSourceOwner = owner } }]);
        if (retained)
        {
            frame = frame with { LastTextureSnapshots = [NativeBattlePcTextureWindowPixels.Capture(mode.TextureSelection!.Row, new(0, 0, 256, 256), textures)] };
        }
        BattleTextureTrace trace = new();
        BattleRenderer renderer = new(320, 216) { TextureTrace = trace };
        byte[] optimized = renderer.RenderNativePrimitiveFrame(frame, textures, replacements: [replacement]);
        byte[] composed = new BattleRenderer(320, 216).RenderNativePrimitiveFrame(frame, textures, replacements: [replacement], effectTextureSource: new StageTextureSource());

        Assert.Equal(composed, optimized);
        Assert.Equal(insideReplacement ? 0 : 1, trace.ModelReplacementCalls);
    }

    [Theory]
    [InlineData(256, 200, true)]
    [InlineData(2048, 200, true)]
    [InlineData(2048, 1, true)]
    [InlineData(2048, 0, false)]
    [InlineData(2048, 201, false)]
    [InlineData(260, 200, false)]
    public void FilteredStagePageUsesAuthoredBlocksOnlyWhenTheBilinearFootprintIsCovered(int size, byte v, bool direct)
    {
        const string owner = "battle/stage";
        byte[] bytes = new byte[size * size];
        ulong blue = 0x40UL | 127UL << 35 | 127UL << 42 | 127UL << 49 | 127UL << 56 | 1UL << 63;
        for (int offset = 0; offset < bytes.Length; offset += 16)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset), blue);
            bytes[offset + 8] = 1;
        }
        Bc7TextureLevel encoding = new(bytes, size, size, size * 4, bytes.Length, null, 0);
        PixelImage authored = encoding.CreateDeferredImage();
        NativeBattleTextureReplacement replacement = new(0, Clut, 0, 0, 256, 208, authored, 64, [], [])
        {
            SourceOwner = owner,
            ImageCanvasWidth = 256,
            ImageCanvasHeight = 256
        };
        NativeBattlePrimitiveDrawMode mode = FullWindowMode();
        NativeBattleLogicalResolvedCommand quad = Quad(10, null, mode, u: 1, v: v);
        NativeBattleLogicalCommand command = quad.Command.ToCommand();
        uint[] words = command.Words.ToArray();
        words[5] = Point(10, 210);
        words[7] = Point(30, 210);
        NativeBattlePrimitiveFrame frame = Frame([quad with { Command = command with { Words = words.ToImmutableArray(), TextureSourceOwner = owner } }]);
        byte[] redWords = Enumerable.Repeat((byte)0x11, 128).ToArray();
        NativeBattleEffectTextureState textures = Texture(0x001F).Upload45BD30(0, 208, 64, 1, redWords).Upload45BD30(0, 255, 64, 1, redWords);
        StageTextureCapture capture = new();
        BattleRenderer renderer = new(320, 216) { TextureFiltering = true, TriangleRenderer = capture };
        _ = renderer.RenderNativePrimitiveFrame(frame, textures, replacements: [replacement]);
        Assert.Equal(TriangleSampler.LinearWrap, capture.Material.Sampler);
        if (direct)
        {
            Assert.Same(authored, capture.Material.Texture);
            Assert.Same(encoding, Bc7TextureLevel.Find(authored));
        }
        else
        {
            Assert.NotSame(authored, capture.Material.Texture);
            Assert.Same(encoding, Bc7TextureLevel.Find(authored));
        }

        byte[] expected = new BattleRenderer(320, 216) { TextureFiltering = true }.RenderNativePrimitiveFrame(frame, textures, replacements: [replacement], effectTextureSource: new StageTextureSource(capture: false));
        byte[] actual = new BattleRenderer(320, 216) { TextureFiltering = true }.RenderNativePrimitiveFrame(frame, textures, replacements: [replacement]);
        Assert.Equal(expected, actual);
        if (v == 0)
        {
            byte[] withoutNativeNeighbour = new BattleRenderer(320, 216) { TextureFiltering = true }.RenderNativePrimitiveFrame(frame, textures, replacements: [replacement with { Height = 256 }]);
            Assert.NotEqual(withoutNativeNeighbour, actual);
        }
    }

    private sealed class StageTextureCapture : ITriangleRenderer
    {
        public TriangleMaterial Material { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1) { }
        public void End() { }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Material = material;
        }
    }

    [Fact]
    public void LiveStagePageStillRequiresTheNativeVramReadTail()
    {
        const ushort page = 0x9F;
        const string owner = "battle/stage";
        NativeBattlePrimitiveDrawMode mode = FullWindowMode(page);
        NativeBattleLogicalResolvedCommand quad = Quad(10, null, mode);
        NativeBattlePrimitiveFrame frame = Frame([quad with { Command = quad.Command.ToCommand() with { TextureSourceOwner = owner } }]);
        NativeBattleTextureReplacement replacement = new(page, Clut, 0, 0, 16, 256, new(512, 512), 8, [], [])
        {
            SourceOwner = owner,
            ImageCanvasWidth = 256,
            ImageCanvasHeight = 256
        };
        BattleRenderer renderer = new(320, 216) { TextureTrace = new() };
        NativeBattleEffectTextureState textures = Texture(0x001F);

        Assert.Throws<NotSupportedException>(() => renderer.RenderNativePrimitiveFrame(frame, textures with { VramReadTail = null }, replacements: [replacement]));
        Assert.Throws<InvalidDataException>(() => renderer.RenderNativePrimitiveFrame(frame, textures with { VramReadTail = ImmutableArray<byte>.Empty }, replacements: [replacement]));
        renderer.TextureTrace.Reset();
        renderer.RenderNativePrimitiveFrame(frame, textures, replacements: [replacement]);
        Assert.Equal(0, renderer.TextureTrace.ModelReplacementCalls);
    }

    [Theory]
    [InlineData(18, false, false, true)]
    [InlineData(18, true, false, true)]
    [InlineData(26, true, false, false)]
    [InlineData(18, true, true, false)]
    public void PointSampledActorUsesAnExactAuthoredRegionWhileOtherNativeWordsChange(byte u, bool retained, bool changePalette, bool direct)
    {
        PixelImage skin = new(96, 48);
        for (int y = 0; y < skin.Height; y++)
        {
            for (int x = 0; x < skin.Width; x++)
            {
                skin[x, y] = new((byte)(x * 3), (byte)(y * 5), (byte)(x + y), 127);
            }
        }
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        byte[] region = Enumerable.Repeat((byte)0x11, 64).ToArray();
        NativeBattleTextureReplacement replacement = new(0, Clut, 16, 0, 16, 8, skin, 4, region.ToImmutableArray(), palette.ToImmutableArray());
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(0, Clut).Prepare464BD0().Cache;
        var bound = cache.Resolve465CE0(0, Clut, 0);
        NativeBattlePrimitiveDrawMode mode = FullWindowMode() with { TextureSelection = bound.Selection with { UsesRetainedPixelWords = retained }, TexturePixelSnapshot = retained ? 0 : null };
        NativeBattlePrimitiveFrame frame = Frame([Quad(10, new("actor"), mode, u)]);
        BattleTextureTrace trace = new();
        BattleRenderer renderer = new(320, 216) { TextureTrace = trace };

        for (byte version = 1; version <= 3; version++)
        {
            NativeBattleEffectTextureState actor = Texture(0x001F).Upload45BD30(4, 0, 4, 8, region).Upload45BD30(63, 255, 1, 1, [version, 0]);
            if (changePalette)
            {
                actor = actor.Upload45BD30(15, 256, 1, 1, [1, 0]);
            }
            NativeBattleEffectTextureState textures = Texture(0x7C00).WithPresentationTexture("actor", new(actor, bound.Cache));
            NativeBattlePrimitiveFrame published = retained ? frame with { LastTextureSnapshots = [NativeBattlePcTextureWindowPixels.Capture(mode.TextureSelection.Row, new(0, 0, 256, 256), actor)] } : frame;
            trace.Reset();

            byte[] actual = renderer.RenderNativePrimitiveFrame(published, textures, replacements: [replacement]);
            byte[] composed = new BattleRenderer(320, 216).RenderNativePrimitiveFrame(published, textures, replacements: [replacement], effectTextureSource: new StageTextureSource());

            Assert.Equal(composed, actual);
            Assert.Equal(direct ? 0 : 1, trace.ModelReplacementCalls);
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    public void RetainedModelProofKeepsPartialWordAndLivePaletteValidation(int depth, bool unaligned)
    {
        int pixelsPerWord = 4 >> depth;
        int u = 2 * pixelsPerWord;
        const int wordWidth = 3;
        const int height = 4;
        byte[] palette = new byte[depth == 0 ? 32 : 512];
        palette[2] = 31;
        byte[] expected = Enumerable.Range(1, wordWidth * height * 2).Select(value => (byte)value).ToArray();
        byte[] words = expected.ToArray();
        if (unaligned)
        {
            for (int row = 0; row < height; row++)
            {
                int start = row * wordWidth * 2;
                words.AsSpan(start, 4).CopyTo(words.AsSpan(start + 2, 4));
            }
        }
        ushort page = (ushort)(depth << 7);
        NativeBattlePrimitiveTextureWindow window = new(u + 1, 3, 2 * pixelsPerWord + 1, 2);
        NativeBattlePrimitiveTextureWindow full = new(u, 2, wordWidth * pixelsPerWord, height);
        PixelImage image = new(wordWidth * pixelsPerWord, height);
        NativeBattleTextureReplacement replacement = new(page, Clut, u + (unaligned ? 1 : 0), 2, wordWidth * pixelsPerWord, height,
            image, wordWidth, expected.ToImmutableArray(), palette.ToImmutableArray())
        {
            NativeBattleSampling = new(TextureNativeBattleAllocation.MonsterAtlas, new(() => image), 0, 0, image.Width, image.Height)
        };
        NativeBattleModelTextureProofs proofs = new();
        NativeBattleEffectTextureState original = State(words, palette);
        NativeBattlePcTextureWindowPixels retained = Capture(original);
        Assert.Equal(unaligned ? NativeBattleModelTextureProofs.Result.CheckRegion : NativeBattleModelTextureProofs.Result.AllWordsMatch, proofs.Check(original, page, Clut, retained, replacement));
        Assert.Same(image, Select(original, retained)?.Image);

        byte[] outsideWords = words.ToArray();
        outsideWords[0] ^= 0x80;
        NativeBattleEffectTextureState outside = State(outsideWords, palette);
        Assert.Same(image, Select(original, Capture(outside))?.Image);

        byte[] changedWords = words.ToArray();
        changedWords[2 * wordWidth * 2 + 5] ^= 0x80;
        NativeBattleEffectTextureState changed = State(changedWords, palette);
        Assert.Null(Select(original, Capture(changed)));
        byte[] changedPalette = palette.ToArray();
        changedPalette[2] = 63;
        Assert.Null(Select(State(words, changedPalette), retained));

        static NativeBattleEffectTextureState State(byte[] words, byte[] palette) => NativeBattleEffectTextureState.FromColdProcess()
            .Upload45BD30(2, 2, wordWidth, height, words).Upload45BD30(0, 256, (short)(palette.Length / 2), 1, palette);

        NativeBattlePcTextureWindowPixels Capture(NativeBattleEffectTextureState state) => NativeBattlePcTextureWindowPixels.Capture(depth * 32, full, state);

        NativeBattleSamplerTexture? Select(NativeBattleEffectTextureState state, NativeBattlePcTextureWindowPixels pixels)
        {
            NativeBattleSamplerTexture? actual = NativeBattleEffectTextureReader.TrySelectModelBinding(state, page, Clut, window.X, window.Y, window.Width, window.Height, pixels, [replacement], null, window, proofs);
            Assert.Equal(NativeBattleEffectTextureReader.TrySelectModelBinding(state, page, Clut, window.X, window.Y, window.Width, window.Height, pixels, [replacement], coverage: window), actual);
            return actual;
        }
    }

    [Theory]
    [InlineData(false, 16, true)]
    [InlineData(true, 18, true)]
    [InlineData(true, 16, false)]
    public void ActorOwnedSamplersReuseAuthoredImagesAcrossIndependentBanksWithTheSameCoordinates(bool filtering, byte v, bool direct)
    {
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(0, Clut).Prepare464BD0().Cache;
        NativeBattlePrimitiveDrawMode mode = FullWindowMode();
        NativeBattleLogicalResolvedCommand firstCommand = Quad(10, new("first"), mode, 18, v: v);
        NativeBattleLogicalResolvedCommand secondCommand = Quad(40, new("second"), mode, 18, v: v);
        NativeBattleLogicalResolvedCommand cloneCommand = Quad(70, new("clone"), mode, 18, v: v);
        NativeBattleLogicalResolvedCommand unownedCommand = Quad(100, null, mode, 18, v: v);
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        byte[] words = Enumerable.Repeat((byte)0x11, 96).ToArray();
        NativeBattleTextureReplacement first = CreateReplacement("first", 80);
        NativeBattleTextureReplacement second = direct ? CreateReplacement("second", 180) : first with { ActorId = "second" };
        NativeBattleTextureReplacement clone = first with { ActorId = "clone" };
        NativeBattleTextureReplacement[] replacements = [first, second, clone];
        NativeBattleEffectTextureState cloneTexture = CreateActorTexture();
        NativeBattleEffectTextureState global = CreateActorTexture().Upload45BD30(1, 256, 1, 1, [0, 124]);
        NativeBattleEffectTextureState textures = global.WithPresentationTexture("first", new(CreateActorTexture(), cache)).WithPresentationTexture("second", new(CreateActorTexture(), cache)).WithPresentationTexture("clone", new(cloneTexture, cache));
        BattleTextureTrace trace = new();
        BattleRenderer renderer = new(320, 216) { TextureTrace = trace, TextureFiltering = filtering };
        NativeBattlePrimitiveFrame frame = Frame([firstCommand, secondCommand, cloneCommand, unownedCommand]);
        byte[] actual = renderer.RenderNativePrimitiveFrame(frame, textures, replacements: replacements).ToArray();
        Assert.Equal(direct ? 0 : 1, trace.ModelReplacementImages);
        Assert.Equal(ForcedComposition(firstCommand, first), ReadQuad(actual, 10));
        Assert.Equal(ForcedComposition(secondCommand, second), ReadQuad(actual, 40));
        Assert.Equal(ForcedComposition(cloneCommand, clone), ReadQuad(actual, 70));
        Assert.Equal(ForcedComposition(unownedCommand, first), ReadQuad(actual, 100));

        NativeBattleEffectTextureState changed = textures.WithPresentationTexture("clone", new(cloneTexture.Upload45BD30(15, 256, 1, 1, [1, 0]), cache));
        byte[] changedPixels = renderer.RenderNativePrimitiveFrame(frame, changed, replacements: replacements);
        Assert.Equal(ReadQuad(actual, 10), ReadQuad(changedPixels, 10));
        Assert.Equal(ReadQuad(actual, 40), ReadQuad(changedPixels, 40));
        Assert.NotEqual(ReadQuad(actual, 70), ReadQuad(changedPixels, 70));

        NativeBattleEffectTextureState changedWords = textures.WithPresentationTexture("clone", new(CreateActorTexture().Upload45BD30(4, 16, 1, 8, new byte[16]), cache));
        byte[] changedWordPixels = renderer.RenderNativePrimitiveFrame(frame, changedWords, replacements: replacements);
        Assert.Equal(ReadQuad(actual, 10), ReadQuad(changedWordPixels, 10));
        Assert.Equal(ReadQuad(actual, 40), ReadQuad(changedWordPixels, 40));
        Assert.NotEqual(ReadQuad(actual, 70), ReadQuad(changedWordPixels, 70));

        NativeBattleEffectTextureState CreateActorTexture() => NativeBattleEffectTextureState.FromColdProcess().Upload45BD30(4, 16, 4, 12, words).Upload45BD30(0, 256, 16, 1, palette);

        NativeBattleTextureReplacement CreateReplacement(string owner, byte green)
        {
            PixelImage crop = new(32, 24);
            PixelImage atlas = new(512, 512);
            atlas.Pixels.AsSpan(31 * atlas.Width + 32, crop.Width).Fill(new(40, 0, 180));
            for (int y = 0; y < crop.Height; y++)
            {
                for (int x = 0; x < crop.Width; x++)
                {
                    Rgba32 pixel = new((byte)(x * 4), green, (byte)(y * 8));
                    crop[x, y] = pixel;
                    atlas[32 + x, 32 + y] = pixel;
                }
            }
            return new(0, Clut, 16, 16, 16, 12, crop, 4, words.ToImmutableArray(), palette.ToImmutableArray())
            {
                ActorId = owner,
                NativeBattleSampling = new(TextureNativeBattleAllocation.MonsterAtlas, new(() => atlas), 32, 32, 32, 24) { DescriptorPage = 10 }
            };
        }

        byte[] ForcedComposition(NativeBattleLogicalResolvedCommand command, NativeBattleTextureReplacement replacement)
        {
            int x = (int)(command.Command.WordSpan[1] & 0xFFFF);
            byte[] baseline = new BattleRenderer(320, 216) { TextureFiltering = filtering }.RenderNativePrimitiveFrame(Frame([command]), textures, replacements: [replacement], effectTextureSource: new StageTextureSource());
            return ReadQuad(baseline, x);
        }

        static byte[] ReadQuad(byte[] pixels, int x)
        {
            byte[] quad = new byte[20 * 20 * 4];
            for (int y = 0; y < 20; y++)
            {
                pixels.AsSpan(4 * ((10 + y) * 320 + x), 20 * 4).CopyTo(quad.AsSpan(y * 20 * 4));
            }
            return quad;
        }
    }

    [Fact]
    public void CoveredLinearActorCropPreservesRgbaAndReusesTheAuthoredImage()
    {
        const string actor = "actor";
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        byte[] words = Enumerable.Repeat((byte)0x11, 128).ToArray();
        NativeBattleEffectTextureState bank = NativeBattleEffectTextureState.FromColdProcess().Upload45BD30(4, 16, 4, 16, words).Upload45BD30(0, 256, 16, 1, palette);
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(0, Clut).Prepare464BD0().Cache;
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess().WithPresentationTexture(actor, new(bank, cache));
        PixelImage skin = new(32, 48);
        for (int y = 0; y < skin.Height; y++)
        {
            for (int x = 0; x < skin.Width; x++)
            {
                skin[x, y] = new((byte)(x * 7), (byte)(y * 5), (byte)(x + y), (byte)(x < 10 ? 0 : x < 20 ? 128 : 255));
            }
        }
        NativeBattleTextureReplacement replacement = new(0, Clut, 16, 16, 16, 16, skin, 4, [.. words], [.. palette]) { ActorId = actor };
        NativeBattleTextureReplacement alias = replacement with { ActorId = "alias" };
        NativeBattlePrimitiveDrawMode mode = FullWindowMode();
        StageTextureCapture capture = new();
        BattleRenderer optimized = new(320, 216) { TextureTrace = new(), TextureFiltering = true, TriangleRenderer = capture };
        BattleRenderer reference = new(320, 216) { TextureTrace = new(), TextureFiltering = true, AllowLinearModelCrops = false };

        NativeBattleLogicalResolvedCommand interior = Quad(10, new(actor), mode, 18, v: 18);
        Render(interior, textures, [replacement, alias], 0);
        PixelImage positioned = Assert.IsType<PixelImage>(capture.Material.Texture);
        Assert.False(positioned.HasExposedPixels);
        Assert.Equal((512, 768), (positioned.Width, positioned.Height));
        Assert.Same(skin, BattlePositionedTexture.Find(positioned)?.Source);
        BattleRenderer software = new(320, 216) { TextureTrace = new(), TextureFiltering = true };
        Assert.Equal(reference.RenderNativePrimitiveFrame(Frame([interior]), textures, replacements: [replacement, alias]), software.RenderNativePrimitiveFrame(Frame([interior]), textures, replacements: [replacement, alias]));
        Assert.Equal(1, reference.TextureTrace.ModelReplacementImages);
        Assert.Equal(1, software.TextureTrace.ModelReplacementImages);
        // The near bilinear tap reaches the native texel immediately above the authored region.
        Render(Quad(10, new(actor), mode, 18, v: 16), textures, [replacement, alias], 1);
        Assert.Null(BattlePositionedTexture.Find(capture.Material.Texture!));
        Render(Quad(10, new(actor), mode, 252, v: 18), textures, [replacement, alias], 0);
        Assert.Null(BattlePositionedTexture.Find(capture.Material.Texture!));
        NativeBattleEffectTextureState changedPalette = textures.WithPresentationTexture(actor, new(bank.Upload45BD30(15, 256, 1, 1, [1, 0]), cache));
        Render(interior, changedPalette, [replacement, alias], 0);
        Assert.Null(BattlePositionedTexture.Find(capture.Material.Texture!));
        PixelImage overlay = new(32, 48);
        Array.Fill(overlay.Pixels, new(8, 24, 48, 180));
        Render(interior, textures, [replacement, alias with { Image = overlay }], 1);
        Assert.Null(BattlePositionedTexture.Find(capture.Material.Texture!));
        NativeBattleTextureReplacement fractionalScale = replacement with { Image = new(31, 48) };
        Render(interior, textures, [fractionalScale], 1);
        Assert.Null(BattlePositionedTexture.Find(capture.Material.Texture!));

        void Render(NativeBattleLogicalResolvedCommand command, NativeBattleEffectTextureState source, IReadOnlyList<NativeBattleTextureReplacement> replacements, int compositions)
        {
            NativeBattlePrimitiveFrame frame = Frame([command]);
            optimized.TextureTrace = new();
            optimized.RenderNativePrimitiveFrame(frame, source, replacements: replacements);
            Assert.Equal(compositions, optimized.TextureTrace.ModelReplacementImages);
        }
    }

    [Fact]
    public void PublishedActorCompositionRequiresUnchangedWordsPaletteAndReplacement()
    {
        const string actor = "actor";
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(0, Clut).Prepare464BD0().Cache;
        NativeBattlePrimitiveDrawMode mode = FullWindowMode();
        NativeBattlePrimitiveFrame frame = Frame([Quad(10, new(actor), mode, 4)]);
        NativeBattleEffectTextureState bank = Texture(0x001F);
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        PixelImage skin = new(16, 16);
        Array.Fill(skin.Pixels, new(0, 255, 0));
        NativeBattleTextureReplacement replacement = new(0, Clut, 0, 0, 8, 8, skin, 2, [.. Enumerable.Repeat((byte)0x11, 32)], [.. palette]) { ActorId = actor };
        BattleRenderer.NativeModelTexturePublication publication = new();
        BattleRenderer source = new(320, 216) { TextureTrace = new(), TextureFiltering = true };
        byte[] original = Render(source, bank, replacement);
        Assert.Equal(1, source.TextureTrace.ModelReplacementImages);
        publication.PublishFrom(source);

        long originalBytes = publication.RetainedBytes;
        Assert.True(originalBytes > 0);
        Assert.Equal(original, Compare(bank, replacement, 0));
        Assert.Equal(originalBytes, publication.RetainedBytes);
        Compare(Texture(0x001F).Upload45BD30(2, 0, 1, 1, [0x11, 0x11]), replacement, 1);
        Compare(Texture(0x001F).Upload45BD30(15, 256, 1, 1, [0x1F, 0]), replacement, 1);
        PixelImage changedSkin = new(16, 16);
        Array.Fill(changedSkin.Pixels, new(0, 0, 255));
        NativeBattleTextureReplacement changedReplacement = replacement with { Image = changedSkin };
        Assert.NotEqual(original, Compare(bank, changedReplacement, 1));
        Assert.NotEqual(original, Compare(bank, changedReplacement, 0));
        publication.Retire(source);
        Assert.Equal(0, publication.RetainedBytes);
        Assert.Equal(original, Compare(bank, replacement, 1));
        Assert.Equal(0, publication.RetainedBytes);

        byte[] Compare(NativeBattleEffectTextureState actorBank, NativeBattleTextureReplacement model, int expectedCompositions)
        {
            BattleRenderer receiver = new(320, 216) { TextureTrace = new(), TextureFiltering = true };
            publication.ReadInto(receiver);
            byte[] result = Render(receiver, actorBank, model);
            Assert.Equal(expectedCompositions, receiver.TextureTrace.ModelReplacementCalls);
            Assert.Equal(Render(new(320, 216) { TextureFiltering = true }, actorBank, model), result);
            return result;
        }

        byte[] Render(BattleRenderer renderer, NativeBattleEffectTextureState actorBank, NativeBattleTextureReplacement model)
        {
            NativeBattleEffectTextureState textures = bank.WithPresentationTexture(actor, new(actorBank, cache));
            return renderer.RenderNativePrimitiveFrame(frame, textures, replacements: [model]).ToArray();
        }
    }

    [Fact]
    public void ActorTexturePublicationEvictsFromOneCombinedBudget()
    {
        const int maximumBytes = BattleRenderer.MaximumExpandedModelTextureBytes;
        const int entryBytes = 16 * 1024 * 1024;
        BattleRenderer.NativeModelTexturePublication publication = new();
        BattleRenderer canonical = new(320, 216);
        BattleRenderer recorder = new(320, 216);
        publication.PublishFrom(canonical);
        publication.ReadInto(recorder);
        NativeBattlePrimitiveTextureWindow bounds = new(0, 0, 1, 1);
        PixelImage raw = new(1, 1);
        PixelImage composed = new(1, 1);
        for (ushort page = 0; page < 20; page++)
        {
            var variant = new BattleRenderer.NativeModelTextureVariant(Key(page), "actor", bounds, [0], [1], raw, composed, entryBytes);
            Assert.Same(variant, publication.Retain(variant, [], 96, maximumBytes));
            Assert.InRange(publication.RetainedBytes, entryBytes, maximumBytes);
        }
        Assert.Equal(maximumBytes, publication.RetainedBytes);
        Assert.Null(publication.Find(Key(0), bounds, [0], [1], []));
        Assert.NotNull(publication.Find(Key(19), bounds, [0], [1], []));
        publication.Retire(canonical);
        Assert.Equal(0, publication.RetainedBytes);

        static BattleRenderer.NativeTextureKey Key(ushort page) => new(page, 0, null, 0, 0, 1, 1, null, null, 0);
    }

    [Fact]
    public void PetrifiedActorChangesColorWithoutChangingItsSharedTexture()
    {
        NativeBattlePrimitiveDrawMode mode = FullWindowMode();
        NativeBattleLogicalResolvedCommand first = Quad(10, null, mode);
        NativeBattleLogicalResolvedCommand second = Quad(40, null, mode);
        first = first with { Command = first.Command.ToCommand() with { PresentationActorId = "first" } };
        second = second with { Command = second.Command.ToCommand() with { PresentationActorId = "second" } };
        NativeBattlePreparedPrimitiveFrame normal = NativeBattlePreparedPrimitiveFrame.From(Frame([first, second, Quad(70, null, mode)]));
        NativeBattlePreparedPrimitiveFrame petrified = normal with { PetrifiedEnemyActors = ImmutableHashSet.Create("first") };
        NativeBattleEffectTextureState textures = Texture(0x001F);
        BattleRenderer renderer = new(320, 216);

        AssertPixel(renderer.RenderNativePrimitiveFrame(normal, textures), 20, 255, 0, 0);
        byte[] stone = renderer.RenderNativePrimitiveFrame(petrified, textures);
        AssertPixel(stone, 20, 90, 90, 90);
        AssertPixel(stone, 50, 255, 0, 0);
        AssertPixel(stone, 80, 255, 0, 0);
        AssertPixel(renderer.RenderNativePrimitiveFrame(normal, textures), 20, 255, 0, 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StageCompositionSharesImageAcrossClutsAndKeepsEachEffectSample(bool changedUncoveredPixel)
    {
        const string owner = "battle/stage";
        const ushort otherClut = Clut + 1;
        NativeBattlePrimitiveDrawMode mode = FullWindowMode() with { TexturePixelSnapshot = 0 };
        NativeBattlePrimitiveFrame frame = Frame([StageQuad(10, 0, Clut), StageQuad(40, 16, Clut), StageQuad(70, 0, otherClut)]);
        NativeBattleTextureReplacement partial = new(0, Clut, 0, 0, 8, 8, new(16, 16), 2, [], []) { SourceOwner = owner };
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(4), changedUncoveredPixel ? (ushort)0x7C00 : (ushort)0x001F);
        NativeBattleEffectTextureState textures = Texture(0x001F)
            .Upload45BD30(4, 0, 1, 1, [0x12, 0x11])
            .Upload45BD30(2, 256, 1, 1, [0x1F, 0])
            .Upload45BD30(16, 256, 16, 1, palette);
        NativeBattlePcTextureWindowPixels held = NativeBattlePcTextureWindowPixels.Capture(mode.TextureSelection!.Row, new(0, 0, 256, 256), textures);
        StageTextureSource effects = new();
        _ = new BattleRenderer(320, 216).RenderNativePrimitiveFrame(frame with { LastTextureSnapshots = [held] }, textures, replacements: [partial], effectTextureSource: effects);

        Assert.Equal(3, effects.Draws.Count);
        PixelImage first = effects.Draws[(Clut, 1)];
        Assert.Same(first, effects.Draws[(Clut, 2)]);
        PixelImage other = effects.Draws[(otherClut, 1)];
        if (changedUncoveredPixel)
        {
            Assert.NotSame(first, other);
            Assert.Equal(new Rgba32(0, 0, 255, 127), other[32, 0]);
        }
        else
        {
            Assert.Same(first, other);
        }
        Assert.Equal(new Rgba32(255, 0, 0, 127), first[32, 0]);

        NativeBattleLogicalResolvedCommand StageQuad(int x, byte u, ushort clut)
        {
            NativeBattleLogicalResolvedCommand quad = Quad(x, null, mode, u, clut);
            return quad with { Command = quad.Command.ToCommand() with { TextureSourceOwner = owner } };
        }
    }

    private sealed class StageTextureSource(bool capture = true) : INativeBattleEffectTextureSource
    {
        public long Generation => 0;
        public Dictionary<(ushort Clut, int Sample), PixelImage> Draws { get; } = [];

        public int GetPrimitiveSampleKey(TexturePrimitiveSample sample) => sample.FirstU == 0 ? 1 : 2;

        public PixelImage Apply(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directTextureFormat = null)
        {
            throw new InvalidOperationException("Stage draws require their original sample variant.");
        }

        public PixelImage Apply(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels, byte? alternatePaletteShift, NativeBattlePcDirectTextureFormat? directTextureFormat, TexturePrimitiveSample sample)
        {
            if (capture)
            {
                Draws.Add((clut, GetPrimitiveSampleKey(sample)), original);
            }
            return original;
        }
    }

    [Fact]
    public void PartialStagePageReusesOnlyMatchingPixelsPaletteAndReplacement()
    {
        const string owner = "battle/stage";
        NativeBattlePrimitiveDrawMode mode = FullWindowMode() with { TexturePixelSnapshot = 0 };
        NativeBattlePrimitiveFrame frame = Frame([StageQuad(10, 0), StageQuad(40, 16)]);
        NativeBattleTextureReplacement partial = new(0, Clut, 0, 0, 8, 8, Image(new(0, 255, 0)), 2, [], []) { SourceOwner = owner };
        NativeBattleTextureReplacement other = partial with { Page = 1 };
        NativeBattleTextureReplacement animated = other with { Image = Image(new(255, 255, 0)) };
        NativeBattleTextureReplacement changed = partial with { Image = Image(new(0, 255, 255)) };
        StageTextureSource effects = new();
        BattleRenderer renderer = new(320, 216);

        AssertPixel(Render(partial, other), 20, 0, 255, 0);
        PixelImage first = effects.Draws[(Clut, 1)];
        AssertPixel(Render(partial, animated), 50, 255, 0, 0);
        Assert.Same(first, effects.Draws[(Clut, 1)]);
        AssertPixel(Render(partial, animated, packedIndices: 0x22), 50, 0, 0, 255);
        PixelImage changedPixels = effects.Draws[(Clut, 1)];
        Assert.NotSame(first, changedPixels);
        AssertPixel(Render(partial, animated, packedIndices: 0x22, rightColor: 0x03E0), 50, 0, 255, 0);
        Assert.NotSame(changedPixels, effects.Draws[(Clut, 1)]);
        AssertPixel(Render(changed, animated), 20, 0, 255, 255);
        Assert.NotSame(first, effects.Draws[(Clut, 1)]);

        NativeBattleLogicalResolvedCommand StageQuad(int x, byte u)
        {
            NativeBattleLogicalResolvedCommand quad = Quad(x, null, mode, u);
            return quad with { Command = quad.Command.ToCommand() with { TextureSourceOwner = owner } };
        }

        byte[] Render(NativeBattleTextureReplacement selected, NativeBattleTextureReplacement unrelated, byte packedIndices = 0x11, ushort rightColor = 0x7C00)
        {
            effects.Draws.Clear();
            byte[] palette = new byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(palette, rightColor);
            NativeBattleEffectTextureState textures = Texture(0x001F)
                .Upload45BD30(4, 0, 2, 8, Enumerable.Repeat(packedIndices, 32).ToArray())
                .Upload45BD30(2, 256, 1, 1, palette);
            NativeBattlePcTextureWindowPixels held = NativeBattlePcTextureWindowPixels.Capture(mode.TextureSelection!.Row, new(0, 0, 256, 256), textures);
            // Each publication has a distinct retained snapshot, even when its mapped words are equal.
            held = held with { Data = held.Data.ToArray().ToImmutableArray() };
            return renderer.RenderNativePrimitiveFrame(frame with { LastTextureSnapshots = [held] }, textures, replacements: [selected, unrelated], effectTextureSource: effects);
        }

        static PixelImage Image(Rgba32 color)
        {
            PixelImage image = new(16, 16);
            Array.Fill(image.Pixels, color);
            return image;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ActorMaterialsKeepTheirOwnPalettesAcrossFrames(bool useFrameSnapshot)
    {
        NativeBattleEffectTextureState global = Texture(0x7C00);
        uint window = NativeBattleQuezacotlGeometryPackets.TextureWindowCommand(new(0, 0, 8, 8)) & 0xFFFFFF;
        NativeBattlePcTextureWindowCache prepared = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(0, Clut).Prepare464BD0().Cache;
        var resolved = prepared.Resolve465CE0(0, Clut, window);
        NativeBattlePcTextureWindowSelection selection = resolved.Selection with { UsesRetainedPixelWords = true };
        NativeBattlePcTextureWindowPixels retained = NativeBattlePcTextureWindowPixels.Capture(selection.Row, new(selection.X, selection.Y, selection.Width, selection.Height), global);
        NativeBattlePcTextureWindowRow row = resolved.Cache.Rows[selection.Row];
        NativeBattlePcTextureWindowRegion region = row.Regions[selection.Slot] with { CurrentPixels = false, RetainedPixels = retained };
        NativeBattlePcTextureWindowCache cache = resolved.Cache with { Rows = resolved.Cache.Rows.SetItem(selection.Row, row with { Regions = row.Regions.SetItem(selection.Slot, region) }) };
        NativeBattlePrimitiveDrawMode mode = new(0) { TextureWindowBits = window, TextureSelection = selection, TexturePixelSnapshot = useFrameSnapshot ? 0 : null };
        NativeBattlePrimitiveFrame frame = Frame([Quad(10, new("first"), mode), Quad(40, new("second"), mode), Quad(70, null, mode), Quad(100, new("first"), mode), Quad(130, new("second"), mode)]);
        if (useFrameSnapshot)
        {
            frame = frame with { LastTextureSnapshots = [retained] };
        }

        NativeBattleEffectTextureState textures = global.WithPresentationTexture("first", new(Texture(0x001F), cache)).WithPresentationTexture("second", new(Texture(0x03E0), cache));
        BattleRenderer renderer = new(320, 216) { PilotDiagnosticsEnabled = true };
        byte[] first = renderer.RenderNativePrimitiveFrame(frame, textures, textureWindowCache: cache).ToArray();
        AssertPixel(first, 20, 255, 0, 0);
        AssertPixel(first, 50, 0, 255, 0);
        AssertPixel(first, 80, 0, 0, 255);
        AssertPixel(first, 110, 255, 0, 0);
        AssertPixel(first, 140, 0, 255, 0);
        Assert.Equal(2, renderer.TextureDecoding!.Value.RawPaletteMismatches);
        Assert.Equal(2, renderer.TextureDecoding!.Value.FullFinalCurrentHits);

        byte[] repeated = renderer.RenderNativePrimitiveFrame(frame, textures, textureWindowCache: cache);
        Assert.Equal(first, repeated);
        Assert.Equal(3, renderer.TextureDecoding!.Value.FullFinalPreviousHits);

        NativeBattleEffectTextureState updated = textures.WithPresentationTexture("first", new(Texture(0x03FF), cache));
        byte[] changed = renderer.RenderNativePrimitiveFrame(frame, updated, textureWindowCache: cache);
        AssertPixel(changed, 20, 255, 255, 0);
        AssertPixel(changed, 50, 0, 255, 0);
        AssertPixel(changed, 80, 0, 0, 255);
        AssertPixel(changed, 110, 255, 255, 0);
        AssertPixel(changed, 140, 0, 255, 0);
        Assert.Equal(2, renderer.TextureDecoding!.Value.FullFinalPreviousHits);

        NativeBattleEffectTextureState missing = updated with { PresentationTextures = updated.PresentationTextures!.Remove("first") };
        Assert.Throws<InvalidDataException>(() => renderer.RenderNativePrimitiveFrame(frame, missing, textureWindowCache: cache));
    }

    [Fact]
    public void Ordinary_sampler_binding_rechecks_replacements_and_the_actor_palette_between_intervals()
    {
        NativeBattleEffectTextureState global = Texture(0x7C00);
        NativeBattleEffectTextureState actor = Texture(0x001F);
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null);
        NativeBattleEffectTextureState original = global.WithPresentationTexture("actor", new(actor, cache));
        NativeBattleEffectTextureState paletteChanged = original.WithPresentationTexture("actor", new(Texture(0x03E0), cache));
        NativeBattleLogicalResolvedCommand resolved = Quad(10, new("actor"), FullWindowMode() with { TexturePixelSnapshot = 0 });
        NativeBattlePilotVisualGeometry pilot = new(new(0, 0x502D40, 1, 0, 0), new(80, 80, 100), new(240, 80, 100), new(80, 240, 100), new(240, 240, 100), 4, true) { ScreenSpace = true };
        NativeBattleLogicalCommand command = resolved.Command.ToCommand() with { Pilot = pilot };
        NativeBattlePcTextureWindowPixels ordered = NativeBattlePcTextureWindowPixels.Capture(0, new(0, 0, 256, 256), actor);
        NativeBattlePreparedPrimitiveFrame frame = NativeBattlePreparedPrimitiveFrame.From(Frame([resolved with { Command = command }]) with { LastTextureSnapshots = [ordered] });
        PixelImage blue = new(8, 8);
        Array.Fill(blue.Pixels, new Rgba32(0, 0, 255));
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        NativeBattleTextureReplacement[] replacements = [new(0, Clut, 0, 0, 8, 8, blue, 2, Enumerable.Repeat((byte)0x11, 32).ToImmutableArray(), palette.ToImmutableArray())];
        BattleRenderer renderer = new(320, 216);

        AssertPixel(Render(1, original), 20, 0, 0, 255);
        AssertPixel(Render(2, original), 20, 0, 0, 255);
        PixelImage white = new(8, 8);
        Array.Fill(white.Pixels, new Rgba32(255, 255, 255));
        replacements[0] = replacements[0] with { Image = white };
        AssertPixel(Render(3, original), 20, 255, 255, 255);
        AssertPixel(Render(4, paletteChanged), 20, 0, 255, 0);

        byte[] Render(long callback, NativeBattleEffectTextureState textures)
        {
            NativeBattlePreparedPresentation earlier = new(callback, callback, callback, false, frame, textures, cache, null, null, [], null, null, [], null)
            {
                SceneMotion = true,
                PilotCamera = new(new(0, 0, 0), new(0, 0, 100), 100, 0),
                PilotProjection = new(NativeBattleCuragaMatrices.Identity8DD770(), 100, 160, 108)
            };
            NativeBattlePreparedPresentation later = earlier with { Callback = callback + 1 };
            return renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0.5f, replacements: replacements);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatingActorPageReusesItsImageUntilAnyPaletteWordChanges(bool retained)
    {
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(0, Clut).Prepare464BD0().Cache;
        var resolved = cache.Resolve465CE0(0, Clut, 0);
        cache = resolved.Cache;
        NativeBattlePrimitiveDrawMode mode = FullWindowMode() with { TextureSelection = resolved.Selection with { UsesRetainedPixelWords = retained }, TexturePixelSnapshot = retained ? 0 : null };
        NativeBattlePrimitiveFrame frame = Frame([Quad(10, new("actor"), mode)]);
        NativeBattleEffectTextureState original = Texture(0x001F);
        PixelImage skin = new(16, 16);
        Array.Fill(skin.Pixels, new Rgba32(0, 255, 0));
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), 0x001F);
        NativeBattleTextureReplacement replacement = new(0, Clut, 0, 0, 4, 8, skin, 1, Enumerable.Repeat((byte)0x11, 16).ToImmutableArray(), palette.ToImmutableArray());
        NativeBattleTextureOrigin origin = new("actor", 0, NativeBattleTextureRole.Pixels, 4, 2, 8);
        NativeBattleTextureRegistration registration = new(origin, 0, 0, 2, 8, [new(0, 0, 2, 8), new(2, 0, 2, 8)], 0);
        BattleTextureTrace trace = new();
        BattleRenderer renderer = new(320, 216) { TextureTrace = trace };

        for (byte version = 1; version <= 3; version++)
        {
            AssertPixel(Render(version), 20, 0, 255, 0);
            Assert.Equal(1, trace.ModelReplacementImages);
        }
        AssertPixel(Render(1, copyFrame: 1), 20, 0, 255, 0);
        Assert.Equal(0, trace.ModelReplacementCalls);
        AssertPixel(Render(1, changeUnusedPaletteWord: true), 20, 255, 0, 0);
        Assert.Equal(1, trace.ModelReplacementCalls);

        byte[] Render(byte version, bool changeUnusedPaletteWord = false, int copyFrame = 0)
        {
            trace.Reset();
            NativeBattleEffectTextureState actor = Texture(0x001F).Upload45BD30(63, 255, 1, 1, [version, 0]);
            if (changeUnusedPaletteWord)
            {
                actor = actor.Upload45BD30(15, 256, 1, 1, [1, 0]);
            }
            actor = actor with { TextureRegistrations = [registration with { CurrentFrame = copyFrame }] };
            NativeBattleEffectTextureState textures = original.WithPresentationTexture("actor", new(actor, cache));
            NativeBattlePrimitiveFrame published = retained ? frame with { LastTextureSnapshots = [NativeBattlePcTextureWindowPixels.Capture(mode.TextureSelection!.Row, new(0, 0, 256, 256), actor)] } : frame;
            return renderer.RenderNativePrimitiveFrame(published, textures, replacements: [replacement]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnimatedStagePageOnlyRebuildsItsOwnMaterial(bool forceComposition)
    {
        const string owner = "battle/stage";
        ushort[] pages = [0x90, 0x92, 0x94];
        NativeBattleLogicalResolvedCommand[] commands = pages.Select((page, index) => Quad(10 + index * 30, null, FullWindowMode(page))).ToArray();
        for (int index = 0; index < commands.Length; index++)
        {
            NativeBattleLogicalResolvedCommand original = commands[index];
            commands[index] = original with { Command = original.Command.ToCommand() with { TextureSourceOwner = owner } };
        }
        NativeBattlePrimitiveFrame frame = Frame(NativeBattleResolvedCommandList.From(commands));
        NativeBattleEffectTextureState textures = Texture(0x001F);
        NativeBattleTextureReplacement first = new(pages[0], Clut, 0, 0, 256, 256, Image(new(255, 0, 0)), 0, [], []) { SourceOwner = owner };
        NativeBattleTextureReplacement second = first with { Page = pages[1], Image = Image(new(0, 255, 0)) };
        NativeBattleTextureReplacement animated = first with { Page = pages[2], Image = Image(new(0, 0, 255)) };
        NativeBattleTextureReplacement advanced = animated with { Image = Image(new(255, 255, 0)) };
        BattleTextureTrace trace = new();
        StageTextureSource? effects = forceComposition ? new(capture: false) : null;
        BattleRenderer renderer = new(320, 216) { PilotDiagnosticsEnabled = true, TextureTrace = trace };

        byte[] initial = renderer.RenderNativePrimitiveFrame(frame, textures, replacements: [first, second, animated], effectTextureSource: effects).ToArray();
        AssertPixel(initial, 20, 255, 0, 0);
        AssertPixel(initial, 50, 0, 255, 0);
        AssertPixel(initial, 80, 0, 0, 255);
        Assert.Equal(forceComposition ? 3 : 0, trace.ModelReplacementImages);
        if (!forceComposition)
        {
            Assert.Equal(0, trace.Decodes);
        }
        trace.Reset();

        byte[] next = renderer.RenderNativePrimitiveFrame(frame, textures, replacements: [first, second, advanced], effectTextureSource: effects);
        byte[] independentlyRendered = new BattleRenderer(320, 216).RenderNativePrimitiveFrame(frame, textures, replacements: [first, second, advanced]);
        Assert.Equal(independentlyRendered, next);
        AssertPixel(next, 80, 255, 255, 0);
        Assert.Equal(forceComposition ? 2 : 0, renderer.TextureDecoding!.Value.FullFinalPreviousHits);
        Assert.Equal(forceComposition ? 1 : 0, trace.ModelReplacementImages);
        Assert.Equal(forceComposition ? 2048L * 2048 : 0, trace.ModelReplacementPixels);
        if (!forceComposition)
        {
            Assert.Equal(0, trace.Decodes);
        }

        static PixelImage Image(Rgba32 color)
        {
            PixelImage image = new(2048, 2048);
            Array.Fill(image.Pixels, color);
            return image;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingOrInvalidatedActorMaterialCannotUseGlobalVram(bool invalidated)
    {
        NativeBattleModelTextureOwner owner = invalidated ? NativeBattleModelTextureOwner.InvalidatedOwner : new("unbound");
        NativeBattlePrimitiveFrame frame = Frame([Quad(10, owner, FullWindowMode())]);
        BattleRenderer renderer = new(320, 216);
        Assert.Throws<InvalidDataException>(() => renderer.RenderNativePrimitiveFrame(frame, Texture(0x7C00)));
    }

    [Fact]
    public void ActorMaterialRejectsGlobalScreenSampling()
    {
        NativeBattleLogicalResolvedCommand command = Quad(10, new("first"), FullWindowMode());
        command = command with { Command = command.Command.ToCommand() with { SceneCapture = new(BattleSceneVisibleArea.Native, NativeBattleSceneCaptureKind.ScreenSample) } };
        Assert.Throws<NotSupportedException>(() => new BattleRenderer(320, 216).RenderNativePrimitiveFrame(Frame([command]), Texture(0x7C00)));
    }

    [Fact]
    public void UnownedTextureRetainsTheOriginalGlobalSamplingPath()
    {
        NativeBattlePrimitiveFrame frame = Frame([Quad(10, null, FullWindowMode())]);
        byte[] pixels = new BattleRenderer(320, 216).RenderNativePrimitiveFrame(frame, Texture(0x7C00));
        AssertPixel(pixels, 20, 0, 0, 255);
    }

    private static NativeBattlePrimitiveFrame Frame(NativeBattleResolvedCommandList commands)
    {
        return new(NativeBattleLogicalOrdering.Clear(), commands, [])
        {
            LastDescriptorPerspective = false,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
        };
    }

    private static NativeBattlePrimitiveDrawMode FullWindowMode(ushort page = 0)
    {
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null).Preprocess462F90(page, Clut).Prepare464BD0().Cache;
        return new(page) { TextureWindowBits = 0, TextureSelection = cache.Resolve465CE0(page, Clut, 0).Selection };
    }

    private static NativeBattleLogicalResolvedCommand Quad(int x, NativeBattleModelTextureOwner? owner, NativeBattlePrimitiveDrawMode mode, byte u = 0, ushort clut = Clut, byte v = 0)
    {
        uint left = u;
        uint right = left + 7;
        uint top = (uint)v << 8;
        uint bottom = top + (7 << 8);
        NativeBattleLogicalCommand command = new(new("off_B6D070", 0, x * 4), 1, 0x2C, [0x2C808080, Point(x, 10), (uint)clut << 16 | top | left, Point(x + 20, 10), top | right, Point(x, 30), bottom | left, Point(x + 20, 30), bottom | right], 1, [], null)
        {
            OrderingBucket = 50,
            ModelTextureOwner = owner
        };
        return new(command, mode, 1);
    }

    private static uint Point(int x, int y) => (ushort)x | unchecked((uint)y << 16);

    private static NativeBattleEffectTextureState Texture(ushort color)
    {
        byte[] palette = new byte[32];
        BinaryPrimitives.WriteUInt16LittleEndian(palette.AsSpan(2), color);
        return NativeBattleEffectTextureState.FromColdProcess()
            .Upload45BD30(0, 0, 2, 8, Enumerable.Repeat((byte)0x11, 32).ToArray())
            .Upload45BD30(0, 256, 16, 1, palette);
    }

    private static void AssertPixel(byte[] pixels, int x, byte red, byte green, byte blue)
    {
        Assert.Equal(new byte[] { red, green, blue, 255 }, pixels.AsSpan(4 * (20 * 320 + x), 4).ToArray());
    }
}
