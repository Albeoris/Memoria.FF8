using System.Numerics;

namespace Memoria.Unity.Formats;

public sealed partial class UnityModel
{
    private UnityModel(UnityArchive archive, UnityObject root, UnityAssetSet? assets)
    {
        Dictionary<long, int> transforms = [];
        List<(Components Owner, int Node)> pending = [];
        Components gameObject = ReadComponents(archive, root);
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
            Components current = index == 0 ? gameObject : ReadComponents(archive, archive.Resolve(owner));
            if (owner != current.Id || current.Transform != item.Transform || Local(transform.Parent) != item.Parent)
            {
                throw new InvalidDataException("Inconsistent GameObject and Transform links.");
            }

            Quaternion rotation = transform.Local.Rotation;
            if (rotation.LengthSquared() == 0)
            {
                throw new InvalidDataException("Invalid zero rotation in Unity transform.");
            }

            UnityGameObject source = current.Source;
            UnityLocalTransform local = transform.Local with { Rotation = Quaternion.Normalize(rotation) };
            int parentIndex = item.Parent == 0 ? -1 : transforms[item.Parent];
            string path = parentIndex < 0 ? "" : parentIndex == 0 ? source.Name : nodes[parentIndex].Path + "/" + source.Name;
            bool active = source.Active && (parentIndex < 0 || nodes[parentIndex].Active);
            nodes.Add(new UnityModelNode(source.Name, path, parentIndex, local, active)
            {
                ObjectId = owner,
                TransformId = item.Transform,
                Rect = transform.Rect,
                Layer = source.Layer,
                Tag = source.Tag
            });
            nodeIndices.TryAdd(source.Name, index);
            if (current.Renderer != 0)
            {
                pending.Add((current, index));
            }

            foreach (UnityReference child in transform.Children)
            {
                queue.Enqueue((Local(child), item.Transform));
            }
        }

        // Resolve bones only after collecting the entire transform hierarchy.
        ModelBindings bindings = new(archive, assets);
        foreach ((Components owner, int node) in pending)
        {
            UnityRenderer renderer = archive.ReadRenderer(archive.Resolve(owner.Renderer));
            CheckOwner(renderer.Settings.Owner, owner.Id);
            if (renderer.Settings.Subsets.Count != 0 || renderer is UnityMeshRenderer { AdditionalVertexStreams.IsNull: false })
            {
                throw new NotSupportedException("Static batching and additional Unity vertex streams are not supported.");
            }
            UnityModelMaterial[] materials = bindings.Materials(renderer.Settings.Materials);
            switch (renderer)
            {
                case UnitySpriteRenderer sprite when owner.Filter == 0 && owner.Text == 0:
                    sprites.Add(bindings.Sprite(node, sprite, materials));
                    break;
                case UnityMeshRenderer textRenderer when owner.Text != 0 && owner.Filter == 0:
                    // TextMesh creates its glyph vertices at runtime and has no MeshFilter.
                    UnityTextMesh text = archive.ReadTextMesh(archive.Resolve(owner.Text));
                    CheckOwner(text.Owner, owner.Id);
                    texts.Add(new UnityModelText(node, textRenderer, text, materials));
                    break;
                case UnityMeshRenderer when owner.Filter != 0 && owner.Text == 0:
                    UnityMeshFilter filter = archive.ReadMeshFilter(archive.Resolve(owner.Filter));
                    CheckOwner(filter.Owner, owner.Id);
                    AddMesh(node, renderer, bindings.Mesh(filter.Mesh), [], transforms, materials);
                    break;
                case UnitySkinnedRenderer skin when owner.Filter == 0 && owner.Text == 0:
                    AddMesh(node, renderer, bindings.Mesh(skin.Mesh), skin.Bones, transforms, materials);
                    break;
                default:
                    throw new InvalidDataException("Mismatched Unity renderer and geometry components.");
            }
        }
        Meshes = renderers.Select(renderer => renderer.Mesh).ToArray();
        Textures = bindings.Textures.ToArray();
    }

    private void AddMesh(int node, UnityRenderer renderer, UnityMesh mesh, IReadOnlyList<UnityReference> bones, Dictionary<long, int> transforms, UnityModelMaterial[] materials)
    {
        if (renderer is UnitySkinnedRenderer && bones.Count != mesh.BindPoses.Count || materials.Length != mesh.Submeshes.Count)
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
        renderers.Add(new UnityModelRenderer(node, renderer.Settings.Enabled, mesh, boneIndices, materials) { Source = renderer });
    }

    private readonly record struct Components(long Id, UnityGameObject Source, long Transform, long Renderer, long Filter, long Text);

    private static Components ReadComponents(UnityArchive archive, UnityObject asset)
    {
        UnityGameObject source = archive.ReadGameObject(asset);
        long transform = 0;
        long renderer = 0;
        long filter = 0;
        long text = 0;
        foreach ((int component, UnityReference pointer) in source.Components)
        {
            switch (component)
            {
                case 4:
                case 224:
                    Assign(ref transform, component, pointer);
                    break;
                case 23:
                case 137:
                case 212:
                    Assign(ref renderer, component, pointer);
                    break;
                case 33:
                    Assign(ref filter, component, pointer);
                    break;
                case 102:
                    Assign(ref text, component, pointer);
                    break;
            }
        }
        if (transform == 0)
        {
            throw new InvalidDataException($"Unity object {asset.PathId} has no transform.");
        }
        return new Components(asset.PathId, source, transform, renderer, filter, text);

        void Assign(ref long slot, int component, UnityReference pointer)
        {
            long id = Local(pointer);
            if (slot != 0 || id == 0 || archive.Resolve(id).ClassId != component)
            {
                throw new InvalidDataException($"Duplicate or invalid component {component} on Unity object {asset.PathId}.");
            }
            slot = id;
        }
    }

    private static void CheckOwner(UnityReference pointer, long owner)
    {
        if (Local(pointer) != owner)
        {
            throw new InvalidDataException("A Unity component must belong to its GameObject.");
        }
    }

    private static long Local(UnityReference pointer)
    {
        if (pointer.FileId != 0)
        {
            throw new NotSupportedException("Expected a local Unity hierarchy link.");
        }
        return pointer.PathId;
    }
}
