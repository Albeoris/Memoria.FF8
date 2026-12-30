using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class CrossoverAppearance
{
    internal static Matrix4x4 Ff8FieldBasis => Matrix4x4.CreateRotationZ(MathF.PI / 2) * Matrix4x4.CreateRotationX(MathF.PI / 2);

    internal static (CrossoverActorPart Part, int[] Vertices)[] FieldSurfaces(FieldModel model)
    {
        return model.Faces.GroupBy(face => (face.Texture, face.SemiTransparent)).Select(group =>
        {
            int texture = group.Key.Texture;
            Vector2 size = ResourceTextureList.LogicalSize(model.Textures, texture);
            List<int> vertices = [];
            List<Vector2> uvs = [];
            List<Vector4> colors = [];
            foreach (ModelFace face in group)
            {
                foreach (int i in face.Quad ? Quad : Triangle)
                {
                    vertices.Add(face.Vertices[i]);
                    uvs.Add(face.TextureCoordinates[i] / size);
                    colors.Add(face.VertexColors?[i] ?? Vector4.One);
                }
            }
            TriangleMaterial material = new(model.Textures[texture], group.Key.SemiTransparent ? TriangleBlend.HalfAdd : TriangleBlend.Replace, Sampler: TriangleSampler.PointClamp);
            CrossoverActorPart part = new(new Vector3[vertices.Count], uvs.ToArray(), Enumerable.Range(0, vertices.Count).ToArray(), material, colors.ToArray());
            return (Part: part, Vertices: vertices.ToArray());
        }).ToArray();
    }

    private Func<CrossoverPose, CrossoverActorMesh> Ff8FieldCharacter(int character)
    {
        var (anatomy, entry, target) = Ff7ModelAppearance.LoadFieldCharacter(Ff8!, character, ff8Save?.Progression?.FieldContinuation?.Actors);
        FieldModel model = target with { Animations = Ff8!.ResolveNativeFieldClips(entry, target) };
        var surfaces = FieldSurfaces(model);
        Matrix4x4 basis = Ff8FieldBasis;
        float height = CrossoverActorMesh.Measure(model.Pose(0, 0).Select(vertex => Vector3.Transform(vertex, basis)));
        CrossoverActorMesh mesh = new(surfaces.Select(surface => surface.Part).ToArray(), height);
        Ff9FieldRetargeter? retargeter = null;
        return pose =>
        {
            if (pose.Field is { } field)
            {
                retargeter ??= Ff9FieldRetargeter.Eighth(model, anatomy, basis, height);
                Vector3[] positions = model.PosePresentationBones(retargeter.Pose(field), null);
                // Multiple instances of the role can be cached in a single field pass.
                CrossoverActorPart[] parts = new CrossoverActorPart[surfaces.Length];
                for (int i = 0; i < surfaces.Length; i++)
                {
                    var (part, vertices) = surfaces[i];
                    parts[i] = part with { Positions = Array.ConvertAll(vertices, index => positions[index]) };
                }
                return new(parts, height);
            }
            int clip = pose.Motion switch
            {
                CrossoverMotion.Running when model.Animations.Count > 2 => 2,
                CrossoverMotion.Walking or CrossoverMotion.Running when model.Animations.Count > 1 => 1,
                _ => 0
            };
            Vector3[] posed = model.Pose(clip, pose.Index(model.Animations[clip].Frames.Count));
            foreach ((CrossoverActorPart part, int[] vertices) in surfaces)
            {
                for (int i = 0; i < vertices.Length; i++)
                {
                    part.Positions[i] = Vector3.Transform(posed[vertices[i]], basis);
                }
            }
            return mesh;
        };
    }

    private static ReadOnlySpan<int> Triangle => [0, 1, 2];
    private static ReadOnlySpan<int> Quad => [0, 1, 2, 1, 3, 2];
}
