using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldOrbitProjectionTests
{
    private static readonly WorldOrbitProjection Empty = new(id => new WorldSegment(id, id, 0, []));

    [Theory]
    [InlineData(0, 0, 0.6f)]
    [InlineData(1024, -112, 1f)]
    [InlineData(3024, -512, 1.5f)]
    public void PlayerAndParticlesShareTheOpticalAxisAtEveryZoom(int yaw, int pitch, float zoom)
    {
        Vector3 position = new(130900, 50, 98000);
        WorldCamera camera = Empty.Apply(WorldCamera.Foot(0, 2048), position, yaw, new WorldOrbitCamera { Active = true, Pitch = pitch, Zoom = zoom });
        WorldCameraFrame frame = camera.ScriptedFrame!.Value;
        Assert.Equal(pitch, camera.NativePitch!.Value);
        Assert.Equal(yaw * MathF.Tau / 4096, camera.Heading, 5);
        Assert.Equal((int)MathF.Round(-7168 * zoom), camera.NativeOffsetZ);
        Vector3 delta = position - frame.Eye;
        float screenY = 112 - 1024 * Vector3.Dot(delta, frame.Up) / Vector3.Dot(delta, frame.Forward);
        Assert.InRange(screenY, 112, 200);
        Vector3 center = WorldOrbitProjection.ParticleCenter(frame, new Vector3(position.X - 262144, -position.Y, position.Z - 196608));
        Assert.InRange(MathF.Abs(center.X), 0, 0.05f);
        Assert.InRange(MathF.Abs(screenY - (112 + 1024 * center.Y / center.Z)), 0, 0.05f);
        Span<short> view = stackalloc short[9];
        WorldOrbitProjection.ParticleView(frame, view);
        Vector3 nativeForward = new(frame.Forward.X, -frame.Forward.Y, -frame.Forward.Z);
        Assert.Equal(Vector3.UnitZ, NativeWorldParticleMath.Transform(view.ToArray(), nativeForward));
    }

    [Fact]
    public void OrbitRevealsAnExistingNearbyPoseWithoutExtendingNativeSectors()
    {
        NativeWorldFootCameraState original = new(0, 0, 0, 0, 0, -256, 0, 0, -341, -7168);
        NativeWorldPathProjectionCertificate projection = NativeWorldPathProjectionCertificate.CreateFoot(original);
        NativeWorldPathNodeProjection near = projection.ProjectNode(new(6000, 0, 6000))!;
        NativeWorldPathNodeProjection far = projection.ProjectNode(new(22000, 0, 6000))!;
        WorldState world = new() { CameraYaw = 512 };
        WorldState manual = world with { OrbitCamera = new WorldOrbitCamera { Active = true, Pitch = 0 } };
        Assert.False(near.Visible);
        Assert.False(WorldMapScene.SubmitWorldModel(world, projection, near));
        Assert.True(WorldMapScene.SubmitWorldModel(manual, projection, near));
        Assert.False(WorldMapScene.SubmitWorldModel(manual, projection, near, hasPose: false));
        Assert.False(WorldMapScene.SubmitWorldModel(manual, projection, far));
        WorldCamera camera = Empty.Apply(WorldCamera.Foot(0, 2048), Vector3.Zero, manual.CameraYaw, manual.OrbitCamera!);
        Vector3 relative = projection.CanonicalModelAnchor(near) - camera.ScriptedFrame!.Value.Eye;
        Vector3 right = Vector3.Cross(camera.ScriptedFrame.Value.Forward, camera.ScriptedFrame.Value.Up);
        Assert.InRange(MathF.Abs(Vector3.Dot(relative, right)), 0, 0.01f);
    }

    [Fact]
    public void ArcInterpolationChecksTheRidgeEvenWhenBothEndpointsAreClear()
    {
        WorldTriangle ridge = Ridge(3500);
        WorldOrbitProjection orbit = new(id => new WorldSegment(id, id, 0, [ridge]));
        WorldRenderFrame first = Frame(orbit, 3584);
        WorldRenderFrame last = Frame(orbit, 512);
        Assert.Equal(0, first.Camera.NativePitch!.Value);
        Assert.Equal(0, last.Camera.NativePitch!.Value);
        WorldRenderFrame middle = WorldRenderInterpolation.Interpolate(first, last, 0.5f);
        Assert.Equal(MathF.Tau, middle.Camera.Heading, 5);
        AssertClearsRidge(middle.Camera, 3500);
        Assert.True(WorldSkyProjection.Native(middle.Camera, middle.Position, middle.Sky).HorizonEighthY < WorldSkyProjection.Native(first.Camera, first.Position, first.Sky).HorizonEighthY);
        Assert.Equal(first.Camera, WorldRenderInterpolation.Interpolate(first, last, 0).Camera);
        Assert.Equal(last.Camera, WorldRenderInterpolation.Interpolate(first, last, 1).Camera);
    }

    [Fact]
    public void TerrainIsReadAcrossTheMapSeamAndZoomCanRevealAnObstacle()
    {
        WorldTriangle ridge = Ridge(-98000);
        WorldOrbitProjection orbit = new(id => new WorldSegment(id, id, 0, id == 16 ? [ridge] : []));
        Vector3 position = new(0, 0, 90000);
        WorldOrbitCamera settings = new() { Active = true, Pitch = 0 };
        WorldCamera original = WorldCamera.Foot(0, 2048);
        WorldCamera close = orbit.Apply(original, position, 0, settings);
        WorldCamera distant = orbit.Apply(original, position, 0, settings with { Zoom = 1.5f });
        Assert.Equal(0, close.NativePitch!.Value);
        AssertClearsRidge(distant, 98608);
        Assert.Null(original.ScriptedFrame);
        Assert.Equal(0, settings.Pitch);
    }

    private static WorldRenderFrame Frame(WorldOrbitProjection orbit, int yaw)
    {
        WorldCamera camera = orbit.Apply(WorldCamera.Foot(0, 2048), Vector3.Zero, yaw, new WorldOrbitCamera { Active = true, Pitch = 0 });
        return new WorldRenderFrame(Vector3.Zero, 0, 0, 0, camera, default);
    }

    private static WorldTriangle Ridge(int z)
    {
        return new WorldTriangle(new(-50, 1200, z), new(50, 1200, z), new(0, 0, z + 1), default, default, default, 0, 0, 0, 0, 0);
    }

    private static void AssertClearsRidge(WorldCamera camera, float z)
    {
        Vector3 eye = camera.ScriptedFrame!.Value.Eye;
        Vector3 target = camera.TargetPosition!.Value;
        Assert.True(eye.Z > z);
        Assert.True(Vector3.Lerp(target, eye, (z - target.Z) / (eye.Z - target.Z)).Y > 1200);
    }
}
