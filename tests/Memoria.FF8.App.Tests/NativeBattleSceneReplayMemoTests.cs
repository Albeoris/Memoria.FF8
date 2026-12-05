using System.Collections.Immutable;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleSceneReplayMemoTests
{
    private static readonly NativeBattleEffectTextureState OuterTextures = NativeBattleEffectTextureState.FromColdProcess();

    [Fact]
    public void HostedCopyRequiresItsProcessCallbackDrawBankAndEnvironment()
    {
        object owner = new();
        ImmutableArray<byte> environment = NativeSoftwareDrawingEnvironmentBuffers.Initialize500400(null).Buffer0;
        ImmutableArray<byte> otherEnvironment = environment.SetItem(0, 1);
        int completed = 0;
        using (NativeBattleHostSceneDraw.Begin(owner, 42, 0, environment, () =>
        {
            completed++;
            return [123];
        }))
        {
            Assert.Null(NativeBattleHostSceneDraw.Capture(new object(), 42, 0, environment));
            Assert.Null(NativeBattleHostSceneDraw.Capture(owner, 41, 0, environment));
            Assert.Null(NativeBattleHostSceneDraw.Capture(owner, 42, 1, environment));
            Assert.Null(NativeBattleHostSceneDraw.Capture(owner, 42, 0, otherEnvironment));
            ImmutableArray<ushort>? background = null;
            Thread worker = new(() => background = NativeBattleHostSceneDraw.Capture(owner, 42, 0, environment));
            worker.Start();
            worker.Join();
            Assert.Null(background);
            Assert.Equal(0, completed);
            Assert.Equal((ushort)123, Assert.Single(NativeBattleHostSceneDraw.Capture(owner, 42, 0, environment)!.Value));
            Assert.Equal((ushort)123, Assert.Single(NativeBattleHostSceneDraw.Capture(owner, 42, 0, environment)!.Value));
            Assert.Equal(1, completed);
        }
        Assert.Null(NativeBattleHostSceneDraw.Capture(owner, 42, 0, environment));
    }

    [Fact]
    public void Interpolated_renders_replay_the_same_completed_source_once_and_match_cold_pixels()
    {
        Fixture fixture = Create();
        CountingSource source = new(fixture.SourceTextures);
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        NativeBattlePreparedPresentation earlier = Presentation(fixture.Frame, 1);
        NativeBattlePreparedPresentation later = Presentation(fixture.Frame, 2);
        PixelImage? firstImage = null;
        foreach (float alpha in new[] { 0.25f, 0.5f, 0.75f })
        {
            Assert.True(renderer.CanSampleNativePilotInterval(earlier, later));
            renderer.RenderNativePilotPrimitiveFrame(earlier, later, alpha, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), effectTextureSource: source);
            PixelImage warm = capture.Image!;
            firstImage ??= warm;
            Assert.Same(firstImage, warm);
            Capture coldCapture = new();
            Renderer(coldCapture).RenderNativePilotPrimitiveFrame(earlier, later, alpha, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), effectTextureSource: new CountingSource(fixture.SourceTextures));
            Assert.Equal(coldCapture.Image!.Pixels, warm.Pixels);
            Assert.Equal(new Rgba32(255, 0, 0, 255), warm[100, 100]);
        }
        Assert.Equal(1, source.Replays);
    }

    [Fact]
    public void Interpolated_model_draw_and_nested_replay_keep_the_same_actor_id_in_separate_banks()
    {
        Fixture fixture = Create();
        NativeBattleSceneReplaySource original = fixture.Frame.SceneReplaySources![1];
        const string actorId = "shared-actor";
        NativeBattlePcTextureWindowCache cache = NativeBattlePcTextureWindowCache.Reset4647A0(null);
        NativeBattleEffectTextureState innerLeaf = NativeBattleEffectTextureState.FromColdProcess();
        NativeBattleEffectTextureState outer = OuterTextures.WithPresentationTexture(actorId, new(NativeBattleEffectTextureState.FromColdProcess(), cache));
        NativeBattleLogicalResolvedCommand innerCommand = original.Frame.LastCommands[0];
        innerCommand = innerCommand with { Command = innerCommand.Command.ToCommand() with { ModelTextureOwner = new(actorId) } };
        NativeBattleSceneReplaySource modelSource = original with
        {
            Frame = original.Frame with { LastCommands = [innerCommand] },
            Textures = original.Textures.WithPresentationTexture(actorId, new(innerLeaf, cache))
        };
        NativeBattleLogicalResolvedCommand consumer = fixture.Frame.LastCommands[0];
        NativeBattleLogicalResolvedCommand outerCommand = innerCommand with
        {
            Command = innerCommand.Command.ToCommand() with { Pilot = consumer.Command.Pilot },
            DrawMode = innerCommand.DrawMode with { TexturePixelSnapshot = 1 }
        };
        NativeBattlePreparedPrimitiveFrame frame = fixture.Frame with
        {
            LastCommands = [outerCommand, consumer, outerCommand],
            LastTextureSnapshots = [fixture.Frame.LastTextureSnapshots!.Value[0], original.Frame.LastTextureSnapshots!.Value[0]],
            SceneReplaySources = fixture.Frame.SceneReplaySources!.SetItem(1, modelSource)
        };
        NativeBattlePreparedPresentation earlier = Presentation(frame, 1) with { Textures = outer };
        NativeBattlePreparedPresentation later = Presentation(frame, 2) with { Textures = outer };
        CountingSource source = new(innerLeaf) { Tint = new(0, 0, 255, 255) };
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);

        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0.5f, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), effectTextureSource: source);

        Assert.Equal(0, renderer.LastPilotFallbackCount);
        Assert.Equal(1, source.Replays);
        Assert.Equal(3, capture.Images.Count);
        Assert.Equal(new Rgba32(255, 0, 0, 255), capture.Images[0][100, 100]);
        Assert.Equal(new Rgba32(0, 0, 255, 255), capture.Images[1][100, 100]);
        Assert.Same(capture.Images[0], capture.Images[2]);
    }

    [Fact]
    public void Pool_identity_source_replacement_capabilities_and_texture_epochs_invalidate_words()
    {
        Fixture fixture = Create();
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        CountingSource source = new(fixture.SourceTextures);
        Render(renderer, fixture.Frame, source);
        Render(renderer, fixture.Frame, source);
        Assert.Equal(1, source.Replays);
        var pool = fixture.Frame.SceneReplaySources!;
        NativeBattlePreparedPrimitiveFrame copiedPool = fixture.Frame with { SceneReplaySources = ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty.Add(1, pool[1]) };
        Render(renderer, copiedPool, source);
        Assert.Equal(2, source.Replays);
        NativeBattleSceneReplaySource green = pool[1] with { Frame = SolidFrame(0x2800FF00) };
        Render(renderer, fixture.Frame with { SceneReplaySources = pool.SetItem(1, green) }, source);
        Assert.Equal(new Rgba32(0, 255, 0, 255), capture.Image![100, 100]);
        Render(renderer, fixture.Frame, source);
        Assert.Equal(3, source.Replays);
        Render(renderer, fixture.Frame, source, NativeBattlePrimitiveCapabilities.PrimaryRgba8() with { GouraudAlpha = false });
        Assert.Equal(4, source.Replays);
        source.Generation++;
        source.Tint = new(0, 0, 255, 255);
        Render(renderer, fixture.Frame, source);
        Assert.Equal(5, source.Replays);
        Assert.Equal(new Rgba32(0, 0, 255, 255), capture.Image![100, 100]);
        CountingSource replacement = new(fixture.SourceTextures);
        Render(renderer, fixture.Frame, replacement);
        Assert.Equal(1, replacement.Replays);
    }

    [Fact]
    public void Rebuilt_source_pool_reuses_matching_raw_decode_and_redraws_when_words_change()
    {
        Fixture fixture = Create();
        NativeBattleSceneReplaySource original = fixture.Frame.SceneReplaySources![1];
        CountingSource source = new(fixture.SourceTextures);
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);

        Render(renderer, fixture.Frame, source);
        PixelImage? first = source.LastNativeImage;
        Assert.NotNull(first);
        var equivalentPool = ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty.Add(1, original);
        Render(renderer, fixture.Frame with { SceneReplaySources = equivalentPool }, source);
        Assert.Same(first, source.LastNativeImage);
        Assert.Equal(2, source.Replays);
        Assert.Equal(new Rgba32(255, 0, 0, 255), capture.Image![100, 100]);

        NativeBattlePcTextureWindowPixels ordered = original.Frame.LastTextureSnapshots!.Value[0];
        byte[] green = new byte[ordered.Data.Length];
        for (int offset = 0; offset < green.Length; offset += 2)
        {
            green[offset] = 0xE0;
            green[offset + 1] = 3;
        }
        NativeBattleSceneReplaySource changed = original with { Frame = original.Frame with { LastTextureSnapshots = [ordered with { Data = green.ToImmutableArray() }] } };
        Render(renderer, fixture.Frame with { SceneReplaySources = equivalentPool.SetItem(1, changed) }, source);
        Assert.NotSame(first, source.LastNativeImage);
        Assert.Equal(3, source.Replays);
        Assert.Equal(new Rgba32(0, 255, 0, 255), capture.Image![100, 100]);
    }

    [Fact]
    public void Published_independent_words_survive_an_unrelated_bank_change_and_follow_the_current_sources()
    {
        Fixture fixture = Create();
        var originalPool = fixture.Frame.SceneReplaySources!;
        NativeBattleSceneReplaySource leaf = originalPool[1];
        var firstPool = originalPool.Add(2, leaf with { Callback = 2 });
        var nextPool = originalPool.Add(3, leaf with { Callback = 3 });
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        renderer.RetainPublishedSceneModelReplacements = true;
        CountingSource source = new(fixture.SourceTextures);
        ReadOnlyMemory<ushort> first = Draw(firstPool, source, new(255, 0, 0, 255));
        Assert.Equal(1, source.Replays);
        Assert.Equal(first, Draw(nextPool, source, new(255, 0, 0, 255)));
        Assert.Equal(1, source.Replays);

        var changedPool = nextPool.SetItem(1, WithColor(leaf, 0x03E0));
        ReadOnlyMemory<ushort> changed = Draw(changedPool, source, new(0, 255, 0, 255));
        Assert.NotEqual(first, changed);
        Assert.Equal(2, source.Replays);

        source.Generation++;
        source.Tint = new(0, 0, 255, 255);
        ReadOnlyMemory<ushort> nextGeneration = Draw(changedPool.SetItem(3, leaf with { Callback = 4 }), source, source.Tint.Value);
        Assert.NotEqual(changed, nextGeneration);
        Assert.Equal(3, source.Replays);

        CountingSource replacement = new(fixture.SourceTextures) { Tint = new(255, 0, 0, 255) };
        ReadOnlyMemory<ushort> nextTextureSource = Draw(changedPool.SetItem(3, leaf with { Callback = 5 }), replacement, replacement.Tint.Value);
        Assert.NotEqual(nextGeneration, nextTextureSource);
        Assert.Equal(1, replacement.Replays);

        renderer.TextureFiltering = true;
        Assert.NotEqual(nextTextureSource, Draw(changedPool.SetItem(3, leaf with { Callback = 6 }), replacement, replacement.Tint.Value));

        ReadOnlyMemory<ushort> Draw(ImmutableDictionary<long, NativeBattleSceneReplaySource> pool, CountingSource textureSource, Rgba32 expected)
        {
            NativeBattlePreparedPrimitiveFrame frame = Consumer(pool, 1);
            Render(renderer, frame, textureSource);
            Assert.Equal(expected, capture.Image![100, 100]);
            Capture coldCapture = new();
            BattleRenderer cold = Renderer(coldCapture);
            cold.TextureFiltering = renderer.TextureFiltering;
            Render(cold, frame, new(fixture.SourceTextures) { Tint = textureSource.Tint });
            Assert.Equal(coldCapture.Image!.Pixels, capture.Image.Pixels);
            ReadOnlyMemory<ushort> words = ReplayWords(renderer, 1);
            Assert.Equal(320 * 216, words.Length);
            Assert.Equal(ReplayWords(cold, 1).ToArray(), words.ToArray());
            return words;
        }
    }

    [Fact]
    public void Published_nested_words_are_rebuilt_when_the_nested_source_changes()
    {
        Fixture fixture = Create();
        NativeBattleSceneReplaySource child = fixture.Frame.SceneReplaySources![1];
        NativeBattleSceneReplaySource root = new(Consumer(ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty, 1), OuterTextures, BattleSceneVisibleArea.Native);
        var pool = fixture.Frame.SceneReplaySources.Add(2, root);
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        renderer.RetainPublishedSceneModelReplacements = true;
        Render(renderer, Consumer(pool, 2), null);
        Assert.Equal(new Rgba32(255, 0, 0, 255), capture.Image![40, 100]);
        ReadOnlyMemory<ushort> first = ReplayWords(renderer, 2);

        NativeBattlePreparedPrimitiveFrame next = Consumer(pool.SetItem(1, WithColor(child, 0x03E0)), 2);
        Render(renderer, next, null);
        Assert.Equal(new Rgba32(0, 255, 0, 255), capture.Image![40, 100]);
        Assert.NotEqual(first, ReplayWords(renderer, 2));
        BattleRenderer cold = Renderer(new());
        Render(cold, next, null);
        Assert.Equal(ReplayWords(cold, 2).ToArray(), ReplayWords(renderer, 2).ToArray());
    }

    [Fact]
    public void Populated_UI_and_nonempty_replacements_bypass_persistent_words()
    {
        Fixture fixture = Create();
        var pool = fixture.Frame.SceneReplaySources!;
        NativeBattlePcUiQuad quad = new(0, 0, 0xFFFFFFFF, [new(0, 0, 0, 0, 0), new(0, 216, 0, 0, 1), new(320, 0, 0, 1, 0), new(320, 216, 0, 1, 1)], new(0, 0, 320, 216), 0);
        NativeBattlePcUiFrame ui = new([], [new(quad.Viewport, 0, [quad])], [], 320, 216);
        NativeBattlePreparedPrimitiveFrame frame = fixture.Frame with { SceneReplaySources = pool.SetItem(1, pool[1] with { UiFrame = ui }) };
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        CountingSource source = new(fixture.SourceTextures);
        PixelImage icon = new(1, 1, [new(0, 255, 0, 255)]);
        Func<int, int, bool, PixelImage> resolve = (_, _, _) => icon;
        renderer.RenderNativePrimitiveFrame(frame, OuterTextures, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), uiTexture: resolve, effectTextureSource: source);
        Rgba32 before = capture.Image![100, 100];
        Assert.Equal(new Rgba32(0, 255, 0, 255), before);
        icon = new(1, 1, [new(0, 0, 255, 255)]);
        renderer.RenderNativePrimitiveFrame(frame, OuterTextures, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), uiTexture: resolve, effectTextureSource: source);
        Assert.Equal(new Rgba32(0, 0, 255, 255), capture.Image![100, 100]);
        Assert.Equal(2, source.Replays);
        NativeBattleTextureReplacement replacement = new(0, 0, 0, 0, 1, 1, icon, 1, [0, 0], []);
        renderer.RenderNativePrimitiveFrame(fixture.Frame, OuterTextures, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), replacements: [replacement], effectTextureSource: source);
        renderer.RenderNativePrimitiveFrame(fixture.Frame, OuterTextures, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), replacements: [replacement], effectTextureSource: source);
        Assert.Equal(4, source.Replays);
    }

    [Fact]
    public void Published_models_reuse_covered_words_and_redraw_the_new_source_region_or_image()
    {
        Fixture fixture = Create();
        NativeBattleSceneReplaySource original = fixture.Frame.SceneReplaySources![1];
        NativeBattleLogicalResolvedCommand stage = original.Frame.LastCommands[0];
        const string stageOwner = "battle/test-stage";
        stage = stage with { Command = stage.Command.ToCommand() with { TextureSourceOwner = stageOwner } };
        var pool = fixture.Frame.SceneReplaySources!.SetItem(1, original with { Frame = original.Frame with { LastCommands = [stage] } });
        NativeBattlePreparedPrimitiveFrame frame = fixture.Frame with { SceneReplaySources = pool };
        NativeBattlePcTextureWindowPixels ordered = frame.LastTextureSnapshots!.Value[0];
        NativeBattleSceneCopyRegion copy = ordered.SceneCopies!.Value[0];
        NativeBattlePreparedPrimitiveFrame otherRegion = frame with { SceneReplaySources = pool.Add(2, original with { Callback = 2 }), LastTextureSnapshots = [ordered with { SceneCopies = [copy with { SourceX = 128 }] }] };
        NativeBattleTextureReplacement red = new(stage.DrawMode.TexturePage!.Value, 0, 0, 0, 256, 256, Solid(new(255, 0, 0, 255)), 256, [], []) { SourceOwner = stageOwner };
        NativeBattleTextureReplacement[] firstPublication = [red];
        NativeBattleTextureReplacement[] secondPublication = [red with { Image = Solid(new(0, 255, 0, 255)) }];
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        renderer.RetainPublishedSceneModelReplacements = true;
        CountingSource source = new(fixture.SourceTextures);

        PixelImage first = Draw(frame, firstPublication);
        Assert.Equal(new Rgba32(255, 0, 0, 255), first[100, 100]);
        Assert.Same(first, Draw(frame, firstPublication));
        Assert.Equal(1, source.Replays);
        Assert.Equal(new Rgba32(255, 0, 0, 255), Draw(otherRegion, firstPublication)[100, 100]);
        Assert.Equal(2, source.Replays);
        Assert.Equal(new Rgba32(0, 255, 0, 255), Draw(otherRegion, secondPublication)[100, 100]);
        Assert.Equal(3, source.Replays);

        PixelImage Draw(NativeBattlePreparedPrimitiveFrame value, NativeBattleTextureReplacement[] replacements)
        {
            renderer.RenderNativePrimitiveFrame(value, OuterTextures, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), replacements: replacements, effectTextureSource: source);
            Capture cold = new();
            Renderer(cold).RenderNativePrimitiveFrame(value, OuterTextures, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), replacements: replacements, effectTextureSource: new CountingSource(fixture.SourceTextures));
            Assert.Equal(cold.Image!.Pixels, capture.Image!.Pixels);
            return capture.Image;
        }

        static PixelImage Solid(Rgba32 color)
        {
            PixelImage image = new(256, 256);
            Array.Fill(image.Pixels, color);
            return image;
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(66)]
    public void Bounded_pools_cache_every_root_and_larger_pools_bypass_persistent_words(int count)
    {
        Fixture fixture = Create();
        var pool = Enumerable.Range(1, count).ToImmutableDictionary(id => (long)id, _ => fixture.Frame.SceneReplaySources![1]);
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        CountingSource source = new(fixture.SourceTextures);
        for (int id = 1; id <= count; id++)
        {
            Render(renderer, Consumer(pool, id), source);
        }
        Assert.Equal(count, source.Replays);
        object? memo = typeof(BattleRenderer).GetField("sceneReplayMemo", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer);
        if (count > 64)
        {
            Assert.Null(memo);
            Render(renderer, Consumer(pool, 1), source);
            Assert.Equal(count + 1, source.Replays);
            return;
        }
        Assert.NotNull(memo);
        object roots = memo.GetType().GetField("Roots", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(memo)!;
        Assert.Equal(64, (int)roots.GetType().GetProperty("Count")!.GetValue(roots)!);
        long retainedBytes = 0;
        foreach (object entry in ((System.Collections.IDictionary)roots).Values)
        {
            ushort[] words = (ushort[])entry.GetType().GetField("Item1")!.GetValue(entry)!;
            retainedBytes += words.LongLength * sizeof(ushort);
        }
        Assert.Equal(64L * 320 * 216 * sizeof(ushort), retainedBytes);
        Render(renderer, Consumer(pool, 1), source);
        Assert.Equal(count, source.Replays);
    }

    [Fact]
    public void Three_roots_with_mixed_warm_and_cold_sources_match_independent_replays()
    {
        Fixture fixture = Create();
        NativeBattleSceneReplaySource first = fixture.Frame.SceneReplaySources![1];
        var pool = ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty.Add(1, first).Add(2, WithColor(first, 0x03E0)).Add(3, WithColor(first, 0x7C00));
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        CountingSource source = new(fixture.SourceTextures);
        Render(renderer, Consumer(pool, 1), source);
        Assert.Equal(1, source.Replays);
        foreach (long[] order in new long[][] { [1, 2, 3], [3, 1, 2] })
        {
            NativeBattlePreparedPrimitiveFrame frame = Combine(order.Select(id => Consumer(pool, id)).ToArray());
            Render(renderer, frame, source);
            Capture cold = new();
            Render(Renderer(cold), frame, new(fixture.SourceTextures));
            Assert.Equal(3, capture.Images.Count);
            Assert.Equal(cold.Images.Count, capture.Images.Count);
            for (int index = 0; index < capture.Images.Count; index++)
            {
                Assert.Equal(cold.Images[index].Pixels, capture.Images[index].Pixels);
                Rgba32 expected = order[index] == 1 ? new(255, 0, 0, 255) : order[index] == 2 ? new(0, 255, 0, 255) : new(0, 0, 255, 255);
                Assert.Equal(expected, capture.Images[index][100, 100]);
            }
            Assert.Equal(3, source.Replays);
        }
    }

    [Fact]
    public void Warm_roots_cannot_mask_missing_sources_cycles_or_excessive_dependency_depth()
    {
        Fixture fixture = Create();
        var pool = fixture.Frame.SceneReplaySources!.Add(2, new(Consumer(ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty, 2), fixture.SourceTextures, BattleSceneVisibleArea.Native));
        BattleRenderer renderer = Renderer(new());
        Render(renderer, Consumer(pool, 1), null);
        InvalidDataException missing = Assert.Throws<InvalidDataException>(() => Render(renderer, Consumer(pool, 3), null));
        Assert.Contains("missing retained source", missing.Message);
        Assert.Throws<InvalidDataException>(() => Render(renderer, Consumer(pool, 2), null));
        var deep = Enumerable.Range(1, 65).ToImmutableDictionary(id => (long)id, id => new NativeBattleSceneReplaySource(id == 65 ? SolidFrame(0x280000FF) : Consumer(ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty, id + 1), fixture.SourceTextures, BattleSceneVisibleArea.Native));
        Assert.Throws<InvalidDataException>(() => Render(renderer, Consumer(deep, 1), null));
    }

    private static NativeBattlePreparedPrimitiveFrame Combine(NativeBattlePreparedPrimitiveFrame[] frames)
    {
        return frames[0] with
        {
            LastCommands = NativeBattleResolvedCommandList.From(frames.Select((frame, index) => frame.LastCommands[0] with { DrawMode = frame.LastCommands[0].DrawMode with { TexturePixelSnapshot = index } })),
            LastTextureSnapshots = frames.Select(frame => frame.LastTextureSnapshots!.Value[0]).ToImmutableArray()
        };
    }

    private static NativeBattleSceneReplaySource WithColor(NativeBattleSceneReplaySource source, ushort word)
    {
        NativeBattlePcTextureWindowPixels pixels = source.Frame.LastTextureSnapshots!.Value[0];
        byte[] bytes = pixels.Data.ToArray();
        for (int offset = 0; offset < bytes.Length; offset += 2)
        {
            bytes[offset] = (byte)word;
            bytes[offset + 1] = (byte)(word >> 8);
        }
        return source with { Frame = source.Frame with { LastTextureSnapshots = [pixels with { Data = bytes.ToImmutableArray() }] } };
    }

    [Fact]
    public void Large_pools_preserve_the_current_render_dependency_union_limit()
    {
        Fixture fixture = Create();
        var builder = ImmutableDictionary.CreateBuilder<long, NativeBattleSceneReplaySource>();
        for (int branch = 0; branch < 2; branch++)
        {
            long start = 1 + branch * 33;
            for (long id = start; id < start + 33; id++)
            {
                NativeBattlePreparedPrimitiveFrame frame = id == start + 32 ? SolidFrame(0x280000FF) : Consumer(ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty, id + 1);
                builder.Add(id, new(frame, fixture.SourceTextures, BattleSceneVisibleArea.Native));
            }
        }
        var pool = builder.ToImmutable();
        Capture capture = new();
        BattleRenderer renderer = Renderer(capture);
        Render(renderer, Consumer(pool, 1), null);
        Render(renderer, Consumer(pool, 34), null);
        NativeBattlePreparedPrimitiveFrame first = Consumer(pool, 1);
        NativeBattlePreparedPrimitiveFrame second = Consumer(pool, 34);
        NativeBattleLogicalResolvedCommand secondCommand = second.LastCommands[0] with { DrawMode = second.LastCommands[0].DrawMode with { TexturePixelSnapshot = 1 } };
        NativeBattlePreparedPrimitiveFrame both = first with { LastCommands = [first.LastCommands[0], secondCommand], LastTextureSnapshots = [first.LastTextureSnapshots!.Value[0], second.LastTextureSnapshots!.Value[0]] };
        Assert.Throws<InvalidDataException>(() => Render(renderer, both, null));
        Assert.Throws<InvalidDataException>(() => Render(Renderer(new()), both, null));
    }

    [Fact]
    public void The_memo_does_not_keep_its_source_pool_or_frames_alive()
    {
        BattleRenderer renderer = Renderer(new());
        renderer.RetainPublishedSceneModelReplacements = true;
        (WeakReference pool, WeakReference leaf) = PopulateWeak(renderer);
        for (int attempt = 0; attempt < 3 && (pool.IsAlive || leaf.IsAlive); attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(pool.IsAlive);
        Assert.False(leaf.IsAlive);
        GC.KeepAlive(renderer);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Pool, WeakReference Leaf) PopulateWeak(BattleRenderer renderer)
    {
        Fixture fixture = Create();
        Render(renderer, fixture.Frame, null);
        NativeBattleSceneReplaySource leaf = fixture.Frame.SceneReplaySources![1];
        ReadOnlyMemory<ushort> first = ReplayWords(renderer, 1);
        var next = fixture.Frame.SceneReplaySources.Add(2, leaf with { Callback = 2 });
        Render(renderer, Consumer(next, 1), null);
        Assert.Equal(first, ReplayWords(renderer, 1));
        return (new(next), new(leaf));
    }

    private static ReadOnlyMemory<ushort> ReplayWords(BattleRenderer renderer, long id)
    {
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        object context = typeof(BattleRenderer).GetField("sceneReplayContext", fields)!.GetValue(renderer)!;
        var words = (Dictionary<long, ReadOnlyMemory<ushort>>)context.GetType().GetField("Words", fields)!.GetValue(context)!;
        return words[id];
    }

    private sealed record Fixture(NativeBattlePreparedPrimitiveFrame Frame, NativeBattleEffectTextureState SourceTextures);

    private static Fixture Create()
    {
        NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
        NativeBattlePreparedPrimitiveFrame source = Consumer(ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty, 1);
        NativeBattlePcTextureWindowPixels pixels = source.LastTextureSnapshots!.Value[0] with { SceneCopies = null };
        byte[] data = pixels.Data.ToArray();
        for (int offset = 0; offset < data.Length; offset += 2)
        {
            data[offset] = 31;
            data[offset + 1] = 0;
        }
        source = source with { LastTextureSnapshots = [pixels with { Data = data.ToImmutableArray() }], LastCommands = [source.LastCommands[0] with { Command = source.LastCommands[0].Command.ToCommand() with { PilotGeometry = null } }] };
        var pool = ImmutableDictionary<long, NativeBattleSceneReplaySource>.Empty.Add(1, new(source, textures, BattleSceneVisibleArea.Native));
        return new(Consumer(pool, 1), textures);
    }

    private static NativeBattlePreparedPrimitiveFrame Consumer(ImmutableDictionary<long, NativeBattleSceneReplaySource> pool, long id)
    {
        NativeBattleSceneCapture copy = new(BattleSceneVisibleArea.Native, NativeBattleSceneCaptureKind.Copy) { X = 384, Y = 256, Height = 224, PaddingBottom = 8, ReplaySourceId = id };
        NativeBattlePcTextureWindowPixels pixels = new(384, 256, 256, 256, ImmutableArray.CreateRange(new byte[256 * 256 * 2])) { SceneCopies = [new(copy, 384, 256, 128, 224, 0, 0)] };
        NativeBattleLogicalCommand command = new(new("consumer", 0, 0), 1, 0x2C, [0x2C808080, 0, 0, 320, 0x011600FF, 216u << 16, 0x0000FF00, 320u | 216u << 16, 0x0000FFFF], 1, [0, 0, 0, 0], null)
        {
            OrderingBucket = 17,
            PilotGeometry = new(new(2, 1, 0, 1, 0), new(0, 0, 100), new(2560, 0, 100), new(0, 1728, 100), new(2560, 1728, 100), 4) { ScreenSpace = true }
        };
        NativeBattlePrimitiveDrawMode mode = new(0x116) { TextureWindowBits = 0, TextureSelection = new(86, 0, 0, 0, 256, 256, 1f / 256, 1f / 256, false, false), TexturePixelSnapshot = 0, SceneCopyPalette = [] };
        return Frame(new(command, mode, 1)) with { LastTextureSnapshots = [pixels], SceneReplaySources = pool };
    }

    private static NativeBattlePreparedPrimitiveFrame SolidFrame(uint color)
    {
        NativeBattleLogicalCommand command = new(new("solid", 0, 0), 1, 0x28, [color, 0, 320, 216u << 16, 320u | 216u << 16], 1, [0, 0, 0, 0], null) { OrderingBucket = 17, ScreenCoverage = NativeBattleScreenCoverage.Full };
        return Frame(new(command, new(0), 1));
    }

    private static NativeBattlePreparedPrimitiveFrame Frame(NativeBattleLogicalResolvedCommand command) => new([command], []) { LastDescriptorPerspective = false, LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(), LastColorState = NativeBattlePrimitiveColorState.FromColdProcess() };

    private static NativeBattlePreparedPresentation Presentation(NativeBattlePreparedPrimitiveFrame frame, long callback) => new(callback, callback, callback, false, frame, OuterTextures, null, null, null, [], null, null, [], null)
    {
        PilotEffect = 2,
        PilotGeneration = 1,
        PilotCamera = new(new(0, 0, 0), new(0, 0, 100), 100, 0),
        PilotProjection = new(NativeBattleCuragaMatrices.Identity8DD770(), 100, 160, 108)
    };

    private static BattleRenderer Renderer(Capture capture) => new(320, 216, new PixelBounds(0, 0, 320, 216)) { TriangleRenderer = capture };

    private static void Render(BattleRenderer renderer, NativeBattlePreparedPrimitiveFrame frame, CountingSource? source, NativeBattlePrimitiveCapabilities? capabilities = null) => renderer.RenderNativePrimitiveFrame(frame, OuterTextures, capabilities: capabilities ?? NativeBattlePrimitiveCapabilities.PrimaryRgba8(), effectTextureSource: source);

    private sealed class CountingSource(NativeBattleEffectTextureState watched) : INativeBattleEffectTextureSource
    {
        public long Generation { get; set; }
        internal int Replays { get; private set; }
        internal PixelImage? LastNativeImage { get; private set; }
        internal Rgba32? Tint { get; set; }

        public PixelImage Apply(PixelImage original, NativeBattleEffectTextureState state, ushort page, ushort clut, int u, int v, int width, int height, NativeBattlePcTextureWindowPixels? retainedPixels = null, byte? alternatePaletteShift = null, NativeBattlePcDirectTextureFormat? directTextureFormat = null)
        {
            if (ReferenceEquals(watched, state))
            {
                Replays++;
                LastNativeImage = original;
                if (Tint is { } tint)
                {
                    return new(original.Width, original.Height, Enumerable.Repeat(tint, original.Pixels.Length).ToArray());
                }
            }
            return original;
        }
    }

    private sealed class Capture : ITriangleRenderer
    {
        internal PixelImage? Image;
        internal List<PixelImage> Images { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Image = null;
            Images.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Image ??= material.Texture;
            if (material.Texture is { } texture && (Images.Count == 0 || !ReferenceEquals(Images[^1], texture)))
            {
                Images.Add(texture);
            }
        }

        public void End()
        {
        }
    }
}
