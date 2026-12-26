using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed record UnityModelNode(string Name, string Path, int ParentIndex, UnityLocalTransform Rest, bool Active);
public sealed record UnityModelMaterial(string Name, UnityTexture2D? Texture, Vector2 Scale, Vector2 Offset)
{
    public bool IsAssigned { get; init; } = true;
    public string? ShaderName { get; init; }
    public UnityMaterial? Properties { get; init; }
    public IReadOnlyDictionary<string, UnityTexture2D> Layers { get; init; } = new Dictionary<string, UnityTexture2D>();
    public IReadOnlyDictionary<string, UnityRenderTexture> RenderTargets { get; init; } = new Dictionary<string, UnityRenderTexture>();
    public Vector4 Color => Properties?.Colors.GetValueOrDefault("_Color", Vector4.One) ?? Vector4.One;
}
public sealed record UnityModelRenderer(int NodeIndex, bool Enabled, UnityMesh Mesh, IReadOnlyList<int> Bones, IReadOnlyList<UnityModelMaterial> Materials);

/// <summary>Posed model-space vertices with top-left UVs suitable for DecodeRgba32.</summary>
public sealed record UnityModelPart(string Name, int NodeIndex, Vector3[] Vertices, Vector2[] Uvs, int[] Indices, UnityTexture2D? Texture)
{
    public UnityModelMaterial? Material { get; init; }
    public Vector3[] Normals { get; init; } = [];
    public Vector2[] SecondaryUvs { get; init; } = [];
}

/// <summary>A self-contained Unity 5.2 GameObject hierarchy with skinned triangle meshes.</summary>
public sealed class UnityModel
{
    private readonly List<UnityModelNode> nodes = [];
    private readonly List<UnityModelRenderer> renderers = [];
    private readonly Dictionary<(string Source, long PathId), UnityTexture2D> textures = [];

    public string Name => nodes[0].Name;
    public IReadOnlyList<UnityModelNode> Nodes => nodes;
    public IReadOnlyList<UnityModelRenderer> Renderers => renderers;
    public IReadOnlyList<UnityMesh> Meshes { get; }
    public IReadOnlyCollection<UnityTexture2D> Textures => textures.Values;

    public static UnityModel Read(UnityArchive archive, UnityObject root)
    {
        return new UnityModel(archive, root, null);
    }

    public static UnityModel Read(UnityAssetSet assets, UnityArchive archive, UnityObject root)
    {
        return new UnityModel(archive, root, assets);
    }

    private UnityModel(UnityArchive archive, UnityObject root, UnityAssetSet? assets)
    {
        GameObject gameObject = ReadGameObject(archive, root);
        Dictionary<long, int> transforms = [];
        List<(GameObject Owner, int Node)> pending = [];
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
                pending.Add((current, index));
            }

