using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed class WorldMaterial
{
    private readonly UnityTexture2D?[] frames;
    private readonly int period;
    private readonly bool reverse;
    private readonly Func<int, UnityTexture2D>? paletteFrame;
    private readonly float paletteSpeed;

    public string Name => Properties.Name;
    public string Shader { get; }
    public UnityMaterial Properties { get; }
    public UnityTexture2D? Detail { get; }
    public int FrameCount => frames.Length;

    internal WorldMaterial(UnityMaterial properties, string shader, UnityTexture2D? detail, UnityTexture2D?[] frames, int period = 0, bool reverse = false, float paletteSpeed = 0, Func<int, UnityTexture2D>? paletteFrame = null)
    {
        Properties = properties;
        Shader = shader;
        Detail = detail;
        this.frames = frames;
        this.period = period;
        this.reverse = reverse;
        this.paletteSpeed = paletteSpeed;
        this.paletteFrame = paletteFrame;
    }

    public Vector2 OffsetAt(int frame)
    {
        Vector2 offset = Properties.Textures["_MainTex"].Offset;
        float rate = Name switch
        {
            "Stream" => 0.018f,
            "Falls" => 0.05f,
            "WaterShrine_mat" or "quicksand_mat" => 0.007f,
            _ => 0
        };
        int elapsed = Math.Max(frame, WorldResources.StartupFrames) - WorldResources.StartupFrames;
        return offset + new Vector2(0, elapsed * rate % 1);
    }

    public UnityTexture2D TextureAt(int frame)
    {
        frame = Math.Max(frame, 0);
        if (paletteFrame != null)
        {
            // Unity's _Time.x advances once per 20 seconds, or 400 world ticks.
            int shift = (int)(Math.Floor(frame * (double)paletteSpeed / 400) % frames.Length);
            return frames[shift] ??= paletteFrame(shift);
        }

        int elapsed = Math.Max(0, frame - WorldResources.StartupFrames);
        int tick = period == 0 ? 0 : elapsed / period;
        if (reverse && period > 0 && elapsed > 0)
        {
            // Both beaches start at frame zero. The second tests counter + 2 before taking the remainder.
            int phase = WorldResources.StartupFrames - 1 + (Name == "Beach2" ? 2 : 0);
            int last = frames.Length - 1;
            tick = (int)(((long)elapsed + phase) / period - phase / period) % (last * 2);
            tick = last - Math.Abs(tick - last);
        }
        return frames[tick % frames.Length]!;
    }
}

public sealed partial class WorldResources
{
    public const int StartupFrames = 5;
    public WorldTextureAnimations TextureAnimations { get; }

    private readonly Dictionary<WorldMesh, UnityObject> meshOwners = [];
    private readonly Dictionary<WorldMesh, WorldMaterial> meshMaterials = [];
    private readonly Dictionary<long, WorldMaterial> materials = [];
    private readonly Dictionary<long, UnityTexture2D> detailTextures = [];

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

    private UnityObject Local(UnityReference reference, int classId)
    {
        if (reference.FileId != 0 || !archive.Objects.TryGetValue(reference.PathId, out UnityObject? obj) || obj.ClassId != classId)
        {
            throw new InvalidDataException($"Invalid world material reference to class {classId}.");
        }
        return obj;
    }

    private WorldMaterial ReadWorldMaterial(UnityObject entry)
    {
        UnityMaterial properties = archive.ReadMaterial(entry);
        string name = properties.Name;
        string shader = archive.ReadShaderName(Local(properties.Shader, 48));
        if (!properties.Textures.TryGetValue("_MainTex", out UnityTextureBinding? main))
        {
            throw new InvalidDataException($"Missing main texture on world material '{name}'.");
        }

        UnityTexture2D? detail = null;
        if (properties.Textures.TryGetValue("_DetailTex", out UnityTextureBinding? binding) && !binding.Texture.IsNull)
        {
            UnityObject obj = Local(binding.Texture, 28);
            if (!detailTextures.TryGetValue(obj.PathId, out detail))
            {
                detail = archive.ReadTexture2D(obj);
                detailTextures.Add(obj.PathId, detail);
            }
        }

        if (name is "VolcanoCrater1" or "VolcanoCrater2" or "VolcanoLava1" or "VolcanoLava2")
        {
            UnityRenderTexture target = archive.ReadRenderTexture(Local(main.Texture, 84));
            if (target.Name != name)
            {
                throw new InvalidDataException("Mismatched volcano render target.");
            }
            return ReadVolcano(properties, shader, detail, target);
        }

        UnityObject texture = Local(main.Texture, 28);
        int period = name switch
        {
            "Beach1" => TextureAnimations.Frames[0].Speed,
            "Beach2" => TextureAnimations.Frames[1].Speed,
            "Sea6" => 4,
            "Sea1" or "Sea2" or "Sea3" or "Sea4" or "Sea5" or "River" or "RiverJoint" => 5,
            _ => 0
        };
        if (period == 0)
        {
            return new WorldMaterial(properties, shader, detail, [archive.ReadTexture2D(texture)]);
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
        return new WorldMaterial(properties, shader, detail, frames, period, beach);
    }

    private WorldMaterial ReadVolcano(UnityMaterial properties, string shader, UnityTexture2D? detail, UnityRenderTexture target)
    {
        string name = properties.Name;
        int page = name[^1] - '1';
        bool crater = name.StartsWith("VolcanoCrater", StringComparison.Ordinal);
        int y = crater ? 128 : 192;
        UnityMaterial animator = archive.ReadMaterial(Asset($"materials/{page}_4_0_{y}_mat.mat"));
        UnityTexture2D indices = archive.ReadTexture2D(Local(animator.Textures["_MainTex"].Texture, 28));
        UnityTexture2D palette = archive.ReadTexture2D(Local(animator.Textures["_ClutTex"].Texture, 28));
        float speed = animator.Floats["_Speed"];
        if (indices.Format != 3 || palette.Format != 3 || palette.Width != 16 || palette.Height != 16 || !float.IsFinite(speed) || speed < 0 || archive.ReadShaderName(Local(animator.Shader, 48)) != "WorldMap/" + name)
        {
            throw new InvalidDataException($"Invalid volcano palette for '{name}'.");
        }

        int cycle = crater ? 79 : page == 0 ? 196 : 102;
        int limit = crater ? 78 : page == 0 ? 256 : 102;
        return new WorldMaterial(properties, shader, detail, new UnityTexture2D?[speed == 0 ? 1 : cycle], paletteSpeed: speed, paletteFrame: Expand);

        UnityTexture2D Expand(int shift)
        {
            byte[] pixels = new byte[indices.Width * indices.Height * 3];
            for (int i = 0; i < pixels.Length; i += 3)
            {
                int index = indices.Data[i];
                if (index < limit)
                {
                    index = (index + shift) % cycle;
                }
                palette.Data.AsSpan(index * 3, 3).CopyTo(pixels.AsSpan(i));
            }
            return new UnityTexture2D(target.Name, indices.Width, indices.Height, 3, 1, pixels) { Settings = target.Settings };
        }
    }
}
