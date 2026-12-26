using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    private FieldTriangle[] triangles = [];

    private void RestoreWalkmesh()
    {
        if (Field.Background != null && State.Animations.Length == 0)
        {
            State.Animations = Field.Background.Animations.Select(OverlayAnimation.Create).ToArray();
        }
        Walkmesh = Field.Walkmesh;
        if (Walkmesh == null)
        {
            triangles = [];
            return;
        }
        triangles = [.. Walkmesh.Triangles];
        Walkmesh = Walkmesh with { Triangles = triangles };
        foreach ((int index, bool enabled) in State.ActiveTriangles)
        {
            SetTriangle(index, enabled);
        }
    }

    private void SetTriangle(int index, bool enabled)
    {
        if ((uint)index >= triangles.Length)
        {
            throw new InvalidDataException($"Invalid walkmesh triangle {index}.");
        }
        FieldTriangle triangle = triangles[index];
        triangles[index] = triangle with { Flags = enabled ? triangle.Flags | 1 : triangle.Flags & ~1 };
        State.ActiveTriangles[index] = enabled;
    }

    private void SetFloor(int index, bool enabled)
    {
        if (Walkmesh == null || (uint)index >= Walkmesh.Floors.Count)
        {
            throw new InvalidDataException($"Invalid walkmesh floor {index}.");
        }
        foreach (int triangle in Walkmesh.Floors[index].Triangles)
        {
            SetTriangle(triangle, enabled);
        }
    }

    private static EventResult AdvanceJump(FieldActor actor)
    {
        int total = actor.JumpDuration;
        int tick = actor.JumpTick++;
        if (total <= 0 || tick > total)
        {
            throw new InvalidDataException("A jump requires a pending trajectory.");
        }
        Vector3 start = actor.JumpFrom;
        Vector3 end = actor.JumpTo;
        int x = ((int)start.X * (total - tick) + (int)end.X * tick) / total;
        int z = ((int)start.Z * (total - tick) + (int)end.Z * tick) / total;
        int y = (int)start.Y + tick * ((int)end.Y - (int)start.Y) / total - 8 * tick * (total - tick);
        actor.Place(new Vector3(x, y, z));
        return tick == total ? EventResult.Continue : EventResult.Retry;
    }

    private void Turn(FieldActor actor, int target, int speed)
    {
        int delta = ((target - actor.Direction + 128) & 255) - 128;
        if (delta == 0)
        {
            return;
        }
        int clip = delta < 0 ? actor.TurnLeft : actor.TurnRight;
        int frames = AnimationLength(clip);
        int duration = (frames * 16 / (speed == 0 ? 16 : speed)) * Math.Min(Math.Abs(delta), 64) / 64;
        actor.Flags |= 128;
        actor.TurnTarget = target & 255;
        actor.TurnDelta = delta;
        actor.TurnRemaining = actor.TurnDuration = Math.Max(1, duration);
        if (duration > 5)
        {
            actor.Animation.Mode = 0;
            actor.Animation.First = 0;
            actor.Animation.Last = 255;
            actor.Animation.Start(clip, frames);
            actor.Animation.Speed = frames * 16 / duration;
        }
    }

    private void SetPathing(FieldActor actor, bool enabled)
    {
        actor.Pathing = enabled;
        if (!enabled)
        {
            actor.Place(actor.Position);
        }
    }

    private bool IsPlayer(FieldActor actor)
    {
        return State.Actors.GetValueOrDefault(Machine.ControlId) == actor;
    }

    private static void ResetWalk(FieldActor actor)
    {
        actor.LastDistance = float.MaxValue;
        actor.WalkApproaching = false;
        actor.WalkDirectionLocked = false;
        actor.WalkPitch = 0;
    }

    private static void BeginWalk(FieldActor actor)
    {
        ResetWalk(actor);
        // Movement and animation commands share a repeat counter. A value of
        // zero moves once, while 255 keeps the event on this instruction.
        actor.Animation.Repeats = byte.MaxValue;
    }

    private EventResult Walk(FieldActor actor, float x, float z, FieldActor? follow = null, bool slide = false, float? y = null)
    {
        Vector3 target = new(x, y ?? actor.Position.Y, z);
        Vector3 offset = target - actor.Position;
        float distance = offset.Length();
        bool arrived = distance < actor.Speed || distance == 0;
        bool passed = actor.WalkApproaching && distance > actor.LastDistance;
        Vector3 step = WalkStep(actor, offset, slide, y.HasValue);
        Vector3 proposed = arrived ? target : actor.Position + step;
        FieldActor? contact = FindContact(actor, proposed, 0, out _);
        if (contact == null)
        {
            Move(actor, proposed);
        }

        if (actor.Animation.Repeats is > 0 and < byte.MaxValue)
        {
            actor.Animation.Repeats--;
        }
        bool complete = follow == null ? actor.Animation.Repeats == 0 : contact == follow;
        if (complete || arrived || passed)
        {
            ResetWalk(actor);
            return EventResult.Yield;
        }

        if (actor.LastDistance != float.MaxValue && distance < actor.LastDistance)
        {
            actor.WalkApproaching = true;
        }
        actor.LastDistance = distance;
        return EventResult.Retry;
    }

    private static Vector3 WalkStep(FieldActor actor, Vector3 offset, bool slide, bool vertical)
    {
        int heading = actor.Direction * 16 + actor.WalkRemainder;
        int maximumTurn = actor.WalkTurnSpeed * 8;
        if (!actor.WalkDirectionLocked && (offset.X != 0 || offset.Z != 0))
        {
            int target = Angle(offset.X, offset.Z);
            if (slide)
            {
                heading = target;
            }
            else
            {
                int difference = SignedAngle(target - heading);
                actor.WalkDirectionLocked = difference == 0;
                heading += Math.Clamp(difference, -maximumTurn, maximumTurn);
                SetFacing(actor, heading);
            }
        }

        if (vertical)
        {
            int pitch = Angle(-offset.Y, -MovementGeometry.Horizontal(offset).Length());
            actor.WalkPitch += Math.Clamp(SignedAngle(pitch - actor.WalkPitch), -maximumTurn, maximumTurn);
        }
        const double radians = Math.PI / 2048;
        double elevation = vertical ? actor.WalkPitch * radians : 0;
        double speed = actor.Speed * Math.Cos(elevation);
        return new Vector3((float)Math.Round(-Math.Sin(heading * radians) * speed), (float)Math.Round(actor.Speed * Math.Sin(elevation)), (float)Math.Round(-Math.Cos(heading * radians) * speed));
    }

    private static int SignedAngle(int angle) => ((angle + 2048) & 4095) - 2048;

    private static void SetFacing(FieldActor actor, int angle)
    {
        actor.Direction = (angle >> 4) & 255;
        actor.WalkRemainder = angle & 15;
    }

    private bool Move(FieldActor actor, Vector3 target)
    {
        Vector3 start = actor.Position;
        if (!actor.Pathing || Walkmesh == null)
        {
            actor.Place(target);
            return start != actor.Position;
        }

        bool player = IsPlayer(actor);
        // During a cutscene the walk command owns the trajectory. Sample
        // floor height where the path crosses the active mesh without
        // introducing a lateral controller push into the scripted bearing.
        if (actor.Triangle < 0 || !State.UserControl)
        {
            if (Walkmesh.TryLocate(target.X, target.Z, out FieldLocation entry, target.Y, State.AttributeMask, player))
            {
                actor.Place(entry.Position, entry);
            }
            else
            {
                // Scripted entrances can begin outside the active floors.
                actor.Place(target);
            }
            return start != actor.Position;
        }

        FieldLocation from = new(actor.Triangle, actor.Floor, start);
        Vector2 delta = MovementGeometry.Horizontal(target - start);
        if (!MovementGeometry.TryMove(Walkmesh, from, delta, actor.Size * 4, out FieldLocation location, State.AttributeMask, player))
        {
            return false;
        }
        actor.Place(location.Position, location);
        return actor.Position != start;
    }

    private void CalculateExit(FieldActor region)
    {
        if (region.Region.Length < 2)
        {
            throw new InvalidDataException("A field exit requires an edge with two endpoints.");
        }
        Vector2 point = MovementGeometry.ExitPoint(region.Region[0], region.Region[1], Actor(Machine.ControlId).Position);
        Progress.ExitX = (int)point.X;
        Progress.ExitZ = (int)point.Y;
    }

    private void StartExit()
    {
        BeginWalk(Actor(Machine.ControlId));
        State.UserControl = false;
        State.WalkingToExit = true;
        foreach (FieldActor actor in State.Actors.Values)
        {
            actor.Flags |= 6;
        }
    }
}
