using System.Numerics;
using Memoria.FF9.Events;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    public event Action<int, int>? Interaction;

    private void UpdatePlayer()
    {
        FieldActor player = Actor(Machine.ControlId);
        Vector2 direction = new(input.X, input.Z);
        if (direction != Vector2.Zero)
        {
            int speed = State.DashEnabled && (input.Buttons & CancelButton) != 0 ? 60 : 30;
            Vector2 delta = Vector2.Normalize(direction) * speed;
            player.Direction = (Angle(delta.X, delta.Y) >> 4) & 255;
            player.Speed = speed;
            if (Move(player, delta, true))
            {
                Progress.Steps++;
            }
        }

        Vector2 position = new(player.Position.X, player.Position.Z);
        bool confirmed = (input.Buttons & ~State.LastButtons & ConfirmButton) != 0;
        if (confirmed && TryInteract(position, player, 3))
        {
            return;
        }
        TryInteract(position, player, 2);
    }

    private bool TryInteract(Vector2 position, FieldActor player, int tag)
    {
        EventObject? contact = null;
        EventObject? region = null;
        float nearest = float.MaxValue;
        foreach (EventObject item in Machine.Objects)
        {
            if (item.Id == Machine.ControlId || !item.HasTag(tag) || item.Kind is not (EventObjectKind.Region or EventObjectKind.Actor))
            {
                continue;
            }

            FieldActor other = Actor(item.Id);
            if (item.Kind == EventObjectKind.Region)
            {
                if (region == null && InRegion(other.Region, position))
                {
                    region = item;
                }
                continue;
            }

            if ((other.Flags & (tag == 3 ? 8 : 2)) != 0)
            {
                continue;
            }
            int range = tag == 3 ? player.TalkRadius + other.TalkRadius : player.CollisionRadius + other.CollisionRadius;
            Vector3 offset = other.Position - player.Position;
            float distance = offset.Length();
            if (distance >= nearest || distance >= 4 * range + other.Speed + 60)
            {
                continue;
            }
            int bearing = ((Angle(offset.X, offset.Z) - player.Direction * 16 + 2048) & 4095) - 2048;
            if (tag == 3 && Math.Abs(bearing) >= 1024)
            {
                continue;
            }
            State.CollisionAngle = bearing;
            nearest = distance;
            contact = item;
        }

        EventObject? target = contact ?? region;
        if (target != null && Machine.Request(target.Id, tag))
        {
            Interaction?.Invoke(target.Id, tag);
            return true;
        }
        return false;
    }

    internal static bool InRegion(Vector2[] vertices, Vector2 point)
    {
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector2 a = vertices[i];
            Vector2 b = vertices[(i + 1) % vertices.Length];
            Vector2 c = vertices[(i + 2) % vertices.Length];
            float area = Cross(b - a, c - a);
            if (area != 0 && Cross(b - a, point - a) * area >= 0 && Cross(c - b, point - b) * area >= 0 && Cross(a - c, point - c) * area >= 0)
            {
                return true;
            }
        }
        return false;

        static float Cross(Vector2 a, Vector2 b) => a.X * b.Y - a.Y * b.X;
    }
}
