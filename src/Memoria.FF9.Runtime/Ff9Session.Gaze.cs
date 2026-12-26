using System.Numerics;
using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public readonly record struct FieldSpeaker(int Actor, int Window);

public sealed partial class Ff9Session
{
    private const int GazeLimit = 640;
    private const int GazeNearSquared = 1000;

    private void AdvanceGaze()
    {
        FieldActor? speaker = State.Speaker is { } speaking ? State.Actors.GetValueOrDefault(speaking.Actor) : null;
        bool closed = State.Speaker is { } last && (!State.Dialogs.TryGetValue(last.Window, out DialogState? dialog) || dialog.Owner != last.Actor);
        foreach (EventObject item in Machine.Objects)
        {
            if (item.Kind != EventObjectKind.Actor || !State.Actors.TryGetValue(item.Id, out FieldActor? actor))
            {
                continue;
            }

            if (actor.Model >= 0 && (actor.FocusFlags != 0 || actor.LookAt.HasValue))
            {
                UpdateGaze(item, actor, speaker);
            }
            if (closed && actor.WatchingSpeaker)
            {
                actor.ReturningGaze = true;
            }
        }
        if (closed)
        {
            State.Speaker = null;
        }
    }

    private void UpdateGaze(EventObject item, FieldActor actor, FieldActor? speaker)
    {
        bool watching = (actor.FocusFlags & 4) != 0 && speaker != null && speaker != actor && HorizontalDistanceSquared(actor, speaker) >= GazeNearSquared;
        bool looking = (actor.FocusFlags & 1) != 0 && !(actor.Sleep > 0 && actor.Animation.Clip == actor.Sleep && actor.Animation.Executing);
        int facing = actor.TurnRemaining > 0 ? actor.TurnTarget * 16 : actor.Direction * 16 + actor.WalkRemainder;
        FieldActor? target = watching ? speaker : looking ? SelectGazeTarget(actor, facing) : null;
        actor.WatchingSpeaker |= watching;
        if (actor.LookAt == null)
        {
            if (target == null || actor.TurnRemaining != 0)
            {
                return;
            }
            actor.LookAt = DefaultGaze(actor);
        }

        Vector3 current = actor.LookAt.Value;
        int previous = Angle(current.X - actor.Position.X, current.Z - actor.Position.Z);
        if (!actor.ReturningGaze && Math.Abs(SignedAngle(previous - facing)) >= GazeLimit + 256)
        {
            actor.LookAt = null;
            return;
        }

        int bearing = target != null ? Angle(target.Position.X - actor.Position.X, target.Position.Z - actor.Position.Z) : previous;
        bool tracking = target != null && Math.Abs(SignedAngle(bearing - facing)) < GazeLimit;
        Vector3 destination;
        if (tracking)
        {
            // The field's Y axis points down. Blend the eye heights in the script's Y-up space.
            int y = (3 * Eye(actor) + Eye(target!)) >> 8;
            destination = target!.Position with { Y = -y };
        }
        else
        {
            if ((watching || looking) && actor.AutoTurn && !actor.ReturningGaze && !actor.Animation.Executing && item.Level > 0)
            {
                Turn(actor, (bearing >> 4) & 255, actor.TurnSpeed);
                item.BeginHostAction();
            }
            destination = DefaultGaze(actor);
        }

        const float speed = 100;
        Vector3 offset = destination - current;
        float distance = offset.Length();
        if (target == null && distance < speed)
        {
            actor.LookAt = null;
            actor.WatchingSpeaker = false;
            actor.ReturningGaze = false;
            return;
        }
        actor.LookAt = current + offset * (speed / Math.Max(speed, distance));

        static int Eye(FieldActor source) => -(int)source.Position.Y * 64 + source.EyeHeight * (byte)source.Scale.Y;
    }

    private FieldActor? SelectGazeTarget(FieldActor actor, int facing)
    {
        FieldActor? best = null;
        float score = 0;
        foreach (FieldActor other in State.Actors.Values)
        {
            if (actor == other || (other.FocusFlags & 2) == 0 || (other.FocusId & actor.FocusTarget) == 0 || Math.Abs(other.Position.Y - actor.Position.Y) >= 400)
            {
                continue;
            }
            float distance = HorizontalDistanceSquared(actor, other);
            if (distance < GazeNearSquared)
            {
                continue;
            }
            int heading = Angle(other.Position.X - actor.Position.X, other.Position.Z - actor.Position.Z);
            int angle = Math.Abs(SignedAngle(heading - facing));
            float candidate = distance - 2000 * 2000 + angle - GazeLimit;
            if (angle < GazeLimit && candidate < score)
            {
                best = other;
                score = candidate;
            }
        }
        return best;
    }

    private static float HorizontalDistanceSquared(FieldActor a, FieldActor b)
    {
        Vector3 delta = b.Position - a.Position;
        return delta.X * delta.X + delta.Z * delta.Z;
    }

    private static Vector3 DefaultGaze(FieldActor actor)
    {
        int relativeHeight = -actor.EyeHeight * (byte)actor.Scale.Y >> 6;
        Vector3 eye = new(0, relativeHeight * (sbyte)actor.Scale.Y / 64f, -500 * (sbyte)actor.Scale.Z / 64f);
        return actor.Position + Vector3.TransformNormal(eye, FieldActorPose.Rotation(actor));
    }
}
