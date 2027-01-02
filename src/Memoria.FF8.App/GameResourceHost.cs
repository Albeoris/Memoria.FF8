using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Application composition root. Resource consumers do not reference the mod adapters.</summary>
internal sealed partial class GameResourceHost : IDisposable, IModelOverrideSource, ISceneLightingProfileSource
{
    private readonly IResourceSource source;
    private readonly string? resourceLanguage;
    private readonly string? fieldScriptContentLanguage;
    private readonly string materializationDirectory = Path.Combine(Path.GetTempPath(), "Memoria.FF8.Junction", Guid.NewGuid().ToString("N"));
    private readonly Dictionary<ModFile, string> materializedFiles = [];
    private TonberryRecognitionCache? recognition;
    private readonly string gameDirectory;
    private readonly string? applicationBaseDirectory;
    private readonly string? configuredModsDirectory;
    private readonly ModDirectories? configuredModLocations;
    private readonly bool watchModFiles;
    private readonly string? modelSourceDirectory;
    private readonly string? compatibilityCatalogDirectory;
    private NativeTextureMods nativeTextureMods = NativeTextureMods.Empty;
    private DemasterTextureResolver? battleTextureResolver;
    internal sealed record ModelPublication(ModelMods Models, FieldSpringBoneMods Springs) : IModelOverrideSource, ISceneLightingProfileSource
    {
        internal ModCatalogSnapshot? Catalog { get; init; }
        public SceneLightingProfile SceneLightingProfile { get; init; } = SceneLightingProfile.Empty;

        public FieldModel Apply(string modelId, FieldModel original) => Springs.Apply(modelId, original, Models.Apply(modelId, original));
        public IReadOnlyList<ModelAnimation> ResolveNativeFieldClips(string modelId, FieldModel original) => Models.ResolveNativeFieldClips(modelId, original);
        public BattleModel Apply(string modelId, BattleModel original) => Models.Apply(modelId, original);
        public BattleModel ApplyBattleBank(string modelId, string bank, BattleModel original) => Models.ApplyBattleBank(modelId, bank, original);
        public IReadOnlyList<string> BattleBanks(string modelId) => Models.BattleBanks(modelId);
        public bool HasModelOverride(string modelId) => Models.HasModelOverride(modelId);
        public BattleStage Apply(string modelId, BattleStage original) => Models.Apply(modelId, original);
        public WorldStaticModel Apply(string modelId, WorldStaticModel original) => Models.Apply(modelId, original);
    }
    private ModelPublication modelPublication = new(ModelMods.Empty, FieldSpringBoneMods.Empty);

    internal BattleEffectTexturePreparationSource? CaptureBattleEffectTexturePreparation()
    {
        INativeBattleGfAtlasSource? atlas = Resources.GetSource<INativeBattleGfAtlasSource>();
        DemasterTextureResolver? resolver = battleTextureResolver;
        return atlas is not null || resolver?.CanPrepareContentUploads(Resources.Source) == true ? new(Resources, Resources.CatalogGeneration, atlas, resolver) : null;
    }

    internal static GameResourceHost OpenForPlayerLoad(LaunchOptions options, BattleDifficulty? startupDifficulty = null)
    {
        return new(options.GameDirectory, watch: false, modsDirectory: options.ModsDirectory, resourceLanguage: options.ResourceLanguage, modelSourceDirectory: options.ModelSourceDirectory, modLocations: options.ModLocations, startupDifficulty: startupDifficulty);
    }

    public GameResourceHost(string gameDirectory, string? applicationBaseDirectory = null, bool watch = true, string? modsDirectory = null, string? resourceLanguage = null, string? modelSourceDirectory = null, ModDirectories? modLocations = null, BattleDifficulty? startupDifficulty = null, bool waitForStartupCapture = true, string? compatibilityCatalogDirectory = null, string? fieldScriptContentLanguage = null) : this(gameDirectory, CancellationToken.None, applicationBaseDirectory, watch, modsDirectory, resourceLanguage, modelSourceDirectory, modLocations, startupDifficulty: startupDifficulty, waitForStartupCapture: waitForStartupCapture, compatibilityCatalogDirectory: compatibilityCatalogDirectory, fieldScriptContentLanguage: fieldScriptContentLanguage)
    {
    }

