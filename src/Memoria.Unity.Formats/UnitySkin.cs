using System.Numerics;

namespace Memoria.Unity.Formats;

/// <summary>Reusable model-space vertices for one pose at a time. Create a separate buffer for poses kept simultaneously.</summary>
public sealed class UnitySkin
{
    private readonly int nodeCount;
    private readonly Surface[] surfaces;
    private readonly UnityModelPart[] parts;

    public UnitySkin(UnityModel model)
    {
        nodeCount = model.Nodes.Count;
        List<UnityModelPart> output = [];
        List<Surface> active = [];
        foreach (UnityModelRenderer renderer in model.Renderers)
        {
            if (renderer.Enabled && model.Nodes[renderer.NodeIndex].Active)
            {
                active.Add(new Surface(renderer, output));
            }
        }
        surfaces = active.ToArray();
        parts = output.ToArray();
    }

    /// <summary>The returned vertex and normal arrays are valid until the next update of this buffer.</summary>
    public IReadOnlyList<UnityModelPart> Update(ReadOnlySpan<Matrix4x4> transforms)
    {
        if (transforms.Length != nodeCount)
        {
            throw new ArgumentException("Expected one transform for each model node.", nameof(transforms));
        }
        foreach (Surface surface in surfaces)
        {
            surface.Update(transforms);
        }
        return parts;
    }

    private sealed class Surface
    {
        private readonly UnityModelRenderer renderer;
        private readonly Vector3[] positions;
        private readonly Vector3[] normals;
        private readonly Matrix4x4[] skin;
        private readonly Matrix4x4[] normalTransforms;

        public Surface(UnityModelRenderer renderer, List<UnityModelPart> parts)
        {
            this.renderer = renderer;
            UnityMesh mesh = renderer.Mesh;
            positions = new Vector3[mesh.Vertices.Length];
            normals = new Vector3[positions.Length];
            skin = new Matrix4x4[mesh.BoneWeights.Count == 0 ? 0 : renderer.Bones.Count];
            normalTransforms = new Matrix4x4[Math.Max(1, skin.Length)];
            Vector2[] secondary = new Vector2[mesh.SecondaryUvs.Length];
            for (int j = 0; j < secondary.Length; j++)
            {
                Vector2 uv = mesh.SecondaryUvs[j];
                secondary[j] = new Vector2(uv.X, 1 - uv.Y);
            }
            for (int i = 0; i < mesh.Submeshes.Count; i++)
            {
                UnityModelMaterial material = renderer.Materials[i];
                if (!material.IsAssigned)
                {
                    continue;
                }
                Vector2[] uvs = new Vector2[positions.Length];
                for (int j = 0; j < uvs.Length; j++)
                {
                    Vector2 uv = (mesh.Uvs.Length == 0 ? Vector2.Zero : mesh.Uvs[j]) * material.Scale + material.Offset;
                    uvs[j] = new Vector2(uv.X, 1 - uv.Y);
                }
                parts.Add(new UnityModelPart(mesh.Name, renderer.NodeIndex, positions, uvs, mesh.Submeshes[i], material.Texture)
                {
                    Material = material,
                    Normals = normals,
                    SecondaryUvs = secondary
                });
            }
        }

        public void Update(ReadOnlySpan<Matrix4x4> transforms)
        {
            UnityMesh mesh = renderer.Mesh;
            Matrix4x4 root = transforms[renderer.NodeIndex];
            for (int i = 0; i < skin.Length; i++)
            {
                skin[i] = mesh.BindPoses[i] * transforms[renderer.Bones[i]];
            }
            bool weighted = skin.Length > 0;
            for (int i = 0; i < normalTransforms.Length; i++)
            {
                Matrix4x4 matrix = weighted ? skin[i] : root;
                normalTransforms[i] = Matrix4x4.Invert(matrix, out Matrix4x4 inverse) ? Matrix4x4.Transpose(inverse) : default;
            }

            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] = weighted
                    ? mesh.BoneWeights[i].Skin(mesh.Vertices[i], skin)
                    : Vector3.Transform(mesh.Vertices[i], root);
                Vector3 normal = weighted
                    ? mesh.BoneWeights[i].Skin(mesh.Normals[i], normalTransforms)
                    : Vector3.TransformNormal(mesh.Normals[i], normalTransforms[0]);
                normals[i] = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.Zero;
            }
        }
    }
}
