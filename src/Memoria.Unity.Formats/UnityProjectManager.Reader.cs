namespace Memoria.Unity.Formats;

public sealed partial class UnityArchive
{
    public static bool IsProjectManager(UnityObject asset) => asset.ClassId is 5 or 11 or 13 or 19 or 30 or 47 or 55 or 78 or 94 or 98 or 116 or 126 or 129 or 141 or 149 or 155 or 292 or 300 or 301 or 303;

    /// <summary>Decode mainData configuration. Service settings and startup methods are never invoked.</summary>
    public UnityProjectManager ReadProjectManager(UnityObject asset)
    {
        if (!IsProjectManager(asset))
        {
            throw new InvalidDataException($"Unity object {asset.PathId} is not a project manager.");
        }
        UnityField tree = ReadTree(asset);
        Dictionary<string, UnityField> fields = tree.Fields().ToDictionary(f => f.Node.Name, StringComparer.Ordinal);
        return asset.ClassId switch
        {
            5 => new UnityTimeSettings(Number("Fixed Timestep"), Number("Maximum Allowed Timestep"), Number("m_TimeScale")),
            11 => new UnityAudioSettings(Number("m_Volume"), Number("Rolloff Scale"), Number("Doppler Factor"), Int("Default Speaker Mode"), Int("m_SampleRate"), Int("m_DSPBufferSize"), Int("m_VirtualVoiceCount"), Int("m_RealVoiceCount"), Text("m_SpatializerPlugin"), Flag("m_DisableAudio")),
            13 => new UnityInputSettings(Items("m_Axes", ReadAxis)),
            19 => new UnityPhysics2DSettings(
                fields["m_Gravity"].Point2(), Reference("m_DefaultMaterial"), Int("m_VelocityIterations"), Int("m_PositionIterations"),
                Number("m_VelocityThreshold"), Number("m_MaxLinearCorrection"), Number("m_MaxAngularCorrection"), Number("m_MaxTranslationSpeed"), Number("m_MaxRotationSpeed"),
                Number("m_MinPenetrationForPenalty"), Number("m_BaumgarteScale"), Number("m_BaumgarteTimeOfImpactScale"), Number("m_TimeToSleep"), Number("m_LinearSleepTolerance"), Number("m_AngularSleepTolerance"),
                Flag("m_QueriesHitTriggers"), Flag("m_QueriesStartInColliders"), Flag("m_ChangeStopsCallbacks"), Masks()),
            30 => new UnityGraphicsSettings(Shader("m_Deferred"), Shader("m_DeferredReflections"), Shader("m_LegacyDeferred"), References("m_AlwaysIncludedShaders"), References("m_PreloadedShaders")),
            47 => new UnityQualitySettings(Int("m_CurrentQuality"), Items("m_QualitySettings", ReadQuality), Int("m_PerPlatformDefaultQuality")),
            55 => new UnityPhysicsSettings(fields["m_Gravity"].Point3(), Reference("m_DefaultMaterial"), Number("m_BounceThreshold"), Number("m_SleepThreshold"), Number("m_DefaultContactOffset"), Int("m_SolverIterationCount"), Flag("m_QueriesHitTriggers"), Flag("m_EnableAdaptiveForce"), Masks()),
            78 => new UnityTagSettings(Strings("tags"), Strings("layers"), Items("m_SortingLayers", f => new UnitySortingLayer(f["name"].String(), (uint)f["uniqueID"].Int32()))),
            94 => new UnityScriptMapper(fields["m_Shaders"]["m_ObjectToName"].Elements().Select(f => new UnityNamedShader(f["first"].Reference(), f["second"].String())).ToArray(), Flag("m_PreloadShaders")),
            98 or 155 or 301 => new UnityEmptyManager(tree.Node.Type),
            116 => new UnityMonoManager(References("m_Scripts"), Strings("m_AssemblyNames")),
            126 => new UnityNavMeshAreas(Items("areas", f => new UnityNavigationArea(f["name"].String(), f["cost"].Single()))),
            129 => new UnityPlayerSettings(
                Flags(), Options("int", f => f.Int32()), Options("string", f => f.String()),
                fields["m_SupportedAspectRatios"].Fields().ToDictionary(f => f.Node.Name, f => f.Byte() != 0, StringComparer.Ordinal),
                Reference("defaultCursor"), fields["cursorHotspot"].Point2(), Reference("ps3SplashScreen"), References("preloadedAssets")),
            141 => new UnityBuildSettings(
                Strings("scenes"), Strings("preloadedPlugins"), Flags(), Text("m_Version"),
                Items("runtimeClassHashes", f => new UnityClassLayoutId(f["classID"].Int32(), Id(f["typeHash"]))),
                Items("scriptHashes", f => new UnityScriptLayoutId(Id(f["scriptHash"]), Id(f["typeHash"]))),
                Integers("m_GraphicsAPIs")),
            149 => new UnityNetworkSettings(Int("m_DebugLevel"), Number("m_Sendrate"), Items("m_Objects", f => new UnityNetworkObject(new Guid(f["guid"].Raw.Span), f["object"].Reference()))),
            292 => new UnityAdSettings(Flag("m_Enabled"), Flag("m_InitializeOnStartup"), Flag("m_TestMode"), Int("m_EnabledPlatforms"), Text("m_IosGameId"), Text("m_AndroidGameId")),
            300 => new UnityInitialization(
                Strings("m_AssemblyNames"), Strings("m_NamespaceNames"),
                Items("m_ClassInfos", f => new UnityInitializationClass(f["m_AssemblyNameIndex"].Int32(), f["m_NamespaceIndex"].Int32(), f["m_ClassName"].String(), f["m_NumOfMethods"].Int32(), f["m_MethodIndex"].Int32(), f["m_IsUnityClass"].Byte() != 0)),
                Items("m_ClassMethodInfos", f => new UnityInitializationMethod(f["m_ClassIndex"].Int32(), f["m_MethodName"].String(), f["m_OrderNumber"].Int32())),
                Integers("m_BeforeUnityMethodExecutionOrders"), Integers("m_AfterUnityMethodExecutionOrders"), Integers("m_BeforeMethodExecutionOrders"), Integers("m_AfterMethodExecutionOrders")),
            303 => new UnityAnalyticsSettings(Flag("m_Enabled"), Flag("m_InitializeOnStartup"), Flag("m_TestMode"), Text("m_TestEventUrl"), Text("m_TestConfigUrl")),
            _ => throw new NotSupportedException($"Unsupported Unity manager {tree.Node.Type}.")
        };

        bool Flag(string name) => fields[name].Byte() != 0;
        int Int(string name) => fields[name].Int32();
        float Number(string name) => fields[name].Single();
        string Text(string name) => fields[name].String();
        UnityReference Reference(string name) => fields[name].Reference();
        UnityBuiltinShader Shader(string name) => new(fields[name]["m_Mode"].Int32(), fields[name]["m_Shader"].Reference());
        T[] Items<T>(string name, Func<UnityField, T> convert) => fields[name].Elements().Select(convert).ToArray();
        int[] Integers(string name) => Items(name, item => item.Int32());
        string[] Strings(string name) => Items(name, item => item.String());
        uint[] Masks() => Items("m_LayerCollisionMatrix", item => (uint)item.Int32());
        UnityReference[] References(string name) => Items(name, item => item.Reference());
        Dictionary<string, bool> Flags() => Options("bool", f => f.Byte() != 0);
        Dictionary<string, T> Options<T>(string type, Func<UnityField, T> convert) => fields.Values.Where(f => f.Node.Type == type).ToDictionary(f => f.Node.Name, convert, StringComparer.Ordinal);
        static string Id(UnityField field) => Convert.ToHexString(field.Raw.Span);
    }

