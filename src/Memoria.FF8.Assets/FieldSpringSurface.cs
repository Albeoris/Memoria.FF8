using System.Numerics;

namespace Memoria.FF8.Assets;

/// <summary>Projects the skinned spring surface out of its colliders at the sampled pose.</summary>
internal sealed class FieldSpringSurface
{
    private const float ContactTolerance = 0.001f;
    private const float Clearance = 0.05f;
    private readonly SurfaceTriangle[] triangles;
    private readonly Triangle[] body;
    private readonly int[] weldedVertices;
    private readonly int[] surfaceVertices;

    private FieldSpringSurface(SurfaceTriangle[] triangles, Triangle[] body, int[] weldedVertices)
    {
        this.triangles = triangles;
        this.body = body;
        this.weldedVertices = weldedVertices;
        var corners = triangles.SelectMany(face => new[] { face.Indices.A, face.Indices.B, face.Indices.C }).ToHashSet();
        surfaceVertices = Enumerable.Range(0, weldedVertices.Length).Where(vertex => corners.Contains(weldedVertices[vertex])).ToArray();
    }

    internal static FieldSpringSurface Create(FieldModel model, IReadOnlyList<FieldSpringBoneJoint> joints, int? center)
    {
        int[] parents = model.GetSpringBoneParents();
        HashSet<int> springBones = joints.Select(joint => joint.Bone).ToHashSet();
        HashSet<int> colliderBones = joints.SelectMany(joint => joint.Colliders).Select(collider => collider.Bone).ToHashSet();
        if (colliderBones.Count == 0)
        {
            throw new InvalidDataException("Spring surface collision requires a collider.");
        }
        // The main-character library can validate attachments before a field supplies its clip bank.
        Vector3[]? positions = null;
        Vector3 interior = default;
        if (center is int centerBone)
        {
            Matrix4x4[] reference = model.ReadPresentationBoneTransforms(0, 0, null, 0, null);
            positions = model.PosePresentationBones(reference, null);
            interior = reference[centerBone].Translation;
        }
        int[] welded = new int[model.Vertices.Count];
        float[] movable = new float[welded.Length];
        bool[] blocks = new bool[welded.Length];
        if (model.EditableOverride is { } edited)
        {
            int offset = 0;
            foreach (EditableMesh mesh in edited.Meshes)
            {
                Dictionary<(Vector3 Position, Vector4 Bones, Vector4 Weights), int> vertices = [];
                foreach (EditableVertex vertex in mesh.Vertices)
                {
                    Vector4 bones = mesh.Skinned ? vertex.Joints : new(mesh.Node, 0, 0, 0);
                    Vector4 weights = mesh.Skinned ? vertex.Weights : Vector4.UnitX;
                    var key = (vertex.Position, bones, weights);
                    vertices.TryAdd(key, offset);
                    welded[offset] = vertices[key];
                    float blockingWeight = 0;
                    for (int influence = 0; influence < 4; influence++)
                    {
                        if (weights[influence] == 0)
                        {
                            continue;
                        }
                        int bone = (int)bones[influence];
                        if (DescendsFrom(bone, springBones))
                        {
                            movable[offset] += weights[influence];
                        }
                        if (DescendsFrom(bone, colliderBones))
                        {
                            blockingWeight += weights[influence];
                        }
                    }
                    blocks[offset] = blockingWeight > 0.5f && movable[offset] == 0;
                    offset++;
                }
            }
        }
        else
        {
            Dictionary<ModelVertex, int> vertices = [];
            for (int index = 0; index < model.Vertices.Count; index++)
            {
                ModelVertex vertex = model.Vertices[index];
                vertices.TryAdd(vertex, index);
                welded[index] = vertices[vertex];
                movable[index] = DescendsFrom(vertex.Bone, springBones) ? 1 : 0;
                blocks[index] = movable[index] == 0 && DescendsFrom(vertex.Bone, colliderBones);
            }
        }
        List<Triangle> body = [];
        HashSet<(int, int, int)> unique = [];
        List<SurfaceTriangle> triangles = [];
        foreach (ModelFace face in model.Faces)
        {
            int[] indices = face.Vertices;
            Add(indices[0], indices[1], indices[2]);
            if (face.Quad)
            {
                Add(indices[1], indices[3], indices[2]);
            }
        }
        if (triangles.Count == 0 || body.Count == 0)
        {
            throw new InvalidDataException("Spring surface collision requires faces attached to the spring joints and to the collider bones.");
        }
        return new(triangles.ToArray(), body.ToArray(), welded);

        bool DescendsFrom(int bone, HashSet<int> roots)
        {
            for (; bone >= 0; bone = parents[bone])
            {
                if (roots.Contains(bone))
                {
                    return true;
                }
            }
            return false;
        }

        void Add(int first, int second, int third)
        {
            int a = welded[first];
            int b = welded[second];
            int c = welded[third];
            bool blocking = blocks[a] && blocks[b] && blocks[c];
            if (a == b || b == c || c == a || !blocking && movable[a] == 0 && movable[b] == 0 && movable[c] == 0)
            {
                return;
            }
            Span<int> sorted = stackalloc[] { a, b, c };
            sorted.Sort();
            if (!unique.Add((sorted[0], sorted[1], sorted[2])))
            {
                return;
            }
            if (positions is not null)
            {
                Vector3 normal = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
                if (normal.LengthSquared() < 1e-8f)
                {
                    return;
                }
                // Native lining and outer cloth can use opposite windings at the same positions.
                Vector3 outward = (positions[a] + positions[b] + positions[c]) / 3 - interior;
                outward.Z = 0;
                if (!blocking && Vector3.Dot(normal, outward) < 0)
                {
                    (b, c) = (c, b);
                }
            }

            if (blocking)
            {
                body.Add(new(a, b, c));
            }
            else
            {
                triangles.Add(new(new(a, b, c), new(movable[a], movable[b], movable[c])));
            }
        }
    }

