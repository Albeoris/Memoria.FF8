using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class WorldResources
{
    private readonly UnityArchive embedded;
    private readonly Dictionary<string, UnityTexture2D> localTextures = [];

    private readonly Dictionary<int, FieldSps> worldSprites = [];
    private FieldTextureBank? worldSpriteTextures;

    public FieldTextureBank SpriteTextures => worldSpriteTextures ??= FieldTextureBank.Parse(embedded.ReadTextAsset(embedded.Assets["embeddedasset/worldsps/fx.tcb"]));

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

    public UnityTexture2D Shadow => LocalTexture("shadow/shadow_plate");
    public UnityTexture2D Clouds => LocalTexture("movefrombundle/cloud_seamless_3_alpha");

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
            string key = "embeddedasset/worldmap_local/" + name;
            UnityObject? asset = embedded.Entries.FirstOrDefault(pair => pair.Key == key && pair.Value.ClassId == 28).Value;
            if (asset == null)
            {
                throw new InvalidDataException($"Missing world map texture '{name}'.");
            }
            result = embedded.ReadTexture2D(asset);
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
        if (Within(1291, -928, 59))
        {
            return Weather[2];
        }
        if (Within(1288, -941, 86) || Within(500, -790, 180))
        {
            return Weather[1];
        }
        if (Disc == 4 && DistanceToEva(position) < 101.875f)
        {
            return Weather[3];
        }
        return Weather[0];

        bool Within(float x, float z, float radius)
        {
            return Vector2.DistanceSquared(new Vector2(position.X, position.Z), new Vector2(x, z)) < radius * radius;
        }
    }
}
