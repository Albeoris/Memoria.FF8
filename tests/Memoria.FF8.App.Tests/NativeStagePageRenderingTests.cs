using System.Buffers.Binary;
using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class NativeStagePageRenderingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BattleEntryMaterializesEveryCompressedStageAnimationFrameThatNeedsPixels(bool useGpu)
    {
        VerifyRemasteredEncounter(animated: true, drawWithGpu: false, fallbackWithGpu: useGpu);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void RemasteredEncounterRendersBeforeTheStageLoadsAndThenUsesItsReplacementPages(bool animated, bool useGpu)
    {
        VerifyRemasteredEncounter(animated, useGpu);
    }

    private static void VerifyRemasteredEncounter(bool animated, bool drawWithGpu, bool? fallbackWithGpu = null)
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        Assert.SkipUnless(source.Descriptor.Edition == GameDataEdition.Remastered, "Installed Remastered battle resources are required.");
        ResourceService resources = new(source);
        int? encodedSize = fallbackWithGpu switch { true => 128, false => 256, _ => null };
        resources.Prepare(new PageResolver(animated, encodedSize)).Commit();
        using GpuTestDevice? device = drawWithGpu ? new GpuTestDevice() : null;
        using GpuTriangleRenderer? gpu = device is null ? null : new GpuTriangleRenderer(device.Device);
        using GameAssets game = new(directory);
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        session.SetCharacterVitals(game.ReadNewGameCharacterVitals().AcquireGuardianForce(0).RebuildParty().Rest());
        using GameWorld world = new(session, directory, resources: resources, sharedAssets: game);
        BattleSession battle = world.StartDiagnosticBattle(new(512, 0, 0, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1 });
        BattleDefinition definition = battle.Capture().Definition;
        int stageId = Assert.IsType<int>(definition.StageId);
        BattleStage stage = world.BattleResources.LoadStage(stageId);
        Assert.Contains(NativeBattleTextureReplacements.Bind(stage), replacement => replacement.SourceOwner is not null && (replacement.Animation is not null) == animated);
        BattleScenePresentation scene = new(world.BattleResources, definition);
        if (fallbackWithGpu is bool useGpu)
        {
            PixelImage[] frames = NativeBattleTextureReplacements.Bind(stage).SelectMany(page => page.Animation?.Frames ?? []).Distinct().ToArray();
            Assert.NotEmpty(frames);
            Assert.All(frames, image => Assert.NotNull(Bc7TextureLevel.Find(image)));
#if MEMORIA_DX12
            Assert.SkipWhen(useGpu && !GpuTriangleRenderer.SupportsDx12BlockTextures, "A native DX12 runtime with BC7 support is required for the GPU preparation case.");
            if (useGpu)
            {
                Assert.All(frames, image => Assert.True(GpuTriangleRenderer.CanPreloadDx12BlockTexture(image)));
            }
#endif
            IReadOnlyList<PixelImage> queued = scene.PrepareEntryTextures(stageId, filtering: false, useGpu, out int stageImageCount);
            Assert.Equal(0, stageImageCount);
            Assert.DoesNotContain(queued, image => frames.Contains(image));
            Assert.All(frames, image =>
            {
                Assert.True(image.HasExposedPixels);
                Assert.Null(Bc7TextureLevel.Find(image));
            });
        }
        scene.Render(battle, 320, 240, gpu);
        bool renderedBeforeStageLoad = false;
        for (int callback = 0; callback < 1024 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
            scene.Render(battle, 320, 240, gpu);
            renderedBeforeStageLoad |= scene.PresentedNativeFrame is { StageResourceId: null };
        }

        Assert.True(renderedBeforeStageLoad);
        Assert.True(battle.NativeEntryReady);
        Assert.Equal(stageId, scene.PresentedNativeFrame!.StageResourceId);
        Assert.NotNull(scene.PresentedNativeFrame.StageTextureAnimationStartCallback);
        NativeBattlePreparedPresentation frame = scene.PresentedNativeFrame;
        long epoch = frame.StageTextureAnimationStartCallback.Value;
        var firstPages = scene.NativeModelReplacements(frame with { Callback = epoch });
        var heldPages = scene.NativeModelReplacements(frame with { Callback = epoch + 1, Actors = [.. frame.Actors.Select(actor => actor with { })] });
        Assert.Same(firstPages, heldPages);
        var nextPages = scene.NativeModelReplacements(frame with { Callback = epoch + 2 });
        if (animated)
        {
            Assert.NotSame(firstPages, nextPages);
            Assert.All(firstPages.Where(page => page.Animation is not null), page => Assert.Same(page.Animation!.Frames[0], page.Image));
            Assert.All(nextPages.Where(page => page.Animation is not null), page => Assert.Same(page.Animation!.Frames[1], page.Image));
            Assert.Throws<NotSupportedException>(() => scene.NativeModelReplacements(frame with { StageTextureAnimationStartCallback = null }));
        }
        else
        {
            Assert.Same(firstPages, nextPages);
        }
        BattleSession fork = battle.ForkForContinuation();
        battle.Tick();
        fork.Tick();
        byte[] replaced = RenderPixels(scene, battle);
        Assert.Equal(replaced, RenderPixels(new BattleScenePresentation(world.BattleResources, definition), fork));
        resources.Prepare(null).Commit();
        Assert.NotEqual(replaced, RenderPixels(scene, battle));

        byte[] RenderPixels(BattleScenePresentation presentation, BattleSession current)
        {
            byte[] pixels = presentation.Render(current, 320, 240, gpu);
            if (gpu is null)
            {
                return pixels.ToArray();
            }
            return System.Runtime.InteropServices.MemoryMarshal.AsBytes(GpuTestDevice.Read(gpu.Target).AsSpan()).ToArray();
        }
    }

    [Fact]
    public void OverlappingEightBitPagesUseIndependentImagesAndOriginalPageLocalUv()
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Classic, ["native-battle-stage-page"]));
        ResourceService resources = new(source);
        BattleStage stage = Stage(resources, source.Descriptor);
        BattleRenderer renderer = new(96, 64);
        BattleCamera camera = new(Vector3.Zero, -Vector3.UnitZ, 1);
        byte[] baseline = renderer.Render(stage, [], camera).ToArray();
        TriangleCapture capture = new();
        renderer.TriangleRenderer = capture;
        renderer.Render(stage, [], camera);
        Vector3[][] originalGeometry = capture.Draws.Select(draw => draw.Positions).ToArray();
        BattleFace[] originalFaces = stage.Meshes.SelectMany(mesh => mesh.Faces).ToArray();
        resources.Prepare(new PageResolver()).Commit();
        renderer.Render(stage, [], camera);
        Assert.Equal(4, capture.Draws.Count);
        Assert.Equal(originalGeometry.Length, capture.Draws.Count);
        for (int index = 0; index < capture.Draws.Count; index++)
        {
            Assert.Equal(originalGeometry[index], capture.Draws[index].Positions);
            Assert.Equal(512, capture.Draws[index].Texture.Width);
            Assert.Equal(index < 2 ? 512 : 510, capture.Draws[index].Texture.Height);
            Assert.Equal(index < 2 ? new Rgba32(220, 30, 40) : new Rgba32(20, 70, 230), capture.Draws[index].Texture[0, 0]);
            Vector2[] expectedUv = index % 2 == 0
                ? [new(10f / 256, 20f / 256), new(10f / 256, 50f / 256), new(40f / 256, 50f / 256)]
                : [new(40f / 256, 50f / 256), new(40f / 256, 20f / 256), new(10f / 256, 20f / 256)];
            Assert.Equal(expectedUv, capture.Draws[index].Uv);
        }
        Assert.Equal(new Vector2(10f / 256, 20f / 256), capture.Draws[0].Uv[0]);
        Assert.Equal(new Vector2(10f / 256, 20f / 256), capture.Draws[2].Uv[0]);
        Assert.Equal(originalFaces, stage.Meshes.SelectMany(mesh => mesh.Faces));
        renderer.TriangleRenderer = null;
        byte[] selected = renderer.Render(stage, [], camera).ToArray();
        Assert.NotEqual(baseline, selected);
        resources.Prepare(null).Commit();
        Assert.Equal(baseline, renderer.Render(stage, [], camera));
    }

    [Fact]
    public void AnimationBoundariesLoopAndRestoredClockRenderDeterministically()
    {
        using InMemoryResourceSource source = new(new("fixture", GameDataEdition.Classic, ["native-battle-stage-page"]));
        ResourceService resources = new(source);
        BattleStage stage = Stage(resources, source.Descriptor);
        resources.Prepare(new PageResolver()).Commit();
        BattleRenderer renderer = new(96, 64);
        BattleCamera camera = new(Vector3.Zero, -Vector3.UnitZ, 1);
        byte[] first = renderer.Render(stage, [], camera, TimeSpan.Zero).ToArray();
        Assert.Equal(first, renderer.Render(stage, [], camera, TimeSpan.FromMilliseconds(99)));
        byte[] second = renderer.Render(stage, [], camera, TimeSpan.FromMilliseconds(100)).ToArray();
        Assert.NotEqual(first, second);
        Assert.Equal(second, renderer.Render(stage, [], camera, TimeSpan.FromMilliseconds(199)));
        Assert.Equal(first, renderer.Render(stage, [], camera, TimeSpan.FromMilliseconds(200)));
        Assert.Equal(second, renderer.Render(stage, [], camera, TimeSpan.FromMilliseconds(300)));
        Assert.Equal(first, renderer.Render(stage, [], camera));
        Assert.Equal(second, renderer.Render(stage, [], camera, TimeSpan.FromMilliseconds(100)));
        TriangleCapture capture = new();
        renderer.TriangleRenderer = capture;
        renderer.Render(stage, [], camera, TimeSpan.FromMilliseconds(100));
        Assert.Equal(new Rgba32(30, 210, 60), capture.Draws[0].Texture[0, 0]);
        Assert.Equal(new Rgba32(230, 200, 20), capture.Draws[2].Texture[0, 0]);
    }

    private static BattleStage Stage(ResourceService resources, ResourceSourceDescriptor source)
    {
        List<BattleMesh> meshes = [];
        Dictionary<(ushort Page, ushort Clut), AssetHandle<TextureValue>> pages = [];
        foreach (ushort page in new ushort[] { 0x90, 0x91 })
        {
            float left = page == 0x90 ? -1.5f : 0.1f;
            float right = left + 1.4f;
            Vector2[] localUv = [new(10, 20), new(10, 50), new(40, 20), new(40, 50)];
            Vector2[] atlasUv = localUv.Select(uv => uv + new Vector2(page == 0x91 ? 128 : 0, 0)).ToArray();
            BattleFace face = new([0, 1, 2, 3], atlasUv, 0, new(128, 128, 128)) { NativeMaterial = new(page, 0, localUv) };
            meshes.Add(new([new(new Vector3(left, -0.8f, -2), 0), new(new Vector3(left, 0.8f, -2), 0), new(new Vector3(right, -0.8f, -2), 0), new(new Vector3(right, 0.8f, -2), 0)], [face]));
            TextureBuildContext context = new(new(new("battle/a0stg001.x"), $"page/{page & 31}"), source, 1, "native-battle-stage-page", 256, 256, () => new(256, 256));
            pages.Add((page, 0), resources.GetTexture(context));
        }
        return new(1, meshes, [new(384, 256, Enumerable.Repeat(new Rgba32(90, 90, 90), 384 * 256).ToArray())]) { NativePages = pages };
    }

    private sealed class PageResolver(bool animated = true, int? encodedSize = null) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            if (context.Layout != "native-battle-stage-page")
            {
                return null;
            }
            bool first = context.Key.Subresource == "page/16";
            PixelImage image = encodedSize is int size ? Encoded(size, 3) : Solid(first ? new(220, 30, 40) : new(20, 70, 230), first ? 512 : 510);
            if (!animated)
            {
                return new(image, "fixture:page", 256, 256);
            }
            PixelImage next = encodedSize is int frameSize ? Encoded(frameSize, 11) : Solid(first ? new(30, 210, 60) : new(230, 200, 20), first ? 512 : 510);
            return new(image, "fixture:page", 256, 256) { Animation = new([image, next], 100) };
        }

        private static PixelImage Solid(Rgba32 color, int height) => new(512, height, Enumerable.Repeat(color, 512 * height).ToArray());

        private static PixelImage Encoded(int size, byte endpoint)
        {
            byte[] blocks = new byte[size * size];
            // Mode 6 with identical RGB endpoints, opaque alpha, and zero indices.
            ulong colors = 0x40UL | (ulong)endpoint << 7 | (ulong)endpoint << 14 | 127UL << 49 | 127UL << 56 | 1UL << 63;
            for (int offset = 0; offset < blocks.Length; offset += 16)
            {
                BinaryPrimitives.WriteUInt64LittleEndian(blocks.AsSpan(offset), colors);
                blocks[offset + 8] = 1;
            }
            return new Bc7TextureLevel(blocks, size, size, size * 4, blocks.Length, null, 0).CreateDeferredImage();
        }
    }

    private sealed record CapturedDraw(Vector3[] Positions, Vector2[] Uv, PixelImage Texture);

    private sealed class TriangleCapture : ITriangleRenderer
    {
        public List<CapturedDraw> Draws { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Draws.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Draws.Add(new([new Vector3(a.Position, a.Depth), new Vector3(b.Position, b.Depth), new Vector3(c.Position, c.Depth)], [a.Uv, b.Uv, c.Uv], material.Texture!));
        }

        public void End()
        {
        }
    }
}
