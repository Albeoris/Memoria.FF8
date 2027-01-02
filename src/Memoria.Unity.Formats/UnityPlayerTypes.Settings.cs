using static Memoria.Unity.Formats.UnityTypeLayout;

namespace Memoria.Unity.Formats;

internal static partial class UnityPlayerTypes
{
    private static UnityTypeNode PlayerSettings()
    {
        return Record("PlayerSettings",
            Flag("AndroidProfiler", true), Int("defaultScreenOrientation"), Int("targetDevice"), Int("targetResolution"), Flag("useOnDemandResources", true),
            Int("accelerometerFrequency"), StringNode("companyName"), StringNode("productName"), Pointer("Texture2D", "defaultCursor"), Vector2("cursorHotspot"), Flag("m_ShowUnitySplashScreen", true),
            Int("defaultScreenWidth"), Int("defaultScreenHeight"), Int("defaultScreenWidthWeb"), Int("defaultScreenHeightWeb"),
            Int("m_RenderingPath"), Int("m_MobileRenderingPath"), Int("m_ActiveColorSpace"), Flag("m_MTRendering"), Flag("m_MobileMTRendering"), Flag("m_Stereoscopic3D", true),
            Int("iosShowActivityIndicatorOnLoading"), Int("androidShowActivityIndicatorOnLoading"), Int("iosAppInBackgroundBehavior"), Int("displayResolutionDialog"),
            Flag("iosAllowHTTPDownload"), Flag("allowedAutorotateToPortrait"), Flag("allowedAutorotateToPortraitUpsideDown"), Flag("allowedAutorotateToLandscapeRight"),
            Flag("allowedAutorotateToLandscapeLeft"), Flag("useOSAutorotation"), Flag("use32BitDisplayBuffer"), Flag("disableDepthAndStencilBuffers"),
            Flag("defaultIsFullScreen"), Flag("defaultIsNativeResolution"), Flag("runInBackground"), Flag("captureSingleScreen"),
            Flag("Override IPod Music"), Flag("Prepare IOS For Recording"), Flag("submitAnalytics"), Flag("usePlayerLog"), Flag("bakeCollisionMeshes"),
            Flag("forceSingleInstance"), Flag("resizableWindow"), Flag("useMacAppStoreValidation"), Flag("gpuSkinning"), Flag("xboxPIXTextureCapture"),
            Flag("xboxEnableAvatar"), Flag("xboxEnableKinect"), Flag("xboxEnableKinectAutoTracking"), Flag("xboxEnableFitness"), Flag("visibleInBackground", true),
            Int("macFullscreenMode"), Int("d3d9FullscreenMode"), Int("d3d11FullscreenMode"), Int("xboxSpeechDB"),
            Flag("xboxEnableHeadOrientation"), Flag("xboxEnableGuest"), Flag("n3dsDisableStereoscopicView"), Flag("n3dsEnableSharedListOpt"), Flag("n3dsEnableVSync", true),
            Int("xboxOneResolution"), Pointer("Texture2D", "ps3SplashScreen"), Int("videoMemoryForVertexBuffers"), Int("psp2PowerMode"), Flag("psp2AcquireBGM", true),
            Int("wiiUTVResolution"), Int("wiiUGamePadMSAA"), Flag("wiiUSupportsNunchuk"), Flag("wiiUSupportsClassicController"), Flag("wiiUSupportsBalanceBoard"),
            Flag("wiiUSupportsMotionPlus"), Flag("wiiUSupportsProController"), Flag("wiiUAllowScreenCapture", true), Int("wiiUControllerCount"),
            Group("AspectRatios", "m_SupportedAspectRatios", [Flag("4:3"), Flag("5:4"), Flag("16:10"), Flag("16:9"), Flag("Others", true)]),
            StringNode("bundleIdentifier"), StringNode("bundleVersion"), Pointers("preloadedAssets", "Object"),
            Flag("metroEnableIndependentInputSource"), Flag("metroEnableLowLatencyPresentationAPI"), Flag("xboxOneDisableKinectGpuReservation", true), Flag("virtualRealitySupported", true),
            StringNode("cloudProjectId"), StringNode("projectName"), StringNode("organizationId"), Flag("cloudEnabled"));
    }

    private static UnityTypeNode BuildSettings()
    {
        return Record("BuildSettings", Items("scenes", StringNode("data")), Items("preloadedPlugins", StringNode("data")),
            Flag("hasRenderTexture"), Flag("hasPROVersion"), Flag("isNoWatermarkBuild"), Flag("isPrototypingBuild"),
            Flag("isEducationalBuild"), Flag("isEmbedded"), Flag("hasPublishingRights"), Flag("hasShadows"),
            Flag("hasSoftShadows"), Flag("hasLocalLightShadows"), Flag("hasAdvancedVersion"), Flag("enableDynamicBatching"),
            Flag("isDebugBuild"), Flag("usesOnMouseEvents"), Flag("enableMultipleDisplays"), Flag("hasClusterRendering", true),
            StringNode("m_Version"), StringNode("m_AuthToken"),
            Items("runtimeClassHashes", Group("pair", "data", [Int("classID"), Hash("typeHash")])),
            Items("scriptHashes", Group("pair", "data", [Hash("scriptHash"), Hash("typeHash")])),
            Items("m_GraphicsAPIs", Int("data")));
    }

