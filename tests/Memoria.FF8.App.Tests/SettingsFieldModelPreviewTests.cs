using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class SettingsFieldModelPreviewTests
{
    [Theory]
    [InlineData(270, 172)]
    [InlineData(3440, 1390)]
    public void InstalledSquallStaysTexturedAndFramedWhenTogglingTheNativeShadow(int width, int height)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        FieldModel source = assets.LoadFieldModelSource(assets.GetFieldModelSource("bghall_1", 0));
        Assert.Single(source.Animations[0].Frames);
        SettingsFieldModelPreview? preview = SettingsFieldModelPreview.TryCreate(assets);
        Assert.NotNull(preview);
        PreviewTriangles disabled = new();
        PreviewTriangles enabled = new();
        preview.Render(disabled, width, height, 0.25f, shadows: false);
        preview.Render(enabled, width, height, 0.25f, shadows: true);

        Assert.Equal(new Vector4(212, 214, 216, 255) / 255, disabled.ClearColor);
        Assert.Equal(disabled.ClearColor, enabled.ClearColor);
        Assert.Equal(disabled.Triangles, enabled.Triangles.Where(triangle => triangle.Material.Blend != TriangleBlend.Subtract));
        List<PreviewTriangle> body = disabled.Triangles;
        Assert.NotEmpty(body);
        Assert.All(body, triangle => Assert.NotNull(triangle.Material.Texture));
        Assert.Contains(body, triangle => triangle.Material.Texture!.Pixels.Any(color => color.R != color.B && color.A > 0));
        float top = body.Min(triangle => triangle.MinimumY);
        float bottom = body.Max(triangle => triangle.MaximumY);
        Assert.InRange(top, 0, height / 2f);
        Assert.InRange(bottom, height / 2f, height);
        Assert.True(bottom - top > height * 0.45f);

        PreviewTriangle[] shadow = enabled.Triangles.Where(triangle => triangle.Material.Blend == TriangleBlend.Subtract).ToArray();
        Assert.Equal(8, shadow.Length);
        Assert.All(shadow, triangle =>
        {
            Assert.Equal(96 / 255f, triangle.A.Color.X);
            Assert.Equal(0, triangle.B.Color.X);
            Assert.Equal(0, triangle.C.Color.X);
            Assert.False(triangle.Material.DepthWrite);
        });
        Assert.InRange(shadow[0].A.Position.Y, bottom - height * 0.14f, bottom + height * 0.14f);

        PreviewTriangles later = new();
        preview.Render(later, width, height, 0.67f, shadows: false);
        Assert.Equal(disabled.Triangles, later.Triangles);
    }

    private sealed class PreviewTriangles : ITriangleRenderer
    {
        public Vector4 ClearColor { get; private set; }
        public List<PreviewTriangle> Triangles { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            ClearColor = clearColor;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles.Add(new PreviewTriangle(a, b, c, material));
        }

        public void End()
        {
        }
    }

    private readonly record struct PreviewTriangle(TriangleVertex A, TriangleVertex B, TriangleVertex C, TriangleMaterial Material)
    {
        public float MinimumY => Math.Min(A.Position.Y, Math.Min(B.Position.Y, C.Position.Y));
        public float MaximumY => Math.Max(A.Position.Y, Math.Max(B.Position.Y, C.Position.Y));
    }
}
