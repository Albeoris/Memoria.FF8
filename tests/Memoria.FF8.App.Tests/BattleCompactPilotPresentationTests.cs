using System.Collections.Immutable;
using System.Numerics;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleCompactPilotPresentationTests
{
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    public void Culled_neighbor_keeps_its_shared_vertices_on_the_same_interpolated_model_pose(bool compact, bool separateMeshes, bool entirelyCulled, bool posed)
    {
        NativeBattleRawMesh mesh = new([new(new(0, 0, 100), 0), new(new(10, 0, 100), 0), new(new(0, 10, 100), 0), new(new(10, 10, 100), 0)], [new(false, [0, 0x80, 1, 0, 2, 0]), new(false, [1, 0x40, 3, 0, 2, 0])]);
        NativeBattlePreparedPresentation earlier = Prepare(1, 0, 2);
        NativeBattlePreparedPresentation later = Prepare(2, 20, entirelyCulled ? 0 : 1);
        Capture capture = new();
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = capture };
        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0.5f);
        Assert.Equal(6, capture.Vertices.Count);
        Assert.Equal(entirelyCulled ? 170 : 180, capture.Vertices[1].Position.X, 3);
        Assert.Equal(capture.Vertices[1].Position, capture.Vertices[3].Position);
        Assert.Equal(capture.Vertices[2].Position, capture.Vertices[5].Position);
        renderer.RenderNativePrimitiveFrame(earlier.Primitives, null);
        TriangleVertex[] first = capture.Vertices.ToArray();
        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0);
        Assert.Equal(first, capture.Vertices.ToArray());
        renderer.RenderNativePrimitiveFrame(later.Primitives, null);
        TriangleVertex[] last = capture.Vertices.ToArray();
        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 1);
        Assert.Equal(last, capture.Vertices.ToArray());
        Assert.Equal(entirelyCulled ? 0 : 3, last.Length);

        NativeBattlePreparedPresentation Prepare(long callback, short x, int admitted)
        {
            NativeBattlePreparedPresentation frame = Frame(callback, x, false, false, false, false);
            NativeBattleActionMatrix matrix = NativeBattleCuragaMatrices.Identity8DD770() with { X = x };
            NativeBattlePilotVisualIdentity identity = new(2, 0x502D40, 11, 3, 0);
            ImmutableArray<NativeBattleRawMesh> meshes = separateMeshes ? [mesh with { Polygons = [mesh.Polygons[0]] }, mesh with { Polygons = [mesh.Polygons[1]] }] : [mesh];
            NativeBattlePilotModelPose pose = NativeBattlePilotModelPose.Capture(meshes, [matrix], frame.PilotProjection!, identity, 1, false, true);
            NativeBattlePilotGeometryReference[] polygons = pose.Geometry().ToArray();
            List<NativeBattleLogicalResolvedCommand> commands = [];
            NativeBattleModelPrimitiveBatch.Builder builder = new();
            for (int index = 0; index < admitted; index++)
            {
                NativeBattlePilotGeometryReference geometry = polygons[index];
                int emission = builder.BeginEmission(new(null, null, null, geometry.Identity, true, false) { ModelPose = pose });
                NativeBattlePilotGeometryReference pilot;
                if (posed)
                {
                    pilot = pose.RetainPolygon(separateMeshes ? index : 0, separateMeshes ? 0 : index);
                }
                else if (compact)
                {
                    pilot = builder.AddPilot(new(geometry.Corner(0), geometry.Corner(1), geometry.Corner(2), default, geometry.Identity.Primitive, emission, 3));
                }
                else
                {
                    pilot = geometry.ToGeometry()! with { ModelPose = pose };
                }
                NativeBattleLogicalResolvedCommand original = frame.Primitives.LastCommands[0];
                uint Coordinate(int corner) => Point((int)(160 + geometry.Corner(corner).X), (int)(108 + geometry.Corner(corner).Y));
                NativeBattleLogicalCommand command = original.Command.ToCommand() with { Pilot = pilot, Words = [0x200000FF, Coordinate(0), Coordinate(1), Coordinate(2)] };
                commands.Add(original with { Command = command });
            }
            builder.Freeze();
            return frame with { Primitives = frame.Primitives with { LastCommands = NativeBattleResolvedCommandList.From(commands) } };
        }
    }

    [Theory]
    [InlineData(false, 170f)]
    [InlineData(true, 180f)]
    public void Authored_override_and_posed_polygon_keep_their_ordered_precedence(bool overrideLast, float expectedX)
    {
        NativeBattleRawMesh mesh = new([new(new(0, 0, 100), 0), new(new(10, 0, 100), 0), new(new(0, 10, 100), 0)], [new(false, [0, 0, 1, 0, 2, 0])]);
        NativeBattlePilotVisualIdentity identity = new(2, 0x502D40, 11, 3, 0);
        NativeBattlePreparedPresentation earlier = Frame(1, 0, false, false, false, false);
        NativeBattlePreparedPresentation later = Frame(2, 20, false, false, false, false);
        NativeBattleLogicalResolvedCommand source = Posed(earlier, 0);
        NativeBattleLogicalResolvedCommand posed = Posed(later, 20);
        NativeBattleLogicalCommand authored = posed.Command.ToCommand() with { Pilot = new NativeBattlePilotVisualGeometry(identity, new(40, 0, 100), new(50, 0, 100), new(40, 10, 100), default, 3) };
        NativeBattleLogicalResolvedCommand overridden = posed with { Command = authored };
        earlier = earlier with { Primitives = earlier.Primitives with { LastCommands = [source] } };
        later = later with { Primitives = later.Primitives with { LastCommands = overrideLast ? [posed, overridden] : [overridden, posed] } };

        Capture capture = new();
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = capture };
        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0.5f);
        Assert.Equal(3, capture.Vertices.Count);
        Assert.Equal(expectedX, capture.Vertices[0].Position.X, 3);

        NativeBattleLogicalResolvedCommand Posed(NativeBattlePreparedPresentation frame, short x)
        {
            NativeBattleActionMatrix matrix = NativeBattleCuragaMatrices.Identity8DD770() with { X = x };
            NativeBattlePilotModelPose pose = NativeBattlePilotModelPose.Capture([mesh], [matrix], frame.PilotProjection!, identity, 1, false, true);
            NativeBattleLogicalResolvedCommand row = frame.Primitives.LastCommands[0];
            return row with { Command = row.Command.ToCommand() with { Pilot = pose.RetainPolygon(0, 0) } };
        }
    }

    [Fact]
    public void Adjacent_interval_reuses_only_the_same_prepared_endpoint_admission()
    {
        NativeBattlePreparedPresentation first = Frame(1, 0, true, false, false, false);
        NativeBattlePreparedPresentation second = Frame(2, 10, true, false, false, false);
        NativeBattlePreparedPresentation third = Frame(3, 20, true, false, false, false);
        NativeBattleLogicalResolvedCommand source = second.Primitives.LastCommands[0];
        NativeBattleLogicalResolvedCommand missing = source with { Command = source.Command.ToCommand() with { Pilot = default } };
        NativeBattlePreparedPresentation invalid = second with { Primitives = second.Primitives with { LastCommands = [missing] } };
        BattleRenderer renderer = new(320, 216);

        Assert.False(renderer.CanSampleNativePilotInterval(first, invalid));
        Assert.Equal(1, renderer.LastPilotFallbackCount);
        Assert.False(renderer.CanSampleNativePilotInterval(invalid, third));
        Assert.Equal(1, renderer.LastPilotFallbackCount);
        Assert.True(renderer.CanSampleNativePilotInterval(second, third));
        Assert.Equal(0, renderer.LastPilotFallbackCount);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void Compact_model_pages_match_rich_geometry_vertices_depth_and_submission_digests(bool screenSpace, bool discrete, bool replacement)
    {
        NativeBattlePreparedPresentation richFirst = Frame(1, 0, false, screenSpace, discrete, false);
        NativeBattlePreparedPresentation richNext = Frame(2, 10, false, screenSpace, discrete, replacement);
        NativeBattlePreparedPresentation compactFirst = Frame(1, 0, true, screenSpace, discrete, false);
        NativeBattlePreparedPresentation compactNext = Frame(2, 10, true, screenSpace, discrete, replacement);
        Capture capture = new();
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = capture, PilotDiagnosticsEnabled = true };
        foreach (float alpha in new[] { 0f, 0.5f, 1f })
        {
            renderer.ObservePilotSource(richFirst, richNext, alpha, true);
            renderer.RenderNativePilotPrimitiveFrame(richFirst, richNext, alpha);
            TriangleVertex[] expected = capture.Vertices.ToArray();
            NativeBattlePilotSubmission digest = renderer.PilotSubmission;
            Assert.NotEmpty(expected);
            renderer.ObservePilotSource(compactFirst, compactNext, alpha, true);
            renderer.RenderNativePilotPrimitiveFrame(compactFirst, compactNext, alpha);
            Assert.Equal(expected, capture.Vertices.ToArray());
            Assert.Equal(digest, renderer.PilotSubmission);
            Assert.Equal(0, renderer.LastPilotFallbackCount);
        }
        Assert.All(compactFirst.Primitives.LastCommands, resolved => Assert.True(resolved.Command.Pilot.IsModel));
    }

    [Fact]
    public void Renderer_and_diagnostics_read_compact_pilot_references_without_compatibility_materialization()
    {
        NativeBattlePreparedPresentation richFirst = Frame(1, 0, false, false, false, false);
        NativeBattlePreparedPresentation richNext = Frame(2, 10, false, false, false, false);
        NativeBattlePreparedPresentation compactFirst = Frame(1, 0, true, false, false, false);
        NativeBattlePreparedPresentation compactNext = Frame(2, 10, true, false, false, false);
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = new Capture(), PilotDiagnosticsEnabled = true };
        Func<byte[]> rich = () => renderer.RenderNativePilotPrimitiveFrame(richFirst, richNext, 0.5f);
        Func<byte[]> compact = () => renderer.RenderNativePilotPrimitiveFrame(compactFirst, compactNext, 0.5f);
        for (int index = 0; index < 3; index++)
        {
            GC.KeepAlive(rich());
            GC.KeepAlive(compact());
        }
        long richBytes = Measure(rich);
        long compactBytes = Measure(compact);
        Assert.True(compactBytes <= richBytes + 1024, $"Compact rendering allocated {compactBytes} bytes; rich rendering allocated {richBytes} bytes. Compatibility geometry must not be materialized per submitted polygon.");
        Assert.Equal(64 * 3, renderer.PilotSubmission.CoveredContinuousCorners);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Interpolated_texture_material_keeps_its_ordered_words_and_reselects_a_changed_device_format(bool sceneMotion)
    {
        NativeBattlePreparedPresentation earlier = TexturedFrame(1, 0, 0x03E0);
        NativeBattlePreparedPresentation later = TexturedFrame(2, 10, 0x001F);
        Capture capture = new();
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = capture };
        NativeBattlePrimitiveCapabilities rgb555 = NativeBattlePrimitiveCapabilities.PrimaryRgba8();
        NativeBattlePrimitiveCapabilities rgb565 = rgb555 with { DirectTextureFormat = NativeBattlePcDirectTextureFormat.Rgb565 };

        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0.25f, capabilities: rgb555);
        var firstImage = capture.LastMaterial.Texture!;
        var firstColor = firstImage[0, 0];
        TriangleVertex firstVertex = capture.Vertices[0];
        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0.75f, capabilities: rgb555);
        Assert.Same(firstImage, capture.LastMaterial.Texture);
        Assert.Equal(firstColor, capture.LastMaterial.Texture![0, 0]);
        Assert.NotEqual(firstVertex.Position, capture.Vertices[0].Position);

        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 0.75f, capabilities: rgb565);
        var changed = capture.LastMaterial.Texture!;
        Assert.NotEqual(firstColor, changed[0, 0]);
        Capture cold = new();
        new BattleRenderer(320, 216) { TriangleRenderer = cold }.RenderNativePilotPrimitiveFrame(earlier, later, 0.75f, capabilities: rgb565);
        Assert.Equal(changed.Pixels, cold.LastMaterial.Texture!.Pixels);
        Assert.Equal(capture.Vertices.ToArray(), cold.Vertices.ToArray());

        renderer.RenderNativePilotPrimitiveFrame(earlier, later, 1, capabilities: rgb555);
        Assert.NotEqual(firstColor, capture.LastMaterial.Texture![0, 0]);

        renderer.ClearNativePilotInterval();
        NativeBattlePreparedPresentation third = TexturedFrame(3, 30, 0x7C00);
        renderer.RenderNativePilotPrimitiveFrame(later, third, 0.75f, capabilities: rgb555);
        new BattleRenderer(320, 216) { TriangleRenderer = cold }.RenderNativePilotPrimitiveFrame(later, third, 0.75f, capabilities: rgb555);
        Assert.NotEqual(firstColor, capture.LastMaterial.Texture![0, 0]);
        Assert.Equal(cold.LastMaterial.Texture!.Pixels, capture.LastMaterial.Texture.Pixels);
        Assert.Equal(cold.Vertices.ToArray(), capture.Vertices.ToArray());

        NativeBattlePreparedPresentation TexturedFrame(long callback, float x, ushort word)
        {
            NativeBattlePreparedPresentation frame = Frame(callback, x, true, true, false, false);
            NativeBattleLogicalResolvedCommand resolved = frame.Primitives.LastCommands[0];
            NativeBattleLogicalCommand command = resolved.Command.ToCommand() with { Opcode = 0x24, Words = [0x24808080, Point((int)(160 + x), 108), 0, Point((int)(170 + x), 108), 0x01000007, Point((int)(160 + x), 118), 7u << 8] };
            NativeBattlePrimitiveDrawMode mode = new(0x100) { TextureWindowBits = 0, TextureSelection = new(64, 0, 0, 0, 8, 8, 0.125f, 0.125f, false, false), TexturePixelSnapshot = 0 };
            byte[] data = new byte[8 * 8 * 2];
            for (int offset = 0; offset < data.Length; offset += 2)
            {
                data[offset] = (byte)word;
                data[offset + 1] = (byte)(word >> 8);
            }
            NativeBattlePreparedPrimitiveFrame primitives = frame.Primitives with { LastCommands = [new(command, mode, 1)], LastTextureSnapshots = [new(0, 0, 8, 8, data.ToImmutableArray())] };
            return frame with { SceneMotion = sceneMotion, PilotEffect = sceneMotion ? null : frame.PilotEffect, PilotGeneration = sceneMotion ? 0 : frame.PilotGeneration, Primitives = primitives, Textures = NativeBattleEffectTextureState.FromColdProcess() };
        }
    }

    private static long Measure(Func<byte[]> render)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] pixels = render();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        GC.KeepAlive(pixels);
        return bytes;
    }

    [Fact]
    public void Adjacent_ordinary_pose_intervals_reselect_material_after_actor_palette_publication_changes()
    {
        const string actor = "actor";
        NativeBattleEffectTextureState actorTextures = NativeBattleEffectTextureState.FromColdProcess()
            .Upload45BD30(64, 0, 2, 8, Enumerable.Repeat((byte)0x11, 32).ToArray()).Upload45BD30(1, 1, 1, 1, [0xE0, 0x03]);
        NativeBattlePcTextureWindowPixels snapshot = NativeBattlePcTextureWindowPixels.Capture(1, new(0, 0, 8, 8), actorTextures);
        NativeBattlePresentationTextureBank bank = new(actorTextures, NativeBattlePcTextureWindowCache.Reset4647A0(null));
        NativeBattleEffectTextureState before = NativeBattleEffectTextureState.FromColdProcess().WithPresentationTexture(actor, bank);
        NativeBattleEffectTextureState after = before.WithPresentationTexture(actor, bank with { Textures = actorTextures.Upload45BD30(1, 1, 1, 1, [0x1F, 0]) });
        NativeBattleRawMesh mesh = new([new(new(0, 0, 100), 0), new(new(10, 0, 100), 0), new(new(0, 10, 100), 0)], [new(false, [0, 0, 1, 0, 2, 0])]);
        NativeBattlePreparedPresentation first = ActorFrame(1, 0, before);
        NativeBattlePreparedPresentation second = ActorFrame(2, 10, before);
        NativeBattlePreparedPresentation third = ActorFrame(3, 20, after);
        NativeBattlePreparedPresentation fourth = ActorFrame(4, 30, after);
        Capture capture = new();
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = capture };

        renderer.RenderNativePilotPrimitiveFrame(first, second, 0.5f);
        var original = capture.LastMaterial.Texture!;
        renderer.RenderNativePilotPrimitiveFrame(second, third, 0.5f);
        Assert.Same(original, capture.LastMaterial.Texture);
        renderer.RenderNativePilotPrimitiveFrame(third, fourth, 0);
        var changed = capture.LastMaterial.Texture!;
        Assert.NotEqual(original[0, 0], changed[0, 0]);

        Capture cold = new();
        new BattleRenderer(320, 216) { TriangleRenderer = cold }.RenderNativePilotPrimitiveFrame(third, fourth, 0.75f);
        renderer.RenderNativePilotPrimitiveFrame(third, fourth, 0.75f);
        Assert.Equal(cold.LastMaterial.Texture!.Pixels, capture.LastMaterial.Texture!.Pixels);
        Assert.Equal(cold.Vertices.ToArray(), capture.Vertices.ToArray());

        NativeBattlePreparedPresentation ActorFrame(long callback, short x, NativeBattleEffectTextureState textures)
        {
            NativeBattlePreparedPresentation frame = Frame(callback, x, false, false, false, false);
            NativeBattlePilotVisualIdentity identity = new(0, 0x502D40, 11, 3, 0);
            NativeBattleActionMatrix matrix = NativeBattleCuragaMatrices.Identity8DD770() with { X = x };
            NativeBattlePilotModelPose pose = NativeBattlePilotModelPose.Capture([mesh], [matrix], frame.PilotProjection!, identity, 1, false, true);
            NativeBattleLogicalCommand command = frame.Primitives.LastCommands[0].Command.ToCommand() with
            {
                Opcode = 0x24,
                Words = [0x24808080, Point(160 + x, 108), 0x00400000, Point(170 + x, 108), 0x00010007, Point(160 + x, 118), 7u << 8],
                Pilot = pose.RetainPolygon(0, 0),
                PresentationActorId = actor,
                ModelTextureOwner = new(actor)
            };
            NativeBattlePrimitiveDrawMode mode = new(1) { TextureWindowBits = 0, TextureSelection = new(1, 0, 0, 0, 8, 8, 0.125f, 0.125f, false, false), TexturePixelSnapshot = 0 };
            return frame with { SceneMotion = true, PilotEffect = null, PilotGeneration = 0, Textures = textures, Primitives = frame.Primitives with { LastCommands = [new(command, mode, 1)], LastTextureSnapshots = [snapshot] } };
        }
    }

    [Fact]
    public void Pilot_rows_keep_command_order_and_visibility_across_intervals_with_offscreen_rows()
    {
        NativeBattlePreparedPresentation first = OrderedFrame(1, 0, hidden: "first", reverse: false);
        NativeBattlePreparedPresentation second = OrderedFrame(2, 10, hidden: null, reverse: true);
        NativeBattlePreparedPresentation third = OrderedFrame(3, 30, hidden: null, reverse: false);
        Capture capture = new();
        BattleRenderer renderer = new(320, 216) { TriangleRenderer = capture };

        renderer.RenderNativePilotPrimitiveFrame(first, second, 0.25f);
        Assert.Equal(3, capture.Vertices.Count);
        TriangleVertex initial = capture.Vertices[0];
        Assert.Equal(1, initial.Color.Y);
        renderer.RenderNativePilotPrimitiveFrame(first, second, 0.75f);
        Assert.Equal(3, capture.Vertices.Count);
        Assert.True(capture.Vertices[0].Position.X > initial.Position.X);

        renderer.RenderNativePilotPrimitiveFrame(second, third, 0.5f);
        Assert.Equal(6, capture.Vertices.Count);
        Assert.Equal(1, capture.Vertices[0].Color.Y);
        Assert.Equal(1, capture.Vertices[3].Color.X);
        Capture independent = new();
        new BattleRenderer(320, 216) { TriangleRenderer = independent }.RenderNativePilotPrimitiveFrame(second, third, 0.5f);
        Assert.Equal(independent.Vertices.ToArray(), capture.Vertices.ToArray());
        renderer.RenderNativePilotPrimitiveFrame(second, third, 0.75f);
        new BattleRenderer(320, 216) { TriangleRenderer = independent }.RenderNativePilotPrimitiveFrame(second, third, 0.75f);
        Assert.Equal(independent.Vertices.ToArray(), capture.Vertices.ToArray());

        static NativeBattlePreparedPresentation OrderedFrame(long callback, float x, string? hidden, bool reverse)
        {
            NativeBattlePreparedPresentation frame = Frame(callback, x, false, true, false, false);
            NativeBattleLogicalResolvedCommand source = frame.Primitives.LastCommands[0];
            NativeBattleLogicalCommand offscreen = source.Command.ToCommand() with { Pilot = default };
            NativeBattleLogicalResolvedCommand prepass = new(offscreen, source.DrawMode, 0);
            NativeBattleLogicalResolvedCommand first = Polygon("first", 0, 0x200000FF);
            NativeBattleLogicalResolvedCommand second = Polygon("second", 1, 0x2000FF00);
            NativeBattleLogicalResolvedCommand[] raster = reverse ? [second, prepass, first] : [first, prepass, second];
            NativeBattleResolvedCommandList commands = NativeBattleResolvedCommandList.From(Enumerable.Repeat(prepass, 16384).Concat(raster));
            return frame with
            {
                Primitives = frame.Primitives with
                {
                    LastCommands = commands,
                    ActorOpacities = hidden is null ? ImmutableDictionary<string, float>.Empty : ImmutableDictionary<string, float>.Empty.Add(hidden, 0)
                }
            };

            NativeBattleLogicalResolvedCommand Polygon(string actor, int index, uint color)
            {
                Vector3 a = new(160 + x + index * 10, 108, 100);
                NativeBattlePilotVisualGeometry pilot = new(new(2, 0x502D40, 11, 3, index), a, a + new Vector3(10, 0, 0), a + new Vector3(0, 10, 0), default, 3, true) { ScreenSpace = true };
                NativeBattleLogicalCommand command = source.Command.ToCommand() with
                {
                    PresentationActorId = actor,
                    Pilot = pilot,
                    Words = [color, Point((int)a.X, (int)a.Y), Point((int)a.X + 10, (int)a.Y), Point((int)a.X, (int)a.Y + 10)]
                };
                return new(command, source.DrawMode, 1);
            }
        }
    }

    private static NativeBattlePreparedPresentation Frame(long callback, float x, bool compact, bool screenSpace, bool discrete, bool replacement)
    {
        NativeBattlePilotVisualIdentity identity = new(2, 0x502D40, 11, 3, 0) { ResourceGeneration = replacement ? 8 : 7 };
        Vector3 a = screenSpace ? new(160 + x, 108, 100) : new(x, 0, 100);
        Vector3 b = a + new Vector3(10, 0, 0);
        Vector3 c = a + new Vector3(0, 10, 0);
        NativeBattlePilotGeometryReference pilot;
        if (compact)
        {
            NativeBattleModelPrimitiveBatch.Builder builder = new();
            int emission = builder.BeginEmission(new(null, null, null, identity, !discrete, screenSpace));
            pilot = builder.AddPilot(new(a, b, c, default, identity.Primitive, emission, 3));
            builder.Freeze();
        }
        else
        {
            pilot = new NativeBattlePilotVisualGeometry(identity, a, b, c, default, 3, !discrete) { ScreenSpace = screenSpace };
        }
        NativeBattleLogicalCommand command = new(new("pilot", 0, 0), 1, 0x20, [0x200000FF, Point((int)(160 + x), 108), Point((int)(170 + x), 108), Point((int)(160 + x), 118)], 0, [100, 100, 100, 0], null)
        {
            OrderingBucket = 50,
            Pilot = pilot
        };
        NativeBattlePreparedPrimitiveFrame primitives = new(NativeBattleResolvedCommandList.From(Enumerable.Repeat(new NativeBattleLogicalResolvedCommand(command, new(0), 1), 64)), [])
        {
            LastDescriptorPerspective = true,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
        };
        return new(callback, callback, callback, false, primitives, null, null, null, new(new(0, 0, 0), new(0, 0, 100), 100, 0), [], null, null, [], null)
        {
            PilotEffect = 2,
            PilotGeneration = 1,
            PilotCamera = new(new(0, 0, 0), new(0, 0, 100), 100, 0),
            PilotProjection = new(NativeBattleCuragaMatrices.Identity8DD770(), 100, 160, 108)
        };
    }

    private static uint Point(int x, int y)
    {
        return unchecked((ushort)(x * 8) | ((uint)(ushort)(y * 8) << 16));
    }

    private sealed class Capture : ITriangleRenderer
    {
        internal List<TriangleVertex> Vertices { get; } = new(256);
        internal TriangleMaterial LastMaterial { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Vertices.Clear();
            LastMaterial = default;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            LastMaterial = material;
            Vertices.Add(a);
            Vertices.Add(b);
            Vertices.Add(c);
        }

        public void End()
        {
        }
    }
}
