using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class WorldResources
{
    private readonly UnityArchive embedded;
    private readonly Dictionary<string, UnityTexture2D> localTextures = [];

    private readonly Dictionary<int, FieldSps> worldSprites = [];
    private readonly Dictionary<int, UnityShaderPass> spritePasses = [];
    private WorldSpriteBank? spriteBank;
    private UnityModelPart? skyDome;
    private UnityModelPart? cloudDome;
    private UnityModelPart? shadowPlane;

    public WorldSpriteBank SpriteBank => spriteBank ??= new WorldSpriteBank(embedded.ReadTextAsset(embedded.Assets["embeddedasset/worldsps/fx.tcb"]));
    public FieldTextureBank SpriteTextures => SpriteBank.Textures;
    public IReadOnlyList<WorldEmitter> Emitters { get; }

    public UnityShaderPass SpritePass(int rate)
    {
        if (!spritePasses.TryGetValue(rate, out UnityShaderPass? pass))
        {
            if ((uint)rate > 4)
            {
                throw new ArgumentOutOfRangeException(nameof(rate));
            }
            string suffix = rate == 4 ? "none" : rate.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string key = $"embeddedasset/shaders/worldmap/wolrdmap-sps_abr_{suffix}";
            pass = UnityShaderPass.Read(embedded.ReadShader(embedded.Assets[key]));
            spritePasses.Add(rate, pass);
        }
        return pass;
    }

    public FieldSps Sprite(int id)
    {
        if (!worldSprites.TryGetValue(id, out FieldSps? effect))
        {
            if ((uint)id >= 40 || !embedded.Assets.TryGetValue($"embeddedasset/worldsps/fx{id:D2}.sps", out UnityObject? obj))
            {
                throw new InvalidDataException($"Missing world sprite {id}.");
            }
            effect = FieldSps.Parse(embedded.ReadTextAsset(obj));
            worldSprites.Add(id, effect);
        }
        return effect;
    }

    public UnityModelPart ShadowPlane => shadowPlane ??= ReadShadowPlane();
    public UnityTexture2D Shadow => ShadowPlane.Texture!;
    public UnityModelPart SkyDome => skyDome ??= Dome("bg", "WorldMap/SkyDome No Fog");
    public UnityModelPart CloudDome => cloudDome ??= Dome("sky", "WorldMap/Cloud No Fog");
    public UnityTexture2D Clouds => CloudDome.Texture!;

    private UnityModelPart ReadShadowPlane()
    {
        // The prefab references a quad from the built-in Unity resources. Its
        // position and uniform scale are supplied by the actor each tick.
        using UnityAssetSet links = new();
        UnityModel model = UnityModel.Read(links, embedded, LocalObject("shadow/wmshadow", 1));
        if (model.Nodes.Count != 1)
        {
            throw new InvalidDataException("Invalid world shadow hierarchy.");
        }
        IReadOnlyList<UnityModelPart> parts = model.Skin([Matrix4x4.CreateFromQuaternion(model.Nodes[0].Rest.Rotation)]);
        if (parts.Count != 1 || parts[0].Material?.ShaderName != "WorldMap/Shadow" || parts[0].Texture == null)
        {
            throw new InvalidDataException("Unsupported world shadow material.");
        }
        return parts[0];
    }

    private UnityModelPart Dome(string suffix, string shader)
    {
        UnityObject source = LocalObject($"movefrombundle/kworldpackeffectsky_{suffix}", 1);
        IReadOnlyList<UnityModelPart> parts = UnityModel.Read(embedded, source).Pose();
        if (parts.Count != 1 || parts[0].Material?.ShaderName != shader || parts[0].Texture == null)
        {
            throw new InvalidDataException($"Unsupported sky dome for {shader}.");
        }
        return parts[0];
    }

    private UnityObject LocalObject(string name, int classId)
    {
        string key = "embeddedasset/worldmap_local/" + name;
        return embedded.Entries.FirstOrDefault(pair => pair.Key == key && pair.Value.ClassId == classId).Value
            ?? throw new InvalidDataException($"Missing world map asset '{name}' of type {classId}.");
    }

    public UnityTexture2D ChocoboTexture(int actorIndex, int mesh)
    {
        string directory = actorIndex switch
        {
            3 => "00normalmaterial",
            4 => "01assasematerial",
            5 => "02yamamaterial",
            6 => "03umimaterial",
            7 => "04soramaterial",
            _ => throw new ArgumentOutOfRangeException(nameof(actorIndex))
        };
        int part = mesh switch
        {
            0 => 1,
            1 => 0,
            2 => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(mesh))
        };
        return LocalTexture($"characters/chocobo/{directory}/geo_sub_w0_003_{part}");
    }

    private UnityTexture2D LocalTexture(string name)
    {
        if (!localTextures.TryGetValue(name, out UnityTexture2D? result))
        {
            result = embedded.ReadTexture2D(LocalObject(name, 28));
            localTextures.Add(name, result);
        }
        return result;
    }

    public float DistanceToEva(Vector3 position)
    {
        return Disc == 4 ? Vector2.Distance(new Vector2(position.X, position.Z), new Vector2(196158, -81825) / WorldGrid.FixedPointScale) : 0;
    }

    public WorldWeather WeatherAt(Vector3 position, int mode)
    {
        if ((uint)mode < Weather.Count)
        {
            return Weather[mode];
        }
        if (mode != 4)
        {
            throw new InvalidDataException($"Invalid world weather selector {mode}.");
        }
        return Weather[WeatherRegion(position)];
    }

    public int WeatherRegion(Vector3 position)
    {
        if (Within(1291, -928, 59))
        {
            return 2;
        }
        if (Within(1288, -941, 86) || Within(500, -790, 180))
        {
            return 1;
        }
        if (Disc == 4 && DistanceToEva(position) < 101.875f)
        {
            return 3;
        }
        return 0;

        bool Within(float x, float z, float radius)
        {
            return Vector2.DistanceSquared(new Vector2(position.X, position.Z), new Vector2(x, z)) < radius * radius;
        }
    }
}
