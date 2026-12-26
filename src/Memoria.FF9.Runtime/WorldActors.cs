using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class FieldActor
{
    public byte OvalRatio { get; set; }
    public bool WorldCameraEye { get; set; }
    public bool WorldCameraAim { get; set; }
}

public sealed partial class Ff9Session
{
    private void BindWorldCamera(FieldActor owner, bool eye)
    {
        if (TryWorldCamera(out WorldCamera camera))
        {
            Vector3 position = eye ? camera.Eye : camera.Aim;
            owner.Place(ConvertWorldAxes(position) * WorldGrid.FixedPointScale);
        }
        owner.WorldCameraEye |= eye;
        owner.WorldCameraAim |= !eye;
    }

    public bool TryWorldCamera(out WorldCamera camera)
    {
        camera = default;
        if (World == null || Progress.World == null)
        {
            return false;
        }
        Vector3? eye = null;
        Vector3? aim = null;
        foreach (FieldActor actor in State.Actors.Values)
        {
            if (actor.WorldCameraEye)
            {
                eye = ConvertWorldAxes(actor.Position) / WorldGrid.FixedPointScale;
            }
            else if (actor.WorldCameraAim)
            {
                aim = ConvertWorldAxes(actor.Position) / WorldGrid.FixedPointScale;
            }
        }

        FieldActor? player = Machine.ControlId == 0 ? null : State.Actors.GetValueOrDefault(Machine.ControlId);
        if (player == null && (eye == null || aim == null))
        {
            return false;
        }

        Vector3 focus = player == null ? aim!.Value : ConvertWorldAxes(player.Position) / WorldGrid.FixedPointScale;
        WorldTerrain surface = WorldPosition?.Terrain ?? default;
        camera = Progress.World.GetCamera(World, focus, surface, eye, aim);
        return Vector3.DistanceSquared(camera.Eye, camera.Aim) > 0;
    }

    private static Vector3 ConvertWorldAxes(Vector3 value) => new(value.X, -value.Y, value.Z);

    private bool WorldContact(FieldActor mover, Vector3 start)
    {
        FieldActor? talk = FindWorldContact(mover, 3, out int talkId);
        if (talk != null)
        {
            State.CollisionAngle = WorldBearing(mover, talk);
            if ((input.Buttons & ~State.LastButtons & ConfirmButton) != 0 && Math.Abs(State.CollisionAngle) < 1024)
            {
                Interact(talkId, 3);
            }
        }
        if (FindWorldContact(mover, 2, out int pushId) != null)
        {
            Interact(pushId, 2);
        }

        if (start == mover.Position || FindWorldContact(mover, 0, out _) is not FieldActor other)
        {
            return false;
        }
        Vector2 movement = MovementGeometry.Horizontal(mover.Position - start);
        Vector2 toward = MovementGeometry.Horizontal(other.Position - mover.Position);
        return Vector2.Dot(movement, toward) >= 0;
    }

    internal bool TouchingWorldActor(FieldActor target) => World != null && FindWorldContact(Actor(Machine.ControlId), 2, out _) == target;

    private FieldActor? FindWorldContact(FieldActor mover, int tag, out int targetId)
    {
        FieldActor? closest = null;
        float best = float.MaxValue;
        targetId = -1;
        foreach (EventObject item in Machine.Objects)
        {
            if (item.Kind != EventObjectKind.Actor || item.Id == Machine.ControlId || tag != 0 && !item.HasTag(tag))
            {
                continue;
            }

            FieldActor other = Actor(item.Id);
            bool talk = tag == 3;
            if (talk ? (other.Flags & 8) != 0 : !MovementGeometry.CanCollide(mover, true, other, false))
            {
                continue;
            }
            int range = WorldRadius(mover, other, talk ? other.TalkRadius : other.CollisionRadius);
            range += 4 * (talk ? mover.TalkRadius : mover.CollisionRadius);
            if (tag != 0)
            {
                range += other.Speed + 60;
            }
            float distance = Vector3.DistanceSquared(mover.Position, other.Position);
            if (distance < (float)range * range && distance < best)
            {
                targetId = item.Id;
                closest = other;
                best = distance;
            }
        }
        return closest;
    }

    private static int WorldBearing(FieldActor origin, FieldActor target)
    {
        Vector3 delta = target.Position - origin.Position;
        if (delta == Vector3.Zero)
        {
            return 0;
        }
        float pitch = MathF.Atan2(delta.Y, MovementGeometry.Horizontal(delta).Length()) * (2048 / MathF.PI);
        float x = SignedAngle((int)MathF.Round(pitch) - origin.Pitch * 16);
        float yaw = MathF.Atan2(delta.X, delta.Z) * (2048 / MathF.PI);
        float y = SignedAngle((int)MathF.Round(yaw) - origin.Direction * 16 - origin.WalkRemainder);
        float z = SignedAngle(-origin.Roll * 16);
        return (int)MathF.Round(MathF.Sqrt(x * x + y * y + z * z)) - 2048;
    }

    private static int WorldRadius(FieldActor mover, FieldActor other, int radius)
    {
        int baseRadius = radius * 4;
        if (other.OvalRatio == 0)
        {
            return baseRadius;
        }
        int cosine = (int)MathF.Round(MathF.Cos(WorldBearing(other, mover) * MathF.Tau / 4096) * 4096);
        float scale = MathF.Sqrt((cosine * cosine >> 4) * other.OvalRatio + 16777216);
        return (int)MathF.Round(baseRadius * scale) >> 12;
    }
}
