using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverGuardianSceneGeometryTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Quezacotl", 0x2521738u, 48, 320, 240)]
    [InlineData("Quezacotl", 0x2521738u, 48, 640, 360)]
    [InlineData("Siren", 0x258A010u, 144, 320, 240)]
    [InlineData("Siren", 0x258A010u, 144, 640, 360)]
    public void Original_sky_and_water_are_produced_for_the_host_view_and_reach_both_edges(string name, uint bank, int sample, int width, int height)
    {
        RequireInstallations();
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using CrossoverCompositeActionTests.Fixture fixture = new(name, character: 0, crisis: 0, requestFlags: 0);
        BattleSceneVisibleArea area = CrossoverNativeSpriteRenderer.VisibleArea(width, height, nativeDrawArea: true);
        using IDisposable scope = BattleSceneVisibleArea.Begin(CrossoverNativeSpriteRenderer.VisibleArea(width, height), area);
        int expandedFaces = 0;
        int surfaces = 0;
        int edgeCoverage = 0;
        long last = -1;
        fixture.Execute(observe: (renderer, host, provider) =>
        {
            Assert.Null(provider.LastPresentationOmission);
            if (provider.ActiveAbility is not { Presentation: { Effect: { Invoked: true } effect, RenderProjection: { View: not null } projection } } || provider.EffectVisual is not { Ordering: { } ordering } visual || effect.Graphics.Callback == last)
            {
                return;
            }
            last = effect.Graphics.Callback;
            if (last > sample + 12)
            {
                return;
            }
            NativeBattlePilotProjector projector = NativeBattlePilotVisualGeometry.PrepareProjector(projection);
            foreach (NativeBattleLogicalPacket packet in ordering.Packets)
            {
                NativeBattlePilotGeometryReference pilot = packet.Pilot;
                if (pilot.IsEmpty || pilot.ScreenSpace || pilot.Identity.Bank != bank)
                {
                    continue;
                }
                surfaces++;
                float left = float.PositiveInfinity;
                float right = float.NegativeInfinity;
                for (int corner = 0; corner < pilot.CornerCount; corner++)
                {
                    Vector3 point = projector.Project(pilot.Corner(corner));
                    left = MathF.Min(left, point.X);
                    right = MathF.Max(right, point.X);
                }
                if (right < BattleSceneVisibleArea.Native.Left && right >= area.Left || left > BattleSceneVisibleArea.Native.Right && left <= area.Right)
                {
                    expandedFaces++;
                }
            }
            if (last != sample)
            {
                return;
            }
            Ff7BattleRenderFrame frame = CrossoverAllGuardianRenderingTests.Frame(host, provider);
            renderer.Render(gpu, width, height, frame);
            var actual = GpuTestDevice.Read(gpu.Target);
            renderer.Render(gpu, width, height, frame with { GuestEffectLayers = [visual with { Ordering = null, PublishedFrame = null, Draws = [] }] });
            var withoutEffect = GpuTestDevice.Read(gpu.Target);
            int leftPixels = 0;
            int rightPixels = 0;
            for (int y = height / 2; y < height; y++)
            {
                int row = y * width;
                leftPixels += actual[row] != withoutEffect[row] ? 1 : 0;
                rightPixels += actual[row + width - 1] != withoutEffect[row + width - 1] ? 1 : 0;
            }
            edgeCoverage = Math.Min(leftPixels, rightPixels);
        });
        Assert.True(surfaces > 0);
        if (width > height * 4 / 3)
        {
            Assert.True(expandedFaces > 0, "The native producer must retain world faces wholly beyond the original horizontal admission range.");
        }
        Assert.True(edgeCoverage >= height / 12, $"The original surface must cover both visible edges below the center of the host scene, observed {edgeCoverage} rows.");
        output.WriteLine($"{name} at callback {sample}: {surfaces} surface primitives, {expandedFaces} beyond the original horizontal range, at least {edgeCoverage} changed rows at both edges.");
    }

    [Theory]
    [InlineData("Shiva", 300, 0, 96, 320, 240)]
    [InlineData("Shiva", 315, 2, 96, 640, 360)]
    [InlineData("Alexander", 300, 0, 192, 320, 240)]
    [InlineData("Alexander", 315, 2, 192, 640, 360)]
    public void Original_model_uses_the_host_floor_camera_and_formation(string name, int formation, int layout, int sample, int width, int height)
    {
        RequireInstallations();
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using CrossoverCompositeActionTests.Fixture fixture = new(name, character: 0, crisis: 0, formationId: formation, requestFlags: 0);
        using IDisposable scope = BattleSceneVisibleArea.Begin(CrossoverNativeSpriteRenderer.VisibleArea(width, height), CrossoverNativeSpriteRenderer.VisibleArea(width, height, nativeDrawArea: true));
        bool rendered = false;
        bool verifiedFacing = false;
        fixture.Execute(observe: (renderer, host, provider) =>
        {
            Assert.Null(provider.LastPresentationOmission);
            if (rendered || provider.ActiveAbility is not { Presentation.Effect: { Invoked: true } effect } active || provider.EffectVisual is not { Ordering: { } ordering } visual || effect.Graphics.Callback != sample)
            {
                return;
            }
            Assert.Equal(layout, host.Layout);
            Assert.Equal(active.Placement.Anchor.Y, active.Placement.Matrix.Translation.Y);
            Assert.True(active.Placement.ActorMatrix.Translation.Y > active.Placement.Matrix.Translation.Y);
            Assert.True(visual.NativeSceneProjection);
            if (effect.Memory.Shiva?.Entry is { } entry)
            {
                CrossoverNativeMagicTarget first = active.Presentation.BoundTargets[0];
                NativeBattleGraphicsModel model = effect.Graphics.ActorModels.Get(first.Contact.Recipient);
                NativeBattleActionMatrix targetWorld = Assert.IsType<NativeBattleActionMatrix>(model.GeometryWorldMatrix);
                Vector3 targetForward = Forward(targetWorld, active.Placement.Matrix);
                int hostYaw = host.RenderActorPlacement(first.HostSlot).Yaw;
                Vector3 actualTargetForward = Vector3.TransformNormal(-Vector3.UnitZ, Matrix4x4.CreateRotationY(hostYaw * MathF.Tau / 4096));
                Assert.True(Vector3.Dot(targetForward, actualTargetForward) > 0.99f);
                Vector3 shivaForward = Forward(entry.World, active.Placement.Matrix);
                Assert.True(Vector3.Dot(shivaForward, targetForward) < -0.99f);
                Assert.True(Vector3.Dot(shivaForward, host.RenderActorPlacement(first.HostSlot).Position - Vector3.Transform(new(entry.World.X, entry.World.Y, entry.World.Z), active.Placement.Matrix)) > 0);
                verifiedFacing = true;
            }
            Assert.Contains(ordering.Packets, packet => !packet.Pilot.IsEmpty && !packet.Pilot.ScreenSpace && packet.Pilot.CornerCount >= 3);
            Ff7BattleRenderFrame frame = CrossoverAllGuardianRenderingTests.Frame(host, provider);
            renderer.Render(new CrossoverAllGuardianRenderingTests.ValidatingRenderer(gpu), width, height, frame);
            var actual = GpuTestDevice.Read(gpu.Target);
            Assert.Contains(actual, color => color.R > 100 && color.G > 100 && color.B > 100);
            if (name == "Alexander")
            {
                Assert.True(visual.HideArena);
                NativeBattlePreparedPresentation native = Assert.IsType<NativeBattlePreparedPresentation>(visual.Renderer.PrepareGuardianMotion(visual, sample, 204, active.Presentation.RenderCamera!, active.Presentation.RenderProjection!));
                BattleRenderer nativeRenderer = new(width, height, ViewportLayout.Fit(320, 240, width, height)) { TriangleRenderer = gpu };
                nativeRenderer.RenderNativePrimitiveFrame(native.Primitives, native.Textures, capabilities: NativeBattlePrimitiveCapabilities.PrimaryRgba8(), textureWindowCache: native.TextureWindows);
                var reference = GpuTestDevice.Read(gpu.Target);
                int mismatched = 0;
                int compared = 0;
                // This region contains the boots and the overlapping floor and smoke from the original shot.
                for (int y = height * 11 / 20; y < height * 19 / 20; y++)
                {
                    for (int x = width / 10; x < width * 9 / 10; x++)
                    {
                        int index = y * width + x;
                        var a = actual[index];
                        var b = reference[index];
                        int difference = Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));
                        mismatched += difference > 20 ? 1 : 0;
                        compared++;
                    }
                }
                Assert.True(mismatched < compared / 10, $"The cinematic must preserve native boot/floor/smoke depth, observed {mismatched}/{compared} differing pixels.");
                output.WriteLine($"Alexander {formation} boot/floor/smoke: {mismatched}/{compared} pixels differ from direct FFVIII submission.");
            }
            rendered = true;
        });
        Assert.True(rendered);
        Assert.Equal(name == "Shiva", verifiedFacing);
    }

    [Fact]
    public void Leased_scene_uses_native_depth_for_occlusion_and_keeps_affine_texture_coordinates()
    {
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        NativeBattlePrimitiveDepthState state = NativeBattlePrimitiveDepthState.FromColdProcess().SetBucketMix460B60(0.8f);
        Ff7BattleRenderer.NativeSceneDepthPass world = new(gpu, state, 1, 512);
        CrossoverNativeEffectVisual layer = new(null!, [], null!, Matrix4x4.Identity, 1) { NativeSceneProjection = true };
        CrossoverNativeSpriteRenderer.HostPass native = new(gpu, 320, 240, 1, layer);
        TriangleMaterial hostMaterial = new(null, DepthComparison: TriangleDepthComparison.GreaterEqual);
        TriangleMaterial sourceMaterial = new(null, DepthComparison: TriangleDepthComparison.LessEqual);
        const int hostZ = 4000;
        gpu.Begin(320, 240, new(0, 0, 0, 1), 0);
        world.Draw(new(new(0, 0), 1f / hostZ, 1f / hostZ, Vector2.Zero, new(1, 0, 0, 1)), new(new(320, 0), 1f / hostZ, 1f / hostZ, Vector2.Zero, new(1, 0, 0, 1)), new(new(0, 240), 1f / hostZ, 1f / hostZ, Vector2.Zero, new(1, 0, 0, 1)), hostMaterial);
        DrawEffect(20, 2000, new(0, 1, 0, 1));
        DrawEffect(120, 6000, new(0, 0, 1, 1));
        world.Draw(new(new(20, 12), 1f / 256, 1f / 256, Vector2.Zero, Vector4.One), new(new(60, 12), 1f / 1000, 1f / 1000, Vector2.Zero, Vector4.One), new(new(20, 50), 1f / 1000, 1f / 1000, Vector2.Zero, Vector4.One), hostMaterial);
        world.Draw(new(new(170, 12), 1f / 256.75f, 1f / 256.75f, Vector2.Zero, new(1, 1, 0, 1)), new(new(210, 12), 1f / 256.75f, 1f / 256.75f, Vector2.Zero, new(1, 1, 0, 1)), new(new(170, 50), 1f / 256.75f, 1f / 256.75f, Vector2.Zero, new(1, 1, 0, 1)), hostMaterial);
        gpu.End();
        var pixels = GpuTestDevice.Read(gpu.Target);
        Assert.True(pixels[20 * 320 + 25].G > 200);
        Assert.True(pixels[20 * 320 + 25].B < 20);
        Assert.True(pixels[20 * 320 + 125].R > 200);
        Assert.True(pixels[20 * 320 + 175].G > 200);

        void DrawEffect(int x, int z, Vector4 color)
        {
            int bucket = NativeBattleGeometryPackets.MainSceneTableBase + (z >> NativeBattleGeometryPackets.MainSceneDepthShift);
            float depth = state.Project461220(bucket, true, 0, [z, z, z, z])[0].Depth;
            native.Draw(new(new(x, 12), depth, 1, Vector2.Zero, color), new(new(x + 40, 12), depth, 1, Vector2.Zero, color), new(new(x, 50), depth, 1, Vector2.Zero, color), sourceMaterial);
        }
    }

    private static Vector3 Forward(NativeBattleActionMatrix source, Matrix4x4 placement)
    {
        return Vector3.Normalize(Vector3.TransformNormal(new(-source.Rotation[2], -source.Rotation[5], -source.Rotation[8]), placement));
    }

    private static void RequireInstallations()
    {
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR")) && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR")), "Select both original game installations.");
    }
}
