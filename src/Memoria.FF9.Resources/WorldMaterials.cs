using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed class WorldMaterial
{
    private readonly UnityTexture2D[] frames;
    private readonly int period;
    private readonly bool reverse;

    public string Name { get; }
    public int FrameCount => frames.Length;

    internal WorldMaterial(string name, UnityTexture2D[] frames, int period = 0, bool reverse = false)
    {
        Name = name;
        this.frames = frames;
        this.period = period;
        this.reverse = reverse;
    }

    public UnityTexture2D TextureAt(int frame)
    {
        if (frames.Length == 1 || period == 0)
        {
            return frames[0];
        }
        int tick = Math.Max(frame, 0) / period;
        if (reverse)
        {
            int last = frames.Length - 1;
            return frames[last - Math.Abs(tick % (last * 2) - last)];
        }
        return frames[tick % frames.Length];
    }
}

public sealed partial class WorldResources
{
    private readonly Dictionary<WorldMesh, UnityObject> meshOwners = [];
    private readonly Dictionary<WorldMesh, WorldMaterial> meshMaterials = [];
    private readonly Dictionary<long, WorldMaterial> materials = [];
    private readonly int[] beachPeriods;

    public WorldMaterial Material(WorldMesh mesh)
    {
        if (meshMaterials.TryGetValue(mesh, out WorldMaterial? material))
        {
            return material;
        }
        if (!meshOwners.TryGetValue(mesh, out UnityObject? owner))
        {
            throw new ArgumentException("The mesh belongs to a different world.", nameof(mesh));
        }

        byte[] renderer = Component(owner, 23);
        if (Number(renderer, 56) != 1)
        {
            throw new NotSupportedException($"Expected one material on world mesh '{mesh.Name}'.");
        }
        UnityObject entry = Reference(renderer, 60, 21);
        if (!materials.TryGetValue(entry.PathId, out material))
        {
            material = ReadWorldMaterial(entry);
            materials.Add(entry.PathId, material);
        }
        meshMaterials.Add(mesh, material);
        return material;
    }

    private WorldMaterial ReadWorldMaterial(UnityObject entry)
    {
        byte[] data = archive.ReadObject(entry);
        string name = archive.ReadName(entry);
        // Texture environments use an aligned property name, an object reference and a UV transform.
        int property = data.AsSpan().IndexOf("\b\0\0\0_MainTex"u8);
        if (property < 0 || (property & 3) != 0 || property > data.Length - 40)
        {
            throw new InvalidDataException($"Missing main texture on world material '{name}'.");
        }
        if (Number(data, property + 24) != BitConverter.SingleToInt32Bits(1) || Number(data, property + 28) != BitConverter.SingleToInt32Bits(1) || Number(data, property + 32) != 0 || Number(data, property + 36) != 0)
        {
            throw new NotSupportedException($"Nonidentity world material UV transform on '{name}'.");
        }

        if (name is "VolcanoCrater1" or "VolcanoCrater2" or "VolcanoLava1" or "VolcanoLava2")
        {
            UnityObject target = Reference(data, property + 12, 84);
            if (archive.ReadName(target) != name)
            {
                throw new InvalidDataException("Mismatched volcano render target.");
            }
            return new WorldMaterial(name, [ReadVolcano(name)]);
        }

        UnityObject texture = Reference(data, property + 12, 28);
        int period = name switch
        {
            "Beach1" => beachPeriods[0],
            "Beach2" => beachPeriods[1],
            "Sea6" => 4,
            "Sea1" or "Sea2" or "Sea3" or "Sea4" or "Sea5" or "River" or "RiverJoint" => 5,
            _ => 0
        };
        if (period == 0)
        {
            return new WorldMaterial(name, [archive.ReadTexture2D(texture)]);
        }
        string frameName = archive.ReadName(texture);
        int split = frameName.LastIndexOf('_');
        if (split < 1)
        {
            throw new InvalidDataException($"Missing frame suffix on world texture '{frameName}'.");
        }
        bool beach = name is "Beach1" or "Beach2";
        UnityTexture2D[] frames = new UnityTexture2D[beach || name == "Sea6" ? 4 : 6];
        for (int i = 0; i < frames.Length; i++)
        {
            frames[i] = archive.ReadTexture2D(Asset($"textures/{frameName[..split]}_{i}.png"));
        }
        return new WorldMaterial(name, frames, period, beach);
    }

    private UnityTexture2D ReadVolcano(string name)
    {
        int page = name[^1] - '1';
        int y = name.StartsWith("VolcanoCrater", StringComparison.Ordinal) ? 128 : 192;
        string stem = $"materials/{page}_4_0_{y}";
        UnityTexture2D indices = archive.ReadTexture2D(Asset(stem + ".png"));
        UnityTexture2D palette = archive.ReadTexture2D(Asset(stem + "_clut.png"));
        if (indices.Format != 3 || palette.Format != 3 || palette.Width != 16 || palette.Height != 16)
        {
            throw new InvalidDataException($"Invalid volcano palette for '{name}'.");
        }
        byte[] pixels = new byte[indices.Width * indices.Height * 3];
        for (int i = 0; i < pixels.Length; i += 3)
        {
            palette.Data.AsSpan(indices.Data[i] * 3, 3).CopyTo(pixels.AsSpan(i));
        }
        return new UnityTexture2D(name, indices.Width, indices.Height, 3, 1, pixels);
    }
}
