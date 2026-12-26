using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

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

    public Vector2 Sample(int frame, Vector2 followTarget)
    {
        int elapsed = frame - StartFrame;
        Vector2 destination = Follow ? ReleasePoint ?? followTarget : new Vector2(X, Y);
        if (Duration <= 0 || elapsed >= Duration)
        {
            return Follow ? followTarget : destination;
        }
        elapsed = Math.Max(0, elapsed);
        float fraction = elapsed / (float)Duration;
        if (Interpolation == 8)
        {
            int angle = 2048 * elapsed / Duration;
            fraction = (4096 - (float)Math.Round(4096 * Math.Cos(angle * Math.PI / 2048))) / 8192;
        }
        return Vector2.Lerp(Origin ?? followTarget, destination, fraction);
    }
}

public readonly record struct FieldCameraView(Vector2 Center, Vector2 Focus, Vector2 FollowTarget)
{
    public static FieldCameraView Resolve(FieldCamera camera, FieldState state, FieldActor? player, Vector2? offset = null)
    {
        CameraBounds bounds = state.Viewports.GetValueOrDefault(state.Camera, new CameraBounds(camera.MinX, camera.MaxX, camera.MinY, camera.MaxY));
        Vector2 start = new((bounds.MinX + bounds.MaxX) / 2, (bounds.MinY + bounds.MaxY) / 2);
        Vector2 focus = offset is { } delta ? new Vector2(camera.Width / 2 + camera.CenterX, camera.Height / 2 + camera.CenterY) + delta : start;
        if (player is { Model: >= 0 } && camera.TryProject(player.Position - Vector3.UnitY * state.AimHeight, out Vector3 projected))
        {
            focus = new Vector2(projected.X, projected.Y);
        }
        Vector2 follow = state.CameraUnlocked ? focus : Vector2.Clamp(focus, new Vector2(bounds.MinX, bounds.MinY), new Vector2(bounds.MaxX, bounds.MaxY));
        Vector2 center = follow;
        if (!state.CameraActive)
        {
            center = state.PausedCamera?.Center ?? start;
        }
        else if (state.Scroll is { } scroll && scroll.Camera == state.Camera)
        {
            center = scroll.Sample(state.Frame, follow);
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
        State.Scroll = new CameraScroll(State.Frame, x, y, duration == -1 ? 30 : duration, interpolation, release)
        {
            Camera = State.Camera,
            ReleasedTarget = release || State.Scroll?.UsesReleasedTarget == true,
            Origin = origin ?? view.Center,
            ReleasePoint = release ? CameraView(true).FollowTarget : null
        };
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
        if (duration != 0)
        {
            PanCamera(0, 0, duration, interpolation, true, paused?.Center);
        }
    }
}
