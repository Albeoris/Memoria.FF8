using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>Field movement and contact queries in the event coordinate system.</summary>
public static class MovementGeometry
{
    public static bool TryMove(FieldWalkmesh mesh, FieldLocation from, Vector2 displacement, float radius, out FieldLocation location, byte mask = 255, bool player = true, bool scripted = false)
    {
        Vector2 target = Horizontal(from.Position) + displacement;
        bool landed = mesh.TryMove(from, target.X, target.Y, out location, mask, player);
        if (!landed)
        {
            if (!scripted || (uint)from.TriangleIndex >= mesh.Triangles.Count)
            {
                return false;
            }

            // Even when a stride leaves the triangle, the radius pass still
            // operates on the proposed endpoint. It may reach a nearby floor
            // around a concave corner or push the actor back inside a wall.
            // The adjacency search disambiguates overlapping floors. A unique
            // landing can be several edges away around a shared vertex.
            if (mesh.TryLocate(target.X, target.Y, out FieldLocation landing, out int candidates, from.Position.Y, mask, player) &&
                (candidates == 1 || TouchesFloor(mesh, from.TriangleIndex, landing.TriangleIndex, mask, player, 3)))
            {
                location = landing;
                landed = true;
            }
        }
        if (radius <= 0)
        {
            return landed;
        }

        // A disc may touch a wall belonging to another connected triangle.
        // Overlapping floors must not contribute walls to this floor.
        Queue<int> pending = new();
        HashSet<int> visited = [location.TriangleIndex];
        pending.Enqueue(location.TriangleIndex);
        HashSet<Vector2> sides = [];
        HashSet<Vector2> corners = [];
        while (pending.TryDequeue(out int index))
        {
            (Vector3 a, Vector3 b, Vector3 c) = mesh.GetTriangle(index);
            FieldIndices neighbors = mesh.Triangles[index].Neighbors;
            CheckEdge(Horizontal(c), Horizontal(a), Horizontal(b), neighbors.A);
            CheckEdge(Horizontal(a), Horizontal(b), Horizontal(c), neighbors.B);
            CheckEdge(Horizontal(b), Horizontal(c), Horizontal(a), neighbors.C);
        }

        // Prefer the normal of a side over the endpoint shared by adjacent sides.
        HashSet<Vector2> corrections = sides.Count > 0 ? sides : corners;
        if (corrections.Count == 0)
        {
            return landed;
        }
        Vector2 correction = Vector2.Zero;
        foreach (Vector2 offset in corrections)
        {
            correction += offset;
        }
        target += correction / corrections.Count;
        // Wall clearance is a second displacement from the proposed footfall.
        FieldLocation origin = scripted ? location : from;
        return mesh.TryMove(origin, target.X, target.Y, out location, mask, player);

        void CheckEdge(Vector2 start, Vector2 end, Vector2 interior, int neighbor)
        {
            Vector2 edge = end - start;
            float length = edge.LengthSquared();
            if (length == 0)
            {
                return;
            }
            float t = Vector2.Dot(target - start, edge) / length;
            Vector2 nearest = start + Math.Clamp(t, 0, 1) * edge;
            Vector2 offset = target - nearest;
            float distance = offset.LengthSquared();
            if (distance >= radius * radius)
            {
                return;
            }

            if (neighbor >= 0 && mesh.Triangles[neighbor].IsWalkable(mask, player))
            {
                if (visited.Add(neighbor))
                {
                    pending.Enqueue(neighbor);
                }
                return;
            }

            if (t is < 0 or > 1)
            {
                corners.Add(offset * (radius / MathF.Sqrt(distance) - 1));
                return;
            }
            Vector2 normal = Vector2.Normalize(new Vector2(-edge.Y, edge.X));
            if (Vector2.Dot(normal, interior - start) < 0)
            {
                normal = -normal;
            }
            sides.Add(radius * normal - offset);
        }
    }

    private static bool TouchesFloor(FieldWalkmesh mesh, int source, int destination, byte mask, bool player, int depth)
    {
        if (depth == 0 || (uint)source >= mesh.Triangles.Count)
        {
            return false;
        }
        FieldIndices edges = mesh.Triangles[source].Neighbors;
        return Connected(edges.A) || Connected(edges.B) || Connected(edges.C);

        bool Connected(int neighbor)
        {
            return neighbor >= 0 && mesh.Triangles[neighbor].IsWalkable(mask, player) && (neighbor == destination || TouchesFloor(mesh, neighbor, destination, mask, player, depth - 1));
        }
    }

    public static bool CanCollide(FieldActor actor, bool player, FieldActor other, bool otherIsPlayer)
    {
        int ignoresOther = otherIsPlayer ? 2 : 4;
        int ignoresActor = player ? 2 : 4;
        return (actor.Flags & ignoresOther) == 0 || (other.Flags & ignoresActor) == 0;
    }

    public static float ContactDistanceSquared(Vector3 position, Vector3 other, float radius)
    {
        Vector3 delta = other - position;
        if (Math.Abs(delta.Y) >= 400 || Math.Abs(delta.X) >= 2048 || Math.Abs(delta.Z) >= 2048)
        {
            return float.PositiveInfinity;
        }
        return Horizontal(delta).LengthSquared() - radius * radius;
    }

    public static Vector2 ExitPoint(Vector2 start, Vector2 end, Vector3 player)
    {
        // The script exposes the projection rounded in 8-bit fixed point.
        Vector2 axis = end - start;
        Vector2 relative = Horizontal(player) - start;
        int denominator = (int)axis.LengthSquared() >> 8;
        int projection = (int)(relative.X * axis.X) + (int)(relative.Y * axis.Y);
        int fraction = denominator == 0 ? 0 : Math.Clamp(projection / denominator, 0, 256);
        return start + new Vector2((int)axis.X * fraction >> 8, (int)axis.Y * fraction >> 8);
    }

    internal static Vector2 Horizontal(Vector3 position) => new(position.X, position.Z);
}
