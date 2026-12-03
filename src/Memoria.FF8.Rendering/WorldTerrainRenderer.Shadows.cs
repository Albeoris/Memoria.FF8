using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.CompilerServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Rendering;

public sealed partial class WorldTerrainRenderer
{
    private readonly ConditionalWeakTable<WorldSegment, TerrainShadowBounds> terrainShadowBounds = new();
    private readonly ConditionalWeakTable<WorldSegment, TerrainShadowReceiverIndex> terrainShadowIndices = new();

    private readonly record struct TerrainShadowReceiver(WorldSegment Segment, Vector3 Offset, (Vector2 Minimum, Vector2 Maximum)? Bounds = null);

    private void DrawWorldShadows(IReadOnlyList<NativeWorldShadowDraw>? shadows, List<TerrainShadowReceiver>? receivers)
    {
        if (shadows is null)
        {
            return;
        }
        foreach (NativeWorldShadowDraw shadow in shadows)
        {
            WorldShadowGeometry geometry = WorldShadowPresentation.Create(shadow, assets.ReadNativeContactShape(shadow.ShapeId));
            PixelImage texture = assets.ReadNativeSectionTexture(38, geometry.TextureMember);
            if (shadow.ShapeId == 1 && receivers is not null)
            {
                DrawTerrainShadow(geometry, texture, receivers);
                continue;
            }
            foreach (WorldShadowTriangle triangle in geometry.Triangles)
            {
                Vertex Convert(WorldShadowVertex vertex)
                {
                    return new(vertex.Position / 16, vertex.Uv);
                }
                Draw(Convert(triangle.A), Convert(triangle.B), Convert(triangle.C), texture, true, TriangleBlend.Subtract);
            }
        }
    }

    private void DrawTerrainShadow(WorldShadowGeometry geometry, PixelImage texture, List<TerrainShadowReceiver> receivers)
    {
        // The allocation supplies the footprint, but its selected ground is only one
        // height sample. Clip the footprint to each opaque receiver in the X/Z plane.
        foreach (WorldShadowTriangle footprint in geometry.Triangles)
        {
            Vector2 a = Horizontal(footprint.A.Position / 16);
            Vector2 b = Horizontal(footprint.B.Position / 16);
            Vector2 c = Horizontal(footprint.C.Position / 16);
            Vector2 minimum = Vector2.Min(a, Vector2.Min(b, c));
            Vector2 maximum = Vector2.Max(a, Vector2.Max(b, c));
            foreach (TerrainShadowReceiver entry in receivers)
            {
                if (entry.Bounds is { } bounds && !ShadowBoundsOverlap(minimum, maximum, bounds.Minimum, bounds.Maximum))
                {
                    continue;
                }
                IReadOnlyList<WorldTriangle> triangles = entry.Segment.Triangles;
                if (triangles is ImmutableArray<WorldTriangle>)
                {
                    Vector2 offset = Horizontal(entry.Offset);
                    if (entry.Bounds is null)
                    {
                        TerrainShadowBounds coarse = terrainShadowBounds.GetValue(entry.Segment, static segment => new(segment.Triangles));
                        if (!ShadowBoundsOverlap(minimum, maximum, coarse.Minimum + offset, coarse.Maximum + offset))
                        {
                            continue;
                        }
                    }
                    TerrainShadowReceiverIndex index = terrainShadowIndices.GetValue(entry.Segment, static segment => new(segment.Triangles));
                    if (index.Root >= 0)
                    {
                        DrawIndexedTerrainShadow(index, index.Root, entry, offset, footprint, a, b, c, minimum, maximum, texture);
                    }
                    continue;
                }

                for (int index = 0; index < triangles.Count; index++)
                {
                    WorldTriangle receiver = triangles[index];
                    if (!receiver.Transparent)
                    {
                        DrawTerrainShadowTriangle(footprint, receiver, entry.Offset, a, b, c, minimum, maximum, texture);
                    }
                }
            }
        }
    }

