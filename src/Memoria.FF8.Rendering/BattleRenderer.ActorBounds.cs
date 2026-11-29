using System.Numerics;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private readonly Dictionary<string, Vector4> actorBounds = [];

    /// <summary>Last rendered body bounds in output pixels, as left, top, right and bottom.</summary>
    public bool TryGetActorBounds(string actorId, out Vector4 bounds) => actorBounds.TryGetValue(actorId, out bounds);

    private void ObserveActorTriangle(string? actorId, in PrimitiveVertex a, in PrimitiveVertex b, in PrimitiveVertex c)
    {
        if (actorId is null)
        {
            return;
        }
        // Submitted triangles already passed the finite-area check.
        Vector2 first = new(a.X, a.Y);
        Vector2 second = new(b.X, b.Y);
        Vector2 third = new(c.X, c.Y);
        Vector2 minimum = Vector2.Min(first, Vector2.Min(second, third));
        Vector2 maximum = Vector2.Max(first, Vector2.Max(second, third));
        ExpandActorBounds(actorId, new(minimum.X, minimum.Y, maximum.X, maximum.Y));
    }

    private void ObserveActorPoint(string actorId, Vector2 point)
    {
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y))
        {
            return;
        }
        ExpandActorBounds(actorId, new(point.X, point.Y, point.X, point.Y));
    }

    private void ExpandActorBounds(string actorId, Vector4 added)
    {
        ref Vector4 bounds = ref CollectionsMarshal.GetValueRefOrAddDefault(actorBounds, actorId, out bool exists);
        bounds = exists ? new(Math.Min(bounds.X, added.X), Math.Min(bounds.Y, added.Y), Math.Max(bounds.Z, added.Z), Math.Max(bounds.W, added.W)) : added;
    }
}
