using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.Fields;

namespace Memoria.FF9.Runtime;

public readonly record struct CameraPause(int Frame, Vector2 Center);

/// <summary>Camera coordinates are absolute logical pixels within the selected field background.</summary>
public readonly record struct CameraScroll(int StartFrame, int X, int Y, int Duration, int Interpolation, bool Follow)
{
    public Vector2? Origin { get; init; }
    public Vector2? ReleasePoint { get; init; }
    public int Camera { get; init; }
    // A subsequent pan moves the viewport without reassigning the camera's actor.
    // Older saves record the binding only through the release command itself.
    public bool? ReleasedTarget { get; init; }
    internal bool UsesReleasedTarget => ReleasedTarget ?? Follow;

    public Vector2 Sample(int frame, Vector2 followTarget, Vector2 reference = default)
    {
        int elapsed = frame - StartFrame;
        Vector2 destination = Follow ? ReleasePoint ?? followTarget : new Vector2(X, Y);
        if (Duration <= 0 || Follow && elapsed >= Duration)
        {
            return Follow ? followTarget : destination;
        }

        Vector2 start = (Origin ?? followTarget) - reference;
        if (elapsed <= 0)
        {
            return start + reference;
        }
        elapsed = Math.Min(Duration, elapsed);
        Vector2 delta = destination - reference - start;
        int x = (short)delta.X;
        int y = (short)delta.Y;
        if (Interpolation != 8)
        {
            return start + new Vector2(x * elapsed, y * elapsed) / Duration + reference;
        }

        // The eased pan uses a 12-bit cosine. Both the scaled displacement
        // and the resulting camera-relative coordinate truncate toward zero.
        int angle = 2048 + 2048 * elapsed / Duration;
        float radians = angle / 4096f * 360 * (MathF.PI / 180);
        int weight = 4096 + (int)(MathF.Cos(radians) * 4096);
        return new Vector2((short)(start.X + x * weight / 8192), (short)(start.Y + y * weight / 8192)) + reference;
    }
}

public readonly record struct FieldCameraView(Vector2 Center, Vector2 Focus, Vector2 FollowTarget)
{
    public static FieldCameraBounds Limits(FieldCamera camera, FieldState state)
    {
        CameraBounds bounds = state.Viewports.GetValueOrDefault(state.Camera, new CameraBounds(camera.MinX, camera.MaxX, camera.MinY, camera.MaxY));
        return new FieldCameraBounds(bounds.MinX, bounds.MaxX, bounds.MinY, bounds.MaxY);
    }

    public static FieldCameraView Resolve(FieldCamera camera, FieldState state, FieldActor? player, Vector2? offset = null)
    {
        FieldCameraBounds bounds = Limits(camera, state);
        Vector2 start = bounds.Midpoint;
        Vector2 focus = offset is { } delta ? new Vector2(camera.Width / 2 + camera.CenterX, camera.Height / 2 + camera.CenterY) + delta : start;
        if (player is { Model: >= 0 } && camera.TryProject(player.Position - Vector3.UnitY * state.AimHeight, out Vector3 projected))
        {
            focus = new Vector2(projected.X, projected.Y);
        }
        Vector2 follow = bounds.Follow(focus, state.CameraUnlocked);
        // The first event pass reads the initialized viewport before actor tracking runs.
        Vector2 center = state.CameraAtOrigin ? start : follow;
        if (!state.CameraActive)
        {
            center = state.PausedCamera?.Center ?? start;
        }
        else if (state.Scroll is { } scroll && scroll.Camera == state.Camera)
        {
            center = scroll.Sample(state.Frame, follow, new Vector2(160 + camera.CenterX, 112 - camera.CenterY));
        }
        return new FieldCameraView(center, focus, follow);
    }
}

public sealed partial class Ff9Session
{
    public FieldCameraView CurrentView()
    {
        return CameraView(State.Scroll?.UsesReleasedTarget == true);
    }

    private FieldCameraView CameraView(bool release)
    {
        if (Field.Background is not { } background || background.Cameras.Count == 0)
        {
            return default;
        }
        int id = Machine.ControlId;
        int? player = State.Actors.GetValueOrDefault(id) is { Model: >= 0 } ? id : null;
        FieldCameraTarget target = Field.CameraTarget(player, Machine.MapVariables, release);
        FieldActor? actor = target.Actor is int selected ? State.Actors.GetValueOrDefault(selected) : null;
        return FieldCameraView.Resolve(background.Cameras[State.Camera], State, actor, target.Offset);
    }

    private void PanCamera(int x, int y, int duration, int interpolation, bool release, Vector2? origin = null)
    {
        if (!State.CameraActive)
        {
            return;
        }

        FieldCameraView view = CurrentView();
        if (release && interpolation == -1)
        {
            interpolation = State.Scroll?.Interpolation ?? 0;
        }
        State.Scroll = new CameraScroll(State.Frame, (short)x, (short)y, release && duration == -1 ? 30 : (short)duration, interpolation, release)
        {
            Camera = State.Camera,
            ReleasedTarget = release || State.Scroll?.UsesReleasedTarget == true,
            Origin = origin ?? view.Center,
            ReleasePoint = release ? ReleaseEndpoint(CameraView(true).FollowTarget) : null
        };
    }

    private static Vector2 ReleaseEndpoint(Vector2 target)
    {
        // Release captures a projected integer point relative to the screen center.
        return new Vector2(160 + (int)(target.X - 160), 112 + (int)(target.Y - 112));
    }

    private void SetCameraActive(bool active, int duration, int interpolation)
    {
        if (!active)
        {
            State.PausedCamera ??= new CameraPause(State.Frame, CurrentView().Center);
            State.CameraActive = false;
            return;
        }

        CameraPause? paused = State.PausedCamera;
        if (paused is { } pause && State.Scroll is { } scroll)
        {
            State.Scroll = scroll with { StartFrame = scroll.StartFrame + State.Frame - pause.Frame };
        }
        State.CameraActive = true;
        State.PausedCamera = null;
        if (duration > 0)
        {
            PanCamera(0, 0, duration, interpolation, true, paused?.Center);
        }
    }
}