    private void DrawIndexedTerrainShadow(TerrainShadowReceiverIndex index, int nodeIndex, TerrainShadowReceiver entry, Vector2 offset, WorldShadowTriangle footprint, Vector2 a, Vector2 b, Vector2 c, Vector2 minimum, Vector2 maximum, PixelImage texture)
    {
        TerrainShadowNode node = index.Nodes[nodeIndex];
        // Translate cached extrema in the same order as the original vertex arithmetic.
        if (!ShadowBoundsOverlap(minimum, maximum, node.Minimum + offset, node.Maximum + offset))
        {
            return;
        }
        if (node.Triangle >= 0)
        {
            WorldTriangle receiver = entry.Segment.Triangles[node.Triangle];
            Vector2 p = Horizontal(receiver.A / 16 + entry.Offset);
            Vector2 q = Horizontal(receiver.B / 16 + entry.Offset);
            Vector2 r = Horizontal(receiver.C / 16 + entry.Offset);
            ClipTerrainShadowTriangle(footprint, receiver, entry.Offset, a, b, c, p, q, r, texture);
            return;
        }
        DrawIndexedTerrainShadow(index, node.Left, entry, offset, footprint, a, b, c, minimum, maximum, texture);
        DrawIndexedTerrainShadow(index, node.Right, entry, offset, footprint, a, b, c, minimum, maximum, texture);
    }

    private void DrawTerrainShadowTriangle(WorldShadowTriangle footprint, WorldTriangle receiver, Vector3 offset, Vector2 a, Vector2 b, Vector2 c, Vector2 minimum, Vector2 maximum, PixelImage texture)
    {
        Vector2 p = Horizontal(receiver.A / 16 + offset);
        Vector2 q = Horizontal(receiver.B / 16 + offset);
        Vector2 r = Horizontal(receiver.C / 16 + offset);
        Vector2 receiverMinimum = Vector2.Min(p, Vector2.Min(q, r));
        Vector2 receiverMaximum = Vector2.Max(p, Vector2.Max(q, r));
        if (!ShadowBoundsOverlap(minimum, maximum, receiverMinimum, receiverMaximum))
        {
            return;
        }
        ClipTerrainShadowTriangle(footprint, receiver, offset, a, b, c, p, q, r, texture);
    }

    private void ClipTerrainShadowTriangle(WorldShadowTriangle footprint, WorldTriangle receiver, Vector3 offset, Vector2 a, Vector2 b, Vector2 c, Vector2 p, Vector2 q, Vector2 r, PixelImage texture)
    {
        float area = Cross(q - p, r - p);
        if (area == 0)
        {
            return;
        }

        Span<Vector2> input = stackalloc Vector2[6];
        Span<Vector2> output = stackalloc Vector2[6];
        input[0] = a;
        input[1] = b;
        input[2] = c;
        int count = ClipShadow(input[..3], output, p, q, MathF.Sign(area));
        count = ClipShadow(output[..count], input, q, r, MathF.Sign(area));
        count = ClipShadow(input[..count], output, r, p, MathF.Sign(area));
        if (count < 3)
        {
            return;
        }

        Vector3 first = TerrainPoint(receiver.A, offset);
        Vector3 second = TerrainPoint(receiver.B, offset);
        Vector3 third = TerrainPoint(receiver.C, offset);
        float footprintArea = Cross(b - a, c - a);
        Vertex Project(Vector2 point)
        {
            Vector2 local = point - p;
            float u = Cross(local, r - p) / area;
            float v = Cross(q - p, local) / area;
            // Interpolate the already curved terrain plane and lift it slightly for depth precision.
            float height = first.Y + (second.Y - first.Y) * u + (third.Y - first.Y) * v + 1f / 256;
            local = point - a;
            u = Cross(local, c - a) / footprintArea;
            v = Cross(b - a, local) / footprintArea;
            Vector2 uv = footprint.A.Uv + (footprint.B.Uv - footprint.A.Uv) * u + (footprint.C.Uv - footprint.A.Uv) * v;
            return new(new Vector3(point.X, height, point.Y), uv);
        }

        Vertex origin = Project(output[0]);
        for (int index = 2; index < count; index++)
        {
            Draw(origin, Project(output[index - 1]), Project(output[index]), texture, true, TriangleBlend.Subtract);
        }
    }