    private GameResourceHost(string gameDirectory, CancellationToken startupCancellationToken, string? applicationBaseDirectory = null, bool watch = true, string? modsDirectory = null, string? resourceLanguage = null, string? modelSourceDirectory = null, ModDirectories? modLocations = null, bool deferStartupPreparation = false, BattleDifficulty? startupDifficulty = null, bool waitForStartupCapture = true, string? compatibilityCatalogDirectory = null, string? fieldScriptContentLanguage = null)
    {
        PrepareEncounterPublication = PrepareEncounterModPublication;
        this.gameDirectory = gameDirectory;
        this.applicationBaseDirectory = applicationBaseDirectory;
        configuredModsDirectory = modsDirectory;
        configuredModLocations = modLocations;
        watchModFiles = watch;
        this.modelSourceDirectory = modelSourceDirectory;
        this.compatibilityCatalogDirectory = compatibilityCatalogDirectory;
        this.resourceLanguage = Memoria.FF8.Platform.GameResourceLanguages.Normalize(resourceLanguage);
        this.fieldScriptContentLanguage = fieldScriptContentLanguage;
        source = GameDataSourceFactory.Open(gameDirectory, modelSourceDirectory, this.resourceLanguage);
        Resources = new ResourceService(source, this.resourceLanguage);
        Mods = new ModRuntime(applicationBaseDirectory ?? ApplicationInstallation.DataDirectory, format => ModCompatibility.IsCompatible(source.Descriptor.Edition, format), PrepareWithLooseData, watch, additionalBaseDirectories: modLocations is null ? [gameDirectory] : null, modsDirectory: modsDirectory, junctionPackageAllowed: CanReadJunctionPackage, nativeRootUnavailable: NativeRootUnavailable, edition: source.Descriptor.Edition.ToString(), language: this.resourceLanguage ?? source.Descriptor.Language, obsoleteBundledPackage: path => Path.GetFileName(path) == OfficialModCatalog.LegacyGirlNextDoorSettingsKey && GirlNextDoorMigration.IsComplete(Mods!.LegacyModsDirectory), modLocations: modLocations, remasteredGameDirectory: source.Descriptor.Edition == GameDataEdition.Remastered ? gameDirectory : null, useReadGenerations: true, ownsDiscoveryCapture: root => holdingStartupCaptures && modLibraryLeases.ContainsKey(root), compatibilityCatalogDirectory: compatibilityCatalogDirectory, classicGameDirectory: source.Descriptor.Edition == GameDataEdition.Classic ? gameDirectory : null);
        Resources.ReplacementFailed += (key, exception) =>
        {
            ModTextureLoadException? rejected = exception as ModTextureLoadException;
            ModDiagnostic diagnostic = new(exception is ResourceReplacementRejectedException ? "resource-rejected" : "replacement-failed", $"{key}: {exception.Message} Original pixels remain active.", rejected?.PackageId, rejected?.RelativePath);
            if (exception is ResourceReplacementRejectedException)
            {
                Mods.ReportResourceRejection(diagnostic);
            }
            else
            {
                Mods.ReportFailure(diagnostic);
            }
        };
        try
        {
            RecoverModLibrary(applicationBaseDirectory ?? Memoria.FF8.Platform.ApplicationInstallation.DataDirectory, waitForStartupCapture);
            if (startupDifficulty is { } difficulty)
            {
                RequestGameplayDifficulty(difficulty);
            }
            if (!deferStartupPreparation)
            {
                CompleteStartupPreparation(startupCancellationToken, waitForStartupCapture);
                ValidateModLibraryStartup(startupCancellationToken, waitForStartupCapture);
                if (startupDifficulty is { } required && !HasGameplayDifficulty(required))
                {
                    throw DifficultyPreparationException(required);
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public bool NativeGameplayModsSupported => ModCompatibility.IsCompatible(source.Descriptor.Edition, ModFormat.Memoria);
    public ResourceService Resources { get; }
    internal Func<IResourceSource>? CaptureOriginalClassicReader(string selectedDirectory)
    {
        return string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameDirectory)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(selectedDirectory)), OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal) && source is ClassicGameDataSource classic
            ? classic.CaptureIndependentReaderFactory()
            : null;
    }
    public Func<ResourceService.PreparedResources, ModCatalogSnapshot, TexturePublication>? PrepareTexturePublication { get; set; }
    public ItemOverrideMods ItemOverrides { get; private set; } = ItemOverrideMods.Empty;
    public ModRuntime Mods { get; }
    public GuardianForceAbilityMods GuardianForceMods { get; private set; } = GuardianForceAbilityMods.Empty;
    public GuardianForceRules GuardianRules { get; private set; } = GuardianForceRules.Empty;
    public GuardianFormMods GuardianForms { get; private set; } = GuardianFormMods.Empty;
    public Func<GuardianForceAbilityMods, ModCatalogSnapshot, ModPreparationResult>? PrepareGuardianForcePublication { get; set; }
    public EncounterMods EncounterMods { get; private set; } = EncounterMods.Empty;
    public Func<EncounterMods, ModCatalogSnapshot, IReadOnlyList<EncodedResource>, ModPreparationResult>? PrepareEncounterPublication { get; set; }
    public SceneLightingProfile SceneLightingProfile { get; private set; } = SceneLightingProfile.Empty;
    public SceneColorGradeMods SceneColorGrades { get; private set; } = SceneColorGradeMods.Empty;
    public FieldSceneMods SceneMods { get; private set; } = FieldSceneMods.Empty;
    public ModelMods ModelMods => modelPublication.Models;
    public StartupPolicy StartupPolicy { get; private set; } = StartupPolicy.Default;
    public GameplayTuningPolicy GameplayPolicy { get; private set; } = GameplayTuningPolicy.Empty;

    public FieldModel Apply(string modelId, FieldModel original) => modelPublication.Apply(modelId, original);

    public IReadOnlyList<ModelAnimation> ResolveNativeFieldClips(string modelId, FieldModel original) => ModelMods.ResolveNativeFieldClips(modelId, original);
    internal FieldSpringBoneAsset? ReadSpringAsset(string modelId, FieldModel original) => modelPublication.Springs.Resolve(modelId, original)?.Asset;

    internal FieldModel ApplySpringPreview(string modelId, FieldModel original, FieldModel selected)
    {
        return modelPublication.Springs.Apply(modelId, original, selected);
    }

    public BattleModel Apply(string modelId, BattleModel original) => ModelMods.Apply(modelId, original);
    public BattleModel ApplyBattleBank(string modelId, string bank, BattleModel original) => ModelMods.ApplyBattleBank(modelId, bank, original);
    public IReadOnlyList<string> BattleBanks(string modelId) => ModelMods.BattleBanks(modelId);
    public bool HasModelOverride(string modelId) => ModelMods.HasModelOverride(modelId);
    public BattleStage Apply(string modelId, BattleStage original) => ModelMods.Apply(modelId, original);
    public WorldStaticModel Apply(string modelId, WorldStaticModel original) => ModelMods.Apply(modelId, original);

    public string ResolveGameFile(string dataRelativePath)
    {
        string relative = ModCatalogSnapshot.NormalizePath(dataRelativePath);
        ModFile? replacement = FindFileReplacement(Mods.Catalog, relative, movieSubtitles.Components);
        if (replacement is null)
        {
            if (Resources.GetSource<IGameFileSource>() is { } files)
            {
                return files.ResolveFile(relative);
            }
            throw new NotImplementedException("The selected resource provider does not implement file resolution.");
        }
        if (relative.EndsWith(".avi", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (replacement.ResolveFileSegment() is ModFileSegment segment)
                {
                    // FFmpeg's subfile protocol retains random access to the selected payload.
                    return FormattableString.Invariant($"subfile,,start,{segment.Offset},end,{checked(segment.Offset + segment.Length)},,:file:{segment.Path}");
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
            {
                ReportFileReplacementFailure(replacement, exception);
                throw;
            }
        }
        if (materializedFiles.TryGetValue(replacement, out string? cached))
        {
            return cached;
        }
        Directory.CreateDirectory(materializationDirectory);
        string path = Path.Combine(materializationDirectory, replacement.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture) + Path.GetExtension(relative));
        string temporary = path + ".tmp";
        try
        {
            using (FileStream destination = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                replacement.CopyTo(destination);
                destination.Flush(true);
            }
            File.Move(temporary, path);
            materializedFiles.Add(replacement, path);
            return path;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException)
        {
            File.Delete(temporary);
            ReportFileReplacementFailure(replacement, exception);
            throw;
        }
    }

    private void ReportFileReplacementFailure(ModFile replacement, Exception exception)
    {
        string code = replacement.Format == ModFormat.Memoria ? "Memoria.MovieReplacementFailed" : "junction-replacement-failed";
        Mods.ReportFailure(new(code, exception.Message, replacement.PackageId, replacement.RelativePath));
    }

    public bool Pump(bool force = false, string? boundaryReason = null)
    {
        Mods.ObservePackagePublications(boundaryReason);
        if (boundaryReason is not null)
        {
            return false;
        }
        bool previousBatchMode = completeResourcePreparationBatch;
        completeResourcePreparationBatch = force;
        try
        {
            Mods.PreparePending(force);
        }
        finally
        {
            completeResourcePreparationBatch = previousBatchMode;
        }
        bool published = Mods.CommitPending();
        if (published)
        {
            PendingResourceRebind = null;
        }
        ValidateLiveModLibraryApplications();
        return published;
    }

    private ModPreparationResult Prepare(ModCatalogSnapshot catalog)
    {
        CandidatePreparation candidate = GetCandidatePreparation(catalog);
        try
        {
            ModPreparationResult result = PrepareCore(catalog, candidate);
            if (!result.Deferred && (!result.Success || !candidate.PublicationPrepared))
            {
                DiscardCandidate(candidate);
            }
            if (result.Deferred)
            {
                return result with
                {
                    Discard = () =>
                    {
                        result.Discard?.Invoke();
                        DiscardCandidate(candidate);
                    }
                };
            }
            return result;
        }
        catch (ResourceReloadRequiredException)
        {
            DiscardCandidate(candidate);
            return RequireResourceRebind(catalog, [ModServiceView.ResourceRebindRequired]);
        }
        catch
        {
            DiscardCandidate(candidate);
            throw;
        }
    }

    private ModPreparationResult PrepareCore(ModCatalogSnapshot catalog, CandidatePreparation candidate)
    {
        if (candidate.Resources is not null)
        {
            return AdvanceCandidate(candidate);
        }
        if (!candidate.Native.IsCompleted)
        {
            return DeferredCandidate(candidate);
        }
        if (!candidate.Native.IsCompletedSuccessfully)
        {
            Exception? error = candidate.Native.Exception?.GetBaseException();
            DiscardCandidate(candidate);
            throw new InvalidDataException("Native texture preparation did not complete.", error);
        }
        NativePreparation nativePreparation = candidate.Native.Result;
        if (!nativePreparation.Success)
        {
            DiscardCandidate(candidate);
            return ModPreparationResult.RejectPackagePayloads(nativePreparation.Diagnostics.Where(diagnostic => diagnostic.Code == "Memoria.InvalidTexture").ToArray());
        }
        ModPreparationResult? waiting = PrepareLocalization(catalog, out var localization);
        if (waiting is not null)
        {
            return waiting;
        }
        if (!StatusMods.TryPrepare(catalog, out StatusMods statusMods, out IReadOnlyList<ModDiagnostic> statusDiagnostics))
        {
            return new ModPreparationResult(false, Diagnostics: statusDiagnostics);
        }
        if (IsLocalizationOnlyChange(catalog) && GameplayPolicy.StatusStatModifiers.SequenceEqual(statusMods.Modifiers) && !catalog.Files.Any(file => file.Format == ModFormat.Memoria && FieldScriptMods.IsDocumentPath(file.RelativePath)))
        {
            return PrepareLocalizationPublication(localization!);
        }
        if (!TryPrepareMovieSubtitles(catalog, out MovieSubtitlePublication subtitles, out IReadOnlyList<ModDiagnostic> subtitleDiagnostics))
        {
            return new ModPreparationResult(false, Diagnostics: subtitleDiagnostics);
        }
        StartupPolicy startupPolicy = StartupPolicy.FromCatalog(catalog);
        GameplayTuningPolicy gameplayPolicy = GameplayTuningPolicy.FromCatalog(catalog, statusMods);
        if (!ElementalDefenseMods.TryPrepare(catalog, out var elementalDefense, out ModDiagnostic? elementalFailure))
        {
            return new ModPreparationResult(false, Diagnostics: [elementalFailure!]);
        }
        if (!DevourRuleMods.TryPrepare(catalog, out var devourRules, out ModDiagnostic? devourFailure))
        {
            return new ModPreparationResult(false, Diagnostics: [devourFailure!]);
        }
        if (!GuardianBoostMods.TryPrepare(catalog, out var guardianBoost, out ModDiagnostic? boostFailure))
        {
            return new ModPreparationResult(false, Diagnostics: [boostFailure!]);
        }
        if (!BattleEnemyVariantMods.TryPrepare(catalog, out var enemyVariants, out ModDiagnostic? variantFailure))
        {
            return new ModPreparationResult(false, Diagnostics: [variantFailure!]);
        }
        if (!JunctionEncodedResources.TryPrepare(catalog, source, Resources.ResourceLanguage, out IReadOnlyList<EncodedResource> encodedResources, out IReadOnlyList<ModDiagnostic> encodedDiagnostics))
        {
            return new ModPreparationResult(false, Diagnostics: encodedDiagnostics);
        }
        List<ModDiagnostic> staticFileDiagnostics = [];
        List<ModDiagnostic> invalidDataDiagnostics = [];
        EncodedResource[] preparedData = encodedResources.ToArray();
        using IResourceSource? embeddedSource = source.Descriptor.Edition == GameDataEdition.Remastered && preparedData.Any(resource => NativeDataResourceFiles.Classify(resource.Key) == NativeDataResourceKind.Enemy || resource.Key.Path.EndsWith("/chara.one", StringComparison.Ordinal)) ? GameDataSourceFactory.Open(gameDirectory, null, resourceLanguage) : null;
        IResourceSource installedFallback = embeddedSource ?? source;
        for (int index = 0; index < preparedData.Length; index++)
        {
            EncodedResource selected = preparedData[index];
            if (NativeDataResourceFiles.Classify(selected.Key) != NativeDataResourceKind.Enemy)
            {
                continue;
            }
            try
            {
                if (installedFallback.Find(selected.Key) is { } original && NativeBattleTextureSelection.UseOriginalForIncompleteImage(selected, original, out int texture) is { } repaired)
                {
                    preparedData[index] = repaired;
                    ModFile owner = catalog.Files.First(file => $"{file.PackageId}:{file.RelativePath}" == selected.Content.Provenance);
                    staticFileDiagnostics.Add(new("Junction.BattleTextureFallback", $"{selected.Key} texture {texture} is incomplete. The complete installed {source.Descriptor.Edition} texture is used for that slot.", owner.PackageId, owner.RelativePath));
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException or UnauthorizedAccessException)
            {
                ModFile owner = catalog.Files.First(file => $"{file.PackageId}:{file.RelativePath}" == selected.Content.Provenance);
                invalidDataDiagnostics.Add(new("Junction.InvalidEncodedResource", $"{selected.Key}: {exception.Message}", owner.PackageId, owner.RelativePath));
            }
        }
        encodedResources = preparedData;
        ResourceService dataCandidate = new(source, resourceLanguage);
        dataCandidate.Prepare(null, encodedResources: encodedResources).Commit();
        using NativeDataResourceValidator dataValidator = new(dataCandidate);
        foreach (EncodedResource resource in encodedResources.OrderBy(resource => NativeDataResourceFiles.Classify(resource.Key) == NativeDataResourceKind.Kernel ? 0 : NativeDataResourceFiles.Classify(resource.Key) == NativeDataResourceKind.Enemy ? 2 : 1))
        {
            ModFile owner = catalog.Files.First(file => $"{file.PackageId}:{file.RelativePath}" == resource.Content.Provenance);
            try
            {
                if (JunctionEncodedResources.FieldGroup(resource.Key) is not null)
                {
                    continue;
                }
                ResourceContent? original = source.Find(resource.Key);
                if (NativeDataResourceFiles.Classify(resource.Key) is NativeDataResourceKind kind)
                {
                    if (original is null && kind is not (NativeDataResourceKind.Texture or NativeDataResourceKind.CompressedImage or NativeDataResourceKind.WorldSettings or NativeDataResourceKind.GuardianForceAbilityIdentities or NativeDataResourceKind.BattleEffectTim or NativeDataResourceKind.BattleCinematicFile or NativeDataResourceKind.BattleEffectProgramSource or NativeDataResourceKind.BattleSound or NativeDataResourceKind.BattleActorSounds or NativeDataResourceKind.BattleScanCameras))
                    {
                        throw new NotSupportedException($"The selected game source does not provide resource {resource.Key}.");
                    }
                    dataValidator.Validate(resource.Content, original);
                    if (kind == NativeDataResourceKind.WorldSettings && resource.Key != NativeResourceNames.WorldSettings(Resources.ResourceLanguage) && !encodedResources.Any(member => member.Key == NativeResourceNames.WorldSettings(Resources.ResourceLanguage) && member.Content.Provenance.StartsWith($"{owner.PackageId}:", StringComparison.Ordinal)))
                    {
                        staticFileDiagnostics.Add(new("resource-language-variant-missing", $"This package provides {resource.Key}, but no variant {NativeResourceNames.WorldSettings(Resources.ResourceLanguage)} for the selected resource language. The package remains active; resources keep their original identities and other language variants are used only when requested.", owner.PackageId, owner.RelativePath));
                    }
                    else if (kind is NativeDataResourceKind.CompressedImage or NativeDataResourceKind.Texture && !NativeDataResourceFiles.IsDisplayedImage(resource.Key))
                    {
                        staticFileDiagnostics.Add(new("resource-unused", $"Resource {resource.Key} was validated and published, but the current interface does not display this native image.", owner.PackageId, owner.RelativePath));
                    }
                    else if (NativeDataResourceFiles.IsStandaloneRefinementTable(resource.Key))
                    {
                        staticFileDiagnostics.Add(new("resource-unused", $"Standalone refinement table {resource.Key} was validated and published, but the current native menu consumes the embedded menu-group tables.", owner.PackageId, owner.RelativePath));
                    }
                    else if (original is null && kind is not (NativeDataResourceKind.WorldSettings or NativeDataResourceKind.GuardianForceAbilityIdentities or NativeDataResourceKind.BattleEffectTim or NativeDataResourceKind.BattleCinematicFile or NativeDataResourceKind.BattleEffectProgramSource or NativeDataResourceKind.BattleSound or NativeDataResourceKind.BattleActorSounds or NativeDataResourceKind.BattleScanCameras))
                    {
                        staticFileDiagnostics.Add(new("resource-unused", $"Resource {resource.Key} was validated and published, but the selected source provides no original target for this identity.", owner.PackageId, owner.RelativePath));
                    }
                }
                else if (JunctionEncodedResources.IsStaticFileResource(resource.Key))
                {
                    original = original ?? throw new NotSupportedException($"The selected game source does not provide resource {resource.Key}.");
                    if (!original.Format.Equals(resource.Content.Format, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new NotSupportedException($"The selected game source does not provide the registered file format for {resource.Key}.");
                    }
                    staticFileDiagnostics.Add(new("resource-unused", $"Resource {resource.Key} was published, but the current renderer has no consumer for this file format.", owner.PackageId, owner.RelativePath));
                }
                else if (resource.Content.Format == JunctionEncodedResources.MainCharacterFormat)
                {
                    GameAssets.ValidateMainCharacterResource(resource.Content, original);
                }
                else
                {
                    original = original ?? throw new NotSupportedException($"The selected game source does not provide resource {resource.Key}.");
                    BattleAssets.ValidateBattleModelResource(resource.Content, original, dataCandidate);
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException or NotSupportedException or OverflowException or UnauthorizedAccessException)
            {
                string? group = NativeDataResourceFiles.Group(resource.Key);
                ModFile[] relatedOwners = group is null ? [owner] : encodedResources.Where(member => NativeDataResourceFiles.Group(member.Key) == group).Select(member => catalog.Files.First(file => $"{file.PackageId}:{file.RelativePath}" == member.Content.Provenance)).ToArray();
                invalidDataDiagnostics.AddRange(relatedOwners.Select(related => new ModDiagnostic("Junction.InvalidEncodedResource", $"{resource.Key}: {exception.Message}", related.PackageId, related.RelativePath)));
            }
        }
        if (invalidDataDiagnostics.Count > 0)
        {
            IReadOnlyList<ModDiagnostic> invalidFieldDiagnostics = ValidateFieldReplacementResources(catalog, encodedResources, installedFallback, out _);
            return new ModPreparationResult(false, Diagnostics: encodedDiagnostics.Concat(staticFileDiagnostics).Concat(invalidDataDiagnostics).Concat(invalidFieldDiagnostics).ToArray());
        }
        // Patches anchor to the selected source. Validate the composed field before publication.
        if (!TryPrepareFieldScripts(catalog, fieldScriptContentLanguage ?? SelectedLocalizationLanguage(localization!, Mods.LocalizationPrimaryTarget), encodedResources, out IReadOnlyList<EncodedResource> composedResources, out IReadOnlyList<string> fieldScriptPackages, out IReadOnlyList<ModDiagnostic> scriptDiagnostics))
        {
            return new ModPreparationResult(false, Diagnostics: scriptDiagnostics);
        }
        IReadOnlyList<ModDiagnostic> fieldResourceDiagnostics = ValidateFieldReplacementResources(catalog, composedResources, installedFallback, out encodedResources);
        if (fieldResourceDiagnostics.Any(issue => issue.Code == "Junction.InvalidFieldResource" && catalog.Files.Any(file => file.PackageId == issue.PackageId && file.RelativePath == issue.RelativePath && FieldScriptMods.IsFieldScript(file))))
        {
            return new ModPreparationResult(false, Diagnostics: fieldResourceDiagnostics);
        }
        if (!JunctionTextResources.TryPrepare(catalog, out IReadOnlyList<StaticTextResource> textResources, out IReadOnlyList<ModDiagnostic> textDiagnostics))
        {
            return new ModPreparationResult(false, Diagnostics: textDiagnostics);
        }
        foreach (StaticTextResource text in textResources.Where(text => text.Key != StaticTextResource.NewGameNames && text.Key != StaticTextResource.CardNames && text.Key != StaticTextResource.BattleScans && text.Key != StaticTextResource.DrawPointMessages))
        {
            if (text.Key == StaticTextResource.CardTexts)
            {
                try
                {
                    int[] unused = NativeTripleTriadClockText.FindOtherChangedRows(text, new ResourceService(installedFallback));
                    if (unused.Length != 0)
                    {
                        staticFileDiagnostics.Add(new("resource-unused", $"The selected Triple Triad text changes rows {string.Join(", ", unused)} outside the supported clock label and increment unit.", text.PackageId, text.RelativePath));
                    }
                }
                catch (Exception exception) when (exception is InvalidDataException or IOException or NotSupportedException)
                {
                    staticFileDiagnostics.Add(new("resource-unused", $"Could not verify which Triple Triad text rows change outside the clock labels: {exception.Message}", text.PackageId, text.RelativePath));
                }
                continue;
            }
            staticFileDiagnostics.Add(new("resource-unused", $"Text table {text.Key} was published, but the current interface has no native indexed consumer for it. Authored interface localization remains separate.", text.PackageId, text.RelativePath));
        }
        if (!PrepareVoices(catalog, encodedResources, out ExternalVoiceResolver? voiceResolver, out IReadOnlyList<EncodedResource> voiceResources, out IReadOnlyList<ModDiagnostic> voiceDiagnostics))
        {
            return new ModPreparationResult(false, Diagnostics: encodedDiagnostics.Concat(fieldResourceDiagnostics).Concat(voiceDiagnostics).ToArray());
        }
        encodedResources = encodedResources.Concat(voiceResources).ToArray();
        IReadOnlyList<ModDiagnostic> musicDiagnostics = ExternalMusicResolver.Validate(catalog);
        if (musicDiagnostics.Count != 0)
        {
            return new ModPreparationResult(false, Diagnostics: musicDiagnostics);
        }
        if (!ModelMods.TryPrepare(catalog, out ModelMods modelMods, out IReadOnlyList<ModDiagnostic> modelDiagnostics))
        {
            return ModPreparationResult.RejectPackagePayloads(modelDiagnostics.Where(diagnostic => diagnostic.Code == "Memoria.InvalidModel").ToArray());
        }
        if (!FieldSpringBoneMods.TryPrepare(catalog, out FieldSpringBoneMods springMods, out IReadOnlyList<ModDiagnostic> springDiagnostics, modelMods.Variants))
        {
            return ModPreparationResult.RejectPackagePayloads(springDiagnostics);
        }
        springDiagnostics = ValidateSpringBoneResources(springMods, modelMods, encodedResources);
        if (springDiagnostics.Count != 0)
        {
            return new ModPreparationResult(false, Diagnostics: springDiagnostics);
        }
        if (!FieldSceneMods.TryPrepare(catalog, out FieldSceneMods sceneMods, out IReadOnlyList<ModDiagnostic> sceneDiagnostics))
        {
            return ModPreparationResult.RejectPackagePayloads(sceneDiagnostics);
        }
        IReadOnlyList<ModDiagnostic> sceneResourceDiagnostics = ValidateSceneModResources(sceneMods, encodedResources);
        if (sceneResourceDiagnostics.Count != 0)
        {
            return new ModPreparationResult(false, Diagnostics: sceneResourceDiagnostics);
        }
        if (!GuardianForceAbilityMods.TryPrepare(catalog, out GuardianForceAbilityMods guardianMods, out IReadOnlyList<ModDiagnostic> guardianDiagnostics))
        {
            return ModPreparationResult.RejectPackagePayloads(guardianDiagnostics);
        }
        if (!GuardianForceRules.TryPrepare(catalog, out GuardianForceRules guardianRules, out IReadOnlyList<ModDiagnostic> guardianRuleDiagnostics))
        {
            return new ModPreparationResult(false, Diagnostics: guardianRuleDiagnostics);
        }
        if (!NativeTableMods.TryBuildResources(catalog, dataCandidate, out IReadOnlyList<EncodedResource> nativeTables, out IReadOnlyList<string> nativeTablePackages, out IReadOnlyList<ModDiagnostic> nativeTableDiagnostics))
        {
            return ModPreparationResult.RejectPackagePayloads(nativeTableDiagnostics);
        }
        if (nativeTables.Count > 0)
        {
            dataCandidate = new ResourceService(source, resourceLanguage);
            dataCandidate.Prepare(null, encodedResources: encodedResources.Concat(nativeTables).ToArray()).Commit();
        }
        if (gameplayPolicy.AngelWingWeaponPolicy is not null || !gameplayPolicy.PostActionHpCosts.IsEmpty)
        {
            try
            {
                using BattleAssets candidateBattle = new(gameDirectory, dataCandidate, modelMods);
                gameplayPolicy.AngelWingWeaponPolicy?.ValidateBindings(candidateBattle.WeaponDefinitions.Select(weapon => weapon.Id), candidateBattle.NativeActions);
                foreach (PostActionHpCost cost in gameplayPolicy.PostActionHpCosts)
                {
                    if (!candidateBattle.NativeActions.Any(action => action.Command == cost.Command && action.ActionId == cost.ActionId))
                    {
                        var diagnostic = new ModDiagnostic("Memoria.InvalidPostActionHpCostBinding", $"The selected kernel does not define action {cost.Command}/{cost.ActionId}.");
                        return new ModPreparationResult(false, Diagnostics: gameplayPolicy.PostActionHpCostPackageIds.Select(id => diagnostic with { PackageId = id }).ToArray());
                    }
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or NotSupportedException)
            {
                return new ModPreparationResult(false, Diagnostics: [new("Memoria.InvalidAngelWingBindings", exception.Message, gameplayPolicy.AngelWingPackageId)]);
            }
        }
        if (!GuardianFormMods.TryPrepare(catalog, () => new BattleAssets(gameDirectory, dataCandidate, modelMods), out GuardianFormMods guardianForms, out IReadOnlyList<ModDiagnostic> guardianFormDiagnostics))
        {
            return ModPreparationResult.RejectPackagePayloads(guardianFormDiagnostics);
        }
        ModPreparationResult guardianPublication = PrepareGuardianForcePublication?.Invoke(guardianMods, catalog) ?? ModPreparationResult.Accepted;
        if (!guardianPublication.Success)
        {
            return guardianPublication;
        }
        if (!EncounterMods.TryPrepare(catalog, out EncounterMods encounterMods, out IReadOnlyList<ModDiagnostic> encounterDiagnostics))
        {
            return ModPreparationResult.RejectPackagePayloads(encounterDiagnostics);
        }
        ModPreparationResult encounterPublication = PrepareEncounterPublication?.Invoke(encounterMods, catalog, encodedResources) ?? (encounterMods.Layers.IsEmpty ? ModPreparationResult.Accepted : new ModPreparationResult(false, Diagnostics: encounterMods.Layers.Select(layer => new ModDiagnostic("Memoria.UnsupportedEncounterRuntime", "Encounter documents require a supported encounter binding and runtime publication provider; no encounter changes were published.", layer.PackageId, layer.PayloadPath)).ToArray()));
        if (!encounterPublication.Success)
        {
            return encounterPublication;
        }
        List<ITextureReplacementResolver> resolvers = [];
        List<string> usable = [];
        List<ModDiagnostic> sceneLightingDiagnostics = [];
        SceneLightingProfile sceneLighting = DemasterSceneLighting.Load(catalog, sceneLightingDiagnostics, Resources.Source.Language);
        SceneColorGradeMods sceneGrades = SceneColorGradeMods.Load(catalog, sceneLightingDiagnostics);
        if (ReferenceEquals(sceneLighting, SceneLightingProfile.Empty) && sceneGrades.PackageIds.Count != 0)
        {
            sceneLighting = new SceneLightingProfile { ClockEnabled = true, GradeEnabled = true };
        }
        usable.AddRange(sceneGrades.PackageIds);
        usable.AddRange(catalog.Files.Where(file => DemasterFieldLayers.IsInput(file.Format, file.RelativePath)).Select(file => file.PackageId));
        usable.AddRange(catalog.Files.Where(file => file.Format == ModFormat.Demaster && DemasterSceneLighting.IsInput(file.RelativePath)
            || file.Format == ModFormat.Memoria && DemasterSceneLighting.IsNativeInput(file.RelativePath)).Select(file => file.PackageId));
        usable.AddRange(subtitles.PackageIds);
        usable.AddRange(catalog.Files.Where(file => file.Format == ModFormat.Memoria && (MoviePackagePaths.IsNativeMovieVideo(file.RelativePath) || MoviePackagePaths.IsNativeMovieCamera(file.RelativePath))).Select(file => file.PackageId).Distinct(StringComparer.OrdinalIgnoreCase));
        NativeTextureMods nativeTextures = nativePreparation.Textures;
        IReadOnlyList<ModDiagnostic> nativeTextureDiagnostics = nativePreparation.Diagnostics;
        if (nativeTextures.Variants.Count != 0)
        {
            resolvers.Add(nativeTextures);
        }
        usable.AddRange(nativeTextures.Variants.Select(variant => variant.PackageId).Distinct(StringComparer.OrdinalIgnoreCase));
        usable.AddRange(localization!.Layers.Select(layer => layer.PackageId));
        usable.AddRange(guardianMods.Layers.Select(layer => layer.PackageId).Distinct(StringComparer.OrdinalIgnoreCase));
        usable.AddRange(guardianForms.PackageIds);
        usable.AddRange(encounterMods.Layers.Select(layer => layer.PackageId).Distinct(StringComparer.OrdinalIgnoreCase));
        usable.AddRange(modelMods.Variants.Select(variant => variant.PackageId).Distinct(StringComparer.OrdinalIgnoreCase));
        usable.AddRange(springMods.PackageIds);
        usable.AddRange(sceneMods.Patches.Select(patch => patch.PackageId).Distinct(StringComparer.OrdinalIgnoreCase));
        usable.AddRange(fieldScriptPackages);
        usable.AddRange(catalog.Files.Where(file => file.Format == ModFormat.Junction && !file.RelativePath.StartsWith("voice/", StringComparison.OrdinalIgnoreCase) && !(JunctionEncodedResources.Address(file.RelativePath) is ResourceKey key && JunctionEncodedResources.FieldGroup(key) is not null) && !JunctionEncodedResources.IsFieldMetadata(file.RelativePath) && !JunctionEncodedResources.IsUnusedFieldMember(file.RelativePath) && !JunctionEncodedResources.IsAncillaryFile(file.RelativePath)).Select(file => file.PackageId).Distinct(StringComparer.OrdinalIgnoreCase));
        usable.AddRange(encodedResources.Select(resource => catalog.Files.First(file => $"{file.PackageId}:{file.RelativePath}" == resource.Content.Provenance).PackageId).Distinct(StringComparer.OrdinalIgnoreCase));
        usable.AddRange(statusMods.PackageIds);
        int itemCount = catalog.Files.Any(ItemOverrideMods.IsItemDocument) ? dataCandidate.Read(new ResourceKey("menu/mitem.bin")).Length / 4 : 0;
        if (!ItemOverrideMods.TryPrepare(catalog, itemCount, out ItemOverrideMods itemOverrides, out IReadOnlyList<ModDiagnostic> itemDiagnostics))
        {
            return ModPreparationResult.RejectPackagePayloads(itemDiagnostics);
        }
        usable.AddRange(itemOverrides.PackageIds);
        if (!DrawPointMods.TryPrepare(catalog, out DrawPointMods drawPointMods, out IReadOnlyList<ModDiagnostic> drawPointDiagnostics)
            || !drawPointMods.TryBuildResource(dataCandidate, catalog.Generation, out EncodedResource? drawPointDefinitions, out drawPointDiagnostics))
        {
            return ModPreparationResult.RejectPackagePayloads(drawPointDiagnostics);
        }
        if (drawPointDefinitions is not null)
        {
            encodedResources = encodedResources.Append(drawPointDefinitions).ToArray();
            usable.AddRange(drawPointMods.PackageIds);
        }
        if (!VibrationProfileMods.TryPrepare(catalog, out EncodedResource? vibrationProfiles, out ModFile? vibrationOwner, out ModDiagnostic? vibrationDiagnostic))
        {
            return ModPreparationResult.RejectPackagePayloads([vibrationDiagnostic!]);
        }
        if (vibrationProfiles is not null)
        {
            encodedResources = encodedResources.Append(vibrationProfiles).ToArray();
            usable.Add(vibrationOwner!.PackageId);
        }
        if (nativeTables.Count > 0)
        {
            encodedResources = encodedResources.Concat(nativeTables).ToArray();
            usable.AddRange(nativeTablePackages);
        }
        if (gameplayPolicy.JunctionFullStockAt is int junctionFullStockAt)
        {
            encodedResources = encodedResources.Append(new EncodedResource(GameAssets.JunctionFullStockKey, "junction-full-stock-v1", catalog.Generation, "Native junction full-stock threshold", [(byte)junctionFullStockAt])).ToArray();
        }
        if (!guardianRules.RecoverOnRest || !guardianRules.RecoverWhileWalking)
        {
            encodedResources = encodedResources.Append(new EncodedResource(GameAssets.GuardianForceRecoveryKey, "gf-field-recovery-v1", catalog.Generation, "Guardian Force field recovery", [Convert.ToByte(guardianRules.RecoverOnRest), Convert.ToByte(guardianRules.RecoverWhileWalking)])).ToArray();
        }
        if (gameplayPolicy.CapStatJunctionStockAtLevel)
        {
            encodedResources = encodedResources.Append(new EncodedResource(GameAssets.StatJunctionLevelCapKey, "stat-junction-level-cap-v1", catalog.Generation, "Character level cap on stat junction stock", [1])).ToArray();
        }
        if (gameplayPolicy.RequireFieldMagicForSpell)
        {
            encodedResources = encodedResources.Append(new EncodedResource(GameAssets.FieldMagicRequirementKey, "field-magic-requirement-v1", catalog.Generation, "Native field spell Magic requirement", [1])).ToArray();
        }
        if (gameplayPolicy.StatusTimingPolicy is { } statusTiming)
        {
            byte statusDisplay = (byte)((statusTiming.InclusiveLowHitPointThreshold ? 1 : 0) | (statusTiming.HideCurseInJunctionDefense ? 2 : 0) | (statusTiming.ShowStatusDuringEffects ? 4 : 0));
            if (statusDisplay != 0)
            {
                encodedResources = encodedResources.Append(new EncodedResource(GameAssets.StatusDisplayPolicyKey, "status-display-policy-v1", catalog.Generation, "Native status display policy", [statusDisplay])).ToArray();
            }
            if (statusTiming.SuppressedLevelUpBonusFlags != 0)
            {
                encodedResources = encodedResources.Append(new EncodedResource(GameAssets.LevelUpBonusSuppressionKey, "level-up-bonus-suppression-v1", catalog.Generation, "Native level-up ability bonus policy", [(byte)(statusTiming.SuppressedLevelUpBonusFlags >> 7)])).ToArray();
            }
        }
        if (gameplayPolicy.EquipmentStatBonuses is { } equipment)
        {
            encodedResources = encodedResources.Append(new EncodedResource(GameAssets.EquipmentStatBonusesKey, "equipment-stat-bonuses-v1", catalog.Generation, "Native equipment statistic bonuses", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(equipment))).ToArray();
        }
        if (elementalDefense is { } defense)
        {
            encodedResources = encodedResources.Append(defense.Resource).ToArray();
            usable.Add(defense.PackageId);
        }
        if (devourRules is { } devour)
        {
            encodedResources = encodedResources.Append(devour.Resource).ToArray();
            usable.Add(devour.PackageId);
        }
        if (guardianBoost is { } boost)
        {
            encodedResources = encodedResources.Append(boost.Resource).ToArray();
            usable.Add(boost.PackageId);
        }
        if (enemyVariants is { } variants)
        {
            encodedResources = encodedResources.Append(variants.Resource).ToArray();
            usable.Add(variants.PackageId);
        }
        GameplayTuning recovery = gameplayPolicy.Apply(new());
        if (recovery.FieldMagicRevivalDivisor != 8 || recovery.FieldItemRevivalDivisor != 8)
        {
            encodedResources = encodedResources.Append(new EncodedResource(GameAssets.FieldRevivalDivisorsKey, "field-revival-divisors-v1", catalog.Generation, "Field revival HP rules", [(byte)recovery.FieldMagicRevivalDivisor, (byte)recovery.FieldItemRevivalDivisor])).ToArray();
        }
        if (recovery.HealingStat is { } healing)
        {
            encodedResources = encodedResources.Append(new EncodedResource(GameAssets.HealingStatKey, "healing-stat-v1", catalog.Generation, "Native healing statistic rule", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(healing))).ToArray();
        }
        usable.AddRange(gameplayPolicy.BattleDrawPackageIds);
        usable.AddRange(gameplayPolicy.BattleStatusTimingPackageIds);
        if (gameplayPolicy.ExtendedRosterEnabled)
        {
            usable.Add(GameplayTuningPolicy.ExtendedRosterPackageId);
        }
        if (gameplayPolicy.LevelBasedStatBonusesEnabled)
        {
            usable.Add(GameplayTuningPolicy.LevelBasedStatBonusesPackageId);
        }
        // The Bestiary package has no game resources, so it counts as usable only while its rules are valid.
        if (GameUi.BestiaryRules.FromCatalog(catalog) is not null)
        {
            usable.Add(GameUi.BestiaryRules.PackageId);
        }
        if (catalog.Files.Any(file => file.PackageId.Equals(ModRuntime.Ff7EnemyIntegrationPackageId, StringComparison.OrdinalIgnoreCase) && file.RelativePath.StartsWith(Ff7EnemyExtensionMods.PayloadDirectory, StringComparison.OrdinalIgnoreCase) && file.RelativePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            usable.Add(ModRuntime.Ff7EnemyIntegrationPackageId);
        }
        usable.AddRange(catalog.FindAll(ModFormat.Memoria, Ff7EnemyExtensionMods.GuestBalancePath).Select(file => file.PackageId));
        List<ModDiagnostic> shellDiagnostics = [];
        if (ShellArtworkMods.Prepare(catalog, Resources.GetSource<RemasteredGameDataSource>(), shellDiagnostics) is { } shell)
        {
            resolvers.Add(shell);
            usable.Add(shell.PackageId);
        }
        usable.AddRange(EnemyPortraitMods.PackageIds(catalog));
        DemasterInspection demaster = DemasterTextureResolver.Inspect(source.Descriptor, catalog, (source as SelectedModelResourceSource)?.ModelSourceDescriptor);
        DemasterTextureResolver? selectedDemaster = null;
        if (catalog.Files.Any(file => file.Format == ModFormat.Demaster))
        {
            selectedDemaster = new(catalog);
            resolvers.Add(selectedDemaster);
            usable.AddRange(demaster.UsablePackageIds);
        }
        using ResourceSourceView candidateSource = new(source, encodedResources, resourceLanguage);
        DemasterInspection ffnx = FfnxTextureResolver.Inspect(source.Descriptor, catalog, candidateSource, Resources.GetSource<IGameNativeMemorySource>());
        if (catalog.Files.Any(file => file.Format == ModFormat.Junction && (file.RelativePath.StartsWith("mods/textures/", StringComparison.OrdinalIgnoreCase) || FfnxTextureResolver.IsNativeFieldBackgroundFamilyPath(file.RelativePath) || FfnxTextureResolver.IsNativeMenuArtworkFamilyPath(file.RelativePath))))
        {
            resolvers.Add(new FfnxTextureResolver(catalog));
            usable.AddRange(ffnx.UsablePackageIds);
        }
        TonberryTextureResolver? tonberry = TonberryTextureResolver.Create(source.Descriptor, catalog, out IReadOnlyList<ModDiagnostic> tonberryDiagnostics, recognition);
        IReadOnlyList<ModDiagnostic> diagnostics = encodedDiagnostics.Concat(statusDiagnostics).Concat(modelDiagnostics).Concat(fieldResourceDiagnostics).Concat(staticFileDiagnostics).Concat(tonberryDiagnostics).Concat(demaster.Diagnostics).Concat(shellDiagnostics).Concat(sceneLightingDiagnostics).Concat(ffnx.Diagnostics).Concat(nativeTextureDiagnostics).Concat(subtitleDiagnostics).Concat(guardianPublication.Diagnostics ?? []).Concat(encounterPublication.Diagnostics ?? []).ToArray();
        if (diagnostics.Any(diagnostic => diagnostic.Code == "Tonberry.MalformedRow" && Mods.Catalog.Files.Any(old => old.PackageId == diagnostic.PackageId && old.RelativePath == diagnostic.RelativePath)))
        {
            return new ModPreparationResult(false, Diagnostics: diagnostics);
        }
        if (tonberry is not null)
        {
            recognition = tonberry.RecognitionCache;
            resolvers.Add(tonberry);
            usable.AddRange(tonberry.UsablePackageIds);
        }
        else
        {
            recognition = null;
        }
        ITextureReplacementResolver? resolver = resolvers.Count switch
        {
            0 => null,
            1 => resolvers[0],
            _ => new OrderedTextureResolver(resolvers.ToArray())
        };
        Dictionary<string, LocalizedTextAlias> textAliases = new(StringComparer.Ordinal);
        if (!statusMods.Names.IsEmpty)
        {
            NativeLocalizationTextReferences references = new(dataCandidate);
            foreach (StatusNameOverride name in statusMods.Names)
            {
                try
                {
                    string key = name.Reference.ResolveKey(Resources.Source.Language);
                    string original = references.ResolveOriginal(key);
                    foreach (string alias in SystemTextCatalog.KeysForSemanticId(BattleStatusLocalization.SemanticId(name.Status)))
                    {
                        textAliases.Add(alias, new(key, original));
                    }
                }
                catch (Exception exception) when (exception is InvalidDataException or IOException or ArgumentException or NotSupportedException)
                {
                    return new ModPreparationResult(false, Diagnostics: [new ModDiagnostic("Memoria.InvalidStatusNameReference", exception.Message, name.Source.PackageId, name.Source.RelativePath)]);
                }
            }
        }
        try
        {
            IReadOnlyList<TextureBuildContext> currentContexts = Resources.CaptureTextureContextsForPreparation();
            if (!currentContexts.SequenceEqual(candidate.Contexts, ReferenceEqualityComparer.Instance))
            {
                DiscardCandidate(candidate);
                return new(false) { Deferred = true };
            }
            candidate.Resources = Resources.BeginPrepare(resolver, textResources, encodedResources, ComposeAuthoringLocalization(localization!.Catalog), textAliases);
        }
        catch (ResourceReloadRequiredException)
        {
            return RequireResourceRebind(catalog, encodedDiagnostics.Concat(fieldResourceDiagnostics).Append(ModServiceView.ResourceRebindRequired));
        }
        catch (InvalidDataException exception) when (!statusMods.Names.IsEmpty)
        {
            return new ModPreparationResult(false, Diagnostics: statusMods.Names.Select(name => new ModDiagnostic("Memoria.InvalidStatusNameReference", exception.Message, name.Source.PackageId, name.Source.RelativePath)).ToArray());
        }
        candidate.Finish = prepared =>
        {
            TexturePublication? texturePublication = PrepareTexturePublication?.Invoke(prepared, catalog);
            return new ModPreparationResult(true, usable, diagnostics, () =>
            {
                System.Diagnostics.Stopwatch publicationClock = System.Diagnostics.Stopwatch.StartNew();
                localization!.InputRevision?.ValidatePublication();
                try
                {
                    prepared.Commit(notify: false, beforePublish: () =>
                    {
                        guardianPublication.Commit?.Invoke();
                        encounterPublication.Commit?.Invoke();
                        texturePublication?.Commit();
                    });
                }
                catch (ResourceReloadRequiredException)
                {
                    MarkResourceRebind(catalog);
                    throw;
                }
                CommittedLocalizations?.InputRevision?.Dispose();
                CommitLocalizationLanguage(localization);
                CommittedLocalizations = localization;
                GuardianForceMods = guardianMods;
                GuardianRules = guardianRules;
                GuardianForms = guardianForms;
                EncounterMods = encounterMods;
                SceneMods = sceneMods;
                SceneLightingProfile = sceneLighting;
                SceneColorGrades = sceneGrades;
                modelPublication = new(modelMods, springMods);
                nativeTextureMods = nativeTextures;
                battleTextureResolver = selectedDemaster;
                movieSubtitles = subtitles;
                ItemOverrides = itemOverrides;
                StartupPolicy = startupPolicy;
                GameplayPolicy = gameplayPolicy;
                LastLocalizationChangedKeys = localization.ChangedKeys;
                LastLocalizationPublicationMilliseconds = publicationClock.Elapsed.TotalMilliseconds;
                VoiceResolver = voiceResolver;
            }, prepared.Notify) { Discard = texturePublication is null ? null : texturePublication.Dispose };
        };
        return AdvanceCandidate(candidate);
    }

    public void Dispose()
    {
        PersistGlobalSceneClock();
        candidatePreparation?.Dispose();
        modLibrary?.Dispose();
        liveRecovery?.GetAwaiter().GetResult();
        liveValidation?.GetAwaiter().GetResult();
        localizationCancellation.Cancel();
        CommittedLocalizations?.InputRevision?.Dispose();
        if (localizationTask is { } pendingLocalization)
        {
            _ = pendingLocalization.ContinueWith(task =>
            {
                if (task.IsCompletedSuccessfully)
                {
                    task.Result.InputRevision?.Dispose();
                }
                else
                {
                    _ = task.Exception;
                }
            }, TaskScheduler.Default);
        }
        Mods.Dispose();
        recognition?.Clear();
        voiceStore.Dispose();
        source.Dispose();
        foreach (ModDirectoryResourceLease lease in modLibraryLeases.Values)
        {
            lease.Dispose();
        }
        if (Directory.Exists(materializationDirectory))
        {
            try
            {
                Directory.Delete(materializationDirectory, recursive: true);
            }
            catch (IOException)
            {
                // A decoder can retain a cache file until its process has exited.
            }
            catch (UnauthorizedAccessException)
            {
                // The operating system can retain an open decoder's cache file.
            }
        }
    }
}
