using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class NativeModelFaceCullingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MappedFf8CoatSidesUseOriginalFaceWindingInFf7(bool reverseCamera)
    {
        PixelImage outer = new(1, 1, [new Rgba32(100, 100, 100, 255)]);
        PixelImage lining = new(1, 1, [new Rgba32(20, 20, 20, 255)]);
        Ff7WorldVertex a = new(new(-100, -100, 0), Vector2.Zero, Vector4.One);
        Ff7WorldVertex b = new(new(100, -100, 0), Vector2.Zero, Vector4.One);
        Ff7WorldVertex c = new(new(-100, 100, 0), Vector2.Zero, Vector4.One);
        // A folded quad can have different projected winding in its second triangle.
        Ff7WorldVertex d = new(new(-50, -50, 20), Vector2.Zero, Vector4.One);
        var front = (a.Position, b.Position, c.Position);
        var back = (a.Position, c.Position, b.Position);
        Appearance appearance = new([
            new(a, b, c, new(outer)) { FrontFace = front },
            new(b, d, c, new(outer)) { FrontFace = front },
            new(a, c, b, new(lining)) { FrontFace = back },
            new(c, d, b, new(lining)) { FrontFace = back }
        ]);
        float side = reverseCamera ? -4096 : 4096;
        PcFieldCamera camera = new(Vector3.UnitX * side, Vector3.UnitY * 4096, Vector3.UnitZ * side, 0, new(0, 0, 1000), 0, 100);
        PcFieldModelDescriptor descriptor = new("coat", 0, "coat.hrc", "512", Enumerable.Repeat(new PcFieldLight(0, Vector3.Zero), 3).ToArray(), 0, ["pose"]);
        Ff7FieldModelResources model = new("coat.hrc", null!, [], new Dictionary<string, PcFieldAnimation>());
        PcFieldTriggers bounds = new("coat", 0, 0, -160, -120, 160, 120, [], [], [], []);
        Ff7FieldResources field = new("coat", null!, null!, new PcFieldModels(0, 512, [descriptor]), [camera], [], bounds, new(0, 0, 1, [[0]]), new(320, 240, [], [], []));
        Ff7FieldRenderer renderer = new(field, new Dictionary<int, Ff7FieldModelResources> { [0] = model }, new(50, 32000), appearance);
        Capture capture = new();
        renderer.Render(capture, 320, 240, new(0, Vector2.Zero, [new(0, 0, 0, 0, 0, 0, 0, 0)], new ushort[256], MovieActive: true));

        Assert.Equal(2, capture.Textures.Count);
        Assert.All(capture.Textures, texture => Assert.Same(reverseCamera ? lining : outer, texture));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CoplanarOppositeFacesShowOnlyTheNativeFrontWindingRegardlessOfSubmissionOrder(bool quad)
    {
        PixelImage front = new(1, 1, [new Rgba32(200, 100, 50, 255)]);
        PixelImage back = new(1, 1, [new Rgba32(20, 40, 80, 255)]);
        ModelVertex[] vertices = [new(new Vector3(0, -32, -32), 0), new(new Vector3(0, 32, -32), 0), new(new Vector3(0, -32, 32), 0), new(new Vector3(0, 32, 32), 0)];
        // At direction192 the root's native Y quarter turn projects these vertices into a front-facing screen primitive.
        ModelFace frontFace = new([0, 2, 1, 3], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], 0, quad);
        ModelFace backFace = new([1, 3, 0, 2], [Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero], 1, quad);
        FieldModel model = new("opposite-coat-surfaces", [new ModelBone(-1, 0)], vertices, [frontFace], [front, back], [new ModelAnimation([new AnimationFrame(Vector3.Zero, [Vector3.Zero])])]);
        FieldAssets field = new(100, "native-winding-component", [], [], [], new FieldCamera(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, new Vector3(0, 0, 256), Vector2.Zero, 256), new FieldWalkmesh([]), [model]);
        ActorVisual actor = new(0, 0, 0, 0, 0, 192, 0, 0, true, PolygonColor: new Vector3(128));
        byte[] Render(params ModelFace[] faces) => new FieldRenderer(field with { Models = [model with { Faces = faces }] }, modelTextureSampling: ModelTextureSampling.Nearest).Render(new Dictionary<int, int>(), [actor], TimeSpan.Zero).ToArray();
        byte[] expected = Render(frontFace);
        Assert.Contains((byte)200, expected);
        Assert.Equal(expected, Render(backFace, frontFace));
        Assert.Equal(expected, Render(frontFace, backFace));
        byte[] rejected = Render(backFace);
        Assert.DoesNotContain((byte)80, rejected);
    }

    private sealed class Appearance(IReadOnlyList<Ff7AppearanceTriangle> faces) : IFf7ActorAppearance
    {
        public bool TryCreate(Ff7ActorVisual actor, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, out IReadOnlyList<Ff7AppearanceTriangle> triangles)
        {
            triangles = faces;
            return true;
        }
    }

    private sealed class Capture : ITriangleRenderer
    {
        public List<PixelImage?> Textures { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Textures.Add(material.Texture);
        }

        public void End()
        {
        }
    }
}
