using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class SettingsBattleModelPreviewTests
{
    [Fact]
    public void InstalledSquallSubmitsOpaqueTexturedGeometryAtEachRequestedSize()
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        BattleLoadoutModelPreview preview = assets.WithPlayerModelResources(() => BattleLoadoutModelPreview.Prepare(assets, 0, 0, 0));
        int frame = preview.IdleFrame(0.25f);
        PreviewTriangles small = new();
        PreviewTriangles full = new();
        PreviewTriangles ultrawide = new();
        PreviewTriangles close = new();
        preview.Render(small, 320, 180, frame, closeUp: false);
        preview.Render(full, 1280, 720, frame, closeUp: false);
        preview.Render(ultrawide, 5120, 1440, frame, closeUp: false);
        preview.Render(close, 1280, 720, frame, closeUp: true);

        Assert.Equal((320, 180), small.Dimensions);
        Assert.Equal((1280, 720), full.Dimensions);
        Assert.Equal((5120, 1440), ultrawide.Dimensions);
        var background = SettingsModelAppearance.Background;
        Assert.Equal(new Vector4(background.R / 255f, background.G / 255f, background.B / 255f, 1), full.ClearColor);
        Assert.InRange(full.Points.Min(point => point.Y), 0.01f, 0.28f);
        Assert.InRange(full.Points.Max(point => point.Y), 0.72f, 0.99f);
        Assert.Equal(small.Points.Min(point => point.Y), full.Points.Min(point => point.Y), 4);
        Assert.Equal(small.Points.Max(point => point.Y), full.Points.Max(point => point.Y), 4);
        Assert.All(full.Materials, material =>
        {
            Assert.NotNull(material.Texture);
            Assert.True(material.ActorOpacityReplacesAlpha);
            Assert.Equal(1, material.ActorOpacity);
            Assert.True(material.DepthWrite);
        });
        Assert.Contains(full.Materials, material => material.Texture!.Pixels.Any(color => color.A is > 0 and < 255));
        float fullSpan = full.Points.Max(point => point.X) - full.Points.Min(point => point.X);
        float closeSpan = close.Points.Max(point => point.X) - close.Points.Min(point => point.X);
        Assert.True(closeSpan > fullSpan * 1.25f);
    }

    private sealed class PreviewTriangles : ITriangleRenderer
    {
        public (int Width, int Height) Dimensions { get; private set; }
        public Vector4 ClearColor { get; private set; }
        public List<Vector2> Points { get; } = [];
        public List<TriangleMaterial> Materials { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Dimensions = (width, height);
            ClearColor = clearColor;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Vector2 size = new(Dimensions.Width, Dimensions.Height);
            Points.Add(a.Position / size);
            Points.Add(b.Position / size);
            Points.Add(c.Position / size);
            Materials.Add(material);
        }

        public void End()
        {
        }
    }
}
