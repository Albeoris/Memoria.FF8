using static Memoria.Unity.Formats.UnityTypeLayout;

namespace Memoria.Unity.Formats;

/// <summary>Unity 5.2 player records whose type trees are absent from the bundles.</summary>
internal static class UnityPlayerTypes
{
    private static UnityTypeNode Int(string name)
    {
        return Leaf("int", name, 4);
    }

    private static UnityTypeNode Float(string name)
    {
        return Leaf("float", name, 4);
    }

    private static UnityTypeNode Flag(string name, bool end = false)
    {
        return Leaf("bool", name, 1, end);
    }

    private static UnityTypeNode Vector2(string name)
    {
        return Leaf("Vector2f", name, 8);
    }

    private static UnityTypeNode Vector3(string name)
    {
        return Leaf("Vector3f", name, 12);
    }

    private static UnityTypeNode Vector4(string name)
    {
        return Leaf("Vector4f", name, 16);
    }

    private static UnityTypeNode Bytes(string name, int length)
    {
        return Leaf("bytes", name, length);
    }

    private static UnityTypeNode Items(string name, UnityTypeNode element)
    {
        return Collection("vector", name, element);
    }

    private static UnityTypeNode Pointers(string name, string type)
    {
        return Items(name, Pointer(type, "data"));
    }

    private static UnityTypeNode Record(string type, params UnityTypeNode[] fields)
    {
        return Group(type, "Base", fields);
    }

    private static readonly UnityTypeNode Owner = Pointer("GameObject", "m_GameObject");
    private static readonly UnityTypeNode Enabled = Flag("m_Enabled", true);
    private static readonly IReadOnlyDictionary<int, UnityTypeNode> Layouts = Create();

    public static UnityTypeNode? Schema(int classId)
    {
        return Layouts.GetValueOrDefault(classId);
    }

