using System.Buffers.Binary;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Runtime.Tests;

public static partial class UnityTests
{
    private static void CheckModelRoots(UnityAssetSet set, UnityArchive file)
    {
        HashSet<long> objects = [];
        HashSet<long> transforms = [];
        int meshes = 0;
        int skins = 0;
        int texts = 0;
        int sprites = 0;
        foreach (UnityObject item in file.Objects.Values)
        {
            if (item.ClassId is not (4 or 224))
            {
                continue;
            }

            UnityTransform transform = file.ReadTransform(item);
            if (!transform.Parent.IsNull)
            {
                continue;
            }

            // Scene roots and their nested renderers need not have entries in the resource catalog.
            UnityModel model = UnityModel.Read(set, file, file.Objects[transform.Owner.PathId]);
            foreach (UnityModelNode node in model.Nodes)
            {
                Require(objects.Add(node.ObjectId) && transforms.Add(node.TransformId), "unique transform hierarchy ownership");
                Require((node.Rect != null) == (file.Objects[node.TransformId].ClassId == 224), "model RectTransform data");
            }
            foreach (UnityModelRenderer renderer in model.Renderers)
            {
                if (renderer.Source is UnitySkinnedRenderer)
                {
                    skins++;
                }
                else
                {
                    meshes++;
                }
                Require(renderer.Materials.Count == renderer.Mesh.Submeshes.Count, "model geometry material slots");
            }
            foreach (UnityModelText label in model.Texts)
            {
                Require(label.Renderer.Settings.Owner == label.Text.Owner && label.Text.Owner.PathId == model.Nodes[label.NodeIndex].ObjectId, "text geometry owner");
                texts++;
            }
            foreach (UnityModelSprite sprite in model.Sprites)
            {
                Require(sprite.Renderer.Sprite.IsNull == (sprite.Sprite == null) && (sprite.Sprite == null) == (sprite.Texture == null), "sprite assignment and external image");
                sprites++;
            }
            foreach (UnityModelPart part in model.Pose())
            {
                Require(part.Normals.Length == part.Vertices.Length && part.Uvs.Length == part.Vertices.Length, "posed vertex attributes");
                for (int i = 0; i < part.Vertices.Length; i++)
                {
                    Require(float.IsFinite(part.Vertices[i].LengthSquared()) && float.IsFinite(part.Normals[i].LengthSquared()) && float.IsFinite(part.Uvs[i].LengthSquared()), "finite model-space pose");
                }
            }
        }

        Require(objects.Count == Count(1) && transforms.Count == Count(4) + Count(224), "all scene and resource hierarchies");
        Require(meshes == Count(33) && meshes + texts == Count(23) && texts == Count(102) && skins == Count(137) && sprites == Count(212), "all static, text, skinned and sprite renderers");

        int Count(int classId)
        {
            return file.Objects.Values.Count(asset => asset.ClassId == classId);
        }
    }

    private static void TestMeshBoundaries()
    {
        using MemoryStream data = new();
        using BinaryWriter writer = new(data);
        writer.Write(0);
        writer.Write(2);
        for (int i = 0; i < 2; i++)
        {
            writer.Write(i * 6);
            writer.Write(3);
            writer.Write(0);
            writer.Write(0);
            writer.Write(3);
            writer.Write(new byte[24]);
        }
        writer.Write(new byte[32]); // Empty shape and bind pose tables, root hash and flags.
        writer.Write(12);
        writer.Write(new byte[] { 0, 0, 1, 0, 2, 0, 2, 0, 1, 0, 0, 0 });
        writer.Write(0);
        writer.Write(3);
        writer.Write(3);
        writer.Write(4);
        int channels = (int)data.Position;
        writer.Write(new byte[] { 0, 0, 0, 3, 0, 12, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0 });
        int payload = (int)data.Position;
        writer.Write(72);
        writer.Write(new byte[72]);
        writer.Write(new byte[200]); // Empty packed vectors, bounds, usage flags and collision tables.

        byte[] mesh = data.ToArray();
        UnityMesh geometry = UnityMesh.Parse(mesh);
        Require(geometry.Submeshes[1].SequenceEqual([2, 1, 0]), "independently indexed submeshes");
        BinaryPrimitives.WriteInt32LittleEndian(mesh.AsSpan(8 + 44), 0);
        Expect<InvalidDataException>(() => UnityMesh.Parse(mesh));
        BinaryPrimitives.WriteInt32LittleEndian(mesh.AsSpan(8 + 44), 6);
        mesh[channels + 5] = 8;
        Expect<InvalidDataException>(() => UnityMesh.Parse(mesh));
        mesh[channels + 5] = 12;
        BinaryPrimitives.WriteInt32LittleEndian(mesh.AsSpan(payload), 76);
        Expect<InvalidDataException>(() => UnityMesh.Parse([.. mesh, 0, 0, 0, 0]));
    }

    private static void TestModelComponents()
    {
        string path = Path.GetTempFileName();
        try
        {
            byte[] transform = Component(108);
            BinaryPrimitives.WriteSingleLittleEndian(transform.AsSpan(24), 1);
            BinaryPrimitives.WriteSingleLittleEndian(transform.AsSpan(92), 240);
            BinaryPrimitives.WriteSingleLittleEndian(transform.AsSpan(96), 160);
            UnityModel canvas = Read((224, transform));
            Require(canvas.Nodes.Single() is { ObjectId: 2, TransformId: 3, Rect.SizeDelta: { X: 240, Y: 160 } }, "RectTransform root geometry");

            byte[] renderer = Component(116);
            renderer[12] = 1;
            byte[] text = Component(68);
            text[12] = 1;
            text[16] = (byte)'A';
            UnityModel label = Read((4, transform[..68]), (23, renderer), (102, text));
            Require(label.Texts.Single() is { NodeIndex: 0, Text.Text: "A", Renderer.Settings.Enabled: true } && label.Pose().Count == 0, "TextMesh renderer without static geometry");

            byte[] sprite = Component(132);
            UnityModel placeholder = Read((4, transform[..68]), (212, sprite));
            Require(placeholder.Sprites.Single() is { Sprite: null, Texture: null } && placeholder.Meshes.Count == 0, "unassigned SpriteRenderer");

            Expect<InvalidDataException>(() => Read((4, transform[..68]), (23, renderer)));
            Expect<InvalidDataException>(() => Read((4, transform[..68]), (224, transform)));
            text[4] = 9;
            Expect<InvalidDataException>(() => Read((4, transform[..68]), (23, renderer), (102, text)));
        }
        finally
        {
            File.Delete(path);
        }

        static byte[] Component(int length)
        {
            byte[] bytes = new byte[length];
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(4), 2);
            return bytes;
        }

        UnityModel Read(params (int ClassId, byte[] Bytes)[] components)
        {
            using MemoryStream data = new();
            using BinaryWriter writer = new(data);
            writer.Write(components.Length);
            for (int i = 0; i < components.Length; i++)
            {
                writer.Write(components[i].ClassId);
                writer.Write(0);
                writer.Write(3L + i);
            }
            writer.Write(0);
            writer.Write(0);
            writer.Write((ushort)0);
            writer.Write(true);
            File.WriteAllBytes(path, BuildBundle(lastClass: 1, lastObject: data.ToArray(), components: components));
            using UnityArchive file = UnityArchive.Open(path);
            return UnityModel.Read(file, file.Objects[2]);
        }
    }
}
