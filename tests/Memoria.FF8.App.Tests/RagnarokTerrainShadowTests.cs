using System.Collections;
using System.Numerics;
using System.Reflection;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class RagnarokTerrainShadowTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_WORLD_SHADOW_SAVE", false)]
    [InlineData("MEMORIA_FF8_VISIBLE_WORLD_SHADOW_SAVE", true)]
    public void Installed_flight_frame_preserves_receiver_order_from_cold_and_warm_indices(string fixtureVariable, bool visible)
    {
        const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        string? source = Environment.GetEnvironmentVariable(fixtureVariable);
        Assert.SkipUnless(File.Exists(source), "A standalone Ragnarok flight save is required for this comparison.");
        string installation = TestResources.GameDirectory;
        GameState saved = string.Equals(Path.GetExtension(source), ".json", StringComparison.OrdinalIgnoreCase) ? GameSession.Load(source!) : PlayerStateLoader.Load(source!, installation);
        GameSession session = new(saved);
        using GameWorld world = new(session, installation);
        world.EnsureField();
        WorldMapScene scene = Assert.IsType<WorldMapScene>(world.WorldScene);
        for (int callback = 0; scene.IsPresentationDeferred && callback < 4; callback++)
        {
            Assert.Equal(1, scene.Apply(new(PlayerActionKind.Wait, Frames: 1)).FramesAdvanced);
        }
        Assert.False(scene.IsPresentationDeferred);
        WorldState state = scene.State;
        Assert.NotNull(state.NativeRagnarokRuntime);
        Type sceneType = typeof(WorldMapScene);
        WorldAssets assets = (WorldAssets)sceneType.GetField("assets", privateInstance)!.GetValue(scene)!;
        WorldRenderFrame frame = (WorldRenderFrame)sceneType.GetMethod("PrepareRenderFrame", privateInstance)!.Invoke(scene, [state])!;
        NativeWorldShadowDraw shadow = Assert.Single(frame.Shadows!, draw => draw.ShapeId == 1);
        WorldShadowGeometry footprint = WorldShadowPresentation.Create(shadow, assets.ReadNativeContactShape(shadow.ShapeId));
        PixelImage texture = assets.ReadNativeSectionTexture(38, footprint.TextureMember);
        Type type = typeof(WorldTerrainRenderer);
        Type receiverType = type.GetNestedType("TerrainShadowReceiver", BindingFlags.NonPublic)!;
        Type receiverList = typeof(List<>).MakeGenericType(receiverType);
        MethodInfo drawTerrain = type.GetMethod("DrawTerrainShadow", privateInstance)!;
        IList exhaustive = (IList)Activator.CreateInstance(receiverList)!;
        int center = WorldAssets.SegmentAt(frame.Position.X, frame.Position.Z);
        int radius = Math.Min(4, (int)MathF.Ceiling(frame.Camera.FarDistance / 512));
        IReadOnlyDictionary<int, int> replacements = WorldTerrainSelection.Replacements(state.ReplacementMask);
        for (int row = -radius; row <= radius; row++)
        {
            for (int column = -radius; column <= radius; column++)
            {
                int rawColumn = center % 32 + column;
                int rawRow = center / 32 + row;
                int mapId = ((rawRow % 24 + 24) % 24) * 32 + (rawColumn % 32 + 32) % 32;
                Vector3 offset = new(MathF.Floor(rawColumn / 32f) * 16384, 0, MathF.Floor(rawRow / 24f) * 12288);
                WorldSegment segment = assets.GetSegment(mapId, replacements);
                // Use the exhaustive path for the same source triangles and wrap placement.
                exhaustive.Add(Activator.CreateInstance(receiverType, segment with { Triangles = segment.Triangles.ToArray() }, offset, null)!);
            }
        }

        WorldTerrainRenderer renderer = new(assets, 320, 224);
        CaptureRenderer capture = new(texture);
        renderer.TriangleRenderer = capture;
        renderer.Render(frame with { Shadows = [] }, replacements);
        drawTerrain.Invoke(renderer, [footprint, texture, exhaustive]);
        (TriangleVertex, TriangleVertex, TriangleVertex, TriangleMaterial)[] reference = capture.Packets.ToArray();
        Assert.Equal(visible, reference.Length > 0);
        capture.Packets.Clear();
        renderer.Render(frame with { Shadows = [shadow] }, replacements);
        Assert.Equal(reference, capture.Packets);
        capture.Packets.Clear();
        renderer.Render(frame with { Shadows = [shadow] }, replacements);
        Assert.Equal(reference, capture.Packets);

        WorldTerrainRenderer software = new(assets, 320, 224);
        byte[] first = software.Render(frame with { Shadows = [shadow] }, replacements).ToArray();
        FieldInfo indices = type.GetField("terrainShadowIndices", privateInstance)!;
        int trees = ((IEnumerable)indices.GetValue(software)!).Cast<object>().Count();
        Assert.InRange(trees, 1, 4);
        Assert.Equal(first, software.Render(frame with { Shadows = [shadow] }, replacements));
        Assert.Equal(trees, ((IEnumerable)indices.GetValue(software)!).Cast<object>().Count());
        TestContext.Current.TestOutputHelper!.WriteLine($"Software built {trees} receiver trees and reused them on the next draw.");
    }

    private sealed class CaptureRenderer(PixelImage texture) : ITriangleRenderer, IWorldTerrainRenderer
    {
        public List<(TriangleVertex, TriangleVertex, TriangleVertex, TriangleMaterial)> Packets { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (ReferenceEquals(texture, material.Texture) && material.Blend == TriangleBlend.Subtract)
            {
                Packets.Add((a, b, c, material));
            }
        }

        public void DrawTerrain(WorldTerrainMesh mesh, in WorldTerrainView view, in TriangleMaterial material, int startVertex = 0, int vertexCount = -1)
        {
        }

        public void End()
        {
        }
    }
}