            foreach (long child in children)
            {
                queue.Enqueue((child, item.Transform));
            }
        }

        Dictionary<UnityReference, UnityModelMaterial> materials = [];
        Dictionary<UnityReference, UnityMesh> loadedMeshes = [];
        foreach ((GameObject owner, int node) in pending)
        {
            bool skinned = owner.Filter == 0;
            UnityReader reader = UnityModelData.Open(archive, archive.Resolve(owner.Renderer), skinned ? 137 : 23);
            if (reader.Reference() != owner.Id)
            {
                throw new InvalidDataException("A renderer must belong to its GameObject.");
            }
            bool enabled = reader.Byte() != 0;
            reader.Skip(3 + 40); // Shadow flags, lightmap indices and tiling.
            UnityReference[] materialIds = reader.Pointers();
            if (skinned)
            {
                reader.Skip(reader.Count(4) * 4L); // Static batch subset.
                reader.Skip(12 + 8 + 12 + 8 + 8); // Batch root, probe settings and anchor, sorting and skin settings.
            }
            else
            {
                reader = UnityModelData.Open(archive, archive.Resolve(owner.Filter), 33);
                if (reader.Reference() != owner.Id)
                {
                    throw new InvalidDataException("A mesh filter must belong to its GameObject.");
                }
            }
            UnityReference meshId = reader.Pointer();
            if (!loadedMeshes.TryGetValue(meshId, out UnityMesh? mesh))
            {
                (UnityArchive source, UnityObject asset) = Resolve(assets, archive, meshId);
                mesh = UnityMesh.Read(source, asset);
                loadedMeshes.Add(meshId, mesh);
            }
            long[] bones = skinned ? reader.References() : [];
            if (skinned && bones.Length != mesh.BindPoses.Count || materialIds.Length != mesh.Submeshes.Count)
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
                UnityReference materialId = materialIds[i];
                if (materialId.IsNull)
                {
                    bindings[i] = new UnityModelMaterial(string.Empty, null, Vector2.One, Vector2.Zero) { IsAssigned = false };
                    continue;
                }

                if (!materials.TryGetValue(materialId, out UnityModelMaterial? material))
                {
                    (UnityArchive source, UnityObject asset) = Resolve(assets, archive, materialId);
                    material = ReadMaterial(assets, source, asset);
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
        long filter = 0;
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
                case 23:
                    renderer = id;
                    break;
                case 33:
                    filter = id;
                    break;
            }
        }

        reader.Skip(4);
        string name = reader.AlignedString();
        reader.Skip(2);
        return new GameObject(asset.PathId, name, transform, renderer, filter, reader.Byte() != 0);
    }

    private static (UnityArchive Archive, UnityObject Asset) Resolve(UnityAssetSet? assets, UnityArchive archive, UnityReference pointer)
    {
        if (pointer.FileId == 0)
        {
            return (archive, archive.Resolve(pointer.PathId));
        }
        if (assets == null)
        {
            throw new NotSupportedException("External model references require a linked Unity archive.");
        }
        return assets.Resolve(archive, pointer);
    }

    private UnityModelMaterial ReadMaterial(UnityAssetSet? assets, UnityArchive archive, UnityObject asset)
    {
        UnityMaterial material = archive.ReadMaterial(asset);
        string? shaderName = null;
        if (!material.Shader.IsNull && (material.Shader.FileId == 0 || assets != null))
        {
            (UnityArchive source, UnityObject shader) = Resolve(assets, archive, material.Shader);
            shaderName = source.ReadShaderName(shader);
        }
        Dictionary<string, UnityRenderTexture> targets = new(StringComparer.Ordinal);
        Dictionary<string, UnityTexture2D> layers = new(StringComparer.Ordinal);
        foreach ((string property, UnityTextureBinding binding) in material.Textures)
        {
            if (binding.Texture.IsNull)
            {
                continue;
            }

            (UnityArchive source, UnityObject image) = Resolve(assets, archive, binding.Texture);
            if (image.ClassId == 84)
            {
                targets.Add(property, source.ReadRenderTexture(image));
                continue;
            }

            if (!textures.TryGetValue((source.SourcePath, image.PathId), out UnityTexture2D? texture))
            {
                texture = source.ReadTexture2D(image);
                textures.Add((source.SourcePath, image.PathId), texture);
            }
            layers.Add(property, texture);
        }

        UnityTextureBinding? main = material.Textures.GetValueOrDefault("_MainTex");
        return new UnityModelMaterial(material.Name, layers.GetValueOrDefault("_MainTex"), main?.Scale ?? Vector2.One, main?.Offset ?? Vector2.Zero)
        {
            ShaderName = shaderName,
            Properties = material,
            Layers = layers,
            RenderTargets = targets
        };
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

            bool weighted = skin.Length > 0 && mesh.BoneWeights.Count > 0;
            Matrix4x4[] normalTransforms = new Matrix4x4[weighted ? skin.Length : 1];
            for (int i = 0; i < normalTransforms.Length; i++)
            {
                Matrix4x4 matrix = weighted ? skin[i] : transforms[renderer.NodeIndex];
                if (Matrix4x4.Invert(matrix, out Matrix4x4 inverse))
                {
                    normalTransforms[i] = Matrix4x4.Transpose(inverse);
                }
            }

            Vector3[] positions = new Vector3[mesh.Vertices.Length];
            Vector3[] normals = new Vector3[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] = weighted
                    ? mesh.BoneWeights[i].Skin(mesh.Vertices[i], skin)
                    : Vector3.Transform(mesh.Vertices[i], transforms[renderer.NodeIndex]);
                Vector3 normal = weighted
                    ? mesh.BoneWeights[i].Skin(mesh.Normals[i], normalTransforms)
                    : Vector3.TransformNormal(mesh.Normals[i], normalTransforms[0]);
                normals[i] = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.Zero;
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

                Vector2[] secondary = new Vector2[mesh.SecondaryUvs.Length];
                for (int j = 0; j < secondary.Length; j++)
                {
                    Vector2 uv = mesh.SecondaryUvs[j];
                    secondary[j] = new Vector2(uv.X, 1 - uv.Y);
                }
                parts.Add(new UnityModelPart(mesh.Name, renderer.NodeIndex, positions, uvs, mesh.Submeshes[i], material.Texture)
                {
                    Material = material,
                    Normals = normals,
                    SecondaryUvs = secondary
                });
            }
        }

        return parts;
    }

    private sealed record GameObject(long Id, string Name, long Transform, long Renderer, long Filter, bool Active);
}