    private static UnityInputAxis ReadAxis(UnityField field)
    {
        return new UnityInputAxis(
            field["m_Name"].String(), field["descriptiveName"].String(), field["descriptiveNegativeName"].String(),
            field["negativeButton"].String(), field["positiveButton"].String(), field["altNegativeButton"].String(), field["altPositiveButton"].String(),
            field["gravity"].Single(), field["dead"].Single(), field["sensitivity"].Single(), field["snap"].Byte() != 0, field["invert"].Byte() != 0,
            field["type"].Int32(), field["axis"].Int32(), field["joyNum"].Int32());
    }

    private static UnityQualityPreset ReadQuality(UnityField field)
    {
        return new UnityQualityPreset(
            field["name"].String(), field["pixelLightCount"].Int32(), field["shadows"].Int32(), field["shadowResolution"].Int32(),
            field["shadowProjection"].Int32(), field["shadowCascades"].Int32(), field["shadowDistance"].Single(),
            field["shadowNearPlaneOffset"].Single(), field["shadowCascade2Split"].Single(), field["shadowCascade4Split"].Point3(),
            field["blendWeights"].Int32(), field["textureQuality"].Int32(), field["anisotropicTextures"].Int32(), field["antiAliasing"].Int32(),
            field["softParticles"].Byte() != 0, field["softVegetation"].Byte() != 0, field["realtimeReflectionProbes"].Byte() != 0, field["billboardsFaceCameraPosition"].Byte() != 0,
            field["vSyncCount"].Int32(), field["lodBias"].Single(), field["maximumLODLevel"].Int32(), field["particleRaycastBudget"].Int32());
    }
}
