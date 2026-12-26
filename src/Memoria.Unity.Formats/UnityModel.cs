using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed record UnityModelNode(string Name, string Path, int ParentIndex, UnityLocalTransform Rest, bool Active)
{
    public uint Layer { get; init; }
    public ushort Tag { get; init; }
}
public sealed record UnityModelMaterial(string Name, UnityTexture2D? Texture, Vector2 Scale, Vector2 Offset)
{
    public bool IsAssigned { get; init; } = true;
    public string? ShaderName { get; init; }
    public UnityMaterial? Properties { get; init; }
    public IReadOnlyDictionary<string, UnityTexture2D> Layers { get; init; } = new Dictionary<string, UnityTexture2D>();
    public IReadOnlyDictionary<string, UnityRenderTexture> RenderTargets { get; init; } = new Dictionary<string, UnityRenderTexture>();
    public Vector4 Color => Properties?.Colors.GetValueOrDefault("_Color", Vector4.One) ?? Vector4.One;
}
public sealed record UnityModelRenderer(int NodeIndex, bool Enabled, UnityMesh Mesh, IReadOnlyList<int> Bones, IReadOnlyList<UnityModelMaterial> Materials)
{
    public UnityRenderer? Source { get; init; }
}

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
    private readonly Dictionary<string, int> nodeIndices = new(StringComparer.Ordinal);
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

            UnityTransform transform = archive.ReadTransform(archive.Resolve(item.Transform));
            long owner = Local(transform.Owner);
            GameObject current = index == 0 ? gameObject : ReadGameObject(archive, archive.Resolve(owner));
            if (owner != current.Id || current.Transform != item.Transform)
            {
                throw new InvalidDataException("Inconsistent GameObject and Transform links.");
            }

            Quaternion rotation = transform.Local.Rotation;
            if (rotation.LengthSquared() == 0)
            {
                throw new InvalidDataException("Invalid zero rotation in Unity transform.");
            }

            UnityLocalTransform local = transform.Local with { Rotation = Quaternion.Normalize(rotation) };
            if (Local(transform.Parent) != item.Parent)
            {
                throw new InvalidDataException("Inconsistent parent in Unity transform hierarchy.");
            }

            int parentIndex = item.Parent == 0 ? -1 : transforms[item.Parent];
            string path = parentIndex < 0 ? "" : parentIndex == 0 ? current.Name : nodes[parentIndex].Path + "/" + current.Name;
            bool active = current.Active && (parentIndex < 0 || nodes[parentIndex].Active);
            nodes.Add(new UnityModelNode(current.Name, path, parentIndex, local, active) { Layer = current.Layer, Tag = current.Tag });
            nodeIndices.TryAdd(current.Name, index);
            if (current.Renderer != 0)
            {
                pending.Add((current, index));
            }

            foreach (UnityReference child in transform.Children)
            {
                queue.Enqueue((Local(child), item.Transform));
            }
        }

        Dictionary<UnityReference, UnityModelMaterial> materials = [];
        Dictionary<UnityReference, UnityMesh> loadedMeshes = [];
        foreach ((GameObject owner, int node) in pending)
        {
            UnityRenderer renderer = archive.ReadRenderer(archive.Resolve(owner.Renderer));
            if (Local(renderer.Settings.Owner) != owner.Id)
            {
                throw new InvalidDataException("A renderer must belong to its GameObject.");
            }
            if (renderer.Settings.Subsets.Count != 0 || renderer is UnityMeshRenderer { AdditionalVertexStreams.IsNull: false })
            {
                throw new NotSupportedException("Static batching and additional Unity vertex streams are not supported.");
            }
            IReadOnlyList<UnityReference> materialIds = renderer.Settings.Materials;
            UnityReference meshId;
            IReadOnlyList<UnityReference> bones;
            if (renderer is UnitySkinnedRenderer skin && owner.Filter == 0)
            {
                meshId = skin.Mesh;
                bones = skin.Bones;
            }
            else if (renderer is UnityMeshRenderer && owner.Filter != 0)
            {
                UnityMeshFilter filter = archive.ReadMeshFilter(archive.Resolve(owner.Filter));
                if (Local(filter.Owner) != owner.Id)
                {
                    throw new InvalidDataException("A mesh filter must belong to its GameObject.");
                }
                meshId = filter.Mesh;
                bones = [];
            }
            else
            {
                throw new InvalidDataException("Mismatched Unity renderer and mesh filter.");
            }
            if (!loadedMeshes.TryGetValue(meshId, out UnityMesh? mesh))
            {
                (UnityArchive source, UnityObject asset) = Resolve(assets, archive, meshId);
                mesh = UnityMesh.Read(source, asset);
                loadedMeshes.Add(meshId, mesh);
            }
            if (renderer is UnitySkinnedRenderer && bones.Count != mesh.BindPoses.Count || materialIds.Count != mesh.Submeshes.Count)
            {
                throw new InvalidDataException("Unity skin and mesh tables disagree.");
            }

            int[] boneIndices = new int[bones.Count];
            for (int i = 0; i < bones.Count; i++)
            {
                if (!transforms.TryGetValue(Local(bones[i]), out boneIndices[i]))
                {
                    throw new InvalidDataException("A skin references a bone outside the model.");
                }
            }

            UnityModelMaterial[] bindings = new UnityModelMaterial[materialIds.Count];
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

            renderers.Add(new UnityModelRenderer(node, renderer.Settings.Enabled, mesh, boneIndices, bindings) { Source = renderer });
        }

        Meshes = renderers.Select(renderer => renderer.Mesh).ToArray();
    }

    private static GameObject ReadGameObject(UnityArchive archive, UnityObject asset)
    {
        UnityGameObject source = archive.ReadGameObject(asset);
        long transform = 0;
        long renderer = 0;
        long filter = 0;
        foreach ((int component, UnityReference pointer) in source.Components)
        {
            long id = Local(pointer);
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

        return new GameObject(asset.PathId, source.Name, transform, renderer, filter, source.Active, source.Layer, source.Tag);
    }

    private static long Local(UnityReference pointer)
    {
        if (pointer.FileId != 0)
        {
            throw new NotSupportedException("Expected a local Unity hierarchy link.");
        }
        return pointer.PathId;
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
        return nodeIndices.GetValueOrDefault(name, -1);
    }

    /// <summary>Samples only the ancestors of one joint in the same order as the full pose.</summary>
    public Matrix4x4 TransformNode(int index, UnityAnimationClip? clip = null, float timeSeconds = 0, int anchor = -1)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)nodes.Count);
        Span<int> path = stackalloc int[128];
        int depth = 0;
        for (int current = index; current >= 0 && current != anchor; current = nodes[current].ParentIndex)
        {
            if (depth == path.Length)
            {
                return Transforms(clip, timeSeconds, anchor)[index];
            }
            path[depth++] = current;
        }
        Matrix4x4 result = Matrix4x4.Identity;
        while (depth > 0)
        {
            result = SampleLocal(nodes[path[--depth]], clip, timeSeconds) * result;
        }
        return result;
    }

    private static Matrix4x4 SampleLocal(UnityModelNode node, UnityAnimationClip? clip, float timeSeconds)
    {
        return (clip?.Sample(node.Path, timeSeconds, node.Rest) ?? node.Rest).Matrix;
    }

    /// <summary>Apply a model-space adjustment to a joint and its descendants after sampling, before skinning.</summary>
    public void TransformBranch(Span<Matrix4x4> transforms, int joint, Matrix4x4 adjustment)
    {
        if (transforms.Length != nodes.Count || (uint)joint >= nodes.Count)
        {
            throw new ArgumentException("Expected a complete pose and a joint in the same model.");
        }
        // Nodes are in parent-first order. No sibling outside the branch inherits this adjustment.
        Span<bool> included = transforms.Length <= 256 ? stackalloc bool[transforms.Length] : new bool[transforms.Length];
        for (int i = joint; i < transforms.Length; i++)
        {
            int parent = nodes[i].ParentIndex;
            included[i] = i == joint || parent >= joint && included[parent];
            if (included[i])
            {
                transforms[i] *= adjustment;
            }
        }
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
            Matrix4x4 local = SampleLocal(node, clip, timeSeconds);
            transforms[i] = node.ParentIndex < 0 ? local : local * transforms[node.ParentIndex];
        }

        return transforms;
    }

    public IReadOnlyList<UnityModelPart> Pose(UnityAnimationClip? clip = null, float timeSeconds = 0)
    {
        return Skin(Transforms(clip, timeSeconds));
    }

    public IReadOnlyList<UnityModelPart> Skin(ReadOnlySpan<Matrix4x4> transforms)
    {
        return new UnitySkin(this).Update(transforms);
    }

    private sealed record GameObject(long Id, string Name, long Transform, long Renderer, long Filter, bool Active, uint Layer, ushort Tag);
}
