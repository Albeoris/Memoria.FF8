using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverForeignPlacementTests
{
    [Theory]
    [InlineData(0, 320, 240)]
    [InlineData(2048, 640, 360)]
    [InlineData(731, 345, 451)]
    public void Cinematic_packets_and_host_ground_project_with_the_same_published_view(int yaw, int width, int height)
    {
        CrossoverGunbladeHostPlacement placement = new(new(1300, -200, -900), yaw);
        NativeBattleCameraPose pose = new(new(0, -200, -2200), new(0, 0, 0), 426, 0);
        NativeBattleActionMatrix shiftedView = new([4095, 0, 3, 0, 4094, -7, -3, 7, 4093], 12, 208, 2204, 4096);
        NativeBattleCameraProjection projection = new(shiftedView, 426, 157, 111);
        SceneCameraPlacement camera = Assert.IsType<SceneCameraPlacement>(CrossoverBattleCamera.ForHost(pose, projection, placement));
        Vector3 origin = new(210, 0, 540);
        Vector3 host = Vector3.Transform(origin, placement.Matrix);
        float sourceX = (4095 * origin.X + 3 * origin.Z) / 4096 + 12;
        float sourceY = (4094 * origin.Y - 7 * origin.Z) / 4096 + 208;
        float sourceZ = (-3 * origin.X + 7 * origin.Y + 4093 * origin.Z) / 4096 + 2204;
        PixelBounds viewport = ViewportLayout.Fit(320, 240, width, height);
        Vector2 expected = new(viewport.X + (157 + sourceX / sourceZ * 426) * viewport.Width / 320, viewport.Y + (111 + sourceY / sourceZ * 426) * viewport.Height / 216);
        Vector2 actual = Assert.IsType<Vector2>(Ff7BattleRenderer.ProjectWorldPoint(camera, width, height, host));
        Assert.InRange(Vector2.Distance(expected, actual), 0, 0.0002f);
        float hostDepth = BattleCameraBasis.Create(camera).Transform(host).Z;
        Assert.InRange(Math.Abs(hostDepth - sourceZ * CrossoverGunbladeHostPlacement.OriginToHostScale), 0, 0.001f);
    }

    [Fact]
    public void The_source_floor_and_actor_mesh_have_independent_vertical_calibration()
    {
        CrossoverGunbladeHostPlacement placement = new(new(1500, 275, -2000), 2048);
        Assert.Equal(275, placement.Matrix.Translation.Y);
        Assert.True(placement.ActorMatrix.Translation.Y > placement.Matrix.Translation.Y);
        Assert.InRange(Vector3.Distance(placement.Anchor.ToVector(), Vector3.Transform(new(0, 0, 2200), placement.Matrix)), 0, 0.001f);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1024)]
    [InlineData(3072)]
    public void Native_world_delta_is_conjugated_through_the_active_sources_host_placement(int yaw)
    {
        CrossoverGunbladeHostPlacement placement = new(new(1300, -200, -900), yaw);
        NativeBattleActionMatrix delta = new([0, 0, 4096, 0, 4096, 0, -4096, 0, 0], 120, -430, 80, 4096);
        Matrix4x4 hostDelta = placement.ResolvePresentationTransform(delta);
        Vector3 original = new(20, -300, 2400);
        Vector3 host = Vector3.Transform(original, placement.Matrix);
        NativeBattleVector changed = NativeBattleGfMatrices.Transform460840(delta, new(20, -300, 2400));
        Vector3 expected = Vector3.Transform(new(changed.X, changed.Y, changed.Z), placement.Matrix);
        Vector3 actual = Vector3.Transform(host, hostDelta);
        Assert.InRange(Vector3.Distance(expected, actual), 0, 0.001f);
        Matrix4x4 guestPlacement = Matrix4x4.CreateRotationY(0.4f) * Matrix4x4.CreateTranslation(-100, 50, 700);
        Vector3 local = new(10, -40, 70);
        Assert.InRange(Vector3.Distance(Vector3.Transform(Vector3.Transform(local, guestPlacement), hostDelta), Vector3.Transform(local, guestPlacement * hostDelta)), 0, 0.001f);
    }

    [Fact]
    public void Identity_delta_keeps_the_base_visual_placement_exactly_unchanged()
    {
        CrossoverGunbladeHostPlacement placement = new(new(1300, -200, -900), 731);
        Matrix4x4 before = placement.Matrix;
        Assert.Equal(Matrix4x4.Identity, placement.ResolvePresentationTransform(NativeBattleForeignModelGeometry.Identity));
        Assert.Equal(before, placement.Matrix);
    }
}
