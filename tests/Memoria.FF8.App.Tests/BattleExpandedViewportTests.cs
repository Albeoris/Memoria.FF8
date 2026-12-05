using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class BattleExpandedViewportTests
{
    [Fact]
    public void External_triangle_target_uses_no_software_buffers_until_software_rendering_resumes()
    {
        const int width = 640;
        const int height = 480;
        NativeBattlePrimitiveFrame frame = Frame(80, 54, true, 1);
        CaptureBackend earlier = new();
        byte[] earlierOutput = new BattleRenderer(width, height) { TriangleRenderer = earlier }.RenderNativePrimitiveFrame(frame, null);
        Assert.Equal(width * height * 4, earlierOutput.Length);
        CaptureBackend target = new();
        long start = GC.GetAllocatedBytesForCurrentThread();
        BattleRenderer renderer = new(width, height) { TriangleRenderer = target, ExternalTargetOwnsOutput = true };
        byte[] external = renderer.RenderNativePrimitiveFrame(frame, null);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.True(allocated < 512 * 1024, $"External target allocated {allocated} bytes.");
        Assert.Empty(external);
        Assert.NotEmpty(target.Triangles);
        Assert.Equal(earlier.Triangles, target.Triangles);

        renderer.TriangleRenderer = null;
        byte[] expected = new BattleRenderer(width, height).RenderNativePrimitiveFrame(frame, null);
        byte[] software = renderer.RenderNativePrimitiveFrame(frame, null);
        Assert.Equal(width * height * 4, software.Length);
        Assert.Equal(expected, software);
        Assert.Same(software, renderer.RenderNativePrimitiveFrame(frame, null));
    }

    [Theory]
    [InlineData(480, 240)]
    [InlineData(840, 240)]
    [InlineData(320, 400)]
    public void Installed_stage_zero_keeps_the_same_native_triangles_in_the_fitted_projection(int width, int height)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        session.SetCharacterVitals(game.ReadNewGameCharacterVitals().AcquireGuardianForce(0).RebuildParty().Rest());
        using GameWorld world = new(session, directory, sharedAssets: game);
        BattleSession battle = world.StartDiagnosticBattle(new(48, 0, 0x80, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1 });
        for (int callback = 0; callback < 1024 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        NativeBattlePreparedPresentation prepared = Assert.IsType<NativeBattlePreparedPresentation>(battle.PreparedPresentation);
        Assert.Equal(0, prepared.StageResourceId);
        Assert.NotEmpty(prepared.Primitives.LastCommands);
        BattleScenePresentation scene = new(world.BattleResources, battle.Capture().Definition);
        CaptureBackend native = new();
        scene.Render(battle, 320, 240, native);
        CaptureBackend actual = new();
        scene.Render(battle, width, height, actual);

        Assert.Same(prepared, scene.PresentedNativeFrame);
        Assert.NotEmpty(native.Triangles);
        PixelBounds bounds = ViewportLayout.Fit(320, 240, width, height);
        Vector2 offset = new(bounds.X, bounds.Y);
        Assert.Equal(native.Triangles.Select(triangle => (Shift(triangle.A), Shift(triangle.B), Shift(triangle.C))), actual.Triangles);

        TriangleVertex Shift(TriangleVertex vertex) => vertex with { Position = vertex.Position + offset };
    }

    [Theory]
    [InlineData(480, 240, 80, 0)]
    [InlineData(840, 240, 260, 0)]
    [InlineData(320, 400, 0, 80)]
    public void Native_coordinates_keep_their_scale_and_center_in_the_fitted_projection(int width, int height, int left, int top)
    {
        PixelBounds bounds = ViewportLayout.Fit(320, 240, width, height);
        Assert.Equal(new PixelBounds(left, top, 320, 240), bounds);
        foreach (bool normalViewport in new[] { false, true })
        {
            foreach (ushort flags in new ushort[] { 0, 1 })
            {
                CaptureBackend backend = new();
                BattleRenderer renderer = new(width, height, bounds) { TriangleRenderer = backend };
                renderer.RenderNativePrimitiveFrame(Frame(80, 54, normalViewport, flags), null);
                var triangle = Assert.Single(backend.Triangles);
                Assert.Equal(new Vector2(left + 80, top + 60), triangle.A.Position);
                Assert.Equal(new Vector2(left + 100, top + 60), triangle.B.Position);
                Assert.Equal(new Vector2(left + 80, top + 80), triangle.C.Position);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Expanded_raster_reveals_geometry_outside_the_native_horizontal_and_vertical_edges(bool normalViewport)
    {
        foreach (var sample in new[] { (Width: 480, Height: 240, X: 340, Y: 80), (Width: 320, Height: 400, X: 120, Y: -36) })
        {
            NativeBattlePrimitiveFrame frame = Frame(sample.X, sample.Y, normalViewport, 1);
            byte[] native = new BattleRenderer(320, 240).RenderNativePrimitiveFrame(frame, null);
            Assert.DoesNotContain(Enumerable.Range(0, native.Length / 4), index => native[index * 4] > 0);
            PixelBounds bounds = ViewportLayout.Fit(320, 240, sample.Width, sample.Height);
            BattleRenderer renderer = new(sample.Width, sample.Height, bounds);
            byte[] expanded = renderer.RenderNativePrimitiveFrame(frame, null).ToArray();
            int x = bounds.X + sample.X + 3;
            int y = bounds.Y + sample.Y * 240 / 216 + 3;
            int pixel = y * sample.Width + x;
            Assert.True(expanded[pixel * 4] > 0);
            using GpuTestDevice device = new();
            using GpuTriangleRenderer gpu = new(device.Device);
            renderer.TriangleRenderer = gpu;
            renderer.RenderNativePrimitiveFrame(frame, null);
            Microsoft.Xna.Framework.Color actual = GpuTestDevice.Read(gpu.Target)[pixel];
            Assert.Equal(expanded[pixel * 4], actual.R);
            Assert.Equal(expanded[pixel * 4 + 1], actual.G);
            Assert.Equal(expanded[pixel * 4 + 2], actual.B);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_projected_coordinates_keep_wrapped_offscreen_geometry_outside_the_cpu_and_gpu_raster(bool normalViewport)
    {
        ImmutableArray<BattleSceneScreenPoint> points = [new(8272 * 8, 54 * 8), new(8292 * 8, 54 * 8), new(8272 * 8, 72 * 8)];
        NativeBattlePrimitiveFrame frame = ExpandedFrame(points, normalViewport);
        NativeBattlePrimitiveFrame wrapped = frame with { LastCommands = [frame.LastCommands[0] with { Command = frame.LastCommands[0].Command.ToCommand() with { ProjectedCoordinates = null } }] };
        byte[] wrappedPixels = new BattleRenderer(320, 240).RenderNativePrimitiveFrame(wrapped, null);
        Assert.Contains(Enumerable.Range(0, 320 * 240), index => wrappedPixels[index * 4] > 0);
        byte[] cpu = new BattleRenderer(320, 240).RenderNativePrimitiveFrame(frame, null);
        Assert.DoesNotContain(Enumerable.Range(0, cpu.Length / 4), index => cpu[index * 4] != 0 || cpu[index * 4 + 1] != 0 || cpu[index * 4 + 2] != 0);
        CaptureBackend capture = new();
        new BattleRenderer(320, 240) { TriangleRenderer = capture }.RenderNativePrimitiveFrame(frame, null);
        var triangle = Assert.Single(capture.Triangles);
        Assert.Equal(new Vector2(8272, 60), triangle.A.Position);
        Assert.Equal(new Vector2(8292, 60), triangle.B.Position);
        Assert.Equal(new Vector2(8272, 80), triangle.C.Position);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        new BattleRenderer(320, 240) { TriangleRenderer = gpu }.RenderNativePrimitiveFrame(frame, null);
        Assert.DoesNotContain(GpuTestDevice.Read(gpu.Target), pixel => pixel.R != 0 || pixel.G != 0 || pixel.B != 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Full_projected_coordinates_preserve_visible_parts_of_a_triangle_crossing_the_word_boundary(bool normalViewport)
    {
        ImmutableArray<BattleSceneScreenPoint> points = [new(-8100 * 8, 54 * 8), new(100 * 8, 54 * 8), new(100 * 8, 90 * 8)];
        NativeBattlePrimitiveFrame frame = ExpandedFrame(points, normalViewport);
        NativeBattleLogicalCommand original = frame.LastCommands[0].Command.ToCommand();
        NativeBattleLogicalCommand restored = JsonSerializer.Deserialize<NativeBattleLogicalCommand>(JsonSerializer.Serialize(original))!;
        Assert.Equal(points, restored.ProjectedCoordinates!.Value);
        Assert.Equal(original.Words, restored.Words);
        frame = frame with { LastCommands = [frame.LastCommands[0] with { Command = restored }] };
        byte[] cpu = new BattleRenderer(320, 240).RenderNativePrimitiveFrame(frame, null);
        int visible = 80 * 320 + 40;
        int outside = 80 * 320 + 140;
        Assert.True(cpu[visible * 4] > 0);
        Assert.Equal(0, cpu[outside * 4]);
        CaptureBackend capture = new();
        new BattleRenderer(320, 240) { TriangleRenderer = capture }.RenderNativePrimitiveFrame(frame, null);
        var triangle = Assert.Single(capture.Triangles);
        Assert.Equal(new Vector2(-8100, 60), triangle.A.Position);
        Assert.Equal(new Vector2(100, 60), triangle.B.Position);
        Assert.Equal(new Vector2(100, 100), triangle.C.Position);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        new BattleRenderer(320, 240) { TriangleRenderer = gpu }.RenderNativePrimitiveFrame(frame, null);
        Microsoft.Xna.Framework.Color[] actual = GpuTestDevice.Read(gpu.Target);
        Assert.Equal(cpu[visible * 4], actual[visible].R);
        Assert.Equal(cpu[visible * 4 + 1], actual[visible].G);
        Assert.Equal(cpu[visible * 4 + 2], actual[visible].B);
        Assert.Equal(0, actual[outside].R);
    }

    private static NativeBattlePrimitiveFrame ExpandedFrame(ImmutableArray<BattleSceneScreenPoint> points, bool normalViewport)
    {
        NativeBattlePrimitiveFrame frame = Frame(0, 0, normalViewport, 0);
        uint Pack(BattleSceneScreenPoint point) => unchecked((ushort)point.X) | unchecked((uint)point.Y << 16);
        NativeBattleLogicalCommand command = frame.LastCommands[0].Command.ToCommand() with
        {
            Words = [0x200000A0, Pack(points[0]), Pack(points[1]), Pack(points[2])],
            ProjectedCoordinates = points
        };
        return frame with { LastCommands = [frame.LastCommands[0] with { Command = command }] };
    }

    [Fact]
    public void Four_by_three_projection_preserves_raw_native_pixels()
    {
        NativeBattlePrimitiveFrame frame = Frame(80, 54, true, 1);
        Assert.Equal(new BattleRenderer(640, 480).RenderNativePrimitiveFrame(frame, null), new BattleRenderer(640, 480, ViewportLayout.Fit(320, 240, 640, 480)).RenderNativePrimitiveFrame(frame, null));
    }

    [Theory]
    [InlineData(480, 240)]
    [InlineData(840, 240)]
    [InlineData(320, 400)]
    public void Classic_projection_preserves_model_scale_when_the_target_expands(int width, int height)
    {
        BattleCamera camera = new(Vector3.Zero, -Vector3.UnitZ, 1, 0.45f);
        BattleStage stage = new(0, [], []);
        BattleRenderer native = new(320, 240);
        BattleRenderer expanded = new(width, height, ViewportLayout.Fit(320, 240, width, height));
        native.Render(stage, [], camera);
        expanded.Render(stage, [], camera);
        Assert.True(native.TryProject(new(1, 1, -10), out Vector2 original));
        Assert.True(expanded.TryProject(new(1, 1, -10), out Vector2 actual));
        Assert.InRange(Vector2.Distance(original + new Vector2(expanded.ProjectionBounds.X, expanded.ProjectionBounds.Y), actual), 0, 0.0001f);
        Assert.True(native.TryProject(new(-1, -1, -10), out Vector2 originalOpposite));
        Assert.True(expanded.TryProject(new(-1, -1, -10), out Vector2 actualOpposite));
        Assert.InRange(Vector2.Distance(original - originalOpposite, actual - actualOpposite), 0, 0.0001f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Explicit_screen_quads_cover_the_expanded_raster_and_unmarked_rectangles_keep_their_coordinates(bool normalViewport)
    {
        foreach (var sample in new[] { (Flags: (ushort)1, Depth: 0, Width: 320, FullScreen: true), (Flags: (ushort)0, Depth: 0, Width: 320, FullScreen: true), (Flags: (ushort)1, Depth: 0, Width: 320, FullScreen: false), (Flags: (ushort)0, Depth: 0, Width: 320, FullScreen: false), (Flags: (ushort)1, Depth: 100, Width: 320, FullScreen: false), (Flags: (ushort)1, Depth: 0, Width: 160, FullScreen: false) })
        {
            NativeBattleLogicalCommand command = new(new("screen-quad", 0, 0), 1, 0x28, [0x28808080, 0, (uint)sample.Width, 216u << 16, (216u << 16) | (uint)sample.Width], sample.Flags, [sample.Depth, sample.Depth, sample.Depth, sample.Depth], null) { OrderingBucket = 1, ScreenCoverage = sample.FullScreen ? NativeBattleScreenCoverage.Full : null };
            NativeBattlePrimitiveDrawMode mode = normalViewport ? new(0) { ViewportInputs = new(640, 480, 0, 0), NormalViewport = new(2, 480f / 216, 0.25f, 60f / 216, 0, -0.5f, -0.5f) } : new(0);
            NativeBattlePrimitiveFrame frame = new(NativeBattleLogicalOrdering.Clear(), [new(command, mode, 1)], [])
            {
                LastDescriptorPerspective = false,
                LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
                LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
            };
            CaptureBackend backend = new();
            BattleRenderer renderer = new(480, 240, ViewportLayout.Fit(320, 240, 480, 240)) { TriangleRenderer = backend };
            renderer.RenderNativePrimitiveFrame(frame, null);
            Assert.Equal(2, backend.Triangles.Count);
            bool fullScreen = sample.FullScreen;
            Assert.Equal(fullScreen ? Vector2.Zero : new Vector2(80, 0), backend.Triangles[0].A.Position);
            Vector2 expected = fullScreen ? new Vector2(480, 240) : new Vector2(80 + sample.Width * (sample.Flags == 0 ? 0.125f : 1), sample.Flags == 0 ? 30 : 240);
            Assert.InRange(Vector2.Distance(expected, backend.Triangles[1].B.Position), 0, 0.0001f);
        }
    }

    private static NativeBattlePrimitiveFrame Frame(int x, int y, bool normalViewport, ushort flags)
    {
        int unit = flags == 0 ? 8 : 1;
        uint Point(int px, int py) => unchecked((ushort)(px * unit)) | (uint)unchecked((ushort)(py * unit)) << 16;
        NativeBattleLogicalCommand command = new(new("triangle", 0, 0), 1, 0x20, [0x200000A0, Point(x, y), Point(x + 20, y), Point(x, y + 18)], flags, [], null) { OrderingBucket = 100 };
        NativeBattlePrimitiveDrawMode mode = new(0);
        if (normalViewport)
        {
            mode = mode with { ViewportInputs = new(320, 216, 0, 0), NormalViewport = new(1, 1, 0.125f, 0.125f, 0, -0.5f, -0.5f) };
        }
        return new(NativeBattleLogicalOrdering.Clear(), [new(command, mode, 1)], [])
        {
            LastDescriptorPerspective = false,
            LastDepthState = NativeBattlePrimitiveDepthState.FromColdProcess(),
            LastColorState = NativeBattlePrimitiveColorState.FromColdProcess()
        };
    }

    private sealed class CaptureBackend : ITriangleRenderer
    {
        public List<(TriangleVertex A, TriangleVertex B, TriangleVertex C)> Triangles { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Triangles.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles.Add((a, b, c));
        }

        public void End()
        {
        }
    }
}
