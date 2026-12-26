using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed record UnityModelNode(string Name, string Path, int ParentIndex, UnityLocalTransform Rest, bool Active);
public sealed record UnityModelMaterial(string Name, UnityTexture2D? Texture, Vector2 Scale, Vector2 Offset);
public sealed record UnityModelRenderer(int NodeIndex, bool Enabled, UnityMesh Mesh, IReadOnlyList<int> Bones, IReadOnlyList<UnityModelMaterial> Materials);

/// <summary>Posed model-space vertices with top-left UVs suitable for DecodeRgba32.</summary>
public sealed record UnityModelPart(string Name, int NodeIndex, Vector3[] Vertices, Vector2[] Uvs, int[] Indices, UnityTexture2D? Texture);

/// <summary>A self-contained Unity 5.2 GameObject hierarchy with skinned triangle meshes.</summary>
public sealed class UnityModel
{
    private readonly List<UnityModelNode> nodes = [];
    private readonly List<UnityModelRenderer> renderers = [];
    private readonly Dictionary<long, UnityTexture2D> textures = [];

    public string Name => nodes[0].Name;
    public IReadOnlyList<UnityModelNode> Nodes => nodes;
    public IReadOnlyList<UnityModelRenderer> Renderers => renderers;
    public IReadOnlyList<UnityMesh> Meshes { get; }
    public IReadOnlyCollection<UnityTexture2D> Textures => textures.Values;

    public static UnityModel Read(UnityArchive archive, UnityObject root)
    {
        return new UnityModel(archive, root);
    }

    private UnityModel(UnityArchive archive, UnityObject root)
    {
        GameObject gameObject = ReadGameObject(archive, root);
        Dictionary<long, int> transforms = [];
        List<(long Renderer, int Node)> skins = [];
        Queue<(long Transform, long Parent)> queue = new();
        queue.Enqueue((gameObject.Transform, 0));
        while (queue.TryDequeue(out var item))
        {
            int index = nodes.Count;
            if (!transforms.TryAdd(item.Transform, index))
            {
                throw new InvalidDataException("A Unity transform cannot appear twice in one hierarchy.");
            }

            UnityReader reader = UnityModelData.Open(archive, archive.Resolve(item.Transform), 4);
            long owner = reader.Reference();
            GameObject current = index == 0 ? gameObject : ReadGameObject(archive, archive.Resolve(owner));
            if (owner != current.Id || current.Transform != item.Transform)
            {
                throw new InvalidDataException("Inconsistent GameObject and Transform links.");
            }

            Quaternion rotation = new(reader.Number(), reader.Number(), reader.Number(), reader.Number());
            if (rotation.LengthSquared() == 0)
            {
                throw new InvalidDataException("Invalid zero rotation in Unity transform.");
            }

            UnityLocalTransform local = new(reader.Point(), Quaternion.Normalize(rotation), reader.Point());
            long[] children = reader.References();
            if (reader.Reference() != item.Parent)
            {
                throw new InvalidDataException("Inconsistent parent in Unity transform hierarchy.");
            }

            int parentIndex = item.Parent == 0 ? -1 : transforms[item.Parent];
            string path = parentIndex < 0 ? "" : parentIndex == 0 ? current.Name : nodes[parentIndex].Path + "/" + current.Name;
            bool active = current.Active && (parentIndex < 0 || nodes[parentIndex].Active);
            nodes.Add(new UnityModelNode(current.Name, path, parentIndex, local, active));
            if (current.Renderer != 0)
            {
                skins.Add((current.Renderer, index));
            }

            foreach (long child in children)
            {
                queue.Enqueue((child, item.Transform));
            }
        }

        Dictionary<long, UnityModelMaterial> materials = [];
        foreach ((long id, int node) in skins)
        {
            UnityReader reader = UnityModelData.Open(archive, archive.Resolve(id), 137);
            reader.Reference();
            bool enabled = reader.Byte() != 0;
            reader.Skip(3 + 40); // Shadow flags, lightmap indices and tiling.
            long[] materialIds = reader.References();
            reader.Skip(reader.Count(4) * 4L); // Static batch subset.
            reader.Skip(12 + 8 + 12 + 8 + 8); // Batch root, probe settings and anchor, sorting and skin settings.
            UnityMesh mesh = UnityMesh.Read(archive, archive.Resolve(reader.Reference()));
            long[] bones = reader.References();
            if (bones.Length != mesh.BindPoses.Count || materialIds.Length != mesh.Submeshes.Count)
            {
                throw new InvalidDataException("Unity skin and mesh tables disagree.");
            }

            int[] boneIndices = new int[bones.Length];
            for (int i = 0; i < bones.Length; i++)
            {
                if (!transforms.TryGetValue(bones[i], out boneIndices[i]))
                {
                    throw new InvalidDataException("A skin references a bone outside the model.");
                }
            }

            UnityModelMaterial[] bindings = new UnityModelMaterial[materialIds.Length];
            for (int i = 0; i < bindings.Length; i++)
            {
                long materialId = materialIds[i];
                if (!materials.TryGetValue(materialId, out UnityModelMaterial? material))
                {
                    material = ReadMaterial(archive, materialId);
                    materials.Add(materialId, material);
                }

                bindings[i] = material;
            }

            renderers.Add(new UnityModelRenderer(node, enabled, mesh, boneIndices, bindings));
        }

        Meshes = renderers.Select(renderer => renderer.Mesh).ToArray();
    }

