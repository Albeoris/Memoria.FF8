using System.Numerics;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public readonly record struct WorldDomeLayer(UnityReference Transform, UnityReference Material);
public readonly record struct WorldSkyShape(float HorizontalOffset, float VerticalScale);
public sealed record WorldDome(WorldDomeLayer Sky, WorldDomeLayer Background, WorldDomeLayer Fog, float VerticalOffset, WorldSkyShape Fine, WorldSkyShape Sunset, WorldSkyShape Night);
public sealed record WorldGarden(UnityReference Shadow, bool HasShadow, bool InSpecialZone, bool CheckedZone, bool LoadedNewShader);
public sealed record WorldSceneTransform(Quaternion Rotation, Vector3 Position, int ScreenDistance, int ClipDistance, Vector2 OffCenter);
public sealed record WorldSceneEffects(UnityReference Sky, IReadOnlyDictionary<WorldEffect, UnityReference> Sources, IReadOnlyList<UnityReference> Thunder1, IReadOnlyList<UnityReference> Thunder2, IReadOnlyList<UnityReference> Arches);
public sealed record WorldSceneChocobos(IReadOnlyList<UnityReference> Normal, IReadOnlyList<UnityReference> ShallowWater, IReadOnlyList<UnityReference> Mountain, IReadOnlyList<UnityReference> Ocean, IReadOnlyList<UnityReference> Sky, IReadOnlyList<UnityReference> Current);

/// <summary>Initial world links before the loader instantiates actors, effect models and dome meshes.</summary>
public sealed record WorldSceneRoot(
    int Version, UnityReference Disc, UnityReference MovingObjects, UnityReference Settings,
    WorldDome Dome, UnityReference SeaPrefab, UnityReference SpriteSystem, IReadOnlyList<UnityReference> Trees,
    WorldGarden Garden, int WalkMesh, int Triangle, WorldSceneEffects Effects, WorldSceneChocobos Chocobos,
    UnityReference Quicksand, UnityReference WaterShrine, WorldSceneTransform Transform, IReadOnlyList<UnityReference> Shadows)
{
    internal static WorldSceneRoot Read(UnityField tree)
    {
        Dictionary<string, UnityField> fields = tree.Fields().ToDictionary(f => f.Node.Name, StringComparer.Ordinal);
        WorldDome dome = new(
            new WorldDomeLayer(Link("SkyDome_Sky"), Link("SkyDome_SkyMaterial")),
            new WorldDomeLayer(Link("SkyDome_Bg"), Link("SkyDowm_BgMaterial")),
            new WorldDomeLayer(Link("SkyDome_Fog"), Link("SkyDowm_FogMaterial")),
            fields["offsetY"].Single(), Shape("Fine"), Shape("Sunset"), Shape("Night"));
        WorldGarden garden = new(Link("AirGardenShadow"), Flag("HasAirGardenShadow"), Flag("AirGardenIsInSpecialZone"), Flag("DidCheckIfAirGardenIsInSpecialZone"), Flag("DidLoadNewAirGardenShader"));
        const string prefix = "kWorldPackEffect";
        WorldSceneEffects effects = new(
            Link(prefix + "Sky"), Enum.GetValues<WorldEffect>().ToDictionary(effect => effect, effect => Link(prefix + effect)),
            Links(prefix + "Thunder1s"), Links(prefix + "Thunder2s"), Links(prefix + "Archs"));
        WorldSceneChocobos chocobos = new(
            Links("NormalChocoboTexture"), Links("AsaseChocoboTexture"), Links("YamaChocoboTexture"),
            Links("UmiChocoboTexture"), Links("SoraChocoboTexture"), Links("CurrentChocoboTextures"));
        Vector4 rotation = fields["Rotation"].Point4();
        WorldSceneTransform transform = new(new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W), fields["Position"].Point3(),
            fields["PsxGeomScreen"].Int32(), fields["ClipDistance"].Int32(), new Vector2(fields["OffCenterOffsetX"].Single(), fields["OffCenterOffsetY"].Single()));
        return new WorldSceneRoot(
            fields["Version"].Int32(), Link("WorldDisc"), Link("TranslatingObjectsGroup"), Link("Settings"), dome, Link("SeaBlockPrefab"), Link("WorldSPSSystem"),
            Links("treeMeshRenderers"), garden, fields["myActiveWalkMesh"].Int32(), fields["myTriangleIndex"].Int32(), effects, chocobos,
            Link("QuicksandMaterial"), Link("WaterShrineMaterial"), transform, Links("Shadows"));

        bool Flag(string key) => fields[key].Byte() != 0;
        UnityReference Link(string key) => fields[key].Reference();
        UnityReference[] Links(string key) => fields[key].Elements().Select(entry => entry.Reference()).ToArray();
        WorldSkyShape Shape(string key) => new(fields[key + "OffsetX"].Single(), fields[key + "ScaleY"].Single());
    }
}

