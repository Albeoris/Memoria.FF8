using System.Numerics;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    public event Action<int, int>? Interaction;

    private float UpdatePlayer()
    {
        FieldActor player = Actor(Machine.ControlId);
        Vector3 start = player.Position;
        Vector2 inputDirection = new(input.X, input.Z);
        PlayerContact contact = State.Contact;
        if (inputDirection != Vector2.Zero)
        {
            Vector2 direction = Vector2.Normalize(inputDirection);
            bool dash = State.DashEnabled && Configuration.IsRunning(input.Buttons);
            player.Speed = dash ? 60 : 30;
            bool moved = false;
            for (int step = 0; step < (dash ? 2 : 1); step++)
            {
                int facing = player.Direction * 16 + player.WalkRemainder;
                int turn = SignedAngle(Angle(input.X, input.Z) - facing);
                SetFacing(player, facing + (int)Math.Round(turn * 0.4f));
                Vector3 target = player.Position + new Vector3(direction.X * 30, 0, direction.Y * 30);
                moved |= MovePlayer(player, target, ref contact);
            }
            if (moved)
            {
                Progress.Steps++;
            }
        }
        else
        {
            contact = contact.Advance(false);
        }
        State.Contact = contact;
        float distance = Vector3.Distance(start, player.Position);

        int action = input.Buttons & ~State.LastButtons & (ConfirmButton | SpecialButton);
        FieldActor? talk = FindContact(player, player.Position, 3, out int talkId);
        if (talk != null)
        {
            int angle = TalkAngle(player, talk);
            State.CollisionAngle = angle;
            if (action != 0 && Math.Abs(angle) < 1024 && Talk(talkId, action))
            {
                return distance;
            }
        }
        if (FindContact(player, player.Position, 2, out int contactId) is not null)
        {
            Interact(contactId, 2);
        }

        Vector2 position = MovementGeometry.Horizontal(player.Position);
        if (action != 0 && TalkRegion(player) is { } region && Talk(region.Id, action))
        {
            return distance;
        }
        if (FindRegion(position, 2) is { } contactRegion)
        {
            Interact(contactRegion.Id, 2);
        }
        return distance;
    }

    private bool Talk(int id, int action)
    {
        return action == SpecialButton && Interact(id, 8) || Interact(id, 3);
    }

    private EventObject? TalkRegion(FieldActor player)
    {
        EventObject? region = FindRegion(MovementGeometry.Horizontal(player.Position), 3);
        // A card player behind a counter may be addressed through a polygon. Unbound opponents have no facing test.
        if (region != null && region.HasTag(8) && resources.Catalog.RegionSpeakers.TryGetValue(Field.Id * 1000 + region.Id, out int id) &&
            State.Actors.TryGetValue(id, out FieldActor? speaker) && Math.Abs(TalkAngle(player, speaker)) >= 880)
        {
            return null;
        }
        return region;
    }

    private int TalkAngle(FieldActor player, FieldActor talk)
    {
        Vector3 offset = talk.Position - player.Position;
        return SignedAngle(Angle(offset.X, offset.Z) - player.Direction * 16 - player.WalkRemainder);
    }

    internal bool TryPlayerLocation(FieldActor actor, out FieldLocation location)
    {
        location = new FieldLocation(actor.Triangle, actor.Floor, actor.Position);
        if (!actor.Pathing || Walkmesh == null)
        {
            return false;
        }
        return actor.Triangle >= 0 || Walkmesh.TryLocate(actor.Position.X, actor.Position.Z, out location, actor.Position.Y, State.AttributeMask);
    }

    private bool MovePlayer(FieldActor actor, Vector3 target, ref PlayerContact contact)
    {
        if (!TryPlayerLocation(actor, out FieldLocation from))
        {
            return ResolveContacts(actor, actor.Position, ref target, ref contact) && Move(actor, target);
        }
        target.Y = from.Position.Y;
        if (!TryPlayerStep(actor, from, target, ref contact, out FieldLocation location))
        {
            return false;
        }
        actor.Place(location.Position, location);
        return true;
    }

    internal bool TryPlayerStep(FieldActor actor, FieldLocation from, Vector3 target, out FieldLocation location)
    {
        PlayerContact contact = State.Contact;
        return TryPlayerStep(actor, from, target, ref contact, out location);
    }

    internal bool TryPlayerStep(FieldActor actor, FieldLocation from, Vector3 target, ref PlayerContact contact, out FieldLocation location)
    {
        location = from;
        if (Walkmesh == null || !ResolveContacts(actor, from.Position, ref target, ref contact))
        {
            return false;
        }
        if (from.TriangleIndex < 0)
        {
            return Walkmesh.TryLocate(target.X, target.Z, out location, target.Y, State.AttributeMask);
        }
        Vector2 delta = MovementGeometry.Horizontal(target - from.Position);
        return MovementGeometry.TryMove(Walkmesh, from, delta, actor.Size * 4, out location, State.AttributeMask) && location.Position != from.Position;
    }

    private bool ResolveContacts(FieldActor actor, Vector3 start, ref Vector3 target, ref PlayerContact contact)
    {
        FieldActor? other = FindContact(actor, target, 0, out _);
        if (other == null)
        {
            contact = contact.Advance(false);
            return true;
        }

        bool fixedObstacle = (other.Flags & 16) != 0;
        if (fixedObstacle)
        {
            contact = default;
        }

        Vector2 separation = MovementGeometry.Horizontal(target - other.Position);
        Vector2 previous = MovementGeometry.Horizontal(start - other.Position);
        bool approaching = separation.LengthSquared() < previous.LengthSquared();
        bool pass = contact.Timer < 0;
        contact = contact.Advance(approaching && !fixedObstacle);
        if (pass || !approaching)
        {
            return true;
        }
        if (separation == Vector2.Zero)
        {
            return false;
        }

        Vector2 outward = Vector2.Normalize(separation) * (4 * (actor.Size + other.CollisionRadius));
        target = new Vector3(other.Position.X + outward.X, target.Y, other.Position.Z + outward.Y);
        return FindContact(actor, target, 0, out _) == null;
    }

    internal FieldActor? FindContact(FieldActor mover, Vector3 position, int tag, out int targetId)
    {
        bool player = IsPlayer(mover);
        bool talk = tag == 3;
        float best = 0;
        FieldActor? contact = null;
        targetId = -1;
        foreach (EventObject item in Machine.Objects)
        {
            if (item.Kind != EventObjectKind.Actor || tag != 0 && !item.HasTag(tag))
            {
                continue;
            }

            FieldActor other = Actor(item.Id);
            if (other == mover || (talk ? (other.Flags & 8) != 0 : !MovementGeometry.CanCollide(mover, player, other, item.Id == Machine.ControlId)))
            {
                continue;
            }
            int range = ContactRange(mover, other, tag);
            float distance = MovementGeometry.ContactDistanceSquared(position, other.Position, range);
            if (distance < best - 1)
            {
                best = distance;
                targetId = item.Id;
                contact = other;
            }
        }
        return contact;
    }

    private static int ContactRange(FieldActor mover, FieldActor other, int tag)
    {
        int distance = 4 * (tag == 3 ? mover.TalkRadius + other.TalkRadius : mover.CollisionRadius + other.CollisionRadius);
        return tag == 0 ? distance : distance + other.Speed + 60;
    }

    private EventObject? FindRegion(Vector2 position, int tag)
    {
        foreach (EventObject item in Machine.Objects)
        {
            if (item.Kind == EventObjectKind.Region && item.HasTag(tag) && InRegion(Actor(item.Id).Region, position))
            {
                return item;
            }
        }
        return null;
    }

    private bool Interact(int id, int tag)
    {
        if (!Machine.Request(id, tag))
        {
            return false;
        }
        Interaction?.Invoke(id, tag);
        return true;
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
