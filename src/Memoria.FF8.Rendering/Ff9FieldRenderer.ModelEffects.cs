using System.Numerics;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff9FieldRenderer
{
    private static TriangleMaterial ActorMaterial(PixelImage? image, Vector4 clip, int mode)
    {
        TriangleBlend blend = mode switch
        {
            0 => TriangleBlend.HalfAdd,
            1 or 2 => TriangleBlend.AlphaAdd,
            3 => TriangleBlend.QuarterAdd,
            _ => TriangleBlend.Alpha
        };
        return new TriangleMaterial(image, blend, TriangleDepthComparison.LessEqual, mode != 1, mode is >= 0 and <= 3 ? 0.01f : 0.5f, TriangleSampler.LinearWrap) { ClipRectangle = clip };
    }

    private static Matrix4x4? Mirror(FieldActor actor)
    {
        if (actor.Effects.GetValueOrDefault(8).A == 0)
        {
            return null;
        }

        ModelEffect point = actor.Effects.GetValueOrDefault(9);
        ModelEffect direction = actor.Effects.GetValueOrDefault(10);
        Vector3 normal = new(direction.A, direction.B, direction.C);
        normal = normal.LengthSquared() == 0 ? Vector3.UnitY : Vector3.Normalize(normal);
        Plane plane = new(normal, -Vector3.Dot(normal, new Vector3(point.A, point.B, point.C)));
        return Matrix4x4.CreateReflection(plane);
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
