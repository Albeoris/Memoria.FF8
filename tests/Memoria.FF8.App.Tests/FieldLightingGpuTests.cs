using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Mods;
using Memoria.FF8.Rendering;
using Color = Microsoft.Xna.Framework.Color;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldLightingGpuTests
{
    [Fact]
    public void Multiple_field_textures_and_shadow_alpha_keep_the_selected_slot_and_restore_sampler_eight()
    {
        using GpuTestDevice device = new();
        using Microsoft.Xna.Framework.Graphics.Texture2D callerTexture = new(device.Device, 1, 1);
        device.Device.Textures[8] = callerTexture;
        device.Device.SamplerStates[8] = Microsoft.Xna.Framework.Graphics.SamplerState.LinearWrap;
        using GpuTriangleRenderer renderer = new(device.Device);
        PixelImage opaque = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
        PixelImage transparent = new(1, 1, [new Rgba32(255, 255, 255, 0)]);
        PixelImage red = new(1, 1, [new Rgba32(255, 0, 0, 255)]);
        PixelImage blue = new(1, 1, [new Rgba32(0, 0, 255, 255)]);
        FieldLight lamp = Lamp();
        FieldLightingScene scene = new() { FieldName = "scene_a", Lights = [lamp], PrimaryLightId = lamp.Id, GroundShadow = new() { Opacity = 1, Softness = 0 } };
        TriangleVertex Caster(float x, float y) => new(Vector2.Zero, 0, 1, Vector2.Zero, Vector4.One) { WorldPosition = new(x, y, 5) };
        FieldShadowTriangle left = new(Caster(-3, -1), Caster(-1, -1), Caster(-3, 1), new(opaque));
        FieldShadowTriangle right = new(Caster(1, -1), Caster(3, -1), Caster(1, 1), new(transparent));
        Color[] Render(bool forceBoundary)
        {
            renderer.Begin(64, 64, Vector4.One);
            renderer.SetFieldLighting(scene);
            Assert.True(renderer.PrepareFieldShadow([left, right], out string? reason), reason);
            TriangleMaterial ground = new(null, TriangleBlend.Alpha, DepthWrite: false) { FieldLighting = FieldLightingPass.GroundShadow };
            DrawPlane(renderer, 0, 64, 0, ground);
            Assert.True(renderer.TryCaptureArgb(out _));
            Assert.Same(Microsoft.Xna.Framework.Graphics.SamplerState.PointClamp, device.Device.SamplerStates[8]);
            Assert.NotSame(callerTexture, device.Device.Textures[8]);
            TriangleMaterial model = new(red) { FieldLighting = FieldLightingPass.Model, DepthWrite = false };
            void DrawStrip(float start, float end, TriangleMaterial material)
            {
                TriangleVertex Vertex(float x, float y) => new(new Vector2(x, y), 0.25f, 1, Vector2.Zero, Vector4.One) { WorldPosition = new((x - 32) / 4, (y - 32) / 4, 0), WorldNormal = Vector3.UnitZ };
                renderer.Draw(Vertex(start, 0), Vertex(end, 0), Vertex(start, 64), material);
                renderer.Draw(Vertex(end, 0), Vertex(end, 64), Vertex(start, 64), material);
            }
            DrawStrip(0, 8, model);
            if (forceBoundary)
            {
                Assert.True(renderer.TryCaptureArgb(out _));
            }
            DrawStrip(56, 64, model with { Texture = blue });
            renderer.End();
            Assert.Same(callerTexture, device.Device.Textures[8]);
            Assert.Same(Microsoft.Xna.Framework.Graphics.SamplerState.LinearWrap, device.Device.SamplerStates[8]);
            return GpuTestDevice.Read(renderer.Target);
        }
        Color[] batched = Render(false);
        Assert.Equal(batched, Render(true));
        Assert.True(batched[32 * 64 + 4].R > 0);
        Assert.True(batched[32 * 64 + 60].B > 0);
        Assert.True(batched[28 * 64 + 12].R < 255);
        Assert.Equal(Color.White, batched[28 * 64 + 44]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(8)]
    public void Empty_active_scene_is_black_and_unlit_background_is_unchanged(int samples)
    {
        using GpuTestDevice device = new(samples);
        using GpuTriangleRenderer renderer = new(device.Device);
        renderer.Begin(64, 64, new Vector4(0.25f, 0.5f, 0.75f, 1));
        renderer.SetFieldLighting(FieldLightingScene.Empty("scene_a"));
        DrawPlane(renderer, 16, 48, 0, new TriangleMaterial(null) { FieldLighting = FieldLightingPass.Model });
        renderer.End();
        Color[] pixels = GpuTestDevice.Read(renderer.Target);
        Assert.Equal(Color.Black, pixels[32 * 64 + 32]);
        Assert.Equal(new Color(0.25f, 0.5f, 0.75f, 1), pixels[4 * 64 + 4]);
    }

    [Fact]
    public void Actual_spot_position_aim_range_and_independent_colors_control_pixels()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        FieldLight lamp = Lamp();
        Color Sample(params FieldLight[] lights)
        {
            renderer.Begin(64, 64, Vector4.One);
            renderer.SetFieldLighting(new FieldLightingScene { FieldName = "scene_a", Lights = lights });
            DrawPlane(renderer, 0, 64, 0, new TriangleMaterial(null) { FieldLighting = FieldLightingPass.Model });
            renderer.End();
            return GpuTestDevice.Read(renderer.Target)[32 * 64 + 32];
        }
        Color near = Sample(lamp);
        Color far = Sample(lamp with { Position = new Vector3(0, 0, 20) });
        Assert.True(near.R > far.R);
        Assert.Equal(Color.Black, Sample(lamp with { Direction = Vector3.UnitZ }));
        Assert.Equal(Color.Black, Sample(lamp with { Range = 5 }));
        Assert.Equal(Color.Black, Sample(lamp with { Enabled = false }));
        Color red = Sample(lamp with { Color = Vector3.UnitX });
        Color combined = Sample(lamp with { Color = Vector3.UnitX }, lamp with { Id = "blue", Position = new Vector3(5, 0, 10), Color = Vector3.UnitZ });
        Assert.True(red.R > 0 && red.G == 0 && red.B == 0);
        Assert.True(combined.R > 0 && combined.B > 0 && combined.G == 0);
    }

    [Fact]
    public void Sunlight_has_constant_diffuse_strength_across_the_field()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        FieldLight sunlight = new() { Id = "sunlight", Name = "Sunlight", Type = FieldLight.SunlightType, Color = Vector3.UnitX, Direction = Vector3.Normalize(new(1, 0, -1)), Intensity = 0.5f };
        Color[] Render(FieldLight light)
        {
            renderer.Begin(64, 64, Vector4.One);
            renderer.SetFieldLighting(new FieldLightingScene { FieldName = "scene_a", Lights = [light] });
            DrawPlane(renderer, 0, 64, 0, new TriangleMaterial(null) { FieldLighting = FieldLightingPass.Model });
            renderer.End();
            return GpuTestDevice.Read(renderer.Target);
        }
        Color[] pixels = Render(sunlight);
        int expected = (int)MathF.Round(FieldLightingMath.LinearToSrgb(sunlight.Intensity * -sunlight.Direction.Z) * 255);
        Assert.All(new[] { pixels[4 * 64 + 4], pixels[32 * 64 + 32], pixels[60 * 64 + 60] }, pixel =>
        {
            Assert.InRange((int)pixel.R, expected - 1, expected + 1);
            Assert.Equal(0, pixel.G);
            Assert.Equal(0, pixel.B);
        });
        Assert.Equal(pixels, Render(sunlight with { Position = new(200, 300, 400), Range = 1, InnerConeDegrees = 1, OuterConeDegrees = 2 }));
        Assert.Equal(Color.Black, Render(sunlight with { Direction = -sunlight.Direction })[32 * 64 + 32]);
        Assert.Equal(Color.Black, Render(sunlight with { Enabled = false })[32 * 64 + 32]);
    }

    [Fact]
    public void Primary_sunlight_casts_parallel_shadows_onto_downstream_receivers()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        PixelImage white = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
        FieldLight primary = new() { Id = "sunlight", Name = "Sunlight", Type = FieldLight.SunlightType, Color = Vector3.UnitX, Direction = Vector3.Normalize(new(1, 0, -1)), Intensity = 0.5f };
        FieldLight fill = new() { Id = "fill", Name = "Fill", Type = FieldLight.SunlightType, Color = Vector3.UnitZ, Intensity = 0.5f };
        FieldLightingScene scene = new() { FieldName = "scene_a", Lights = [primary, fill], PrimaryLightId = primary.Id, GroundShadow = new() { Opacity = 1, Softness = 0 } };
        TriangleVertex Vertex(float x, float y) => new(Vector2.Zero, 0, 1, Vector2.Zero, Vector4.One) { WorldPosition = new(x, y, 5) };
        FieldShadowTriangle first = new(Vertex(-3, -1), Vertex(-1, -1), Vertex(-3, 1), new(white));
        FieldShadowTriangle second = new(Vertex(-1, -1), Vertex(-1, 1), Vertex(-3, 1), new(white));
        Color[] Render(float z, FieldLightingPass pass, string? primaryId)
        {
            renderer.Begin(64, 64, Vector4.One);
            renderer.SetFieldLighting(scene with { PrimaryLightId = primaryId });
            Assert.True(renderer.PrepareFieldShadow([first, second], out string? reason, [new(-8, -8, z), new(8, -8, z), new(-8, 8, z), new(8, 8, z)]), reason);
            TriangleMaterial material = pass == FieldLightingPass.Model ? new(null) : new(null, TriangleBlend.Alpha, DepthWrite: false);
            DrawPlane(renderer, 0, 64, z, material with { FieldLighting = pass });
            renderer.End();
            return GpuTestDevice.Read(renderer.Target);
        }
        Color[] ground = Render(0, FieldLightingPass.GroundShadow, primary.Id);
        Assert.InRange((int)ground[32 * 64 + 44].R, 1, 254);
        Assert.Equal(Color.White, ground[32 * 64 + 24]);
        Color[] raised = Render(2, FieldLightingPass.GroundShadow, primary.Id);
        Assert.Equal(ground[32 * 64 + 44], raised[32 * 64 + 36]);
        Assert.Equal(Color.White, raised[32 * 64 + 44]);
        Assert.Equal(Color.White, Render(7, FieldLightingPass.GroundShadow, primary.Id)[32 * 64 + 16]);
        Assert.Equal(Color.White, Render(0, FieldLightingPass.GroundShadow, null)[32 * 64 + 44]);
        Color[] lit = Render(0, FieldLightingPass.Model, null);
        Color[] shadowed = Render(0, FieldLightingPass.Model, primary.Id);
        Assert.True(lit[32 * 64 + 44].R > 0);
        Assert.Equal(0, shadowed[32 * 64 + 44].R);
        Assert.Equal(lit[32 * 64 + 44].B, shadowed[32 * 64 + 44].B);
        Assert.Equal(lit[32 * 64 + 24], shadowed[32 * 64 + 24]);
    }

    [Fact]
    public void Perspective_primary_map_unions_casters_and_obeys_receiver_ordering()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        PixelImage white = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
        FieldLight lamp = Lamp();
        FieldLightingScene scene = new() { FieldName = "scene_a", Lights = [lamp], PrimaryLightId = lamp.Id, GroundShadow = new() { Opacity = 1, Softness = 0 } };
        TriangleVertex Vertex(float x, float y) => new(Vector2.Zero, 0, 1, Vector2.Zero, Vector4.One) { WorldPosition = new(x, y, 5) };
        FieldShadowTriangle first = new(Vertex(-1, -1), Vertex(1, -1), Vertex(-1, 1), new(white));
        FieldShadowTriangle second = new(Vertex(1, -1), Vertex(1, 1), Vertex(-1, 1), new(white));
        Color[] Render(bool duplicate, bool foreground)
        {
            renderer.Begin(64, 64, Vector4.One);
            renderer.SetFieldLighting(scene);
            Assert.True(renderer.PrepareFieldShadow(duplicate ? [first, second, first, second] : [first, second], out string? reason), reason);
            if (foreground)
            {
                DrawPlane(renderer, 0, 64, 0, new TriangleMaterial(null), 0.1f);
            }
            DrawPlane(renderer, 0, 64, 0, new TriangleMaterial(null, TriangleBlend.Alpha, DepthWrite: false) { FieldLighting = FieldLightingPass.GroundShadow }, 0.5f);
            renderer.End();
            return GpuTestDevice.Read(renderer.Target);
        }
        Color[] once = Render(false, false);
        Color[] twice = Render(true, false);
        Assert.InRange((int)once[32 * 64 + 32].R, 1, 254);
        Assert.Equal(once, twice);
        Assert.Equal(Color.White, once[4 * 64 + 4]);
        Assert.Equal(Color.White, Render(false, true)[32 * 64 + 32]);
        scene = scene with { Lights = [lamp with { Position = new Vector3(0, 0, -10), Direction = Vector3.UnitZ }] };
        Assert.Equal(Color.White, Render(false, false)[32 * 64 + 32]);
        scene = scene with { Lights = [lamp with { Position = new Vector3(4, 0, 10) }] };
        Color[] moved = Render(false, false);
        Assert.Equal(Color.White, moved[32 * 64 + 32]);
        Assert.True(moved[32 * 64 + 16].R < 255);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void Reused_shadow_map_matches_fresh_passes_after_scene_and_texture_changes(int samples)
    {
        using GpuTestDevice device = new(samples);
        using GpuTriangleRenderer renderer = new(device.Device);
        PixelImage texture = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
        PixelImage cutout = new(1, 1, [new Rgba32(255, 255, 255, 0)]);
        FieldLight sunlight = Lamp() with { Type = FieldLight.SunlightType };
        FieldLightingScene scene = new() { FieldName = "scene_a", Lights = [sunlight], PrimaryLightId = sunlight.Id, GroundShadow = new() { Opacity = 1 } };
        Vector3[] receivers = [new(-8, -8, 0), new(8, 8, 0)];
        FieldShadowTriangle[] Casters(float x, PixelImage image)
        {
            TriangleVertex Vertex(float dx, float y) => new(Vector2.Zero, 0, 1, Vector2.Zero, Vector4.One) { WorldPosition = new(x + dx, y, 5) };
            TriangleMaterial material = new(image);
            return [new(Vertex(-1, -1), Vertex(1, -1), Vertex(-1, 1), material), new(Vertex(1, -1), Vertex(1, 1), Vertex(-1, 1), material)];
        }
        (Color[] Pixels, int ShadowDraws) Render(FieldShadowTriangle[] casters, bool cold = false, bool upload = false, int width = 64)
        {
            renderer.Begin(width, 64, Vector4.One);
            if (cold)
            {
                renderer.SetFieldLighting(null);
            }
            renderer.SetFieldLighting(scene);
            Assert.True(renderer.PrepareFieldShadow(casters, out string? reason, receivers), reason);
            int draws = renderer.FrameDrawCalls;
            TriangleMaterial ground = new(null, TriangleBlend.Alpha, DepthWrite: false) { FieldLighting = FieldLightingPass.GroundShadow };
            DrawPlane(renderer, 0, 64, 0, ground);
            if (upload)
            {
                DrawPlane(renderer, 0, 64, 0, new(texture, DepthWrite: false) { DynamicTexture = true, ColorWrite = false });
            }
            renderer.End();
            return (GpuTestDevice.Read(renderer.Target), draws);
        }

        FieldShadowTriangle[] original = Casters(0, texture);
        Color[] initial = Render(original).Pixels;
        Assert.True(initial[32 * 64 + 32].R < 255);
        Assert.True(Render(original).ShadowDraws > 0);
        var reused = Render(original);
        Assert.Equal(0, reused.ShadowDraws);
        Assert.Equal(initial, reused.Pixels);

        scene = scene with { GroundShadow = scene.GroundShadow with { Opacity = 0.25f, Softness = 2 } };
        var softer = Render(original);
        Assert.Equal(0, softer.ShadowDraws);
        Assert.NotEqual(initial, softer.Pixels);
        Assert.Equal(Render(original, cold: true).Pixels, softer.Pixels);

        FieldShadowTriangle[] moved = Casters(3, texture);
        var movedFrame = Render(moved);
        Assert.True(movedFrame.ShadowDraws > 0);
        Assert.NotEqual(softer.Pixels, movedFrame.Pixels);
        Assert.Equal(Render(moved, cold: true).Pixels, movedFrame.Pixels);

        receivers = [new(-8, -8, -10), new(8, 8, -10)];
        var changedReceivers = Render(moved);
        Assert.True(changedReceivers.ShadowDraws > 0);
        Assert.Equal(Render(moved, cold: true).Pixels, changedReceivers.Pixels);

        scene = scene with { Lights = [sunlight with { Direction = Vector3.Normalize(new(0.4f, 0, -1)) }] };
        var changedLight = Render(moved);
        Assert.True(changedLight.ShadowDraws > 0);
        Assert.Equal(Render(moved, cold: true).Pixels, changedLight.Pixels);

        var replacement = Render(Casters(3, cutout));
        Assert.True(replacement.ShadowDraws > 0);
        Assert.NotEqual(changedLight.Pixels, replacement.Pixels);
        Assert.Equal(Render(moved, cold: true).Pixels, changedLight.Pixels);
        texture[0, 0] = new Rgba32(255, 255, 255, 0);
        Assert.Equal(0, Render(moved, upload: true).ShadowDraws);
        var refreshed = Render(moved);
        Assert.True(refreshed.ShadowDraws > 0);
        Assert.Equal(replacement.Pixels, refreshed.Pixels);

        var resized = Render(moved, width: 96);
        Assert.True(resized.ShadowDraws > 0);
        Assert.Equal(Render(moved, cold: true, width: 96).Pixels, resized.Pixels);
        Assert.Equal(0, Render(moved, width: 96).ShadowDraws);
        device.Device.Reset();
        var reset = Render(moved, width: 96);
        Assert.True(reset.ShadowDraws > 0);
        Assert.Equal(resized.Pixels, reset.Pixels);
    }

    [Fact]
    public void Material_and_wrap_previews_are_local_to_authored_model_shading()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        FieldLight lamp = Lamp();
        FieldLightingScene scene = new() { FieldName = "scene_a", Lights = [lamp] };
        (Color Model, Color Background) Sample(bool gray, bool wrap, Vector3 normal, FieldLight activeLamp)
        {
            renderer.PreviewGrayFieldMaterial = gray;
            renderer.PreviewWrappedFieldDiffuse = wrap;
            renderer.Begin(64, 64, new Vector4(0.25f, 0.5f, 0.75f, 1));
            renderer.SetFieldLighting(scene with { Lights = [activeLamp] });
            TriangleVertex Vertex(float x, float y) => new(new Vector2(x, y), 0.5f, 1, Vector2.Zero, new Vector4(1, 0, 0, 1)) { WorldPosition = Vector3.Zero, WorldNormal = normal };
            renderer.Draw(Vertex(8, 8), Vertex(56, 8), Vertex(8, 56), new TriangleMaterial(null) { FieldLighting = FieldLightingPass.Model });
            renderer.End();
            Color[] pixels = GpuTestDevice.Read(renderer.Target);
            return (pixels[16 * 64 + 16], pixels[4 * 64 + 4]);
        }

        var nativeDiffuse = Sample(false, false, Vector3.UnitZ, lamp);
        var grayMaterial = Sample(true, false, Vector3.UnitZ, lamp);
        Assert.True(nativeDiffuse.Model.R > 0 && nativeDiffuse.Model.G == 0);
        Assert.True(grayMaterial.Model.R == grayMaterial.Model.G && grayMaterial.Model.G == grayMaterial.Model.B && grayMaterial.Model.R > 0);
        Assert.Equal(nativeDiffuse.Background, grayMaterial.Background);
        Assert.Equal(Color.Black, Sample(false, false, Vector3.UnitX, lamp).Model);
        Assert.True(Sample(false, true, Vector3.UnitX, lamp).Model.R > 0);
        Assert.Equal(Color.Black, Sample(false, true, Vector3.UnitX, lamp with { Direction = Vector3.UnitZ }).Model);
        Assert.Equal(nativeDiffuse, Sample(false, false, Vector3.UnitZ, lamp));
    }

    private static FieldLight Lamp() => new() { Id = "lamp", Name = "Lamp", Position = new(0, 0, 10), Range = 30 };

    [Theory]
    [InlineData(0f, false)]
    [InlineData(0.8f, false)]
    [InlineData(0f, true)]
    [InlineData(0.8f, true)]
    public void Primary_does_not_occlude_its_own_light_facing_surface(float slope, bool sunlight)
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        PixelImage white = new(1, 1, [new Rgba32(255, 255, 255, 255)]);
        FieldLight primary = sunlight ? Lamp() with { Type = FieldLight.SunlightType, Direction = Vector3.Normalize(new(0.5f, 0, -1)) } : Lamp();
        FieldLightingScene scene = new() { FieldName = "scene_a", Lights = [primary], PrimaryLightId = primary.Id };
        Vector3 normal = Vector3.Normalize(new Vector3(-slope, 0, 1));
        TriangleVertex Vertex(float x, float y) => new(new Vector2(x * 4 + 32, y * 4 + 32), 0.5f, 1, Vector2.Zero, Vector4.One) { WorldPosition = new(x, y, 5 + slope * x), WorldNormal = normal };
        TriangleVertex a = Vertex(-4, -4);
        TriangleVertex b = Vertex(4, -4);
        TriangleVertex c = Vertex(-4, 4);
        TriangleVertex d = Vertex(4, 4);
        Color Render(bool shadow)
        {
            renderer.Begin(64, 64, Vector4.One);
            renderer.SetFieldLighting(scene);
            if (shadow)
            {
                Assert.True(renderer.PrepareFieldShadow([new(a, b, c, new(white)), new(b, d, c, new(white))], out string? reason), reason);
            }
            TriangleMaterial material = new(null) { FieldLighting = FieldLightingPass.Model };
            renderer.Draw(a, b, c, material);
            renderer.Draw(b, d, c, material);
            renderer.End();
            return GpuTestDevice.Read(renderer.Target)[32 * 64 + 32];
        }
        Color unshadowed = Render(false);
        Color shadowed = Render(true);
        Assert.InRange((int)shadowed.R, unshadowed.R - 3, unshadowed.R + 3);
    }

    [Fact]
    public void Per_pixel_world_position_and_normal_use_perspective_interpolation()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer renderer = new(device.Device);
        FieldLightingScene scene = new() { FieldName = "scene_a", Lights = [Lamp()] };
        renderer.Begin(64, 64, Vector4.One);
        renderer.SetFieldLighting(scene);
        TriangleVertex a = new(Vector2.Zero, 0.5f, 1, Vector2.Zero, Vector4.One) { WorldPosition = Vector3.Zero, WorldNormal = Vector3.UnitZ };
        TriangleVertex b = new(new Vector2(64, 0), 0.5f, 0.1f, Vector2.Zero, Vector4.One) { WorldPosition = new(20, 0, 0), WorldNormal = Vector3.UnitX };
        TriangleVertex c = new(new Vector2(0, 64), 0.5f, 0.1f, Vector2.Zero, Vector4.One) { WorldPosition = new(0, 20, 0), WorldNormal = Vector3.UnitY };
        renderer.Draw(a, b, c, new TriangleMaterial(null) { FieldLighting = FieldLightingPass.Model });
        renderer.End();
        float weightB = 16.5f / 64;
        float weightC = weightB;
        float weightA = 1 - weightB - weightC;
        float reciprocal = weightA + (weightB + weightC) * 0.1f;
        Vector3 position = (a.WorldPosition * weightA + b.WorldPosition * (weightB * 0.1f) + c.WorldPosition * (weightC * 0.1f)) / reciprocal;
        Vector3 normal = (a.WorldNormal * weightA + b.WorldNormal * (weightB * 0.1f) + c.WorldNormal * (weightC * 0.1f)) / reciprocal;
        int expected = (int)MathF.Round(FieldLightingMath.LinearToSrgb(FieldLightingMath.Illumination(scene, position, normal).X) * 255);
        Color pixel = GpuTestDevice.Read(renderer.Target)[16 * 64 + 16];
        Assert.InRange((int)pixel.R, expected - 1, expected + 1);
    }

    private static void DrawPlane(GpuTriangleRenderer renderer, float start, float end, float z, TriangleMaterial material, float depth = 0.5f)
    {
        TriangleVertex Vertex(float x, float y) => new(new Vector2(x, y), depth, 1, Vector2.Zero, Vector4.One) { WorldPosition = new((x - 32) / 4, (y - 32) / 4, z), WorldNormal = Vector3.UnitZ };
        renderer.Draw(Vertex(start, start), Vertex(end, start), Vertex(start, end), material);
        renderer.Draw(Vertex(end, start), Vertex(end, end), Vertex(start, end), material);
    }
}