    private static UnityTypeNode Initialization()
    {
        return Record("RuntimeInitializeOnLoadManager",
            Items("m_AssemblyNames", StringNode("data")), Items("m_NamespaceNames", StringNode("data")),
            Items("m_ClassInfos", Group("ClassInfo", "data", [
                Int("m_AssemblyNameIndex"), Int("m_NamespaceIndex"), StringNode("m_ClassName"), Int("m_NumOfMethods"), Int("m_MethodIndex"), Flag("m_IsUnityClass", true)
            ])),
            Items("m_ClassMethodInfos", Group("ClassMethodInfo", "data", [Int("m_ClassIndex"), StringNode("m_MethodName"), Int("m_OrderNumber")])),
            Items("m_BeforeUnityMethodExecutionOrders", Int("data")), Items("m_AfterUnityMethodExecutionOrders", Int("data")),
            Items("m_BeforeMethodExecutionOrders", Int("data")), Items("m_AfterMethodExecutionOrders", Int("data")));
    }

    private static UnityTypeNode Probe(string name)
    {
        return Group("SphericalHarmonicsL2", name, Enumerable.Range(0, 27).Select(index => Float($"sh[{index,2}]")).ToArray());
    }

    private static UnityTypeNode LightProbes()
    {
        UnityTypeNode tetrahedron = Group("Tetrahedron", "data", [
            Int("indices[0]"), Int("indices[1]"), Int("indices[2]"), Int("indices[3]"),
            Int("neighbors[0]"), Int("neighbors[1]"), Int("neighbors[2]"), Int("neighbors[3]"),
            Leaf("Matrix3x4f", "matrix", 48)
        ]);
        UnityTypeNode tetrahedra = Group("ProbeSetTetrahedralization", "m_Tetrahedralization", [Items("m_Tetrahedra", tetrahedron), Items("m_HullRays", Vector3("data"))]);
        UnityTypeNode indices = Group("ProbeSetIndex", "data", [Hash("m_Hash"), Int("m_Offset"), Int("m_Size")]);
        UnityTypeNode probes = Group("LightProbeData", "m_Data", [tetrahedra, Items("m_ProbeSets", indices), Items("m_Positions", Vector3("data")), Items("m_NonTetrahedralizedProbeSetIndexMap", Int("data"))]);
        return Record("LightProbes", StringNode("m_Name"), probes, Items("m_BakedCoefficients", Probe("data")));
    }

    private static UnityTypeNode LightmapSettings()
    {
        UnityTypeNode mapping = Group("EnlightenSceneMapping", "m_EnlightenSceneMapping", [
            Items("m_Renderers", Group("EnlightenRendererInformation", "data", [Pointer("Renderer", "renderer"), Vector4("dynamicLightmapSTInSystem"), Int("systemId"), Hash("instanceHash")])),
            Items("m_Systems", Group("EnlightenSystemInformation", "data", [Int("rendererIndex"), Int("rendererSize"), Int("atlasIndex"), Int("atlasOffsetX"), Int("atlasOffsetY"), Hash("inputSystemHash"), Hash("radiositySystemHash")])),
            Items("m_SystemAtlases", Group("EnlightenSystemAtlasInformation", "data", [Int("atlasSize"), Hash("atlasHash")])),
            Items("m_TerrainChunks", Group("EnlightenTerrainChunksInformation", "data", [Int("firstSystemId"), Int("numChunksInX"), Int("numChunksInY")]))
        ]);
        UnityTypeNode gi = Group("GISettings", "m_GISettings", [
            Float("m_BounceScale"), Float("m_IndirectOutputScale"), Float("m_AlbedoBoost"), Float("m_TemporalCoherenceThreshold"),
            Int("m_EnvironmentLightingMode"), Flag("m_EnableBakedLightmaps"), Flag("m_EnableRealtimeLightmaps", true)
        ]);
        UnityTypeNode map = Group("LightmapData", "data", [Pointer("Texture2D", "m_Lightmap"), Pointer("Texture2D", "m_IndirectLightmap")]);
        return Record("LightmapSettings", mapping, Pointer("LightProbes", "m_LightProbes"), Items("m_Lightmaps", map), Int("m_LightmapsMode"), gi, Int("m_RuntimeCPUUsage"));
    }
}