public readonly record struct WorldClipPair(UnityReference Idle, UnityReference Moving);
public sealed record WorldAnimationBank(WorldClipPair Zidane, UnityReference Mount, WorldClipPair Riding, WorldClipPair Dagger, WorldClipPair Chocobo, UnityReference Flying, WorldClipPair Ship, WorldClipPair HildaGarde, WorldClipPair Invincible);
public sealed record WorldCameraAspect(float Ratio, Vector2 Border, Vector2 Size, UnityReference Main, UnityReference Background);
public sealed record WorldWatcher(UnityReference EyeOffset, UnityReference Aim, UnityReference Eye, Vector3 TextPosition, IReadOnlyList<string> Labels);
public sealed record WorldDirector(UnityReference World, UnityReference Movement, UnityReference Textures, UnityReference HonoText, bool UpdateHono, int FrameCounter, UnityReference MonoText, bool UpdateMono, float UpdatesPerSecond, bool ForceTwenty, float LowFrameTime, float ResetLowFrameTime);
public readonly record struct WorldCameraSetting(int Type, int Current, int Previous, int Target);
public sealed record WorldTweaks(int CameraDistance, bool CustomCamera, int EyeY, int AimY, WorldCameraSetting Eye, WorldCameraSetting Aim, int Denominator, int Scene, bool EffectBlock, Vector2 FogDistances, int TreeRadius, int TestIndex);

/// <summary>Serialized component defaults. Scene initialization supplies the actual clips and replaces the debug camera values.</summary>
public sealed record WorldSceneComponents(WorldSceneRoot Root, WorldAnimationBank Animations, WorldCameraAspect Aspect, WorldWatcher Watcher, WorldDirector Director, WorldTweaks Tweaks, bool ShowMenu)
{
    internal static WorldSceneComponents Read(IReadOnlyDictionary<string, UnityField> components)
    {
        UnityField animation = Component("WMAnimationBank");
        WorldAnimationBank clips = new(Pair("Zidane"), Clip("ZidaneGetOnChocobo"), new WorldClipPair(Clip("ZidaneIdleChocobo"), Clip("ZidaneRunChocobo")),
            Pair("Dagger"), Pair("Chocobo"), Clip("ChocoboFly"), Pair("Bluenalusisu", "TakeOff"), Pair("Hirudagarude", "TakeOff"), Pair("Invincible", "TakeOff"));
        UnityField camera = Component("PSXCameraAspect");
        WorldCameraAspect aspect = new(camera["Ratio"].Single(), camera["Border"].Point2(), camera["Size"].Point2(), camera["MainCamera"].Reference(), camera["BgCamera"].Reference());
        UnityField watch = Component("WMWatcher");
        WorldWatcher watcher = new(watch["w_cameraEyeOffset"].Reference(), watch["w_cameraWorldAim"].Reference(), watch["w_cameraWorldEye"].Reference(),
            watch["TextPosition"].Point3(), watch["StartupLabels"].Elements().Select(entry => entry.String()).ToArray());
        UnityField script = Component("WMScriptDirector");
        WorldDirector director = new(script["World"].Reference(), script["BeeMovementAnimation"].Reference(), script["RenderTextureBank"].Reference(),
            script["HonoUpsText"].Reference(), script["UpdateHonoUpsText"].Byte() != 0, script["monoFrameCounter"].Int32(), script["MonoUpsText"].Reference(),
            script["UpdateMonoUpsText"].Byte() != 0, script["Ups"].Single(), script["ForceUpdate20FPS"].Byte() != 0, script["lowFpsTime"].Single(), script["resetLowFpsTime"].Single());
        UnityField tweak = Component("WMTweaker");
        WorldTweaks tweaks = new(tweak["w_cameraDebugDist"].Int32(), tweak["CustomCamera"].Byte() != 0, tweak["w_cameraWorldEye_Y"].Int32(), tweak["w_cameraWorldAim_Y"].Int32(),
            Setting("FixTypeCamEyeY"), Setting("FixTypeCamAimY"), tweak["denominator"].Int32(), tweak["w_frameScenePtr"].Int32(), tweak["HaskEffectBlockEva_"].Byte() != 0,
            new Vector2(tweak["_FogStartDistance"].Single(), tweak["_FogEndDistance"].Single()), tweak["TreeRadius"].Int32(), tweak["testIndex"].Int32());
        return new WorldSceneComponents(WorldSceneRoot.Read(Component("WMWorld")), clips, aspect, watcher, director, tweaks, Component("WMBeeMenu")["ShowMenu"].Byte() != 0);

        UnityField Component(string name)
        {
            return components.TryGetValue(name, out UnityField? value) ? value : throw new InvalidDataException($"Missing world component '{name}'.");
        }

        UnityReference Clip(string name) => animation[name + "Clip"].Reference();
        WorldClipPair Pair(string name, string moving = "Run") => new(Clip(name + "Idle"), Clip(name + moving));
        WorldCameraSetting Setting(string name) => new(tweak[name].Int32(), tweak[name + "Current"].Int32(), tweak[name + "Previous"].Int32(), tweak[name + "Target"].Int32());
    }
}