    private static Dictionary<int, UnityTypeNode> Create()
    {
        UnityTypeNode[] collider = [Owner, Pointer("PhysicMaterial", "m_Material"), Flag("m_IsTrigger"), Enabled];
        UnityTypeNode[] renderer = [
            Owner, Enabled, Leaf("UInt8", "m_CastShadows", 1), Flag("m_ReceiveShadows", true),
            Leaf("UInt16", "m_LightmapIndex", 2), Leaf("UInt16", "m_LightmapIndexDynamic", 2),
            Vector4("m_LightmapTilingOffset"), Vector4("m_LightmapTilingOffsetDynamic"),
            Pointers("m_Materials", "Material"), Items("m_SubsetIndices", Int("data")),
            Pointer("Transform", "m_StaticBatchRoot"), Flag("m_UseLightProbes", true),
            Int("m_ReflectionProbeUsage"), Pointer("Transform", "m_ProbeAnchor"),
            Int("m_SortingLayerID"), Leaf("SInt16", "m_SortingOrder", 2, true)
        ];

        return new Dictionary<int, UnityTypeNode>
        {
            [54] = Record("Rigidbody", Owner, Float("m_Mass"), Float("m_Drag"), Float("m_AngularDrag"), Flag("m_UseGravity"), Flag("m_IsKinematic"), Leaf("UInt8", "m_Interpolate", 1, true), Int("m_Constraints"), Int("m_CollisionDetection")),
            [65] = Record("BoxCollider", [.. collider, Vector3("m_Size"), Vector3("m_Center")]),
            [136] = Record("CapsuleCollider", [.. collider, Float("m_Radius"), Float("m_Height"), Int("m_Direction"), Vector3("m_Center")]),
            [81] = Record("AudioListener", Owner, Enabled),
            [82] = Record("AudioSource",
                Owner, Enabled, Pointer("AudioMixerGroup", "OutputAudioMixerGroup"), Pointer("AudioClip", "m_audioClip"),
                Flag("m_PlayOnAwake", true), Float("m_Volume"), Float("m_Pitch"),
                Flag("Loop"), Flag("Mute"), Flag("Spatialize"), Flag("SpatializePostEffects", true),
                Int("Priority"), Float("DopplerLevel"), Float("MinDistance"), Float("MaxDistance"), Float("Pan2D"),
                Int("rolloffMode"), Flag("BypassEffects"), Flag("BypassListenerEffects"), Flag("BypassReverbZones", true),
                Curve("rolloffCustomCurve"), Curve("panLevelCustomCurve"), Curve("spreadCustomCurve"), Curve("reverbZoneMixCustomCurve")),
            [89] = Record("Cubemap", StringNode("m_Name"), Int("m_Width"), Int("m_Height"), Int("m_CompleteImageSize"),
                Int("m_TextureFormat"), Int("m_MipCount"), Flag("m_IsReadable"), Flag("m_ReadAllowed", true),
                Int("m_ImageCount"), Int("m_TextureDimension"), TextureSettings(), Int("m_LightmapFormat"), Int("m_ColorSpace"),
                Items("image data", Leaf("UInt8", "data", 1)), Pointers("m_SourceTextures", "Texture2D")),
            [92] = Record("GUILayer", Owner, Enabled),
            [102] = Record("TextMesh", Owner, StringNode("m_Text"), Float("m_OffsetZ"), Float("m_CharacterSize"),
                Float("m_LineSpacing"), Leaf("UInt8", "m_Anchor", 1), Leaf("UInt8", "m_Alignment", 1, true), Float("m_TabSize"), Int("m_FontSize"),
                Int("m_FontStyle"), Flag("m_RichText", true), Pointer("Font", "m_Font"), Leaf("Color32", "m_Color", 4)),
            [104] = Record("RenderSettings",
                Flag("m_Fog", true), Vector4("m_FogColor"), Int("m_FogMode"), Float("m_FogDensity"), Float("m_LinearFogStart"), Float("m_LinearFogEnd"),
                Vector4("m_AmbientSkyColor"), Vector4("m_AmbientEquatorColor"), Vector4("m_AmbientGroundColor"), Float("m_AmbientIntensity"), Int("m_AmbientMode"),
                Pointer("Material", "m_SkyboxMaterial"), Float("m_HaloStrength"), Float("m_FlareStrength"), Float("m_FlareFadeSpeed"),
                Pointer("Texture2D", "m_HaloTexture"), Pointer("Texture2D", "m_SpotCookie"), Int("m_DefaultReflectionMode"),
                Int("m_DefaultReflectionResolution"), Int("m_ReflectionBounces"), Float("m_ReflectionIntensity"),
                Pointer("Cubemap", "m_CustomReflection"), Bytes("m_AmbientProbe", 108),
                Bytes("m_IndirectSpecularColorProbe", 108), Pointer("Cubemap", "m_DefaultReflection"), Pointer("Light", "m_Sun")),
            [108] = Record("Light", Owner, Enabled, Int("m_Type"), Vector4("m_Color"), Float("m_Intensity"), Float("m_Range"),
                Float("m_SpotAngle"), Float("m_CookieSize"), Int("m_Shadows.type"), Int("m_Shadows.resolution"), Float("m_Shadows.strength"),
                Float("m_Shadows.bias"), Float("m_Shadows.normalBias"), Pointer("Texture", "m_Cookie"), Flag("m_DrawHalo", true),
                Pointer("Flare", "m_Flare"), Int("m_RenderMode"), Int("m_CullingMask"), Int("m_Lightmapping"), Float("m_BounceIntensity")),
            [109] = Record("CGProgram", StringNode("m_Name"), Bytes("programData", 8)),
            [124] = Record("FlareLayer", Owner, Enabled),
            [128] = Record("Font", StringNode("m_Name"), Int("m_AsciiStartOffset"), Float("m_FontScale"), Float("m_LineSpacing"),
                Int("m_CharacterSpacing"), Int("m_CharacterPadding"), Int("m_ConvertCase"), Pointer("Material", "m_DefaultMaterial"),
                Items("m_CharacterRects", Bytes("data", 44)), Pointer("Texture2D", "m_Texture"),
                Items("m_KerningValues", Group("pair", "data", [Int("first"), Float("second")])), Float("m_PixelScale"),
                Items("m_FontData", Leaf("UInt8", "data", 1)), Float("m_FontSize"), Float("m_Ascent"), Int("m_DefaultStyle"),
                Items("m_FontNames", StringNode("data")), Pointers("m_FallbackFonts", "Font"), Int("m_FontRenderingMode")),
            [132] = Record("GUIText", Owner, Enabled, StringNode("m_Text"), Pointer("Material", "m_Material"), Vector2("m_PixelOffset"),
                Int("m_Alignment"), Int("m_Anchor"), Float("m_TabSize"), Pointer("Font", "m_Font"), Int("m_FontSize"),
                Int("m_FontStyle"), Leaf("Color32", "m_Color", 4), Flag("m_AlignToPixel"), Flag("m_RichText")),
            [150] = Record("PreloadData", StringNode("m_Name"), Pointers("m_Assets", "Object"), Pointers("m_Dependencies", "Object")),
            [157] = Record("LightmapSettings", Bytes("lightmapState", 16), Pointer("LightProbes", "m_LightProbes"), Bytes("bakeSettings", 36)),
            [212] = Record("SpriteRenderer", [.. renderer, Pointer("Sprite", "m_Sprite"), Vector4("m_Color")]),
            [213] = Record("Sprite", StringNode("m_Name"), Vector4("m_Rect"), Vector2("m_Offset"), Vector4("m_Border"), Float("m_PixelsToUnits"), Int("m_Extrude"),
                Pointer("Texture2D", "texture"), Pointer("Texture2D", "alphaTexture"), Items("vertices", Vector3("data")),
                Items("indices", Leaf("UInt16", "data", 2)), Vector4("textureRect"), Vector2("textureRectOffset"), Int("settingsRaw"), Vector4("uvTransform")),
            [222] = Record("CanvasRenderer", Owner),
            [223] = Record("Canvas", Owner, Enabled, Int("m_RenderMode"), Pointer("Camera", "m_Camera"), Float("m_PlaneDistance"),
                Flag("m_PixelPerfect"), Flag("m_ReceivesEvents"), Flag("m_OverrideSorting"), Flag("m_OverridePixelPerfect"),
                Int("m_SortingLayerID"), Leaf("SInt16", "m_SortingOrder", 2)),
            [224] = Record("RectTransform", Owner, Vector4("m_LocalRotation"), Vector3("m_LocalPosition"), Vector3("m_LocalScale"),
                Pointers("m_Children", "Transform"), Pointer("Transform", "m_Father"), Vector2("m_AnchorMin"), Vector2("m_AnchorMax"),
                Vector2("m_AnchoredPosition"), Vector2("m_SizeDelta"), Vector2("m_Pivot")),
            [258] = Record("LightProbes", Bytes("probeState", 28)),
            [5] = Record("TimeManager", Float("Fixed Timestep"), Float("Maximum Allowed Timestep"), Float("m_TimeScale")),
            [11] = Record("AudioManager", Float("m_Volume"), Float("Rolloff Scale"), Float("Doppler Factor"), Int("Default Speaker Mode"),
                Int("m_SampleRate"), Int("m_DSPBufferSize"), Int("m_VirtualVoiceCount"), Int("m_RealVoiceCount"), Bytes("audioFlags", 8)),
            [13] = Record("InputManager", Items("m_Axes", Group("InputAxis", "data", [
                StringNode("m_Name"), StringNode("descriptiveName"), StringNode("descriptiveNegativeName"), StringNode("negativeButton"),
                StringNode("positiveButton"), StringNode("altNegativeButton"), StringNode("altPositiveButton"),
                Float("gravity"), Float("dead"), Float("sensitivity"), Flag("snap"), Flag("invert", true), Int("type"), Int("axis"), Int("joyNum")
            ]))),
            [19] = Record("Physics2DSettings", Vector2("m_Gravity"), Pointer("PhysicsMaterial2D", "m_DefaultMaterial"),
                Int("m_VelocityIterations"), Int("m_PositionIterations"), Bytes("solverSettings", 44), Bytes("queryFlags", 4), Items("m_LayerCollisionMatrix", Int("data"))),
            [30] = Record("GraphicsSettings", ShaderSetting("m_Deferred"), ShaderSetting("m_DeferredReflections"), ShaderSetting("m_ScreenSpaceShadows"),
                Pointers("m_AlwaysIncludedShaders", "Shader"), Pointers("m_PreloadedShaders", "ShaderVariantCollection")),
            [47] = Record("QualitySettings", Int("m_CurrentQuality"), Items("m_QualitySettings", Group("QualitySetting", "data", [
                StringNode("name"), Int("pixelLightCount"), Int("shadows"), Int("shadowResolution"), Int("shadowProjection"), Int("shadowCascades"),
                Float("shadowDistance"), Float("shadowNearPlaneOffset"), Float("shadowCascade2Split"), Vector3("shadowCascade4Split"),
                Int("blendWeights"), Int("textureQuality"), Int("anisotropicTextures"), Int("antiAliasing"), Bytes("qualityFlags", 4),
                Int("vSyncCount"), Float("lodBias"), Int("maximumLODLevel"), Int("particleRaycastBudget")
            ])), Int("m_PerPlatformDefaultQuality")),
            [55] = Record("PhysicsManager", Vector3("m_Gravity"), Pointer("PhysicMaterial", "m_DefaultMaterial"), Float("m_BounceThreshold"),
                Float("m_SleepThreshold"), Float("m_DefaultContactOffset"), Int("m_SolverIterationCount"), Bytes("queryFlags", 4), Items("m_LayerCollisionMatrix", Int("data"))),
            [78] = Record("TagManager", Items("tags", StringNode("data")), Items("layers", StringNode("data")),
                Items("m_SortingLayers", Group("SortingLayer", "data", [StringNode("name"), Int("uniqueID")]))),
            [94] = Record("ScriptMapper", Items("m_Map", Group("pair", "data", [Pointer("Shader", "first"), StringNode("second")])), Flag("m_Preloaded")),
            [98] = Leaf("DelayedCallManager", "Base", 0),
            [116] = Record("MonoManager", Pointers("m_Scripts", "MonoScript"), Items("m_AssemblyNames", StringNode("data"))),
            [126] = Record("NavMeshAreas", Items("areas", Group("NavMeshArea", "data", [StringNode("name"), Float("cost")]))),
            [129] = Record("PlayerSettings", Bytes("startupSettings", 20), Int("targetFrameRate"), StringNode("companyName"), StringNode("productName"),
                Bytes("cursorSettings", 24), Int("defaultScreenWidth"), Int("defaultScreenHeight"), Int("defaultScreenWidthWeb"), Int("defaultScreenHeightWeb"),
                Bytes("platformSettings", 140), StringNode("bundleIdentifier"), StringNode("bundleVersion"), Bytes("buildSettings", 25)),
            [141] = Record("BuildSettings", Items("scenes", StringNode("data")), Bytes("buildFlags", 20), StringNode("version"), StringNode("buildIdentifier"),
                Items("classHashes", Group("pair", "data", [Int("classID"), Bytes("typeHash", 16)])),
                Items("scriptHashes", Group("pair", "data", [Bytes("scriptHash", 16), Bytes("typeHash", 16)])), Bytes("buildOptions", 8)),
            [147] = Record("ResourceManager", Items("m_Container", Group("pair", "data", [StringNode("first"), Pointer("Object", "second")])),
                Items("m_DependentAssets", Group("pair", "data", [Pointer("Object", "first"), Pointers("second", "Object")]))),
            [149] = Record("NetworkManager", Int("m_DebugLevel"), Float("m_Sendrate"),
                Items("m_Objects", Group("pair", "data", [Bytes("guid", 16), Pointer("GameObject", "object")]))),
            [155] = Leaf("MasterServerInterface", "Base", 0),
            [292] = Record("UnityAdsSettings", Bytes("flags", 4), Int("gameId"), StringNode("androidGameId"), StringNode("iosGameId")),
            [300] = Record("RuntimeInitializeOnLoadManager", Items("assemblies", StringNode("data")), Items("namespaces", StringNode("data")),
                Items("classes", Group("class", "data", [Int("assemblyIndex"), Int("namespaceIndex"), StringNode("name")])),
                Items("methods", Group("method", "data", [Int("classIndex"), Int("methodIndex")])),
                Items("callbacks", Group("callback", "data", [Int("index"), StringNode("name")])), Bytes("callbackOrder", 24)),
            [301] = Leaf("CloudWebServicesManager", "Base", 0),
            [303] = Record("UnityAnalyticsManager", Bytes("flags", 4), StringNode("enabledServices"), StringNode("testServices"))
        };
    }

    private static UnityTypeNode TextureSettings()
    {
        return Group("GLTextureSettings", "m_TextureSettings", [Int("m_FilterMode"), Int("m_Aniso"), Float("m_MipBias"), Int("m_WrapMode")]);
    }

    private static UnityTypeNode ShaderSetting(string name)
    {
        return Group("BuiltinShaderSettings", name, [Int("m_Mode"), Pointer("Shader", "m_Shader")]);
    }

    private static UnityTypeNode Curve(string name)
    {
        return Group("AnimationCurve", name, [Items("m_Curve", Bytes("data", 16)), Int("m_PreInfinity"), Int("m_PostInfinity")]);
    }
}
