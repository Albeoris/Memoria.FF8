using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class WorldState
{
    public int Control { get; set; }
    public int CameraYaw { get; set; }
    public int CameraRaise { get; set; }
    public int CameraRaiseRate { get; set; }
    public bool CameraLocked { get; set; }
    public bool CameraTransition { get; set; }
    public float CameraTurn { get; set; }
    public float ForwardSpeed { get; set; }
    public float VerticalSpeed { get; set; }
    public float Bank { get; set; }

    internal void ValidateMotion(WorldResources world)
    {
        if ((uint)Control >= world.Controllers.Count || CameraYaw is < 0 or >= 4096 || CameraRaise is < 0 or > 4096 || CameraRaiseRate is not (-256 or 0 or 256) || !float.IsFinite(CameraTurn) || Math.Abs(CameraTurn) > 256)
        {
            throw new InvalidDataException("Invalid world controller or camera.");
        }
        if (CameraEyeHeight.HasValue != CameraAimHeight.HasValue || !float.IsFinite(CameraEyeHeight ?? 0) || !float.IsFinite(CameraAimHeight ?? 0) || !float.IsFinite(CameraShake.LengthSquared()) || CameraShake.LengthSquared() > 0.17f)
        {
            throw new InvalidDataException("Invalid world camera heights.");
        }
        WorldMotionProfile profile = world.Controllers[Control];
        if (!float.IsFinite(ForwardSpeed) || Math.Abs(ForwardSpeed) > profile.Speed || !float.IsFinite(VerticalSpeed) || Math.Abs(VerticalSpeed) > profile.ClimbSpeed || !float.IsFinite(Bank) || Math.Abs(Bank) > profile.RollSpeed)
        {
            throw new InvalidDataException("Invalid world vehicle speed.");
        }
    }

    internal void ChangeController(WorldResources world, int index)
    {
        if ((uint)index >= world.Controllers.Count)
        {
            throw new InvalidDataException($"Invalid world controller {index}.");
        }
        StopPilot();
        Control = index;
        CameraTransition = false;
        ResetSpeed();
        CameraTurn = 0;
        Moved = false;
        if (!world.Controllers[index].CanRaiseCamera)
        {
            CameraRaise = 0;
            CameraRaiseRate = 0;
        }
    }

    internal void ResetSpeed()
    {
        ForwardSpeed = 0;
        VerticalSpeed = 0;
        Bank = 0;
    }

    /// <summary>Convert a walking direction in world coordinates to the current camera's input axes.</summary>
    public FieldInput Steer(float dx, float dz)
    {
        if (dx == 0 && dz == 0)
        {
            return default;
        }
        (float sin, float cos) = MathF.SinCos(CameraYaw * MathF.Tau / 4096);
        Vector2 direction = Vector2.Normalize(new Vector2(dx, dz)) * 32767;
        return new FieldInput(0, (int)MathF.Round(-cos * direction.X + sin * direction.Y), (int)MathF.Round(-sin * direction.X - cos * direction.Y));
    }
}

public sealed partial class Ff9Session
{
    private void RefreshWorldSurfaces()
    {
        WorldResources world = World!;
        foreach (FieldActor actor in State.Actors.Values)
        {
            if (actor.Index <= 0 || actor.Index >= world.Actors.Count)
            {
                continue;
            }

            Vector3 position = actor.Position / WorldGrid.FixedPointScale;
            if (world.TryProject(position.X, position.Z, out WorldLocation hit, flying: world.Actors[actor.Index].Flight != 0))
            {
                float height = hit.Position.Y * WorldGrid.FixedPointScale + world.SurfaceOffset(actor.Index, hit.Terrain);
                if (world.Actors[actor.Index].Flight != 0)
                {
                    height = Math.Max(height, -actor.Position.Y);
                }
                actor.Position = actor.Position with { Y = -height };
                actor.Triangle = hit.Triangle;
                actor.Floor = hit.Layer;
            }
        }
    }

