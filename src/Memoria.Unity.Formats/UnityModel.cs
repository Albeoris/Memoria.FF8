using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed record UnityModelNode(string Name, string Path, int ParentIndex, UnityLocalTransform Rest, bool Active)
{
    public long ObjectId { get; init; }
    public long TransformId { get; init; }
    public UnityRectTransform? Rect { get; init; }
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

public sealed record UnityModelText(int NodeIndex, UnityMeshRenderer Renderer, UnityTextMesh Text, IReadOnlyList<UnityModelMaterial> Materials);
public sealed record UnityModelSprite(int NodeIndex, UnitySpriteRenderer Renderer, UnitySprite? Sprite, UnityTexture2D? Texture, UnityTexture2D? Alpha, IReadOnlyList<UnityModelMaterial> Materials);

/// <summary>Posed model-space vertices with top-left UVs suitable for DecodeRgba32.</summary>
public sealed record UnityModelPart(string Name, int NodeIndex, Vector3[] Vertices, Vector2[] Uvs, int[] Indices, UnityTexture2D? Texture)
{
    public UnityModelMaterial? Material { get; init; }
    public Vector3[] Normals { get; init; } = [];
    public Vector2[] SecondaryUvs { get; init; } = [];
}

/// <summary>Unity 5.2 hierarchy with static and skinned meshes, text and sprite bindings.</summary>
public sealed partial class UnityModel
{
    private readonly List<UnityModelNode> nodes = [];
    private readonly Dictionary<string, int> nodeIndices = new(StringComparer.Ordinal);
    private readonly List<UnityModelRenderer> renderers = [];
    private readonly List<UnityModelText> texts = [];
    private readonly List<UnityModelSprite> sprites = [];

    public string Name => nodes[0].Name;
    public IReadOnlyList<UnityModelNode> Nodes => nodes;
    public IReadOnlyList<UnityModelRenderer> Renderers => renderers;
    public IReadOnlyList<UnityMesh> Meshes { get; }
    public IReadOnlyCollection<UnityTexture2D> Textures { get; }
    public IReadOnlyList<UnityModelText> Texts => texts;
    public IReadOnlyList<UnityModelSprite> Sprites => sprites;

    public static UnityModel Read(UnityArchive archive, UnityObject root)
    {
        return new UnityModel(archive, root, null);
    }

    public static UnityModel Read(UnityAssetSet assets, UnityArchive archive, UnityObject root)
    {
        return new UnityModel(archive, root, assets);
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
}
