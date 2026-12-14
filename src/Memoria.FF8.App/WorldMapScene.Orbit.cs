using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class WorldMapScene
{
    private const float TurnUnits = 4096;
    private const float StickYawPerSecond = TurnUnits / 2;
    private const float StickPitchPerSecond = TurnUnits / 6;
    private const float MouseUnitsPerPixel = TurnUnits / 1800;
    private const float ReturnUnitsPerSecond = TurnUnits / 3;

    internal static bool CanControlOrbit(WorldState state)
    {
        return state.NativeTrainRuntime is null && state.NativeScriptedRuntime is null && state.ChocoboDismount is null
            && state.NativeGardenRuntime?.Transfer is null && state.NativeRagnarokRuntime?.Transfer is null
            && state.DrawPoint is null && state.EventUi?.ScriptMode is null or 0
            && NativeWorldEntryControl.DelayAfterCallback(state.Frame + 1, 0) == 0
            && (state.NativeFootRuntime is not null || state.NativeChocoboRuntime is not null || state.NativeCarRuntime is not null || state.NativeGardenRuntime is not null || state.NativeRagnarokRuntime is not null)
            && MapDisplayMode(state) != 3;
    }

    private static void ValidateOrbitInput(PlayerAction action)
    {
        if (action.CameraSettings is null && !action.HasOrbitInput)
        {
            return;
        }
        action.CameraSettings?.Validate();
        if (action.Kind is not (PlayerActionKind.Move or PlayerActionKind.Wait or PlayerActionKind.WorldButtons) || action.HasOrbitInput && action.CameraSettings is not { Modern: true })
        {
            throw new ArgumentException("Orbit controls require modern camera settings on a world movement, wait or vehicle action.", nameof(action));
        }
        if (!float.IsFinite(action.CameraVertical) || Math.Abs(action.CameraVertical) > 1 || !float.IsFinite(action.CameraZoom) || Math.Abs(action.CameraZoom) > 1
            || !float.IsFinite(action.CameraMouseX) || !float.IsFinite(action.CameraMouseY) || !float.IsFinite(action.CameraWheel))
        {
            throw new ArgumentOutOfRangeException(nameof(action), "World camera axes must be normalized and pointer deltas finite.");
        }
    }

    private static int OrbitRestPitch(WorldState state)
    {
        // The native terrain correction can linger after a turn. Orbit resolves
        // terrain along its own sight line, so center on the owner's resting pitch.
        if (state.NativeFootRuntime is not null || state.NativeCarRuntime is not null)
        {
            return -112;
        }
        int pitch = state.NativeChocoboRuntime?.Objects.CameraDefaults.Pitch ?? state.NativeGardenRuntime?.CameraDefaults.Pitch ?? state.NativeRagnarokRuntime?.Motor.CameraPitch ?? -112;
        return Math.Clamp(pitch, -512, 0);
    }

    internal static WorldState AdvanceOrbit(WorldState state, PlayerAction action, NativeWorldInputHistory? input, int index, bool playerControl)
    {
        WorldOrbitCamera? previous = state.OrbitCamera;
        if (action.CameraSettings is not { Modern: true } settings)
        {
            if (previous is null || action.Kind is not (PlayerActionKind.Move or PlayerActionKind.Wait or PlayerActionKind.WorldButtons))
            {
                return state;
            }
            return state with { OrbitCamera = null };
        }
        if (!playerControl || !CanControlOrbit(state))
        {
            // A reload can have a retained view while player input is still disarmed.
            if (previous is not { Active: true } || playerControl && NativeWorldEntryControl.DelayAfterCallback(state.Frame + 1, 0) > 0)
            {
                return state;
            }
            return state with { OrbitCamera = previous with { Active = false, CenterYaw = null, FollowYaw = null, MovingFrames = 0 } };
        }

        int restPitch = OrbitRestPitch(state);
        WorldOrbitCamera orbit = previous ?? new WorldOrbitCamera { Pitch = restPitch, Free = settings.Free, PreferredFree = settings.Free };
        bool free = orbit.PreferredFree != settings.Free ? settings.Free : orbit.Free;
        if (input?.PreviousButtons is ushort prior && (prior & 2) == 0 && (input.CurrentButtons & 2) != 0)
        {
            free = !free;
        }

        // Stick axes are rates. Mouse motion, wheel and click are displacements or edges from a single host sample.
        float stick = settings.StickSensitivityPercent / (100f * (float)SimulationFps);
        float mouse = index == 0 ? settings.MouseSensitivityPercent * 0.01f * MouseUnitsPerPixel : 0;
        double yawInput = action.CameraHorizontal * StickYawPerSecond * stick + (double)action.CameraMouseX * mouse;
        double pitchInput = action.CameraVertical * StickPitchPerSecond * stick + (double)action.CameraMouseY * mouse;
        float wheel = index == 0 ? action.CameraWheel : 0;
        float zoom = Math.Clamp(orbit.Zoom + action.CameraZoom / (float)SimulationFps - wheel * 0.1f, 0.6f, 1.5f);
        bool center = index == 0 && action.CameraCenter;
        bool looking = yawInput != 0 || pitchInput != 0;
        bool cameraRelative = state.NativeFootRuntime is not null || state.NativeChocoboRuntime is not null;
        bool moving = cameraRelative
            ? action.Horizontal != 0 || action.Vertical != 0
            : (state.NativeCarRuntime?.Speed ?? state.NativeGardenRuntime?.Speed ?? state.NativeRagnarokRuntime?.Motor.Speed ?? 0) != 0;
        int delay = (int)Math.Ceiling(settings.ReturnDelayMilliseconds * SimulationFps / 1000);
        int movingFrames = !moving || free || looking || center || wheel != 0 || action.CameraZoom != 0 ? 0 : Math.Min(orbit.MovingFrames, delay) + 1;
        int? centerYaw = center ? state.BodyYaw : looking ? null : orbit.CenterYaw;
        // A held strafe turns with the camera. Following the newly rotated body every
        // tick would turn both forever. Vehicles steer independently of the view.
        int? followYaw = cameraRelative && movingFrames > delay ? orbit.FollowYaw ?? state.BodyYaw : null;
        int yaw = state.CameraYaw;
        int pitch = orbit.Pitch;
        float yawRemainder = orbit.YawRemainder;
        float pitchRemainder = orbit.PitchRemainder;
        if (centerYaw.HasValue || movingFrames > delay)
        {
            int target = centerYaw ?? followYaw ?? state.BodyYaw;
            int delta = YawDelta(target, yaw);
            int speed = (int)Math.Round(ReturnUnitsPerSecond * settings.ReturnSpeedPercent / (100 * SimulationFps));
            int turn = Math.Min(speed, (Math.Abs(delta) + 5) / 6);
            yaw = WrapYaw(yaw + Math.Sign(delta) * turn);
            pitch += Math.Clamp(restPitch - pitch, -speed, speed);
            yawRemainder = 0;
            pitchRemainder = 0;
            if (yaw == target && pitch == restPitch)
            {
                centerYaw = null;
            }
        }
        else if (looking)
        {
            double exactYaw = yawRemainder + (settings.InvertX ? -yawInput : yawInput) % TurnUnits;
            double exactPitch = Math.Clamp(pitch + pitchRemainder + (settings.InvertY ? pitchInput : -pitchInput), -512, 0);
            int wholeYaw = NativeRound(exactYaw);
            yaw = WrapYaw(yaw + wholeYaw);
            pitch = NativeRound(exactPitch);
            yawRemainder = (float)(exactYaw - wholeYaw);
            pitchRemainder = (float)(exactPitch - pitch);
        }
        WorldOrbitCamera next = orbit with
        {
            Active = true,
            Free = free,
            PreferredFree = settings.Free,
            Pitch = pitch,
            Zoom = zoom,
            YawRemainder = yawRemainder,
            PitchRemainder = pitchRemainder,
            MovingFrames = movingFrames,
            CenterYaw = centerYaw,
            FollowYaw = followYaw
        };
        return state with { CameraYaw = yaw, OrbitCamera = next, CameraVelocity = 0 };
    }
}
