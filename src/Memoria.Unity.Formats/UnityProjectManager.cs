using System.Numerics;

namespace Memoria.Unity.Formats;

/// <summary>Player-level settings in the serialized main scene. Callback names remain inert metadata.</summary>
public abstract record UnityProjectManager;
public sealed record UnityTimeSettings(float FixedStep, float MaximumStep, float TimeScale) : UnityProjectManager;
public sealed record UnityAudioSettings(float Volume, float RolloffScale, float Doppler, int SpeakerMode, int SampleRate, int DspBufferSize, int VirtualVoices, int RealVoices, string Spatializer, bool Disabled) : UnityProjectManager;
public sealed record UnityInputSettings(IReadOnlyList<UnityInputAxis> Axes) : UnityProjectManager;
public sealed record UnityInputAxis(string Name, string Description, string NegativeDescription, string Negative, string Positive, string AlternateNegative, string AlternatePositive, float Gravity, float DeadZone, float Sensitivity, bool Snap, bool Invert, int Type, int Axis, int Joystick);
public sealed record UnityPhysics2DSettings(Vector2 Gravity, UnityReference DefaultMaterial, int VelocityIterations, int PositionIterations, float VelocityThreshold, float MaximumLinearCorrection, float MaximumAngularCorrection, float MaximumTranslationSpeed, float MaximumRotationSpeed, float MinimumPenetrationForPenalty, float BaumgarteScale, float ImpactScale, float TimeToSleep, float LinearSleepTolerance, float AngularSleepTolerance, bool QueriesHitTriggers, bool QueriesStartInColliders, bool ChangeStopsCallbacks, IReadOnlyList<uint> LayerMasks) : UnityProjectManager;
public sealed record UnityPhysicsSettings(Vector3 Gravity, UnityReference DefaultMaterial, float BounceThreshold, float SleepThreshold, float ContactOffset, int SolverIterations, bool QueriesHitTriggers, bool AdaptiveForce, IReadOnlyList<uint> LayerMasks) : UnityProjectManager;
public readonly record struct UnityBuiltinShader(int Mode, UnityReference Shader);
public sealed record UnityGraphicsSettings(UnityBuiltinShader Deferred, UnityBuiltinShader DeferredReflections, UnityBuiltinShader LegacyDeferred, IReadOnlyList<UnityReference> IncludedShaders, IReadOnlyList<UnityReference> PreloadedVariants) : UnityProjectManager;
public sealed record UnityQualitySettings(int Current, IReadOnlyList<UnityQualityPreset> Presets, int PlatformDefault) : UnityProjectManager;
public sealed record UnityQualityPreset(string Name, int PixelLights, int Shadows, int ShadowResolution, int ShadowProjection, int ShadowCascades, float ShadowDistance, float ShadowNearOffset, float TwoCascades, Vector3 FourCascades, int BlendWeights, int TextureQuality, int Anisotropy, int AntiAliasing, bool SoftParticles, bool SoftVegetation, bool RealtimeReflections, bool BillboardsFaceCamera, int VSync, float LodBias, int MaximumLod, int ParticleRaycastBudget);
public readonly record struct UnitySortingLayer(string Name, uint Id);
public sealed record UnityTagSettings(IReadOnlyList<string> Tags, IReadOnlyList<string> Layers, IReadOnlyList<UnitySortingLayer> SortingLayers) : UnityProjectManager;
public readonly record struct UnityNamedShader(UnityReference Shader, string Name);
public sealed record UnityScriptMapper(IReadOnlyList<UnityNamedShader> Shaders, bool Preload) : UnityProjectManager;
public sealed record UnityMonoManager(IReadOnlyList<UnityReference> Scripts, IReadOnlyList<string> Assemblies) : UnityProjectManager;
public readonly record struct UnityNavigationArea(string Name, float Cost);
public sealed record UnityNavMeshAreas(IReadOnlyList<UnityNavigationArea> Areas) : UnityProjectManager;
public sealed record UnityPlayerSettings(IReadOnlyDictionary<string, bool> Flags, IReadOnlyDictionary<string, int> Numbers, IReadOnlyDictionary<string, string> Strings, IReadOnlyDictionary<string, bool> AspectRatios, UnityReference Cursor, Vector2 CursorHotspot, UnityReference Ps3SplashScreen, IReadOnlyList<UnityReference> PreloadedAssets) : UnityProjectManager
{
    public int ScreenWidth => Numbers["defaultScreenWidth"];
    public int ScreenHeight => Numbers["defaultScreenHeight"];
    public int ColorSpace => Numbers["m_ActiveColorSpace"];
    public bool GpuSkinning => Flags["gpuSkinning"];
}

public readonly record struct UnityClassLayoutId(int ClassId, string TypeHash);
public readonly record struct UnityScriptLayoutId(string ScriptHash, string TypeHash);
public sealed record UnityBuildSettings(IReadOnlyList<string> Scenes, IReadOnlyList<string> Plugins, IReadOnlyDictionary<string, bool> Flags, string Version, IReadOnlyList<UnityClassLayoutId> Classes, IReadOnlyList<UnityScriptLayoutId> Scripts, IReadOnlyList<int> GraphicsApis) : UnityProjectManager
{
    /// <summary>The first scene is in mainData. Other scene indices begin at level0.</summary>
    public string SceneFile(string name)
    {
        int found = -1;
        for (int i = 0; i < Scenes.Count; i++)
        {
            if (!string.Equals(Path.GetFileName(Scenes[i]), name, StringComparison.Ordinal))
            {
                continue;
            }
            if (found >= 0)
            {
                throw new InvalidDataException($"Ambiguous Unity scene '{name}'.");
            }
            found = i;
        }
        return found switch
        {
            -1 => throw new FileNotFoundException($"Missing Unity scene '{name}'."),
            0 => "mainData",
            _ => $"level{found - 1}"
        };
    }
}

public readonly record struct UnityNetworkObject(Guid Id, UnityReference Object);
public sealed record UnityNetworkSettings(int DebugLevel, float SendRate, IReadOnlyList<UnityNetworkObject> Objects) : UnityProjectManager;
public sealed record UnityAdSettings(bool Enabled, bool Initialize, bool Test, int Platforms, string IosId, string AndroidId) : UnityProjectManager;
public sealed record UnityAnalyticsSettings(bool Enabled, bool Initialize, bool Test, string EventUrl, string ConfigurationUrl) : UnityProjectManager;
public sealed record UnityInitialization(IReadOnlyList<string> Assemblies, IReadOnlyList<string> Namespaces, IReadOnlyList<UnityInitializationClass> Classes, IReadOnlyList<UnityInitializationMethod> Methods, IReadOnlyList<int> BeforeUnity, IReadOnlyList<int> AfterUnity, IReadOnlyList<int> Before, IReadOnlyList<int> After) : UnityProjectManager;
public sealed record UnityInitializationClass(int Assembly, int Namespace, string Name, int MethodCount, int FirstMethod, bool UnityClass);
public sealed record UnityInitializationMethod(int Class, string Name, int Order);
public sealed record UnityEmptyManager(string Type) : UnityProjectManager;
