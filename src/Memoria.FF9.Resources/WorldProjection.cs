using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public readonly record struct WorldProjection(float Near, float Far);
public readonly record struct WorldFogComponent(bool Enabled, bool Distance, bool Radial, bool HeightFog, float Height, float Density, float StartDistance, string Shader);
public readonly record struct WorldRainComponent(bool Enabled, int Count, int Maximum, int Strength, int Speed, int Over, int Generation, float Factor, Vector3 Offset);
public readonly record struct WorldMapSettings(float DetectionFarPlane, bool CullBlocks, bool DrawGizmos, bool WrapWorld, bool EnableFog, bool ShowWalkMeshes);
public sealed record WorldScene(UnityCamera Camera, UnityRenderSettings Rendering, IReadOnlyList<UnityLight> Lights, WorldFogComponent Fog, WorldRainComponent Rain, WorldMapSettings Settings, WorldTextureBank Textures, IReadOnlyList<WorldBlockPlacement> Blocks, string OceanPrefab)
{
    public WorldWeather ApplyLights(WorldWeather weather)
    {
        return weather with
        {
            Light0 = weather.Light0 * Strength(Lights[0]),
            Light1 = weather.Light1 * Strength(Lights[1]),
            Light2 = weather.Light2 * Strength(Lights[2])
        };

        static float Strength(UnityLight light)
        {
            return light.Enabled ? light.Intensity : 0;
        }
    }
}

public sealed partial class Ff9Resources
{
    private WorldScene ReadWorldScene(string oceanPrefab)
    {
        UnityAssetSet files = InterfaceFiles();
        UnityArchive main = files.Open(Path.Combine(data, "mainData"));
        UnityObject settings = main.Objects.Values.Single(o => o.ClassId == 141);
        UnityBuildSettings build = (UnityBuildSettings)main.ReadProjectManager(settings);
        UnityArchive level = files.Open(Path.Combine(data, build.SceneFile("WorldMap.unity")));
        UnityCamera camera = level.Objects.Values.Where(item => item.ClassId == 20).Select(level.ReadCamera).Single(item => Owner(item.Owner) == "WorldCamera");
        if (!(camera.Near > 0 && camera.Far > camera.Near) || camera.Orthographic)
        {
            throw new InvalidDataException("Invalid world perspective camera.");
        }

        UnityRenderSettings rendering = level.ReadRenderSettings(level.Objects.Values.Single(item => item.ClassId == 104));
        Dictionary<string, UnityLight> lights = level.Objects.Values.Where(item => item.ClassId == 108).Select(level.ReadLight).ToDictionary(item => Owner(item.Owner), StringComparer.Ordinal);
        WorldFogComponent? fog = null;
        WorldRainComponent? rain = null;
        WorldMapSettings? map = null;
        WorldTextureBank? textures = null;
        WorldBlockPlacement[] blocks = new WorldBlockPlacement[WorldGrid.Columns * WorldGrid.Rows];
        foreach (UnityObject component in level.Objects.Values.Where(item => item.ClassId == 114))
        {
            UnityMonoBehaviour behaviour = level.ReadMonoBehaviour(component);
            (UnityArchive source, UnityObject script) = files.Resolve(level, behaviour.Script);
            string type = source.ReadMonoScript(script).ClassName;
            if (type is not ("WMBlock" or "WMRenderTextureBank" or "GlobalFog" or "WorldRainRenderer" or "WMWorldSettings"))
            {
                continue;
            }

            UnityField fields = files.ReadTree(level, component);
            switch (type)
            {
                case "WMBlock":
                    WorldBlockPlacement placement = WorldBlockPlacement.Read(fields);
                    if ((uint)placement.InitialX >= WorldGrid.Columns || (uint)placement.InitialY >= WorldGrid.Rows ||
                        placement.Number != placement.InitialY * WorldGrid.Columns + placement.InitialX || blocks[placement.Number] != null)
                    {
                        throw new InvalidDataException($"Invalid world placement {placement.Number}.");
                    }
                    blocks[placement.Number] = placement;
                    break;
                case "GlobalFog" when behaviour.Owner == camera.Owner:
                    (UnityArchive file, UnityObject shader) = files.Resolve(level, fields["fogShader"].Reference());
                    fog = new WorldFogComponent(behaviour.Enabled, Flag("distanceFog"), Flag("useRadialDistance"), Flag("heightFog"),
                        fields["height"].Single(), fields["heightDensity"].Single(), fields["startDistance"].Single(), file.ReadShaderName(shader));
                    break;
                case "WorldRainRenderer" when behaviour.Owner == camera.Owner:
                    rain = new WorldRainComponent(behaviour.Enabled, fields["numRain"].Int32(), fields["maxRain"].Int32(), fields["strength"].Int32(),
                        fields["speed"].Int32(), fields["over"].Int32(), fields["gen"].Int32(), fields["factor"].Single(), fields["offset"].Point3());
                    break;
                case "WMRenderTextureBank":
                    textures = WorldTextureBank.Read(fields);
                    break;
                case "WMWorldSettings":
                    map = new WorldMapSettings(fields["FarClipPlaneForDetection"].Single(), Flag("CullBlocks"), Flag("DrawGizmos"), Flag("WrapWorld"), Flag("EnableFog"), Flag("ShowWalkMeshes"));
                    break;
            }

            bool Flag(string key) => fields[key].Byte() != 0;
        }
        if (fog == null || rain == null || map == null || textures == null || blocks.Any(block => block == null))
        {
            throw new InvalidDataException("The selected world scene is incomplete.");
        }
        return new WorldScene(camera, rendering, [lights["DirectionalLight0"], lights["DirectionalLight1"], lights["DirectionalLight2"]], fog.Value, rain.Value, map.Value, textures, blocks, oceanPrefab);

        string Owner(UnityReference reference)
        {
            (UnityArchive file, UnityObject owner) = files.Resolve(level, reference);
            return file.ReadGameObject(owner).Name;
        }
    }
}
