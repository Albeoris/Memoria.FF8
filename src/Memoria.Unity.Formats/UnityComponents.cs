using System.Numerics;

namespace Memoria.Unity.Formats;

public readonly record struct UnityComponent(int ClassId, UnityReference Object);
public sealed record UnityGameObject(string Name, uint Layer, ushort Tag, bool Active, IReadOnlyList<UnityComponent> Components);
public sealed record UnityRectTransform(Vector2 AnchorMin, Vector2 AnchorMax, Vector2 AnchoredPosition, Vector2 SizeDelta, Vector2 Pivot);
public sealed record UnityTransform(UnityReference Owner, UnityLocalTransform Local, IReadOnlyList<UnityReference> Children, UnityReference Parent, UnityRectTransform? Rect);
public sealed record UnityMonoScript(string Name, int ExecutionOrder, string PropertiesHash, string ClassName, string Namespace, string AssemblyName, bool IsEditorScript);
public sealed record UnityMonoBehaviour(UnityReference Owner, bool Enabled, UnityReference Script, string Name, ReadOnlyMemory<byte> Fields);
public sealed record UnitySprite(string Name, Vector4 Rect, Vector2 Offset, Vector4 Border, float PixelsPerUnit, uint Extrude, UnityReference Texture, UnityReference Alpha, Vector3[] Vertices, ushort[] Indices, Vector4 TextureRect, Vector2 TextureOffset, uint Settings, Vector4 UvTransform);
public sealed record UnityAnimation(UnityReference Owner, bool Enabled, UnityReference DefaultClip, IReadOnlyList<UnityReference> Clips, int WrapMode, bool PlayAutomatically, bool AnimatePhysics, int CullingType);

public sealed partial class UnityArchive
{
    public UnityTexture2D ReadStandaloneSprite(UnityObject item, UnityAssetSet? links = null)
    {
        UnitySprite sprite = ReadSprite(item);
        (UnityArchive file, UnityObject source) = links != null
            ? links.Resolve(this, sprite.Texture)
            : sprite.Texture.FileId == 0 ? (this, this.Resolve(sprite.Texture.PathId)) : throw new InvalidDataException($"Missing linked archive for sprite {sprite.Name}.");
        UnityTexture2D texture = file.ReadTexture2D(source);
        Vector4 full = new(0, 0, texture.Width, texture.Height);
        // A tight mesh may cover only the opaque pixels of a full, unpacked texture.
        if (sprite.Rect != full || (sprite.Settings & 1) != 0 || !sprite.Alpha.IsNull)
        {
            throw new NotSupportedException($"Expected an unpacked sprite for {sprite.Name}.");
        }
        return texture;
    }

    public UnityGameObject ReadGameObject(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 1);
        UnityComponent[] components = new UnityComponent[reader.Count(16)];
        for (int i = 0; i < components.Length; i++)
        {
            components[i] = new UnityComponent(reader.Int32(), reader.Pointer());
        }
        uint layer = (uint)reader.Int32();
        string name = reader.AlignedString();
        ushort tag = reader.UInt16();
        bool active = reader.Byte() != 0;
        reader.Finish();
        return new UnityGameObject(name, layer, tag, active, components);
    }

    public UnityTransform ReadTransform(UnityObject asset)
    {
        bool rect = asset.ClassId == 224;
        UnityReader reader = UnityModelData.Open(this, asset, rect ? 224 : 4);
        UnityReference owner = reader.Pointer();
        Quaternion rotation = new(reader.Number(), reader.Number(), reader.Number(), reader.Number());
        UnityLocalTransform local = new(reader.Point(), rotation, reader.Point());
        UnityReference[] children = reader.Pointers();
        UnityReference parent = reader.Pointer();
        UnityRectTransform? bounds = rect ? new UnityRectTransform(reader.Point2(), reader.Point2(), reader.Point2(), reader.Point2(), reader.Point2()) : null;
        reader.Finish();
        return new UnityTransform(owner, local, children, parent, bounds);
    }

    public UnityMonoScript ReadMonoScript(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 115);
        UnityMonoScript script = new(reader.AlignedString(), reader.Int32(), Convert.ToHexString(reader.Bytes(16)), reader.AlignedString(), reader.AlignedString(), reader.AlignedString(), reader.Byte() != 0);
        reader.Finish();
        return script;
    }

    public UnityMonoBehaviour ReadMonoBehaviour(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 114);
        UnityReference owner = reader.Pointer();
        bool enabled = reader.Byte() != 0;
        reader.Align();
        UnityReference script = reader.Pointer();
        if ((uint)asset.ScriptIndex >= Scripts.Count || Scripts[asset.ScriptIndex] != script)
        {
            throw new InvalidDataException($"Inconsistent script link for Unity behaviour {asset.PathId}.");
        }
        string name = reader.AlignedString();
        return new UnityMonoBehaviour(owner, enabled, script, name, reader.Bytes((int)reader.Remaining));
    }

    public UnityAnimation ReadAnimation(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 111);
        UnityReference owner = reader.Pointer();
        bool enabled = reader.Byte() != 0;
        reader.Align();
        UnityReference clip = reader.Pointer();
        UnityReference[] clips = reader.Pointers();
        int wrapMode = reader.Int32();
        bool play = reader.Byte() != 0;
        bool physics = reader.Byte() != 0;
        reader.Align();
        int culling = reader.Int32();
        reader.Finish();
        return new UnityAnimation(owner, enabled, clip, clips, wrapMode, play, physics, culling);
    }

    public UnitySprite ReadSprite(UnityObject asset)
    {
        UnityReader reader = UnityModelData.Open(this, asset, 213);
        string name = reader.AlignedString();
        Vector4 rect = reader.Point4();
        Vector2 offset = reader.Point2();
        Vector4 border = reader.Point4();
        float pixels = reader.Number();
        uint extrude = (uint)reader.Int32();
        UnityReference texture = reader.Pointer();
        UnityReference alpha = reader.Pointer();
        Vector3[] vertices = new Vector3[reader.Count(12)];
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = reader.Point();
        }
        ushort[] indices = new ushort[reader.Count(2)];
        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = reader.UInt16();
            if (indices[i] >= vertices.Length)
            {
                throw new InvalidDataException($"Unity sprite '{name}' index exceeds its vertex count.");
            }
        }
        reader.Align();
        UnitySprite sprite = new(name, rect, offset, border, pixels, extrude, texture, alpha, vertices, indices, reader.Point4(), reader.Point2(), (uint)reader.Int32(), reader.Point4());
        reader.Finish();
        return sprite;
    }
}
