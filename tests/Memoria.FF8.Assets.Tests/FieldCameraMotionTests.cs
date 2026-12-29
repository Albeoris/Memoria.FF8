using System.Numerics;
using Memoria.FF8.Rendering;
using Memoria.FF9.Runtime;
using Memoria.Fields;
using Ff9Camera = Memoria.FF9.Formats.FieldCamera;

namespace Memoria.FF8.Assets.Tests;

public sealed class FieldCameraMotionTests
{
    [Fact]
    public void SignedCameraStoresTheUpperLimitBeforeTestingTheLowerLimit()
    {
        FieldCameraBounds narrow = FieldCameraBounds.FromImage(-100, 100, -90, 90, 160, 112);
        Assert.Equal(((short)60, (short)22), narrow.Follow(-200, 200));
        Assert.Equal(((short)60, (short)22), narrow.Follow(200, -200));
        FieldCameraBounds overflow = FieldCameraBounds.FromImage(short.MinValue, short.MinValue, short.MaxValue, short.MaxValue, 160, 112);
        Assert.Equal(((short)32608, (short)-32657), overflow.Follow(0, 0));
    }

    [Theory]
    [InlineData(0, 140)]
    [InlineData(0.25f, 145)]
    [InlineData(0.5f, 150)]
    [InlineData(1, 160)]
    public void TheCameraBlendsBoundedPositionsForEitherScrollDirection(float fraction, float expected)
    {
        foreach (int direction in new[] { -1, 1 })
        {
            FieldCameraMotion motion = new(new Vector2(direction * 140, 0), new Vector2(direction * 180, 0), fraction);
            FieldViewport viewport = FieldViewport.Track(1280, 640, 2, -480, 480, motion);
            Assert.Equal(direction * expected, motion.Sample.X + viewport.Shift);
            Assert.Equal(0, viewport.Left);
            Assert.Equal(1280, viewport.Right);
        }
    }

    [Fact]
    public void AProjectedActorMovesAcrossTheStreetUntilTheCameraReachesTheImageBoundary()
    {
        Ff9Camera camera = new(640, 224, 100, 0, 0, 160, 480, 112, 112, 0, Matrix4x4.Identity);
        FieldState state = new() { AimHeight = 0 };
        FieldActor actor = new() { Model = 1 };
        foreach (float x in new[] { -200f, -100f, -20.5f, 0, 20.5f, 100f, 200f })
        {
            actor.Position = new Vector3(x, 0, 100);
            FieldCameraView view = FieldCameraView.Resolve(camera, state, actor);
            Assert.Equal(320 + x, view.Focus.X);
            Assert.Equal(Math.Clamp(320 + x, 160, 480), view.Center.X);
            FieldViewport viewport = FieldViewport.Track(480, 240, 1, 0, camera.Width, new FieldCameraMotion(-view.Center));
            Assert.Equal(Math.Clamp(320 + x, 240, 400), view.Center.X - viewport.Shift);
        }

        state.Viewports[0] = new CameraBounds(160, 160, 112, 112);
        Assert.Equal(new Vector2(160, 112), FieldCameraView.Resolve(camera, state, actor).Center);
        state.CameraUnlocked = true;
        Assert.Equal(new Vector2(520, 112), FieldCameraView.Resolve(camera, state, actor).Center);
    }
}