    private bool MoveWorld(WorldResources world, WorldState state, WorldMotionProfile profile, FieldActor actor, WorldLocation start, out float travelled, out float speed)
    {
        int facing = actor.Direction * 16 + actor.WalkRemainder;
        Vector2 direction;
        int target;
        if (profile.Kind == WorldMotionKind.Ground)
        {
            bool walking = input.X != 0 || input.Z != 0;
            (float sin, float cos) = MathF.SinCos(state.CameraYaw * MathF.Tau / 4096);
            direction = walking ? Vector2.Normalize(new Vector2(-cos * input.X - sin * input.Z, sin * input.X - cos * input.Z)) : default;
            // The world controller uses the analog pad bearing in the camera frame.
            target = walking ? (int)MathF.Round(MathF.Atan2(-direction.X, -direction.Y) * (2048 / MathF.PI)) : facing;
            SetFacing(actor, facing + (int)Math.Round(SignedAngle(target - facing) / 3.0));
            speed = walking ? profile.Speed : 0;
        }
        else
        {
            int steering = Math.Sign(input.X);
            int shoulders = input.Buttons & 0xC00;
            if (profile.Flying && !state.CameraLocked)
            {
                if (shoulders == 0xC00 && state.PilotDestination >= 0)
                {
                    state.CameraLocked = true;
                }
                else if (shoulders != 0)
                {
                    steering = (shoulders & 0x800) != 0 ? 1 : -1;
                }
            }
            int throttle = (input.Buttons & ConfirmButton) != 0 ? 1 : (input.Buttons & SpecialButton) != 0 ? -1 : profile.Flying ? 0 : Math.Sign(input.Z);
            if (steering != 0 || throttle < 0)
            {
                state.StopPilot();
            }
            state.ForwardSpeed = Approach(state.ForwardSpeed, throttle * profile.Speed);
            state.VerticalSpeed = Approach(state.VerticalSpeed, -Math.Sign(input.Z) * profile.ClimbSpeed);
            state.Bank = Approach(state.Bank, steering * profile.RollSpeed);
            float turn = steering * profile.TurnSpeed;
            if (profile.Index is 8 or 9)
            {
                turn *= ((profile.Index == 8 ? 580 : 600) - state.ForwardSpeed / 2) / 256;
            }
            speed = state.ForwardSpeed < 0 ? state.ForwardSpeed / 2 : state.ForwardSpeed;
            if (state.PilotDestination >= 0)
            {
                state.FlyTo(world, actor.Position, facing, ref turn, ref speed);
            }
            target = facing + (int)MathF.Round(turn);
            SetFacing(actor, target);
            (float sin, float cos) = MathF.SinCos(target * MathF.Tau / 4096);
            direction = new Vector2(-sin, -cos);
        }

        UpdateWorldCamera(state, profile, start.Terrain.AreaId, target, speed != 0);
        travelled = 0;
        if (speed == 0 && state.VerticalSpeed == 0)
        {
            return false;
        }
        return TryWorldStep(world, state, profile, actor, start, direction, speed, out travelled);

        static float Approach(float value, float target)
        {
            float delta = target - value;
            return MathF.Abs(delta) < 1 ? target : value + delta / 8;
        }
    }