    internal void Constrain(Vector3[] positions)
    {
        Span<PoseTriangle> obstacles = body.Length <= 512 ? stackalloc PoseTriangle[body.Length] : new PoseTriangle[body.Length];
        for (int i = 0; i < body.Length; i++)
        {
            obstacles[i] = Sample(body[i], positions);
        }

        // Converge shared cloth vertices without moving the attachments or the collision mesh.
        const int passes = 24;
        bool moved = false;
        for (int pass = 0; pass < passes; pass++)
        {
            bool adjusted = false;
            foreach (var face in triangles)
            {
                var indices = face.Indices;
                PoseTriangle cloth = Sample(indices, positions);
                Vector3 ab = cloth.B - cloth.A;
                Vector3 ac = cloth.C - cloth.A;
                Vector3 cross = Vector3.Cross(ab, ac);
                float areaSquared = cross.LengthSquared();
                if (areaSquared < 1e-8f)
                {
                    continue;
                }
                Vector3 normal = cross / MathF.Sqrt(areaSquared);
                Vector3 across = Vector3.Cross(ac, cross) / areaSquared;
                Vector3 along = Vector3.Cross(cross, ab) / areaSquared;
                Vector3 weights = Vector3.Zero;
                float depth = 0;
                foreach (PoseTriangle obstacle in obstacles)
                {
                    if (cloth.Min.X > obstacle.Max.X || cloth.Max.X < obstacle.Min.X || cloth.Min.Y > obstacle.Max.Y || cloth.Max.Y < obstacle.Min.Y || cloth.Min.Z > obstacle.Max.Z || cloth.Max.Z < obstacle.Min.Z)
                    {
                        continue;
                    }
                    if (Contact(cloth.A, across, along, normal, obstacle, face.Movable, out Vector3 sample, out float intrusion) && intrusion > depth)
                    {
                        weights = sample;
                        depth = intrusion;
                    }
                }
                if (depth <= 0)
                {
                    continue;
                }
                Vector3 movable = face.Movable * weights;
                float response = Vector3.Dot(movable, weights);
                Vector3 correction = normal * (depth / response);
                positions[indices.A] += correction * movable.X;
                positions[indices.B] += correction * movable.Y;
                positions[indices.C] += correction * movable.Z;
                adjusted = true;
            }
            if (!adjusted)
            {
                break;
            }
            moved = true;
        }
        if (moved)
        {
            for (int i = 0; i < weldedVertices.Length; i++)
            {
                positions[i] = positions[weldedVertices[i]];
            }
        }
    }

