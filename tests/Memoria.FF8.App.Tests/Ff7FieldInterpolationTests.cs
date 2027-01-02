using System.Numerics;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7FieldInterpolationTests
{
    [Theory]
    [InlineData(-300, -90, 160, 40)]
    [InlineData(28, -35, -28, 35)]
    [InlineData(300, 90, -160, -40)]
    public void ProjectedFocusUsesTheTriggerRectangleBeforeConvertingToFieldScroll(int x, int y, short scrollX, short scrollY)
    {
        PcFieldCamera camera = new(Vector3.UnitX * 4096, Vector3.UnitY * 4096, Vector3.UnitZ * 4096, 0, new Vector3(0, 0, 100), 0, 100);
        PcFieldTriggers triggers = new("camera", 0, 0, -320, -160, 320, 160, [], [], [], []);
        Ff7Actor actor = new() { Slot = 0, Entity = 1, Model = 0, X4096 = x << 12, Y4096 = y << 12 };
        Assert.Equal((scrollX, scrollY), new Ff7NativeCamera(camera, triggers).Follow(actor, 0));
    }

    [Fact]
    public void TheFreePlayerRendersAFullMovementLoopAfterAScriptedHold()
    {
        Ff7Actor actor = new() { Slot = 0, Entity = 1, Model = 0, PlayerControlled = true, FirstAnimationFrame = 39, LastAnimationFrame = 48, AnimationFrame16 = 8, HoldAnimation = true, AnimationStopped = true, AnimationLoop = false };
        Ff7FieldProcess state = new() { PlayerLocked = false };
        Ff7Actor rendered = Ff7ActorPresentation.NormalizePlayback(actor, state, 30);

        Assert.Equal(0, rendered.FirstAnimationFrame);
        Assert.Equal(29, rendered.LastAnimationFrame);
        Assert.Equal(actor.AnimationFrame16, rendered.AnimationFrame16);
        Assert.True(rendered.AnimationLoop);
        Assert.False(rendered.HoldAnimation);
        Assert.False(rendered.AnimationStopped);
        Assert.Same(actor, Ff7ActorPresentation.NormalizePlayback(actor, state with { PlayerLocked = true }, 50));
    }

    [Fact]
    public void TheScriptedRunSeamRetainsItsNativeClockForTheAppearance()
    {
        const int runFrames = 15;
        Ff7Actor runner = new() { Slot = 1, Entity = 2, Model = 1, Animation = 2, AnimationStatus = 1, AnimationLoop = true, AnimationSpeed = 16, AnimationFrame16 = (runFrames - 1) * 16, LastAnimationFrame = runFrames - 1 };
        Ff7FieldProcess state = new() { Actors = [runner] };
        Ff7FieldResources field = new("scripted-run", null!, null!, null!, [], [], null!, null!, null!);
        Ff7FieldHost host = new(field, (_, _) => runFrames, state);

        host.AdvanceActors();
        Ff7Actor next = Assert.Single(host.Process.Actors);
        Assert.Equal(16, next.AnimationFrame16);
        Ff7Actor middle = Ff7ActorPresentation.Interpolate(runner, next, 0.5f, runFrames);
        Assert.Equal(0, middle.AnimationFrame16);
        Assert.Equal(new Ff7FieldLoopClock(16, true), Ff7ActorPresentation.ReadLoopClock(middle, host.Process));
        Assert.Equal(new Ff7FieldLoopClock(16, false), Ff7ActorPresentation.ReadLoopClock(middle with { PlayerControlled = true }, host.Process));
        Assert.Equal(default, Ff7ActorPresentation.ReadLoopClock(middle with { AnimationStatus = 2 }, host.Process));
    }

    [Fact]
    public void GaitComesFromTheActiveMovementOwner()
    {
        Ff7Actor runner = new() { Slot = 1, Entity = 2, Model = 1, Animation = 7, PlayerControlled = true };
        Ff7FieldProcess player = new() { Actors = [runner], NativeWalkAnimation = 6, NativeRunAnimation = 7 };
        Assert.Equal(Ff7FieldGait.Run, Ff7ActorPresentation.ReadGait(runner, player));
        Assert.Equal(Ff7FieldGait.Walk, Ff7ActorPresentation.ReadGait(runner with { Animation = 6 }, player));
        Assert.Equal(Ff7FieldGait.None, Ff7ActorPresentation.ReadGait(runner, player with { NativeRunAnimation = 6 }));
        Assert.Equal(Ff7FieldGait.None, Ff7ActorPresentation.ReadGait(runner, player with { NativeIdleAnimation = 7 }));

        Ff7Actor follower = runner with { PlayerControlled = false, AnimationStatus = 1, Animation = 2, HoldAnimation = true };
        Ff7FieldProcess scripted = new() { Actors = [follower], Motions = [new(1, follower.Entity, 10, 0, Turn: true, Animated: true)] };
        Ff7ActorVisual rendered = Ff7Scene.CreateFieldActorVisual(follower, scripted, 0.5f);
        Assert.Equal(Ff7FieldGait.Run, rendered.FieldGait);
        Assert.Equal(new Ff7FieldLoopClock(16, true), rendered.FieldLoopClock);
        Assert.Equal(Ff7FieldGait.None, Ff7ActorPresentation.ReadGait(follower with { AnimationLoop = false }, scripted));
        Assert.Equal(Ff7FieldGait.None, Ff7ActorPresentation.ReadGait(follower with { RequestedAnimation = 1 }, scripted));
        Assert.Equal(Ff7FieldGait.None, Ff7ActorPresentation.ReadGait(follower with { EntityBound = false }, scripted));
        Assert.Equal(Ff7FieldGait.None, Ff7ActorPresentation.ReadGait(follower, scripted with { Motions = [scripted.Motions[0] with { Animated = false }] }));

        Ff7FieldProcess join = scripted with { Motions = [], Join = new(2, 1, [new(follower.Entity, Stage: 1)]) };
        Assert.Equal(Ff7FieldGait.Run, Ff7ActorPresentation.ReadGait(follower, join));
        Assert.Equal(Ff7FieldGait.None, Ff7ActorPresentation.ReadGait(follower with { AnimationStatus = 0 }, join));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(29)]
    public void FullMovementLoopWrapsThroughZeroAfterAHeldGesture(int lastFrame)
    {
        Ff7Actor previous = new() { Slot = 1, Entity = 2, Model = 1, FirstAnimationFrame = 39, LastAnimationFrame = lastFrame, AnimationLoop = true, AnimationFrame16 = 29 * 16 };
        Ff7Actor current = previous with { AnimationFrame16 = 0 };

        Assert.Equal(29 * 16 + 8, Ff7ActorPresentation.Interpolate(previous, current, 0.5f, 30).AnimationFrame16);
        Assert.Equal(0, Ff7ActorPresentation.Interpolate(previous, current, 1, 30).AnimationFrame16);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(200)]
    public void AcceleratedMovementAndFollowCameraShareOnePresentationFraction(int movementPercent)
    {
        int distance = movementPercent * 4096 / 100;
        Ff7Actor previousActor = new() { Slot = 0, Entity = 3, Model = 0, Visible = true };
        Ff7Actor currentActor = previousActor with { X4096 = distance, AnimationFrame16 = 16 };
        Ff7FieldProcess previous = new() { Actors = [previousActor], CameraX = 0, CameraY = 0 };
        Ff7FieldProcess current = new() { Actors = [currentActor], CameraX = -movementPercent, CameraY = movementPercent / 2 };
        string nativeBefore = JsonSerializer.Serialize(new[] { previous, current });
        Vector2? previousPoint = null;
        Vector2? firstStep = null;
        foreach (float fraction in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
        {
            Ff7Actor actor = Ff7ActorPresentation.Interpolate(previousActor, currentActor, fraction, 30);
            Vector2 camera = Ff7FieldPresentation.InterpolateCameraOffset(previous, current, fraction);
            Vector2 screen = new(actor.X4096 / 4096f + camera.X, actor.Y4096 / 4096f + camera.Y);
            if (previousPoint is Vector2 before)
            {
                Vector2 step = screen - before;
                firstStep ??= step;
                Assert.InRange(Vector2.Distance(step, firstStep.Value), 0, 0.001f);
            }
            previousPoint = screen;
        }
        Assert.Equal(nativeBefore, JsonSerializer.Serialize(new[] { previous, current }));
    }

    [Fact]
    public void InstantScriptedCameraCutRemainsAnImmediateNativeEndpoint()
    {
        Ff7FieldProcess previous = new() { CameraX = 10, CameraY = 20, CameraFollowPlayer = true };
        Ff7FieldProcess cut = previous with { CameraX = 130, CameraY = -70, CameraFollowPlayer = false };
        Assert.Equal(new Vector2(130, -70), Ff7FieldPresentation.InterpolateCameraOffset(previous, cut, 0.25f));
        Ff7FieldProcess scrolling = cut with { CameraScroll = new(5, 10, 20, 130, -70, 10) };
        Assert.Equal(new Vector2(40, -2.5f), Ff7FieldPresentation.InterpolateCameraOffset(previous, scrolling, 0.25f));
    }

    [Fact]
    public void CameraShakeSharesTheSameEndpointsAndMovieCameraKeepsItsNativeOwner()
    {
        Ff7FieldProcess previous = new() { CameraX = 10, CameraY = 20, CameraShakeX = new(Enabled: false, Offset: -4), CameraShakeY = new(Enabled: true, Offset: 2) };
        Ff7FieldProcess current = previous with { CameraX = 20, CameraY = 40, CameraShakeX = new(Enabled: true, Offset: 6), CameraShakeY = new(Enabled: false, Offset: -8) };
        Assert.Equal(new Vector2(16, 27), Ff7FieldPresentation.InterpolateCameraOffset(previous, current, 0.5f));
        PcFieldCamera camera = new(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, 0, default, unchecked((ushort)31 | (ushort)-20 << 16), 386);
        current = current with { Movie = new(0, true, 0, false, 1) };
        Assert.Equal(new Vector2(-31, -20), Ff7FieldPresentation.InterpolateCameraOffset(previous, current, 0.5f, camera));
        Assert.Equal(Ff7Scene.FieldCameraOffset(previous), Ff7FieldPresentation.InterpolateCameraOffset(previous, previous, 0.5f));
    }
}