    private void UpdateWorldCamera(WorldState state, WorldMotionProfile profile, int area, int target, bool moving)
    {
        int pressed = input.Buttons & ~State.LastButtons;
        if ((pressed & 0x100) != 0)
        {
            state.CameraLocked = !state.CameraLocked;
        }
        if ((pressed & 0x200) != 0 && profile.CanRaiseCamera && (state.Scenario >= 4990 || area != 12))
        {
            state.CameraRaiseRate = state.CameraRaiseRate > 0 || state.CameraRaise == 4096 ? -256 : 256;
        }
        state.CameraRaise = Math.Clamp(state.CameraRaise + state.CameraRaiseRate, 0, 4096);
        if (state.CameraRaise is 0 or 4096)
        {
            state.CameraRaiseRate = 0;
        }

        int manual = ((input.Buttons & 0x800) >> 11) - ((input.Buttons & 0x400) >> 10);
        if (profile.Flying && !state.CameraLocked)
        {
            manual = 0;
        }
        int delta = SignedAngle(target - state.CameraYaw);
        if (manual != 0 || state.CameraLocked)
        {
            state.CameraTurn = manual * (profile.Flying ? 16 : 32);
        }
        else if (profile.Kind != WorldMotionKind.Ground)
        {
            state.CameraTurn = delta == 0 ? 0 : Math.Sign(delta) * Math.Max(1, Math.Abs(delta) / 16);
        }
        else if (moving)
        {
            // Walking towards the camera should not cause it to spin through a half turn.
            if (Math.Abs(delta) > 1536)
            {
                delta = SignedAngle(delta - 2048);
            }
            float offset = delta * (360f * 0.75f / 4096);
            float magnitude = MathF.Abs(offset);
            float degrees = offset / Math.Clamp(magnitude, 54.6875f, 256) * ((180 - magnitude) * 32 + 2048) / 2048;
            state.CameraTurn = degrees * 4096 / 360;
        }
        else
        {
            state.CameraTurn *= 0.875f;
        }
        state.CameraYaw = (state.CameraYaw + (int)MathF.Round(state.CameraTurn)) & 4095;
    }

    private static bool TryWorldStep(WorldResources world, WorldState state, WorldMotionProfile profile, FieldActor actor, WorldLocation start, Vector2 direction, float speed, out float travelled)
    {
        // Probe straight ahead, then alternate left and right in 1/32-turn increments.
        float step = speed / WorldGrid.FixedPointScale;
        int probes = profile.Flying ? 1 : 15;
        for (int probe = 0; probe < probes; probe++)
        {
            int offset = (probe + 1) / 2 * (probe % 2 == 0 ? -1 : 1);
            (float sin, float cos) = MathF.SinCos(offset * MathF.Tau / 32);
            float dx = direction.X * cos + direction.Y * sin;
            float dz = direction.Y * cos - direction.X * sin;
            float stride = step;
            if (!Cast(step, out WorldLocation hit))
            {
                continue;
            }

            float dy = hit.Position.Y - start.Position.Y;
            if (profile.Kind == WorldMotionKind.Ground && dy != 0)
            {
                stride = step * step / MathF.Sqrt(step * step + dy * dy);
                if (!Cast(stride, out hit))
                {
                    continue;
                }
                dy = hit.Position.Y - start.Position.Y;
            }

            float height = hit.Position.Y * WorldGrid.FixedPointScale + world.SurfaceOffset(actor.Index, hit.Terrain);
            if (profile.Flying)
            {
                float requested = -actor.Position.Y + state.VerticalSpeed;
                if (state.Parameters.GetValueOrDefault(5) == 0)
                {
                    requested = Math.Min(10800, requested);
                }
                height = Math.Max(height, requested);
                dy = (height + actor.Position.Y) / WorldGrid.FixedPointScale;
            }
            travelled = MathF.Sqrt(stride * stride + dy * dy) * WorldGrid.FixedPointScale;
            actor.Position = new Vector3(hit.Position.X * WorldGrid.FixedPointScale, -height, hit.Position.Z * WorldGrid.FixedPointScale);
            actor.Triangle = hit.Triangle;
            actor.Floor = hit.Layer;
            return travelled != 0;

            bool Cast(float distance, out WorldLocation location)
            {
                return world.TryProject(start.Position.X + distance * dx, start.Position.Z + distance * dz, out location, flying: profile.Flying) && world.Traversable(profile, start.Terrain, location.Terrain);
            }
        }
        travelled = 0;
        return false;
    }
}
