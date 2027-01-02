using System.Numerics;

namespace Memoria.FF8.Rendering;

internal static class Ff9Shadow
{
    internal static readonly Vector3[] Corners = [new(-1, 0, -1), new(1, 0, -1), new(1, 0, 1), new(-1, 0, 1)];
    internal static readonly Vector2[] Uvs = [Vector2.UnitY, Vector2.One, Vector2.UnitX, Vector2.Zero];
    internal static readonly int[] Indices = [0, 1, 2, 0, 2, 3];
}
