using System.Numerics;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private static Matrix4x4 Rotation(FieldActor actor)
    {
        float heading = (actor.Direction * 16 + actor.WalkRemainder) * MathF.Tau / 4096;
        return Matrix4x4.CreateRotationX(actor.Pitch * MathF.Tau / 256) * Matrix4x4.CreateRotationY(heading) * Matrix4x4.CreateRotationZ(actor.Roll * MathF.Tau / 256);
    }

    internal static Matrix4x4 Mirror(FieldActor actor)
    {
        // The separate field model retains the source orientation and uses its
        // own fixed scale. Only the translated point is flipped vertically.
        ModelEffect point = actor.Effects.GetValueOrDefault(9);
        Vector3 origin = actor.Position with { Y = -actor.Position.Y };
        origin += 2 * new Vector3(point.A, point.B, point.C);
        return Matrix4x4.CreateScale(-1, -1, 1) * Rotation(actor) * Matrix4x4.CreateTranslation(origin);
    }

    private static int ClipSlice(ReadOnlySpan<CameraSpaceVertex> vertices, Span<CameraSpaceVertex> output, float height, Matrix4x4 camera)
    {
        // Field coordinates are positive down. The script cuts away the part
        // below a horizontal plane, independently of the camera's orientation.
        int count = 0;
        CameraSpaceVertex previous = vertices[^1];
        foreach (CameraSpaceVertex current in vertices)
        {
            bool inside = current.Position.Y <= height;
            if (inside != (previous.Position.Y <= height))
            {
                float t = (height - previous.Position.Y) / (current.Position.Y - previous.Position.Y);
                Vector3 crossing = Vector3.Lerp(previous.Position, current.Position, t);
                output[count++] = new CameraSpaceVertex(Vector3.Transform(crossing, camera), Vector2.Lerp(previous.Uv, current.Uv, t));
            }
            if (inside)
            {
                output[count++] = new CameraSpaceVertex(Vector3.Transform(current.Position, camera), current.Uv);
            }
            previous = current;
        }
        return count;
    }
}
