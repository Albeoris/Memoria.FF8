using System.Numerics;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    internal static Matrix4x4 Mirror(FieldActor actor)
    {
        // The separate field model retains the source orientation and uses its
        // own fixed scale. Only the translated point is flipped vertically.
        ModelEffect point = actor.Effects.GetValueOrDefault(9);
        Vector3 origin = actor.Position with { Y = -actor.Position.Y };
        origin += 2 * new Vector3(point.A, point.B, point.C);
        return Matrix4x4.CreateScale(-1, -1, 1) * FieldActorPose.Rotation(actor) * Matrix4x4.CreateTranslation(origin);
    }

    internal readonly record struct FieldVertex(Vector2 Position, float Depth, Vector2 Uv, float Y)
    {
        public bool InFront { get; } = true;

        public Vector4 Tint { get; init; } = Vector4.One;
        public TriangleVertex Vertex(Vector4 color) => new(Position, Depth, 1, Uv, color * Tint);
    }

    internal static int ClipSlice(ReadOnlySpan<FieldVertex> vertices, Span<FieldVertex> output, float height)
    {
        // Positive field Y points down. The fragment program compares this
        // interpolated height to the slice plane after screen projection.
        int count = 0;
        FieldVertex previous = vertices[^1];
        foreach (FieldVertex current in vertices)
        {
            bool inside = current.Y <= height;
            if (inside != (previous.Y <= height))
            {
                float t = (height - previous.Y) / (current.Y - previous.Y);
                Vector2 screen = Vector2.Lerp(previous.Position, current.Position, t);
                float depth = previous.Depth + (current.Depth - previous.Depth) * t;
                output[count++] = new FieldVertex(screen, depth, Vector2.Lerp(previous.Uv, current.Uv, t), height) { Tint = Vector4.Lerp(previous.Tint, current.Tint, t) };
            }
            if (inside)
            {
                output[count++] = current;
            }
            previous = current;
        }
        return count;
    }
}
