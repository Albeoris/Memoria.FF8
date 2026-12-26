using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    private FieldTriangle[] triangles = [];

    private void RestoreWalkmesh()
    {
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

    private void Turn(FieldActor actor, int target, int speed)
    {
        int delta = ((target - actor.Direction + 128) & 255) - 128;
        if (delta == 0)
        {
            return;
        }
        int clip = delta < 0 ? actor.TurnLeft : actor.TurnRight;
        int frames = resources.ReadAnimation(clip).FrameCount;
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

    private EventResult Walk(FieldActor actor, float x, float z)
    {
        Vector2 delta = new(x - actor.Position.X, z - actor.Position.Z);
        float distance = delta.Length();
        bool arrived = distance < actor.Speed || distance > actor.LastDistance;
        if (distance > 0)
        {
            actor.Direction = (Angle(delta.X, delta.Y) >> 4) & 255;
            Move(actor, delta * Math.Min(1, actor.Speed / distance), false);
        }
        actor.LastDistance = arrived ? float.MaxValue : distance;
        return arrived ? EventResult.Continue : EventResult.Retry;
    }

    private bool Move(FieldActor actor, Vector2 delta, bool player)
    {
        Vector3 target = actor.Position + new Vector3(delta.X, 0, delta.Y);
        if (Walkmesh is { } mesh && actor.Triangle >= 0)
        {
            FieldLocation from = new(actor.Triangle, actor.Floor, actor.Position);
            if (!mesh.TryMove(from, target.X, target.Z, out FieldLocation location, State.AttributeMask, player))
            {
                return false;
            }
            actor.Place(location.Position, location);
        }
        else
        {
            actor.Place(target);
        }
        return true;
    }
}