    private sealed class TerrainShadowBounds
    {
        public readonly Vector2 Minimum;
        public readonly Vector2 Maximum;

        public TerrainShadowBounds(IReadOnlyList<WorldTriangle> triangles)
        {
            Vector2 minimum = new(float.PositiveInfinity);
            Vector2 maximum = new(float.NegativeInfinity);
            foreach (WorldTriangle triangle in triangles)
            {
                if (triangle.Transparent)
                {
                    continue;
                }
                Vector2 a = Horizontal(triangle.A);
                Vector2 b = Horizontal(triangle.B);
                Vector2 c = Horizontal(triangle.C);
                minimum = Vector2.Min(minimum, Vector2.Min(a, Vector2.Min(b, c)));
                maximum = Vector2.Max(maximum, Vector2.Max(a, Vector2.Max(b, c)));
            }
            Minimum = minimum / 16;
            Maximum = maximum / 16;
        }
    }

    private readonly record struct TerrainShadowNode(Vector2 Minimum, Vector2 Maximum, int Triangle, int Left = -1, int Right = -1);

    private sealed class TerrainShadowReceiverIndex
    {
        public readonly List<TerrainShadowNode> Nodes;
        public readonly int Root;

        public TerrainShadowReceiverIndex(IReadOnlyList<WorldTriangle> triangles)
        {
            Nodes = new(triangles.Count * 2);
            Root = Build(triangles, 0, triangles.Count);
        }

        private int Build(IReadOnlyList<WorldTriangle> triangles, int start, int end)
        {
            TerrainShadowNode node;
            if (start == end)
            {
                return -1;
            }
            if (start + 1 == end)
            {
                WorldTriangle triangle = triangles[start];
                if (triangle.Transparent)
                {
                    return -1;
                }
                Vector2 a = Horizontal(triangle.A / 16);
                Vector2 b = Horizontal(triangle.B / 16);
                Vector2 c = Horizontal(triangle.C / 16);
                node = new(Vector2.Min(a, Vector2.Min(b, c)), Vector2.Max(a, Vector2.Max(b, c)), start);
            }
            else
            {
                // Split contiguous source ranges so visiting left first retains native draw order.
                int middle = start + (end - start) / 2;
                int left = Build(triangles, start, middle);
                int right = Build(triangles, middle, end);
                if (left < 0 || right < 0)
                {
                    return Math.Max(left, right);
                }
                TerrainShadowNode first = Nodes[left];
                TerrainShadowNode second = Nodes[right];
                node = new(Vector2.Min(first.Minimum, second.Minimum), Vector2.Max(first.Maximum, second.Maximum), -1, left, right);
            }
            Nodes.Add(node);
            return Nodes.Count - 1;
        }
    }

    private static int ClipShadow(ReadOnlySpan<Vector2> input, Span<Vector2> output, Vector2 start, Vector2 end, float winding)
    {
        if (input.IsEmpty)
        {
            return 0;
        }
        int count = 0;
        Vector2 edge = end - start;
        Vector2 previous = input[^1];
        float previousSide = winding * Cross(edge, previous - start);
        foreach (Vector2 current in input)
        {
            float side = winding * Cross(edge, current - start);
            if ((previousSide < 0 && side > 0) || (previousSide > 0 && side < 0))
            {
                output[count++] = Vector2.Lerp(previous, current, previousSide / (previousSide - side));
            }
            if (side >= 0)
            {
                output[count++] = current;
            }
            previous = current;
            previousSide = side;
        }
        return count;
    }

    private static bool ShadowBoundsOverlap(Vector2 minimum, Vector2 maximum, Vector2 receiverMinimum, Vector2 receiverMaximum)
    {
        return !(receiverMinimum.X >= maximum.X || receiverMaximum.X <= minimum.X || receiverMinimum.Y >= maximum.Y || receiverMaximum.Y <= minimum.Y);
    }

    private static Vector2 Horizontal(Vector3 point)
    {
        return new(point.X, point.Z);
    }

    private static float Cross(Vector2 first, Vector2 second)
    {
        return first.X * second.Y - first.Y * second.X;
    }
}
