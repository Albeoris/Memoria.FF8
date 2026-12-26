using System.Numerics;

namespace Memoria.Unity.Formats;

public readonly record struct UnityBounds(Vector3 Center, Vector3 Extent)
{
    internal static UnityBounds Read(UnityReader reader)
    {
        UnityBounds bounds = new(reader.Point(), reader.Point());
        if (bounds.Extent.X < 0 || bounds.Extent.Y < 0 || bounds.Extent.Z < 0)
        {
            throw new InvalidDataException("Negative Unity bounding box extent.");
        }
        return bounds;
    }
}

public readonly record struct UnityMeshFilter(UnityReference Owner, UnityReference Mesh);
public readonly record struct UnityLightmap(ushort Index, Vector4 TilingOffset);
public sealed record UnityRendererSettings(
    UnityReference Owner,
    bool Enabled,
    byte CastShadows,
    bool ReceiveShadows,
    UnityLightmap Lightmap,
    UnityLightmap DynamicLightmap,
    IReadOnlyList<UnityReference> Materials,
    IReadOnlyList<uint> Subsets,
    UnityReference BatchRoot,
    bool UseLightProbes,
    int ReflectionProbeUsage,
    UnityReference ProbeAnchor,
    int SortingLayerId,
    short SortingOrder);

public abstract record UnityRenderer(UnityRendererSettings Settings);
public sealed record UnityMeshRenderer(UnityRendererSettings Settings, UnityReference AdditionalVertexStreams) : UnityRenderer(Settings);
public sealed record UnitySpriteRenderer(UnityRendererSettings Settings, UnityReference Sprite, Vector4 Color) : UnityRenderer(Settings);
public sealed record UnitySkinnedRenderer(
    UnityRendererSettings Settings,
    int Quality,
    bool UpdateWhenOffscreen,
    UnityReference Mesh,
    IReadOnlyList<UnityReference> Bones,
    IReadOnlyList<float> BlendShapeWeights,
    UnityReference RootBone,
    UnityBounds Bounds,
    bool DirtyBounds) : UnityRenderer(Settings);

public sealed partial class UnityArchive
{
    public UnityMeshFilter ReadMeshFilter(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 33);
        UnityMeshFilter filter = new(reader.Pointer(), reader.Pointer());
        reader.Finish();
        return filter;
    }

    /// <summary>MeshRenderer, SkinnedMeshRenderer and SpriteRenderer share the same Unity 5.2 renderer header.</summary>
    public UnityRenderer ReadRenderer(UnityObject asset)
    {
        if (asset.ClassId is not (23 or 137 or 212))
        {
            throw new InvalidDataException("Expected a mesh or sprite renderer.");
        }

        UnityReader reader = UnityModelData.Open(this, asset, asset.ClassId);
        UnityReference owner = reader.Pointer();
        bool enabled = reader.Byte() != 0;
        reader.Align();
        byte cast = reader.Byte();
        bool receive = reader.Byte() != 0;
        reader.Align();
        ushort lightmap = reader.UInt16();
        ushort dynamicLightmap = reader.UInt16();
        UnityLightmap baked = new(lightmap, reader.Point4());
        UnityLightmap dynamic = new(dynamicLightmap, reader.Point4());
        UnityReference[] materials = reader.Pointers();
        uint[] subsets = new uint[reader.Count(4)];
        for (int i = 0; i < subsets.Length; i++)
        {
            subsets[i] = (uint)reader.Int32();
        }
        UnityReference batchRoot = reader.Pointer();
        bool useProbes = reader.Byte() != 0;
        reader.Align();
        int reflection = reader.Int32();
        UnityReference anchor = reader.Pointer();
        int layer = reader.Int32();
        short order = unchecked((short)reader.UInt16());
        reader.Align();

        UnityRendererSettings settings = new(owner, enabled, cast, receive, baked, dynamic, materials, subsets, batchRoot, useProbes, reflection, anchor, layer, order);
        UnityRenderer renderer = asset.ClassId switch
        {
            23 => new UnityMeshRenderer(settings, reader.Pointer()),
            212 => new UnitySpriteRenderer(settings, reader.Pointer(), reader.Point4()),
            _ => ReadSkin(reader, settings)
        };
        reader.Finish();
        return renderer;
    }

    private static UnitySkinnedRenderer ReadSkin(UnityReader reader, UnityRendererSettings settings)
    {
        int quality = reader.Int32();
        bool updateWhenHidden = reader.Byte() != 0;
        reader.Align();
        UnityReference mesh = reader.Pointer();
        UnityReference[] bones = reader.Pointers();
        float[] weights = new float[reader.Count(4)];
        for (int i = 0; i < weights.Length; i++)
        {
            weights[i] = reader.Number();
        }
        UnityReference root = reader.Pointer();
        UnityBounds bounds = UnityBounds.Read(reader);
        bool dirty = reader.Byte() != 0;
        reader.Align();
        return new UnitySkinnedRenderer(settings, quality, updateWhenHidden, mesh, bones, weights, root, bounds, dirty);
    }
}
