using System.Numerics;
using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7TargetScanModelTests
{
    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(4096, 0, true)]
    [InlineData(8192, 0, false)]
    [InlineData(4096, 16, false)]
    public void Automatic_scan_framing_applies_only_at_native_default_zoom_without_pan(int scale, ushort pan, bool expected)
    {
        NativeBattleModulePoolTask task = new(1, 0, null, 0x84F860, new byte[128].ToImmutableArray());
        task = task.WriteDword(0x30, (uint)scale).WriteDword(0x34, (uint)scale).WriteDword(0x38, (uint)scale).WriteWord(0x40, pan);

        Assert.Equal(expected, NativeBattleScanViewer.UsesDefaultPreviewTransform(task));
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Default_scan_framing_contains_rotation_about_an_off_center_pivot_and_preserves_user_pan()
    {
        NativeBattleForeignSurface surface = new(new NativeBattleForeignRenderMaterial(new(null), Cull: false), [Vector2.Zero, Vector2.Zero, Vector2.Zero], [Vector4.One, Vector4.One, Vector4.One]);
        Ff7BattleActorGeometry opening = new([], []) { GuestFaces = [(new(0, -2, 0), new(-1, 1, 0), new(2, 1, 0))], GuestSurfaces = [surface] };
        Ff7TargetScanModel model = new(opening);
        Vector3 pivot = new(8, 0, 0);
        Vector3 Turn(Vector3 point) => Vector3.Transform(point - pivot, Matrix4x4.CreateRotationY(MathF.PI / 2)) + pivot;
        var (a, b, c) = opening.GuestFaces[0];
        Ff7BattleActorGeometry rotated = opening with { GuestFaces = [(Turn(a), Turn(b), Turn(c))] };
        model.UpdateGeometry(rotated);
        TriangleCapture unframed = new();
        model.Render(unframed, 0, 0);
        Assert.Contains(unframed.Triangles, triangle => triangle.A.X < 0 || triangle.A.X > TargetScanScreen.ModelWidth);
        model.UpdateGeometry(rotated, keepDefaultViewInside: true);
        TriangleCapture fitted = new();
        model.Render(fitted, 0, 0);
        var (first, second, third) = Assert.Single(fitted.Triangles);
        foreach (Vector2 point in new[] { first, second, third })
        {
            Assert.InRange(point.X, -0.001f, TargetScanScreen.ModelWidth + 0.001f);
            Assert.InRange(point.Y, -0.001f, TargetScanScreen.ModelHeight + 0.001f);
        }
        model.UpdateGeometry(rotated with { GuestFaces = [(Turn(a) + new Vector3(20, 0, 0), Turn(b) + new Vector3(20, 0, 0), Turn(c) + new Vector3(20, 0, 0))] });
        TriangleCapture panned = new();
        model.Render(panned, 0, 0);
        Assert.Contains(panned.Triangles, triangle => triangle.A.X < 0 || triangle.A.X > TargetScanScreen.ModelWidth);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Empty_scan_geometry_does_not_submit_nonfinite_vertices()
    {
        Ff7TargetScanModel model = new(new([], []));
        TriangleCapture renderer = new();

        model.Render(renderer, 0, 0);

        Assert.False(model.IsVisible);
        Assert.Empty(renderer.Triangles);
    }

    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData(false)]
    [InlineData(true)]
    public void Native_preview_maps_logical_uvs_to_the_selected_physical_texture(bool atlas)
    {
        PixelImage image = new(32, 64, new Rgba32[32 * 64]);
        TextureValue texture = new(image, 4, 4, "test");
        if (atlas)
        {
            texture = texture with { NativeBattleSampling = new(TextureNativeBattleAllocation.MonsterAtlas, new(() => image), 8, 16, 16, 16) };
        }
        ResourceTextureList textures = ResourceTextureList.FromResolvedTextures([texture]);

        NativeBattleSamplerTexture sampling = CrossoverFf8BattleActorRenderer.ReadModelTextureSampling(textures, 0);

        Assert.Same(image, sampling.Image);
        Assert.Equal(atlas ? 0.25f : 0, sampling.OffsetU);
        Assert.Equal(atlas ? 0.25f : 0, sampling.OffsetV);
        Assert.Equal(atlas ? 0.75f : 1, 4 * sampling.ScaleU + sampling.OffsetU);
        Assert.Equal(atlas ? 0.5f : 1, 4 * sampling.ScaleV + sampling.OffsetV);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Native_preview_keeps_the_whole_model_inside_the_panel_during_rotation()
    {
        NativeBattleForeignSurface surface = new(new NativeBattleForeignRenderMaterial(new(null), Cull: false), [Vector2.Zero, Vector2.Zero, Vector2.Zero], [Vector4.One, Vector4.One, Vector4.One]);
        Ff7BattleActorGeometry geometry = new([], []) { GuestFaces = [(new(-1, -1, 100), new(1, -1, -100), new(0, 1, 100))], GuestSurfaces = [surface] };
        Ff7TargetScanModel model = new(geometry);
        foreach (float yaw in new[] { 0, MathF.PI / 2, MathF.PI, 3 * MathF.PI / 2 })
        {
            TriangleCapture renderer = new();
            model.Render(renderer, yaw, 0);
            var (a, b, c) = Assert.Single(renderer.Triangles);
            foreach (Vector2 point in new[] { a, b, c })
            {
                Assert.InRange(point.X, 0, TargetScanScreen.ModelWidth);
                Assert.InRange(point.Y, 0, TargetScanScreen.ModelHeight);
            }
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Native_preview_view_preserves_the_published_camera_direction()
    {
        BattleStageCamera native = new(new(1200, -300, 2400), new(100, -100, 50), 512);
        BattleCamera camera = BattleCamera.FromNative(native, 128);
        Vector3 eye = Vector3.Transform(native.NativeEye, camera.NativeViewMatrix);
        Vector3 target = Vector3.Transform(native.NativeTarget, camera.NativeViewMatrix);

        Assert.True(eye.Length() < 0.0001f);
        Assert.True(MathF.Abs(target.X) < 0.0001f);
        Assert.True(MathF.Abs(target.Y) < 0.0001f);
        Assert.True(target.Z < 0);
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void Native_guest_geometry_keeps_the_opening_fit_while_its_scan_pose_zooms()
    {
        NativeBattleForeignSurface surface = new(new NativeBattleForeignRenderMaterial(new(null), Cull: true), [Vector2.Zero, Vector2.Zero, Vector2.Zero], [Vector4.One, Vector4.One, Vector4.One]);
        Ff7BattleActorGeometry geometry = new([], []) { GuestFaces = [(new(0, -2, 0), new(-1, 1, 0), new(2, 1, 0))], GuestSurfaces = [surface] };
        Ff7TargetScanModel model = new(geometry);
        TriangleCapture opening = new();
        model.Render(opening, 0, 0);
        var (a, b, c) = Assert.Single(opening.Triangles);
        Assert.All(opening.Materials, material => Assert.True(material.ActorOpacityReplacesAlpha));
        Assert.All(new[] { a, b, c }, point =>
        {
            Assert.InRange(point.X, 0, TargetScanScreen.ModelWidth);
            Assert.InRange(point.Y, 0, TargetScanScreen.ModelHeight);
        });
        model.UpdateGeometry(geometry with { GuestFaces = [(new(0, -4, 0), new(-2, 2, 0), new(4, 2, 0))] });
        TriangleCapture zoomed = new();
        model.Render(zoomed, 0, 0);
        var (zoomA, zoomB, _) = Assert.Single(zoomed.Triangles);
        Assert.True(Vector2.Distance(zoomA, zoomB) > Vector2.Distance(a, b));
    }

    [Fact]
    public void Scan_projects_native_negative_y_up_and_preserves_front_face_winding()
    {
        NativeBattleForeignSurface surface = new(new NativeBattleForeignRenderMaterial(new(null), Cull: true), [Vector2.Zero, Vector2.Zero, Vector2.Zero], [Vector4.One, Vector4.One, Vector4.One]);
        Ff7BattleActorFace face = new(new(0, -2, 0), new(-1, 1, 0), new(2, 1, 0), 0, 0, 0, null!) { Surface = surface };
        Ff7TargetScanModel model = new(new([face], []));
        TriangleCapture renderer = new();

        model.Render(renderer, yaw: 0, pitch: 0);

        var (top, right, left) = Assert.Single(renderer.Triangles);
        Assert.True(top.Y < right.Y);
        Assert.Equal(right.Y, left.Y);
        Assert.True(right.X > left.X);
    }

    private sealed class TriangleCapture : ITriangleRenderer
    {
        public List<(Vector2 A, Vector2 B, Vector2 C)> Triangles { get; } = [];
        public List<TriangleMaterial> Materials { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles.Add((a.Position, b.Position, c.Position));
            Materials.Add(material);
        }

        public void End()
        {
        }
    }
}