    internal void UseDeformedNormals(Vector3[] normals)
    {
        foreach (int vertex in surfaceVertices)
        {
            normals[vertex] = Vector3.Zero;
        }
    }

    private static bool Contact(Vector3 origin, Vector3 across, Vector3 along, Vector3 normal, PoseTriangle obstacle, Vector3 movable, out Vector3 weights, out float depth)
    {
        // Clip the projected body triangle to the cloth triangle in cloth barycentric coordinates.
        // The third coordinate carries signed distance from the cloth plane through each cut.
        Span<Vector3> first = stackalloc Vector3[6];
        Span<Vector3> second = stackalloc Vector3[6];
        first[0] = Project(obstacle.A);
        first[1] = Project(obstacle.B);
        first[2] = Project(obstacle.C);
        int count = Clip(first[..3], second, 0);
        count = Clip(second[..count], first, 1);
        count = Clip(first[..count], second, 2);
        depth = 0;
        weights = default;
        bool inside = false;
        foreach (Vector3 point in second[..count])
        {
            inside |= point.Z < -ContactTolerance;
            Vector3 candidate = new(1 - point.X - point.Y, point.X, point.Y);
            if (point.Z > depth && Vector3.Dot(movable, candidate) > 0.03f)
            {
                weights = candidate;
                depth = point.Z;
            }
        }
        if (!inside || depth < ContactTolerance)
        {
            return false;
        }
        depth += Clearance;
        return true;

        Vector3 Project(Vector3 point)
        {
            Vector3 offset = point - origin;
            return new(Vector3.Dot(offset, across), Vector3.Dot(offset, along), Vector3.Dot(offset, normal));
        }
    }

    private static int Clip(ReadOnlySpan<Vector3> input, Span<Vector3> output, int side)
    {
        if (input.IsEmpty)
        {
            return 0;
        }
        int count = 0;
        Vector3 previous = input[^1];
        float previousDistance = Distance(previous, side);
        foreach (Vector3 current in input)
        {
            float distance = Distance(current, side);
            if (distance > 0 && previousDistance < 0 || distance < 0 && previousDistance > 0)
            {
                output[count++] = Vector3.Lerp(previous, current, previousDistance / (previousDistance - distance));
            }
            if (distance >= 0)
            {
                output[count++] = current;
            }
            previous = current;
            previousDistance = distance;
        }
        return count;

        static float Distance(Vector3 point, int side) => side switch
        {
            0 => point.X,
            1 => point.Y,
            _ => 1 - point.X - point.Y
        };
    }

    private static PoseTriangle Sample(Triangle triangle, Vector3[] positions)
    {
        Vector3 a = positions[triangle.A];
        Vector3 b = positions[triangle.B];
        Vector3 c = positions[triangle.C];
        return new(a, b, c, Vector3.Min(a, Vector3.Min(b, c)), Vector3.Max(a, Vector3.Max(b, c)));
    }

    private readonly record struct SurfaceTriangle(Triangle Indices, Vector3 Movable);
    private readonly record struct Triangle(int A, int B, int C);
    private readonly record struct PoseTriangle(Vector3 A, Vector3 B, Vector3 C, Vector3 Min, Vector3 Max);
}