    private static GameObject ReadGameObject(UnityArchive archive, UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(archive, asset, 1);
        int count = reader.Count(16);
        long transform = 0;
        long renderer = 0;
        for (int i = 0; i < count; i++)
        {
            int component = reader.Int32();
            long id = reader.Reference();
            switch (component)
            {
                case 4:
                    transform = id;
                    break;
                case 137:
                    renderer = id;
                    break;
                case 23:
                    throw new NotSupportedException("Static mesh renderers require a separate mesh filter.");
            }
        }

        reader.Skip(4);
        string name = reader.AlignedString();
        reader.Skip(2);
        return new GameObject(asset.PathId, name, transform, renderer, reader.Byte() != 0);
    }

    private UnityModelMaterial ReadMaterial(UnityArchive archive, long id)
    {
        UnityReader reader = UnityModelData.Open(archive, archive.Resolve(id), 21);
        string name = reader.AlignedString();
        reader.Skip(12); // Shader reference.
        reader.AlignedString();
        reader.Skip(8); // Lightmap flags and render queue.
        int tagCount = reader.Count(8);
        for (int i = 0; i < tagCount; i++)
        {
            reader.AlignedString();
            reader.AlignedString();
        }

        int count = reader.Count(32);
        for (int i = 0; i < count; i++)
        {
            string property = reader.AlignedString();
            long textureId = reader.Reference();
            Vector2 scale = new(reader.Number(), reader.Number());
            Vector2 offset = new(reader.Number(), reader.Number());
            if (property != "_MainTex")
            {
                continue;
            }

            if (textureId != 0 && !textures.ContainsKey(textureId))
            {
                textures.Add(textureId, archive.ReadTexture2D(archive.Resolve(textureId)));
            }

            return new UnityModelMaterial(name, textures.GetValueOrDefault(textureId), scale, offset);
        }

        return new UnityModelMaterial(name, null, Vector2.One, Vector2.Zero);
    }

    public int FindNode(string name)
    {
        return nodes.FindIndex(node => node.Name == name);
    }

    /// <summary>Samples the hierarchy. For a mounted model the anchor node defines its local origin.</summary>
    public Matrix4x4[] Transforms(UnityAnimationClip? clip = null, float timeSeconds = 0, int anchor = -1)
    {
        Matrix4x4[] transforms = new Matrix4x4[nodes.Count];
        for (int i = 0; i < transforms.Length; i++)
        {
            if (i == anchor)
            {
                transforms[i] = Matrix4x4.Identity;
                continue;
            }

            UnityModelNode node = nodes[i];
            UnityLocalTransform local = clip?.Sample(node.Path, timeSeconds, node.Rest) ?? node.Rest;
            transforms[i] = node.ParentIndex < 0 ? local.Matrix : local.Matrix * transforms[node.ParentIndex];
        }

        return transforms;
    }

    public IReadOnlyList<UnityModelPart> Pose(UnityAnimationClip? clip = null, float timeSeconds = 0)
    {
        return Skin(Transforms(clip, timeSeconds));
    }

    public IReadOnlyList<UnityModelPart> Skin(ReadOnlySpan<Matrix4x4> transforms)
    {
        if (transforms.Length != nodes.Count)
        {
            throw new ArgumentException("Expected one transform for each model node.", nameof(transforms));
        }

        List<UnityModelPart> parts = [];
        foreach (UnityModelRenderer renderer in renderers)
        {
            if (!renderer.Enabled || !nodes[renderer.NodeIndex].Active)
            {
                continue;
            }

            UnityMesh mesh = renderer.Mesh;
            Matrix4x4[] skin = new Matrix4x4[renderer.Bones.Count];
            for (int i = 0; i < skin.Length; i++)
            {
                skin[i] = mesh.BindPoses[i] * transforms[renderer.Bones[i]];
            }

            Vector3[] positions = new Vector3[mesh.Vertices.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] = mesh.BoneWeights.Count == 0
                    ? Vector3.Transform(mesh.Vertices[i], transforms[renderer.NodeIndex])
                    : mesh.BoneWeights[i].Skin(mesh.Vertices[i], skin);
            }

            for (int i = 0; i < mesh.Submeshes.Count; i++)
            {
                UnityModelMaterial material = renderer.Materials[i];
                Vector2[] uvs = new Vector2[mesh.Uvs.Length];
                for (int j = 0; j < uvs.Length; j++)
                {
                    Vector2 uv = mesh.Uvs[j] * material.Scale + material.Offset;
                    uvs[j] = new Vector2(uv.X, 1 - uv.Y);
                }

                parts.Add(new UnityModelPart(mesh.Name, renderer.NodeIndex, positions, uvs, mesh.Submeshes[i], material.Texture));
            }
        }

        return parts;
    }

    private sealed record GameObject(long Id, string Name, long Transform, long Renderer, bool Active);
}
