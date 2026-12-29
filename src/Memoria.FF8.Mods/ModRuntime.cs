using System.Collections.Immutable;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

/// <summary>Owns mod discovery and publication. File watcher callbacks only request a later transaction.</summary>
public sealed partial class ModRuntime : IModService, IDisposable
{
    public const string InstalledDemasterPackageId = "InstalledDemaster";
    private const string InstalledDemasterDirectoryName = "DEMASTER_EXP";
    private const string InstalledDemasterPreferenceFile = "DEMASTER_EXP.ini";

    private static readonly IComparer<string> PathOrder = Comparer<string>.Create((left, right) =>
    {
        int insensitive = StringComparer.OrdinalIgnoreCase.Compare(left, right);
        return insensitive != 0 ? insensitive : StringComparer.Ordinal.Compare(left, right);
    });

    private readonly object gate = new();
    private readonly int ownerThread = Environment.CurrentManagedThreadId;
    private readonly string modsRoot;
    private readonly string preferenceRoot;
    private readonly string legacyModsRoot;
    private readonly string bundledModsRoot;
    private readonly string? installedDemasterRoot;
    private readonly Func<ModFormat, bool> isCompatible;
    private readonly Func<string, bool>? junctionPackageAllowed;
    private readonly Func<string, string?>? nativeRootUnavailable;
    private readonly string edition;
    private readonly string language;
    private readonly Func<string, bool>? obsoleteBundledPackage;
    private readonly Func<ModCatalogSnapshot, ModPreparationResult> prepare;
    private readonly TimeSpan debounce;
    private readonly List<Action<ModCatalogSnapshot>> subscribers = [];
    private readonly Dictionary<ModFileKey, FileEntry> fileEntries = [];
    private readonly ModTextureContentCache textureContentCache = new();
    private Dictionary<ModFileKey, FileEntry> committedFileEntries = [];
    private readonly List<(string ModsDirectory, FileSystemWatcher Watcher)> watchers = [];
    private readonly Queue<string> watcherErrors = [];
    private ModCatalogSnapshot catalog = new(0, [], []);
    private IReadOnlyList<ModPackage> installedPackages = Array.Empty<ModPackage>();
    private ModUpdateOutcome updateOutcome = ModUpdateOutcome.Updating;
    private readonly HashSet<string> changedPackageIds = new(StringComparer.OrdinalIgnoreCase);
    private ModCatalogSnapshot? pending;
    private ModPreparationResult? pendingPreparation;
    private FieldScene3DMods? pendingFieldScenes3D;
    private FieldScene3DMods fieldScenes3D = FieldScene3DMods.Empty;
    private FieldLightingMods? pendingLighting;
    private FieldLightingMods lighting = FieldLightingMods.Empty;
    private (ModCatalogSnapshot Candidate, bool AutoEnable, CatalogIdentity Identity)? deferredDiscovery;
    private ModPreparationResult? deferredPreparation;
    private IReadOnlyList<ModDiagnostic> diagnostics = Array.Empty<ModDiagnostic>();
    private DateTime requestedAt = DateTime.MinValue;
    private DateTime firstRequestedAt = DateTime.MinValue;
    private DateTime retryDue = DateTime.MinValue;
    private int retryAttempt;
    private bool forceRevalidate;
    private bool reloadRequested = true;
    private bool autoEnable = true;
    private bool disposed;
    private long fileRevision;
    private long explicitRefreshRevision;
    private long localizationChangeEpoch;
    private CatalogIdentity? lastIdentity;
    private CatalogIdentity? pendingIdentity;

    public ModRuntime(string? applicationBaseDirectory = null, Func<ModFormat, bool>? isCompatible = null, Func<ModCatalogSnapshot, ModPreparationResult>? prepare = null, bool watch = true, TimeSpan? debounce = null, IEnumerable<string>? additionalBaseDirectories = null, string? modsDirectory = null, Func<string, bool>? junctionPackageAllowed = null, Func<string, string?>? nativeRootUnavailable = null, string edition = "Classic", string language = "en", Func<string, bool>? obsoleteBundledPackage = null, ModDirectories? modLocations = null, string? remasteredGameDirectory = null, bool useReadGenerations = false, Func<string, bool>? ownsDiscoveryCapture = null, string? compatibilityCatalogDirectory = null, bool observePackagePublications = false, string? classicGameDirectory = null)
    {
        if (modsDirectory is null && modLocations is null && ApplicationInstallation.ResolveManagedModDirectories(ApplicationPaths.Current) is { } managedMods)
        {
            modLocations = managedMods;
            additionalBaseDirectories = null;
        }
        modsRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(modLocations?.Primary ?? modsDirectory ?? DefaultModsDirectory(applicationBaseDirectory ?? AppContext.BaseDirectory)));
        preferenceRoot = modLocations?.Preferences ?? modsRoot;
        legacyModsRoot = modLocations?.LegacyDefault ?? modsRoot;
        installedDemasterRoot = remasteredGameDirectory is null ? null : Path.GetFullPath(Path.Combine(remasteredGameDirectory, InstalledDemasterDirectoryName));
        if (modLocations is not null)
        {
            ImportLocationPreferences(modLocations);
        }
        IEnumerable<string> roots = (additionalBaseDirectories ?? []).Select(directory => Path.Combine(directory, "Mods")).Concat(modLocations?.Discovery ?? []).Append(modsRoot);
        bundledModsRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(applicationBaseDirectory ?? AppContext.BaseDirectory, "BundledMods")));
        if (Directory.Exists(bundledModsRoot))
        {
            roots = roots.Append(bundledModsRoot);
        }
        ModsDirectories = Array.AsReadOnly(roots.Select(directory => Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory))).Distinct(ApplicationInstallation.ModPathComparer).ToArray());
        readGenerations = useReadGenerations ? new() : null;
        this.observePackagePublications = useReadGenerations || observePackagePublications;
        this.ownsDiscoveryCapture = ownsDiscoveryCapture;
        this.compatibilityCatalogDirectory = compatibilityCatalogDirectory ?? OfficialModCatalog.DefaultCacheDirectory;
        enemyOpcodeReview = new(classicGameDirectory, language, this.compatibilityCatalogDirectory);
        ReadLocalizationPreferences();
        this.isCompatible = isCompatible ?? (_ => true);
        this.junctionPackageAllowed = junctionPackageAllowed;
        this.nativeRootUnavailable = nativeRootUnavailable;
        this.edition = edition;
        this.language = language;
        this.obsoleteBundledPackage = obsoleteBundledPackage;
        this.prepare = prepare ?? (_ => ModPreparationResult.Accepted);
        this.debounce = debounce ?? TimeSpan.FromMilliseconds(250);
        if (watch)
        {
            IEnumerable<string> watchRoots = ModsDirectories.Append(preferenceRoot);
            if (installedDemasterRoot is not null)
            {
                watchRoots = watchRoots.Append(installedDemasterRoot);
            }
            foreach (string directory in watchRoots.Distinct(ApplicationInstallation.ModPathComparer))
            {
                FileSystemWatcher watcher = new(ExistingWatchDirectory(directory))
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                watcher.Changed += OnFileChanged;
                watcher.Created += OnFileChanged;
                watcher.Deleted += OnFileChanged;
                watcher.Renamed += OnFileChanged;
                watcher.Error += OnWatcherError;
                watchers.Add((directory, watcher));
            }
            ConfigureWatcher();
        }
    }

    private static string DefaultModsDirectory(string applicationBaseDirectory)
    {
        string applicationDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(applicationBaseDirectory, ".")));
        string? packageDirectory = Path.GetDirectoryName(applicationDirectory);
        string? contentsDirectory = packageDirectory is null ? null : Path.GetDirectoryName(packageDirectory);
        string? bundleDirectory = contentsDirectory is null ? null : Path.GetDirectoryName(contentsDirectory);
        if (HostPlatforms.Current == HostPlatform.MacOS && Path.GetFileName(applicationDirectory) == "Data" && Path.GetFileName(packageDirectory) is ("MacOS" or "Resources") && Path.GetFileName(contentsDirectory) == "Contents" && bundleDirectory?.EndsWith(".app", StringComparison.Ordinal) == true)
        {
            return ApplicationInstallation.ResolveModsDirectory(packageDirectory ?? applicationDirectory, HostPlatform.MacOS, ApplicationPaths.Current.Configuration);
        }
        string launcher = HostPlatforms.Current.ExecutableName("Memoria.Launcher");
        if (Path.GetFileName(applicationDirectory).Equals("Data", StringComparison.OrdinalIgnoreCase) && packageDirectory is not null && File.Exists(Path.Combine(packageDirectory, launcher)) && (Directory.Exists(Path.Combine(packageDirectory, "Mods")) || File.Exists(Path.Combine(applicationDirectory, "distribution.json"))))
        {
            return Path.Combine(packageDirectory, "Mods");
        }
        return Path.Combine(applicationDirectory, "Mods");
    }

    public IReadOnlyList<string> ModsDirectories { get; }
    public string PrimaryModsDirectory => modsRoot;
    public string PreferencesDirectory => preferenceRoot;
    public string LegacyModsDirectory => legacyModsRoot;

    public static void ImportLocationPreferences(ModDirectories locations)
    {
        if (ApplicationInstallation.ModPathComparer.Equals(locations.Preferences, locations.LegacyDefault))
        {
            return;
        }
        foreach (string relative in new[] { "mods.ini", "localization-stack.json", InstalledDemasterPreferenceFile, Path.Combine("Memoria", MemoriaSettingsFile) })
        {
            string previous = Path.Combine(locations.LegacyDefault, relative);
            string destination = Path.Combine(locations.Preferences, relative);
            if (File.Exists(destination) || !File.Exists(previous))
            {
                continue;
            }
            ModPackageInstaller.EnsureNoLinks(previous);
            ModPackageInstaller.EnsureNoLinks(destination);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(previous, temporary);
                File.Move(temporary, destination);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // Another process imported these settings or wrote a newer preference.
            }
            finally
            {
                File.Delete(temporary);
            }
        }
    }

    public FieldScene3DMods FieldScenes3D
    {
        get
        {
            lock (gate)
            {
                return fieldScenes3D;
            }
        }
    }

    public FieldLightingMods Lighting
    {
        get
        {
            lock (gate)
            {
                return lighting;
            }
        }
    }

    public IReadOnlyList<ModPackage> InstalledPackages
    {
        get
        {
            lock (gate)
            {
                return installedPackages;
            }
        }
    }

    public ModServiceView View
    {
        get
        {
            lock (gate)
            {
                bool updating = reloadRequested || pending is not null;
                IReadOnlyList<ModDiagnostic> notices = ReadPresentationDiagnostics(updating);
                ModServiceView view = ModServiceView.Create(catalog, installedPackages, autoEnable, updating, notices, updateOutcome, changedPackageIds);
                view = view with { Packages = Array.AsReadOnly(view.Packages.Select(package => package with
                {
                    Package = ApplyCompatibilityAssetWarnings(package.Package, notices),
                    CanToggle = package.CanToggle && RequiredPackageReason(package.Package.Id) is null,
                    CompatibilityAcquisition = compatibilityAcquisitionNotices.GetValueOrDefault(package.Package.Id)
                }).ToArray()) };
                return GroupMemoriaComponents(view);
            }
        }
    }

    public IReadOnlyList<ModDiagnostic> PresentationDiagnostics
    {
        get
        {
            lock (gate)
            {
                return ReadPresentationDiagnostics(reloadRequested || pending is not null);
            }
        }
    }

    private IReadOnlyList<ModDiagnostic> ReadPresentationDiagnostics(bool updating) => updating && publicationBoundary is { } boundary ? [..diagnostics, boundary] : diagnostics;

    /// <summary>Returns discovered files for inspection, including disabled packages, without activating them.</summary>
    public IReadOnlyList<ModFile> ReadInstalledFiles(ModFormat format)
    {
        lock (gate)
        {
            ThrowIfDisposed();
            return fileEntries.Values.Select(entry => entry.File).Where(file => file.Format == format).OrderBy(file => file.PackageId, StringComparer.OrdinalIgnoreCase).ThenBy(file => file.RelativePath, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    public ModCatalogSnapshot Catalog
    {
        get
        {
            lock (gate)
            {
                return catalog;
            }
        }
    }

    public bool AutoEnableNewMods
    {
        get
        {
            lock (gate)
            {
                return autoEnable;
            }
        }
    }

    public bool IsReloadPending
    {
        get
        {
            lock (gate)
            {
                return reloadRequested || pending is not null;
            }
        }
    }

    /// <summary>A discovered candidate is retained for another preparation pass.</summary>
    public bool HasDeferredPreparation
    {
        get
        {
            lock (gate)
            {
                return deferredDiscovery is not null && explicitTextureImport is null;
            }
        }
    }

    public long ExplicitRefreshRevision => Interlocked.Read(ref explicitRefreshRevision);

    public IReadOnlyList<string> ReadChangedPackageIds()
    {
        lock (gate)
        {
            return changedPackageIds.ToArray();
        }
    }

    public IReadOnlyList<ModDiagnostic> Diagnostics
    {
        get
        {
            lock (gate)
            {
                return diagnostics;
            }
        }
    }

    public ModOperationResult SetEnabled(string packageId, bool enabled)
    {
        lock (gate)
        {
            ThrowIfDisposed();
            ModPackage? package = installedPackages.FirstOrDefault(item => item.Id.Equals(packageId, StringComparison.OrdinalIgnoreCase));
            if (package is null)
            {
                return new(false, $"Unknown mod package: {packageId}.");
            }
            if (LanguagePackages.IsDependency(package))
            {
                return new(false, "This package is managed by its selected language provider.");
            }
            if (GetPackageLockReason(packageId) is string lockReason)
            {
                return new(false, lockReason);
            }
            if (!isCompatible(package.Format) && package.Compatibility is null && !package.LocalizationOnly && !package.TextureContentOnly && !package.MoviePresentationOnly && !package.UiAppearanceOnly && !package.FieldScenePresentationOnly && !package.FieldSpringPresentationOnly && !package.ModelPresentationOnly && !package.GuardianFormContentOnly && !package.NativeGameplayContentOnly || enabled && package.Status == ModEffectiveStatus.IncompatibleEdition)
            {
                return new(false, $"{package.Name} is incompatible with the selected game-data edition.");
            }
            if (enabled && package.HasLocalization && !installedPackages.Any(other => other.Id != package.Id && other.HasLocalization && other.RequestedEnabled))
            {
                return SetLocalizationSelection([package.Id], LocalizationPrimaryTarget);
            }
            try
            {
                if (IsMemoriaComponent(package) && (package.Descriptor is not null || MemoriaComponentPreference(ReadMemoriaSettings(), package.Id, package.Official, package.Descriptor) is not null))
                {
                    string component = MemoriaComponentSettingsKey(package.Id, package.Official, package.Descriptor)!;
                    return SaveMemoriaSettings(ComponentGroupId(ComponentGroup(package)), [(ComponentBehavior, component, enabled ? 1 : 0)]);
                }
                ValidatePreferenceTarget(package);
                string preferencePath = PreferencePath(package);
                ValidatePreferencePath(preferencePath);
                ModConfiguration.WriteBoolean(preferencePath, "enabled", enabled);
                installedPackages = Array.AsReadOnly(installedPackages.Select(item => item.Id.Equals(packageId, StringComparison.OrdinalIgnoreCase) ? item with { ExplicitEnabled = enabled, RequestedEnabled = enabled } : item).ToArray());
                RequestRefreshCore(DateTime.MinValue);
                return ModOperationResult.Completed;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                return OperationFailed(exception, packageId);
            }
        }
    }

    public ModOperationResult SetPackageOption(string packageId, string setting, int value)
    {
        lock (gate)
        {
            ThrowIfDisposed();
            ModPackage? package = installedPackages.FirstOrDefault(item => item.Id.Equals(packageId, StringComparison.OrdinalIgnoreCase));
            if (package?.JunctionMetadata is not { } metadata || !metadata.OptionValues.Any(option => option.Setting == setting && option.Value == value) || setting.IndexOfAny(['\r', '\n', '=']) >= 0)
            {
                return new(false, "Unknown package option.");
            }
            if (LanguagePackages.IsDependency(package) || package.HasLocalization || !isCompatible(package.Format))
            {
                return new(false, "This selection is managed by the active game profile.");
            }
            if (GetPackageLockReason(packageId) is string lockReason)
            {
                return new(false, lockReason);
            }
            try
            {
                ValidatePreferenceTarget(package);
                string preferencePath = PreferencePath(package);
                ValidatePreferencePath(preferencePath);
                ModConfiguration.WriteJunctionOption(preferencePath, setting, value);
                RequestRefreshCore(DateTime.MinValue);
                return ModOperationResult.Completed;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                return OperationFailed(exception, packageId);
            }
        }
    }

    public ModOperationResult SetAutoEnableNewMods(bool enabled)
    {
        lock (gate)
        {
            ThrowIfDisposed();
            try
            {
                ModConfiguration.WriteBoolean(Path.Combine(preferenceRoot, "mods.ini"), "auto_enable_new_mods", enabled);
                autoEnable = enabled;
                ReconcilePreferences();
                RequestRefreshCore(DateTime.MinValue);
                return ModOperationResult.Completed;
            }
            catch (Exception exception) when (IsFileError(exception))
            {
                List<ModDiagnostic> errors = [new("configuration-write-failed", exception.Message)];
                updateOutcome = ModUpdateOutcome.Failed;
                ReconcilePreferences(errors);
                diagnostics = Array.AsReadOnly(errors.ToArray());
                return new(false, exception.Message);
            }
        }
    }

    public IDisposable Subscribe(Action<ModCatalogSnapshot> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        lock (gate)
        {
            ThrowIfDisposed();
            subscribers.Add(changed);
            return new Subscription(this, changed);
        }
    }

    public void RequestRefresh()
    {
        lock (gate)
        {
            ThrowIfDisposed();
            Interlocked.Increment(ref explicitRefreshRevision);
            RequestRefreshCore(DateTime.MinValue);
        }
    }

    public void Refresh()
    {
        lock (gate)
        {
            ThrowIfDisposed();
            Interlocked.Increment(ref explicitRefreshRevision);
            backingValidationRevision++;
            forceRevalidate = true;
            RequestRefreshCore(DateTime.MinValue);
        }
    }

    public void ReportFailure(ModDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        if (Environment.CurrentManagedThreadId != ownerThread)
        {
            throw new InvalidOperationException("Mod failures must be reported on the runtime's owning thread.");
        }
        lock (gate)
        {
            ThrowIfDisposed();
            diagnostics = Array.AsReadOnly(diagnostics.Append(diagnostic).ToArray());
            updateOutcome = ModUpdateOutcome.Failed;
            ScheduleRetry();
        }
    }

    /// <summary>Records a rejected resource without rejecting its package or scheduling a catalog retry.</summary>
    public void ReportResourceRejection(ModDiagnostic diagnostic)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        lock (gate)
        {
            ThrowIfDisposed();
            if (diagnostics.Any(existing => existing.Code == diagnostic.Code && string.Equals(existing.PackageId, diagnostic.PackageId, StringComparison.OrdinalIgnoreCase) && string.Equals(existing.RelativePath, diagnostic.RelativePath, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }
            diagnostics = Array.AsReadOnly(diagnostics.Append(diagnostic).ToArray());
        }
    }

    public void ReportResourceRebindBoundary(string message)
    {
        lock (gate)
        {
            ThrowIfDisposed();
            if (diagnostics.Any(diagnostic => diagnostic.Code == "resource-rebind-boundary" && diagnostic.Message == message))
            {
                return;
            }
            diagnostics = Array.AsReadOnly(diagnostics.Where(diagnostic => diagnostic.Code != "resource-rebind-boundary")
                .Append(new ModDiagnostic("resource-rebind-boundary", message)).ToArray());
        }
    }

    /// <summary>Reconciles every file revision, including unchanged timestamps, after a lost watcher event batch.</summary>
    public void NotifyWatcherOverflow()
    {
        lock (gate)
        {
            ThrowIfDisposed();
            backingValidationRevision++;
            forceRevalidate = true;
            RequestRefreshCore(DateTime.MinValue);
        }
    }

    /// <summary>May run on a worker thread. Does not publish catalog, resolver, resource or GPU state.</summary>
    public bool PreparePending(bool force = false)
    {
        lock (gate)
        {
            ThrowIfDisposed();
            if (explicitTextureImport is not null)
            {
                return false;
            }
            DateTime now = DateTime.UtcNow;
            PollPackagePublications(now);
            if (!reloadRequested || (!force && (now < retryDue || now - requestedAt < debounce && now - firstRequestedAt < TimeSpan.FromSeconds(2))))
            {
                return false;
            }
            reloadRequested = false;
            if (deferredDiscovery is null)
            {
                deferredPreparation?.Discard?.Invoke();
                deferredPreparation = null;
            }
            pendingPreparation?.Discard?.Invoke();
            pending = null;
            pendingPreparation = null;
            pendingLighting = null;
            pendingFieldScenes3D = null;
            using CatalogReads? catalogReads = observePackagePublications && readGenerations is null ? new() : null;
            try
            {
                if (catalogReads is not null)
                {
                    if (!TryAcquireCatalogReads(catalogReads))
                    {
                        reloadRequested = true;
                        retryDue = now + TimeSpan.FromMilliseconds(50);
                        return false;
                    }
                    reloadRequested = false;
                }
                ModCatalogSnapshot candidate;
                bool nextAutoEnable;
                CatalogIdentity identity;
                if (deferredDiscovery is { } deferred)
                {
                    candidate = deferred.Candidate;
                    nextAutoEnable = deferred.AutoEnable;
                    identity = deferred.Identity;
                }
                else
                {
                    ConfigureWatcher();
                    if (!TryDiscover(out candidate, out nextAutoEnable, out identity, captureInBackground: !force))
                    {
                        reloadRequested = true;
                        retryDue = now + TimeSpan.FromMilliseconds(50);
                        return false;
                    }
                    changedPackageIds.Clear();
                    foreach (string id in candidate.Packages.Select(package => package.Id).Concat(catalog.Packages.Select(package => package.Id)).Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (PackageFileVersionsChanged(id) || candidate.Packages.SingleOrDefault(package => package.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Priority != catalog.Packages.SingleOrDefault(package => package.Id.Equals(id, StringComparison.OrdinalIgnoreCase))?.Priority)
                        {
                            changedPackageIds.Add(id);
                        }
                    }
                    installedPackages = Array.AsReadOnly(candidate.Packages.Select(package => package.Status == ModEffectiveStatus.Active ? package with { Status = ModEffectiveStatus.ReloadFailure } : package).ToArray());
                    memoriaSettingsViews.Clear();
                }
                deferredDiscovery = null;
                autoEnable = nextAutoEnable;
                if (identity.Matches(lastIdentity))
                {
                    installedPackages = catalog.Packages;
                    HashSet<string> rejected = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.ReloadFailure).Select(package => package.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    rejected.ExceptWith(candidate.Packages.Where(package => package.Status == ModEffectiveStatus.ReloadFailure).Select(package => package.Id));
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(diagnostics.Where(diagnostic => diagnostic.Code is "subscriber-failed" or "resource-rejected")).Concat(catalog.Diagnostics.Where(diagnostic => diagnostic.Code is "Junction.FieldGroupConflict" or "Junction.BattleTextureFallback" or "Junction.FieldModelFallback" or "Junction.DynamicFieldTextReference" or "Junction.MissingFieldColors" or "Memoria.FieldSceneViewConflict" || diagnostic.PackageId is { } id && rejected.Contains(id))).Distinct().ToArray());
                    updateOutcome = ModUpdateOutcome.Idle;
                    changedPackageIds.Clear();
                    if (force)
                    {
                        ReconcileCompatibilityReceipts(catalog);
                    }
                    return false;
                }
                if (PrepareCatalogRules(candidate) is { } ruleFailure)
                {
                    if (RetryWithoutRejectedPackages(candidate, ModPreparationResult.RejectPackagePayloads(ruleFailure.Diagnostics), nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(ruleFailure.Diagnostics).Append(new ModDiagnostic("reload-failed", $"{ruleFailure.RuleName} preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                if (!StatusMods.TryPrepare(candidate, out StatusMods statuses, out IReadOnlyList<ModDiagnostic> statusErrors))
                {
                    if (RetryWithoutRejectedPackages(candidate, ModPreparationResult.RejectPackagePayloads(statusErrors), nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(statusErrors).Append(new ModDiagnostic("reload-failed", "Mod preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                if (!GuardianForceRules.TryPrepare(candidate, out GuardianForceRules guardianForceRules, out IReadOnlyList<ModDiagnostic> guardianForceErrors))
                {
                    if (RetryWithoutRejectedPackages(candidate, ModPreparationResult.RejectPackagePayloads(guardianForceErrors.Where(diagnostic => diagnostic.Code == "Memoria.InvalidGuardianForceRules").ToArray()), nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(guardianForceErrors).Append(new ModDiagnostic("reload-failed", "GF rule preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                if (!AngelWingMods.TryPrepare(candidate, out AngelWingMods angelWingMods, out IReadOnlyList<ModDiagnostic> angelWingErrors))
                {
                    if (RetryWithoutRejectedPackages(candidate, ModPreparationResult.RejectPackagePayloads(angelWingErrors.Where(diagnostic => diagnostic.Code == AngelWingMods.InvalidDocument).ToArray()), nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(angelWingErrors).Append(new ModDiagnostic("reload-failed", "Angel Wing rule preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                if (!CommandSelectionMods.TryPrepare(candidate, out CommandSelectionMods commandSelectionMods, out IReadOnlyList<ModDiagnostic> commandSelectionErrors))
                {
                    if (RetryWithoutRejectedPackages(candidate, ModPreparationResult.RejectPackagePayloads(commandSelectionErrors), nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(commandSelectionErrors).Append(new ModDiagnostic("reload-failed", "Automatic command rule preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                if (!PostActionHpCostMods.TryPrepare(candidate, out PostActionHpCostMods postActionHpCosts, out IReadOnlyList<ModDiagnostic> postActionHpCostErrors))
                {
                    if (RetryWithoutRejectedPackages(candidate, ModPreparationResult.RejectPackagePayloads(postActionHpCostErrors.Where(error => error.Code == PostActionHpCostMods.InvalidDocument).ToArray()), nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(postActionHpCostErrors).Append(new ModDiagnostic("reload-failed", "Post-action HP cost preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                if (!FieldLightingMods.TryPrepare(candidate, out FieldLightingMods candidateLighting, out IReadOnlyList<ModDiagnostic> lightingDiagnostics))
                {
                    if (RetryWithoutRejectedPackages(candidate, ModPreparationResult.RejectPackagePayloads(lightingDiagnostics), nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(lightingDiagnostics).Append(new ModDiagnostic("reload-failed", "Lighting preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                if (!FieldScene3DMods.TryPrepare(candidate, out FieldScene3DMods candidateScenes3D, out IReadOnlyList<ModDiagnostic> scenes3DDiagnostics))
                {
                    if (RetryWithoutRejectedPackages(candidate, ModPreparationResult.RejectPackagePayloads(scenes3DDiagnostics.Where(diagnostic => diagnostic.Code == "Memoria.InvalidFieldScene3D").ToArray()), nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(scenes3DDiagnostics).Append(new ModDiagnostic("reload-failed", "3D field scene preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                candidate.PreparedStatusMods = statuses;
                candidate.PreparedGuardianForceRules = guardianForceRules;
                candidate.PreparedAngelWingMods = angelWingMods;
                candidate.PreparedCommandSelectionMods = commandSelectionMods;
                candidate.PreparedPostActionHpCostMods = postActionHpCosts;
                ModPreparationResult appearance = UiAppearancePresetMods.Prepare(candidate);
                if (!appearance.Success)
                {
                    if (RetryWithoutRejectedPackages(candidate, appearance, nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(appearance.Diagnostics!).Append(new ModDiagnostic("reload-failed", "Menu appearance preset preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                ModPreparationResult result = prepare(candidate);
                diagnostics = Array.AsReadOnly(candidate.Diagnostics.Concat(scenes3DDiagnostics).Concat(result.Diagnostics ?? []).ToArray());
                if (result.Deferred)
                {
                    deferredPreparation = result;
                    deferredDiscovery = (candidate, nextAutoEnable, identity);
                    reloadRequested = true;
                    requestedAt = DateTime.MinValue;
                    retryDue = now + TimeSpan.FromMilliseconds(25);
                    updateOutcome = ModUpdateOutcome.Updating;
                    return false;
                }
                deferredPreparation = null;
                if (!result.Success)
                {
                    result.Discard?.Invoke();
                    if (RetryWithoutRejectedPackages(candidate, result, nextAutoEnable, identity))
                    {
                        return false;
                    }
                    diagnostics = Array.AsReadOnly(diagnostics.Append(new ModDiagnostic("reload-failed", "Mod preparation failed; the last committed generation remains active.")).ToArray());
                    updateOutcome = ModUpdateOutcome.Failed;
                    ScheduleRetry();
                    return false;
                }
                IEnumerable<ModPackage> preparedPackages = candidate.Packages;
                if (result.UsablePackageIds is not null)
                {
                    HashSet<string> usable = new(result.UsablePackageIds.Concat(candidateLighting.PackageIds).Concat(candidateScenes3D.PackageIds).Concat(guardianForceRules.PackageIds).Concat(candidate.Files.Where(file => file.CompatibilityContract is not null).Select(file => file.PackageId)), StringComparer.OrdinalIgnoreCase);
                    usable.UnionWith(candidate.Files.Where(file => file.Format == ModFormat.SeventhHeaven).Select(file => file.PackageId));
                    usable.UnionWith(candidate.PreparedNativeGameplayRules!.PackageIds);
                    usable.UnionWith(candidate.PreparedNativeMenuRules!.PackageIds);
                    usable.UnionWith(appearance.UsablePackageIds!);
                    usable.UnionWith(candidate.PreparedBattleDrawMods!.PackageIds);
                    usable.UnionWith(candidate.Packages.Where(package => package.JunctionMetadata?.Behaviors.Any(behavior =>
                        behavior is JunctionBehavior.InstantManualSkip or JunctionBehavior.SaveAnywhere or JunctionBehavior.DreamJunctionCarry) == true).Select(package => package.Id));
                    usable.UnionWith(commandSelectionMods.PackageIds);
                    usable.UnionWith(postActionHpCosts.PackageIds);
                    if (angelWingMods.PackageId is { } angelWingPackageId)
                    {
                        usable.Add(angelWingPackageId);
                    }
                    preparedPackages = preparedPackages.Select(package => package.Status == ModEffectiveStatus.Active && !usable.Contains(package.Id) ? package with { Status = ModEffectiveStatus.NoUsableEntries } : package);
                }
                candidate = candidate.WithPublication(diagnostics, preparedPackages.Select(package => ApplyCompatibilityAssetWarnings(package, diagnostics)));
                autoEnable = nextAutoEnable;
                installedPackages = candidate.Packages;
                updateOutcome = ModUpdateOutcome.Updating;
                pending = candidate;
                pendingPreparation = result;
                pendingLighting = candidateLighting;
                pendingFieldScenes3D = candidateScenes3D;
                pendingIdentity = identity;
                return true;
            }
            catch (Exception exception) when (IsPreparationError(exception))
            {
                ModTextureLoadException? textureFailure = exception as ModTextureLoadException;
                PackageDescriptorException? descriptorFailure = exception as PackageDescriptorException;
                List<ModDiagnostic> errors = [new("reload-failed", $"{exception.Message} The last committed generation remains active.", textureFailure?.PackageId ?? descriptorFailure?.PackageId, textureFailure?.RelativePath ?? descriptorFailure?.RelativePath)];
                if (descriptorFailure is not null)
                {
                    errors.Add(new("native-descriptor", descriptorFailure.Message, descriptorFailure.PackageId, descriptorFailure.RelativePath));
                }
                diagnostics = Array.AsReadOnly(errors.ToArray());
                updateOutcome = ModUpdateOutcome.Failed;
                ScheduleRetry();
                return false;
            }
        }
    }

    private static (string RuleName, IReadOnlyList<ModDiagnostic> Diagnostics)? PrepareCatalogRules(ModCatalogSnapshot candidate)
    {
        try
        {
            candidate.PreparedFf7Localizations = Localization.Ff7Localization.Prepare(candidate);
        }
        catch (Localization.LocalizationPackageException error)
        {
            return ("FFVII localization", [new("Memoria.InvalidFf7Localization", error.Message, error.PackageId, Localization.Ff7Localization.ManifestPath)]);
        }
        if (!BattleDrawMods.TryPrepare(candidate, out BattleDrawMods draw, out IReadOnlyList<ModDiagnostic> diagnostics))
        {
            return ("Battle Draw", diagnostics);
        }
        if (!BattleStatusTimingMods.TryPrepare(candidate, out BattleStatusTimingMods timing, out diagnostics))
        {
            return ("Battle status timing", diagnostics);
        }
        if (!NativeGameplayRules.TryPrepare(candidate, out NativeGameplayRules gameplay, out diagnostics))
        {
            return ("Native gameplay rule", diagnostics);
        }
        if (!NativeMenuRuleMods.TryPrepare(candidate, out NativeMenuRuleMods menu, out diagnostics))
        {
            return ("Native menu rule", diagnostics);
        }
        if (!NativeTutorialUnavailabilityMods.TryPrepare(candidate, out NativeTutorialUnavailabilityMods tutorials, out diagnostics))
        {
            return ("Native tutorial", diagnostics);
        }
        candidate.PreparedNativeTutorialUnavailability = tutorials;
        if (!StartupArtworkSlides.TryPrepare(candidate, out _, out diagnostics))
        {
            return ("Startup slides", diagnostics);
        }
        candidate.PreparedBattleDrawMods = draw;
        candidate.PreparedBattleStatusTimingMods = timing;
        candidate.PreparedNativeGameplayRules = gameplay;
        candidate.PreparedNativeMenuRules = menu;
        return null;
    }

    private bool RetryWithoutRejectedPackages(ModCatalogSnapshot candidate, ModPreparationResult result, bool nextAutoEnable, CatalogIdentity identity)
    {
        if (result.RejectedPackageIds.Count == 0)
        {
            return false;
        }
        HashSet<string> rejected = new(result.RejectedPackageIds, StringComparer.OrdinalIgnoreCase);
        ModPackage[] packages = candidate.Packages.Where(package => rejected.Contains(package.Id)).ToArray();
        if (packages.Length != rejected.Count || packages.Any(package => package.Status != ModEffectiveStatus.Active || package.Format.IsCatalogPackage() || RequiredPackageReason(package.Id) is not null
            || catalog.Packages.Any(previous => previous.Status == ModEffectiveStatus.Active && previous.Id.Equals(package.Id, StringComparison.OrdinalIgnoreCase))))
        {
            return false;
        }
        ModCatalogSnapshot filtered = new(candidate.Generation,
            candidate.Packages.Select(package => rejected.Contains(package.Id) ? package with { Status = ModEffectiveStatus.ReloadFailure } : package),
            candidate.Files.Where(file => !rejected.Contains(file.PackageId)), candidate.Diagnostics.Concat(result.Diagnostics ?? []))
        {
            Hardcore = candidate.Hardcore,
            StatusPreferences = candidate.StatusPreferences
        };
        diagnostics = filtered.Diagnostics;
        deferredDiscovery = (filtered, nextAutoEnable, identity);
        reloadRequested = true;
        requestedAt = DateTime.MinValue;
        retryDue = DateTime.MinValue;
        updateOutcome = ModUpdateOutcome.Updating;
        return true;
    }

    /// <summary>Publishes only on the thread which constructed this runtime, after all preparation succeeded.</summary>
    public bool CommitPending()
    {
        return CommitPending(out _);
    }

    /// <summary>Reports when a new refresh superseded a prepared generation before publication.</summary>
    public bool CommitPending(out bool superseded)
    {
        if (Environment.CurrentManagedThreadId != ownerThread)
        {
            throw new InvalidOperationException("Mod generations must be committed on the runtime's owning thread.");
        }
        Action<ModCatalogSnapshot>[] listeners;
        Action? afterCommit;
        ModCatalogSnapshot committed;
        lock (gate)
        {
            ThrowIfDisposed();
            superseded = false;
            if (explicitTextureImport is not null || pending is null || reloadRequested)
            {
                superseded = explicitTextureImport is null && pending is not null && reloadRequested && updateOutcome == ModUpdateOutcome.Updating;
                return false;
            }
            try
            {
                pendingPreparation?.Commit?.Invoke();
            }
            catch (Exception exception) when (IsPreparationError(exception))
            {
                diagnostics = Array.AsReadOnly(new[] { exception is ResourceReloadRequiredException ? ModServiceView.ResourceRebindRequired : new ModDiagnostic("reload-failed", exception.Message) });
                pendingPreparation?.Discard?.Invoke();
                pending = null;
                pendingPreparation = null;
                updateOutcome = ModUpdateOutcome.Failed;
                ScheduleRetry();
                return false;
            }
            catalog = pending;
            textureContentCache.RetainRevisions(catalog.Files.Select(file => file.Revision));
            lighting = pendingLighting ?? FieldLightingMods.Empty;
            fieldScenes3D = pendingFieldScenes3D ?? FieldScene3DMods.Empty;
            pendingLighting = null;
            pendingFieldScenes3D = null;
            committedFileEntries = new(fileEntries);
            updateOutcome = ModUpdateOutcome.Idle;
            changedPackageIds.Clear();
            installedPackages = catalog.Packages;
            memoriaSettingsViews.Clear();
            committed = catalog;
            ReconcileCompatibilityReceipts(committed);
            afterCommit = pendingPreparation?.AfterCommit;
            pending = null;
            pendingPreparation = null;
            lastIdentity = pendingIdentity;
            retryAttempt = 0;
            retryDue = DateTime.MinValue;
            listeners = subscribers.ToArray();
        }
        try
        {
            afterCommit?.Invoke();
        }
        catch (Exception exception)
        {
            lock (gate)
            {
                diagnostics = Array.AsReadOnly(diagnostics.Append(new ModDiagnostic("subscriber-failed", exception.Message)).ToArray());
            }
        }
        foreach (Action<ModCatalogSnapshot> listener in listeners)
        {
            try
            {
                listener(committed);
            }
            catch (Exception exception)
            {
                lock (gate)
                {
                    diagnostics = Array.AsReadOnly(diagnostics.Append(new ModDiagnostic("subscriber-failed", exception.Message)).ToArray());
                }
            }
        }
        return true;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            textureContentCache.Dispose();
            deferredPreparation?.Discard?.Invoke();
            deferredPreparation = null;
            explicitTextureImport?.Preparation?.Discard?.Invoke();
            explicitTextureImport = null;
            foreach ((_, FileSystemWatcher watcher) in watchers)
            {
                watcher.Dispose();
            }
            subscribers.Clear();
            pendingPreparation?.Discard?.Invoke();
            pending = null;
            pendingPreparation = null;
            DisposeGenerationCapture();
        }
    }

    private bool PackageFileVersionsChanged(string packageId)
    {
        int previousCount = 0;
        foreach ((ModFileKey key, FileEntry before) in committedFileEntries)
        {
            if (!key.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            previousCount++;
            if (!fileEntries.TryGetValue(key, out FileEntry? after) || before.Stamp != after.Stamp || before.LocalizationEpoch != after.LocalizationEpoch || before.TextureLayoutIdentity != after.TextureLayoutIdentity)
            {
                return true;
            }
        }
        return fileEntries.Keys.Count(key => key.PackageId.Equals(packageId, StringComparison.OrdinalIgnoreCase)) != previousCount;
    }

    private ModCatalogSnapshot Discover(out bool nextAutoEnable, out CatalogIdentity identity)
    {
        ReadLocalizationPreferences();
        memoriaSettingsViews.Clear();
        nextAutoEnable = ModConfiguration.ReadBoolean(Path.Combine(preferenceRoot, "mods.ini"), "auto_enable_new_mods") ?? true;
        MemoriaSettings memoriaSettings = ImportStatusPreferences();
        List<ModPackage> packages = [];
        List<ModFile> files = [];
        List<ModDiagnostic> notices = [];
        Dictionary<string, ModPackage> describedPackages = catalog.Packages.Where(package => package.Descriptor is not null).ToDictionary(package => package.RootDirectory, StringComparer.Ordinal);
        StringComparison pathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        while (watcherErrors.TryDequeue(out string? error))
        {
            notices.Add(new("watcher-error", error));
        }
        CatalogIdentity identities = new([nextAutoEnable.ToString(), hardcore.ToString(), forceFf7EnemyIntegration.ToString(), string.Join(";", LocalizationOrder ?? []), LocalizationPrimaryTarget ?? ""]);
        foreach (var setting in memoriaSettings.StatusSettings.OrderBy(setting => setting.Key, StringComparer.Ordinal))
        {
            identities.Add($"status-setting\0{setting.Key}\0{setting.Value}");
        }
        HashSet<ModFileKey> visitedFiles = [];
        CompatibilityCatalogSnapshot compatibilityIndex = OfficialModCatalog.ReadCachedCompatibility(compatibilityCatalogDirectory);
        Dictionary<string, InstalledCompatibility[]> profileAdmissions = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, IReadOnlyDictionary<string, ModPackageInstallResult>> managed = new(ApplicationInstallation.ModPathComparer);
        foreach (ModFormat format in Enum.GetValues<ModFormat>())
        {
            if ((format == ModFormat.MemoriaIX) != (edition == ModLibraryProfile.Ff9Edition))
            {
                continue;
            }
            if (format.IsCatalogPackage())
            {
                DiscoverCatalogPackages(format, nextAutoEnable, packages, files, notices, identities, visitedFiles, compatibilityIndex, profileAdmissions);
                continue;
            }
            Dictionary<string, string> packageRootsById = new(StringComparer.OrdinalIgnoreCase);
            string[] roots = ModsDirectories.SelectMany(directory => format == ModFormat.Demaster
                ? new[] { Path.Combine(directory, "Demaster"), Path.Combine(directory, "Demastered") }
                : new[] { Path.Combine(directory, format.ToString()) }).Where(Directory.Exists).SelectMany(directory => Directory.GetDirectories(directory).OrderBy(path => Path.GetFileName(path), PathOrder)).OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase).ToArray();
            Dictionary<string, string> bundledPackages = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> bundledDescriptors = new(StringComparer.Ordinal);
            HashSet<string> requiredLanguageDependencies = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> unavailableLanguageRoots = new(ApplicationInstallation.ModPathComparer);
            if (format == ModFormat.Memoria)
            {
                // Live installs publish the receipt before the package directory becomes visible.
                foreach (string modRoot in ModsDirectories.Where(directory => Path.GetDirectoryName(directory) is not null && directory != bundledModsRoot))
                {
                    try
                    {
                        managed.Add(modRoot, ModPackageInstaller.ReadOfficialInventory(modRoot));
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
                    {
                        notices.Add(new("native-receipt", exception.Message));
                    }
                }
                foreach (string root in roots)
                {
                    if (obsoleteBundledPackage?.Invoke(root) == true || !string.Equals(Path.GetDirectoryName(root), Path.Combine(bundledModsRoot, format.ToString()), StringComparison.OrdinalIgnoreCase) || (File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }
                    if (Directory.EnumerateFileSystemEntries(root).Any(path => Path.GetFileName(path).Equals(NativeModDescriptor.FileName, StringComparison.OrdinalIgnoreCase)))
                    {
                        bundledDescriptors.Add(root);
                    }
                    else
                    {
                        bundledPackages.TryAdd(Path.GetFileName(root), root);
                    }
                }
                // Installed descriptors own their stable IDs before the bundled fallback is considered.
                roots = roots.OrderBy(bundledDescriptors.Contains).ToArray();
                (requiredLanguageDependencies, unavailableLanguageRoots) = InspectLanguageDependencies(roots, managed, memoriaSettings);
            }
            if (format == ModFormat.Demaster && installedDemasterRoot is not null && Directory.Exists(installedDemasterRoot) && !roots.Contains(installedDemasterRoot, ApplicationInstallation.ModPathComparer))
            {
                roots = [.. roots, installedDemasterRoot];
            }
            foreach (string root in roots)
            {
                bool installedDemaster = format == ModFormat.Demaster && ApplicationInstallation.ModPathComparer.Equals(root, installedDemasterRoot);
                string name = installedDemaster ? "Installed Demaster (DEMASTER_EXP)" : Path.GetFileName(root);
                string id = installedDemaster ? InstalledDemasterPackageId : $"{format}/{name}";
                string? modRoot = Path.GetDirectoryName(Path.GetDirectoryName(root));
                if (format == ModFormat.Memoria && (modRoot == bundledModsRoot && obsoleteBundledPackage?.Invoke(root) == true || IsLegacyStatusPreferenceDirectory(root)))
                {
                    continue;
                }
                ModPackageInstallResult? native = format == ModFormat.Memoria
                    ? managed.GetValueOrDefault(modRoot!)?.Values.FirstOrDefault(entry => string.Equals(entry.NativeDestinationName, name, pathComparison))
                    : null;
                if (native is not null && nativeRootUnavailable?.Invoke(modRoot!) is { } leaseError)
                {
                    notices.Add(new("native-resource-lease", leaseError, native.PackageId));
                    continue;
                }
                bundledPackages.TryGetValue(name, out string? bundledRoot);
                if (native?.Official is { } installedOfficial && OfficialModCatalog.HasDescriptorIdentity(installedOfficial))
                {
                    id = installedOfficial.RuntimePackageId;
                    bundledRoot = null;
                }
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                {
                    notices.Add(new("package-link-rejected", "Package roots must be unpacked directories, not links.", id));
                    continue;
                }
                string resourceRoot = ResolveResourceRoot(modRoot!, root, id, notices);
                NativeModDescriptor? descriptor = null;
                string? descriptorFailure = null;
                ModPackage? describedPackage = describedPackages.GetValueOrDefault(root);
                NativeModDescriptor? committedDescriptor = describedPackage?.Descriptor;
                if (native is { Installed: true, Official: { } restored } && describedPackage?.Official is { } replaced
                    && OfficialModCatalog.HasLegacyGirlNextDoorIdentity(restored) && OfficialModCatalog.CanUpgradeIdentity(restored, replaced))
                {
                    // Startup rollback restored the verified legacy payload at this receipt-owned path.
                    committedDescriptor = null;
                }
                if (format == ModFormat.Memoria)
                {
                    if (TextureModInstaller.ActiveTransactions.ContainsKey(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root))))
                    {
                        throw new IOException("A texture installation is preparing this package; discovery will retry after publication.");
                    }
                    try
                    {
                        TextureModInstaller.Recover(Path.GetDirectoryName(root)!, root);
                    }
                    catch (Exception exception) when (IsPreparationError(exception))
                    {
                        throw new PackageDescriptorException(id, "Texture installation recovery failed: " + exception.Message);
                    }
                    try
                    {
                        descriptor = ReadPackageDescriptor(resourceRoot, native?.Official, committedDescriptor is not null);
                    }
                    catch (Exception exception) when (IsFileError(exception))
                    {
                        descriptor = committedDescriptor;
                        descriptorFailure = exception.Message;
                    }
                }
                if (descriptor is not null)
                {
                    if (descriptor.IsCompatibility)
                    {
                        notices.Add(new("native-compatibility-role", "Compatibility adapters are managed under their imported parent.", id));
                        continue;
                    }
                    id = descriptor.RuntimePackageId;
                    bundledRoot = null;
                }
                if (!packageRootsById.TryAdd(id, root))
                {
                    if (string.Equals(root, bundledRoot, StringComparison.OrdinalIgnoreCase)
                        || bundledDescriptors.Contains(root) && packages.Any(package => package.Id == id && package.Descriptor is not null && !package.IsBundled))
                    {
                        continue;
                    }
                    identities.Add($"duplicate\0{root}");
                    notices.Add(new("duplicate-package", $"{packageRootsById[id]} owns {id}; ignoring duplicate at {root}.", id));
                    continue;
                }
                if (descriptor is not null)
                {
                    identities.Add($"descriptor\0{id}\0{descriptor.Name}\0{descriptor.Group}\0{System.Text.Json.JsonSerializer.Serialize(descriptor.Descriptions.OrderBy(entry => entry.Key, StringComparer.Ordinal))}\0{System.Text.Json.JsonSerializer.Serialize(descriptor.LanguageOffers)}\0{System.Text.Json.JsonSerializer.Serialize(descriptor.Dependencies)}");
                }
                bool? explicitEnabled = null;
                bool rejected = false;
                try
                {
                    explicitEnabled = ModConfiguration.ReadBoolean(installedDemaster ? InstalledDemasterPreferencePath : Path.Combine(root, "mod.ini"), "enabled");
                    if (explicitEnabled is null && bundledRoot is not null && !root.Equals(bundledRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        explicitEnabled = ModConfiguration.ReadBoolean(Path.Combine(bundledRoot, "mod.ini"), "enabled");
                    }
                }
                catch (Exception exception) when (IsFileError(exception))
                {
                    notices.Add(new("invalid-package-configuration", exception.Message, id, installedDemaster ? InstalledDemasterPreferenceFile : "mod.ini"));
                    rejected = true;
                }
                int priority = 0;
                if (!installedDemaster && (format is ModFormat.Tonberry or ModFormat.Demaster || descriptor is not null))
                {
                    try
                    {
                        priority = ModConfiguration.ReadPriority(Path.Combine(root, "mod.ini"));
                    }
                    catch (Exception exception) when (IsFileError(exception))
                    {
                        notices.Add(new("invalid-package-priority", exception.Message, id, "mod.ini"));
                        rejected = true;
                    }
                }
                if (bundledRoot is not null || native?.Official is not null || descriptor is not null)
                {
                    explicitEnabled = MemoriaComponentPreference(memoriaSettings, id, native?.Official, descriptor) ?? explicitEnabled;
                }
                if (native?.Official is { } official && ModPackageInstaller.HasPendingEnable(modRoot!, official, preferenceRoot))
                {
                    explicitEnabled = true;
                }
                bool hasLocalization = format == ModFormat.Memoria && File.Exists(Path.Combine(resourceRoot, "Localization", "localization.manifest.json"));
                bool hasFf7Localization = format == ModFormat.Memoria && File.Exists(Path.Combine(resourceRoot, Localization.Ff7Localization.ManifestPath));
                bool optInLanguage = hasFf7Localization || descriptor?.LanguageOffers.Count > 0 || descriptor?.Group == "Localization" && hasLocalization || native?.Official?.LanguageOffers is { Count: > 0 };
                bool requested = RequiredPackageReason(id) is not null || (explicitEnabled ?? (!optInLanguage && descriptor?.RequiresExplicitEnable != true && nextAutoEnable));
                if (descriptor?.IsLanguageDependency == true || native?.Official?.IsLanguageDependency == true)
                {
                    requested = requiredLanguageDependencies.Contains(id);
                }
                bool hasLighting = format == ModFormat.Memoria && (File.Exists(Path.Combine(resourceRoot, FieldLightingSceneIO.ComponentPath)) || bundledRoot is not null && File.Exists(Path.Combine(bundledRoot, FieldLightingSceneIO.ComponentPath)));
                bool hasFieldScene3D = format == ModFormat.Memoria && (File.Exists(Path.Combine(resourceRoot, FieldSceneDocuments.ComponentPath)) || bundledRoot is not null && File.Exists(Path.Combine(bundledRoot, FieldSceneDocuments.ComponentPath)));
                bool localizationOnly = hasLocalization && Directory.EnumerateFileSystemEntries(resourceRoot).All(path => Path.GetFileName(path).Equals("mod.ini", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Equals("Localization", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Equals(NativeModDescriptor.FileName, StringComparison.OrdinalIgnoreCase));
                string? nativeError = native?.Error;
                if (unavailableLanguageRoots.TryGetValue(root, out string? dependencyError))
                {
                    nativeError ??= dependencyError;
                }
                GameLanguageProfile activeProfile = LanguageBase(descriptor);
                if (descriptor?.LanguageOffers is { Count: > 0 } offers && !offers.Any(offer => offer.NativeVariants.Any(variant => variant.Matches(activeProfile)))
                    || descriptor?.IsLanguageDependency == true && !descriptor.NativeVariants.Any(variant => variant.Matches(activeProfile)))
                {
                    nativeError ??= "This language package is unavailable for the selected game-data base.";
                }
                if (native?.Official is { } nativeComponent)
                {
                    if (OfficialModCatalog.HasLegacyGirlNextDoorIdentity(nativeComponent))
                    {
                        nativeError ??= "Update this component to use it with the current engine.";
                    }
                    if (!OfficialModCatalog.TargetMatches(nativeComponent, activeProfile.Edition, activeProfile.ResourceLanguage))
                    {
                        nativeError ??= "This component is unavailable for the selected game edition or language.";
                    }
                    if (native.EngineVersionRange is { } range)
                    {
                        nativeError ??= OfficialModCatalog.EngineError(range, EngineBuildMetadata.CompatibilityVersion);
                    }
                }
                if (nativeError is not null)
                {
                    notices.Add(new("native-availability", nativeError, id));
                }
                if (descriptorFailure is not null)
                {
                    if (requested && committedDescriptor is not null)
                    {
                        throw new PackageDescriptorException(id, descriptorFailure);
                    }
                    notices.Add(new("native-descriptor", descriptorFailure, id, NativeModDescriptor.FileName));
                }
                string[] packageRoots = bundledRoot is not null && !string.Equals(root, bundledRoot, StringComparison.OrdinalIgnoreCase) ? [resourceRoot, bundledRoot] : [resourceRoot];
                List<(string Root, string Physical, string Relative)> packageFiles = [];
                try
                {
                    foreach (string packageRoot in packageRoots)
                    {
                        List<(string Physical, string Relative)> sourceFiles = [];
                        EnumerateFiles(packageRoot, packageRoot, string.Empty, id, new HashSet<string>(StringComparer.OrdinalIgnoreCase), sourceFiles, notices, hasLocalization);
                        packageFiles.AddRange(sourceFiles.OrderBy(item => item.Relative, PathOrder).Select(file => (packageRoot, file.Physical, file.Relative)));
                    }
                    if (installedDemaster && !packageFiles.Any(file => file.Relative.Equals("demaster.conf", StringComparison.OrdinalIgnoreCase)))
                    {
                        string gameRoot = Path.GetDirectoryName(root)!;
                        string config = Path.Combine(gameRoot, "demaster.conf");
                        if (File.Exists(config))
                        {
                            ValidateContentPath(gameRoot, config);
                            packageFiles.Add((gameRoot, config, "demaster.conf"));
                        }
                    }
                }
                catch (Exception exception) when (IsFileError(exception))
                {
                    notices.Add(new("package-read-failed", exception.Message, id));
                    rejected = true;
                }
                PresentationPackageKind presentation = format == ModFormat.Memoria ? TexturePackageCompatibility.Classify(packageFiles.Select(file => file.Relative), hasLocalization) : PresentationPackageKind.None;
                bool guardianFormContentOnly = format == ModFormat.Memoria && GuardianFormMods.IsGuardianFormContentOnly(packageFiles.Select(file => file.Relative));
                bool fieldScenePresentationOnly = hasFieldScene3D && packageFiles.All(file => file.Relative.StartsWith("scene3d/", StringComparison.OrdinalIgnoreCase) ||
                    hasLighting && file.Relative.StartsWith("lighting/", StringComparison.OrdinalIgnoreCase) || file.Relative.Equals("mod.ini", StringComparison.OrdinalIgnoreCase) || file.Relative.Equals(NativeModDescriptor.FileName, StringComparison.OrdinalIgnoreCase));
                bool modelPresentationOnly = format == ModFormat.Memoria && ModelMods.IsModelPresentationOnly(packageFiles.Select(file => file.Relative));
                bool fieldSpringPresentationOnly = format == ModFormat.Memoria && packageFiles.Any(file => FieldSpringBoneMods.IsSpringDocumentPath(file.Relative)) &&
                    packageFiles.All(file => FieldSpringBoneMods.IsSpringDocumentPath(file.Relative) || FieldSpringBoneMods.IsObsoleteSpringDocumentPath(file.Relative) || file.Relative.Equals("mod.ini", StringComparison.OrdinalIgnoreCase) || file.Relative.Equals(NativeModDescriptor.FileName, StringComparison.OrdinalIgnoreCase) || file.Relative.Equals("README.md", StringComparison.OrdinalIgnoreCase));
                bool nativeGameplayContentOnly = format == ModFormat.Memoria && descriptor is not null && packageFiles.Any(file => IsPortableNativeGameplayPath(file.Relative))
                    && packageFiles.All(file => IsPortableNativeGameplayPath(file.Relative) || file.Relative.Equals("mod.ini", StringComparison.OrdinalIgnoreCase)
                        || file.Relative.Equals(NativeModDescriptor.FileName, StringComparison.OrdinalIgnoreCase) || file.Relative.Equals("README.md", StringComparison.OrdinalIgnoreCase) || hasFf7Localization && file.Relative.Equals("NOTICE.md", StringComparison.OrdinalIgnoreCase));
                bool hasFf7Gameplay = format == ModFormat.Memoria && packageFiles.Any(file => IsFf7Gameplay(file.Relative));
                bool compatible = ((native?.Official is not null && nativeError is null) || isCompatible(format) || localizationOnly || presentation != PresentationPackageKind.None || fieldScenePresentationOnly || fieldSpringPresentationOnly || modelPresentationOnly || guardianFormContentOnly || nativeGameplayContentOnly) && nativeError is null && descriptorFailure is null;
                if (edition == ModLibraryProfile.Ff7Edition && format == ModFormat.Memoria && native?.Official is null)
                {
                    compatible &= ModCatalogScope.HasFf7Content(id, hasFf7Gameplay, hasFf7Localization);
                }
                ModEffectiveStatus status = !compatible ? ModEffectiveStatus.IncompatibleEdition : !requested ? ModEffectiveStatus.Disabled : ModEffectiveStatus.Active;
                var directBacking = DirectPackageBacking(modRoot, root);
                identities.Add($"{id}\0{resourceRoot}\0{directBacking?.Revision}\0{explicitEnabled}\0{requested}\0{compatible}\0{priority}");
                Dictionary<string, string> normalizedPaths = new(StringComparer.OrdinalIgnoreCase);
                List<(string Root, string Physical, string Relative)> selectedFiles = [];
                foreach ((string packageRoot, string physical, string relative) in packageFiles)
                {
                    if (relative.Equals("mod.ini", StringComparison.OrdinalIgnoreCase) || format == ModFormat.Memoria && relative.Equals(NativeModDescriptor.FileName, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(relative).StartsWith("~$", StringComparison.Ordinal) || relative.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || relative.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (!normalizedPaths.TryAdd(relative, packageRoot))
                    {
                        if (string.Equals(normalizedPaths[relative], packageRoot, StringComparison.OrdinalIgnoreCase))
                        {
                            notices.Add(new("normalized-path-conflict", "A preceding path with equivalent casing owns this package address.", id, relative));
                        }
                        continue;
                    }
                    selectedFiles.Add((packageRoot, physical, relative));
                }
                int packageFileStart = files.Count;
                try
                {
                    if (!rejected)
                    {
                        TrackPackageFiles(ReadTextureLayouts(id, format, selectedFiles));
                    }
                }
                catch (PackageTextureLayoutException exception)
                {
                    notices.Add(new("invalid-texture-layouts", exception.Message, id, exception.RelativePath));
                    rejected = true;
                }
                catch (Exception exception) when (IsFileError(exception))
                {
                    notices.Add(new("package-read-failed", exception.Message, id));
                    rejected = true;
                }
                if (rejected)
                {
                    files.RemoveRange(packageFileStart, files.Count - packageFileStart);
                    if (status == ModEffectiveStatus.Active)
                    {
                        status = ModEffectiveStatus.ReloadFailure;
                    }
                }
                identities.Add($"package-status\0{id}\0{status}");
                if (status == ModEffectiveStatus.Active && !files.Any(file => file.PackageId == id))
                {
                    status = ModEffectiveStatus.NoUsableEntries;
                }
                ModPackage discovered = new(id, descriptor?.Name ?? native?.Official?.Name ?? name, format, explicitEnabled, requested, status, root) { BackingPath = resourceRoot == root ? null : resourceRoot, DirectBacking = directBacking, IsBundled = format == ModFormat.Memoria && (bundledRoot is not null || modRoot == bundledModsRoot), Official = native?.Official, OfficialAvailable = native?.Installed == true, Descriptor = descriptor, Priority = priority, HasLocalization = hasLocalization, HasFf7Localization = hasFf7Localization, HasLighting = hasLighting, HasFieldScene3D = hasFieldScene3D, FieldScenePresentationOnly = fieldScenePresentationOnly, FieldSpringPresentationOnly = fieldSpringPresentationOnly, ModelPresentationOnly = modelPresentationOnly, LocalizationOnly = localizationOnly, TextureContentOnly = presentation == PresentationPackageKind.Texture, MoviePresentationOnly = presentation == PresentationPackageKind.Movie, UiAppearanceOnly = presentation == PresentationPackageKind.UiAppearance, GuardianFormContentOnly = guardianFormContentOnly, NativeGameplayContentOnly = nativeGameplayContentOnly };
                if (hasFf7Localization)
                {
                    discovered = Localization.Ff7Localization.Describe(discovered, notices);
                }
                if (hasFf7Gameplay || hasFf7Localization)
                {
                    discovered = discovered with
                    {
                        HasFf7Gameplay = hasFf7Gameplay,
                        HasAdditionalFf8Content = selectedFiles.Any(file => !IsFf7Gameplay(file.Relative) && !file.Relative.StartsWith("ff7/", StringComparison.OrdinalIgnoreCase)
                            && !file.Relative.Equals("README.md", StringComparison.OrdinalIgnoreCase) && !file.Relative.Equals("NOTICE.md", StringComparison.OrdinalIgnoreCase))
                    };
                }
                if (directBacking is not null && hasLocalization)
                {
                    discovered = discovered with { DiscoveredLanguageOffers = LanguagePackages.NativeOffers(discovered) };
                }
                packages.Add(discovered);

                static bool IsFf7Gameplay(string path) => path.Equals(Ff7EnemyExtensionMods.GuestBalancePath, StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith(Ff7EnemyExtensionMods.PayloadDirectory, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);

                void TrackPackageFiles(PackageTextureLayouts textureLayouts)
                {
                    if (textureLayouts.Identity is not null)
                    {
                        identities.Add($"texture-layouts\0{id}\0{textureLayouts.Identity}");
                    }
                    foreach ((string packageRoot, string physical, string relative) in selectedFiles.OrderBy(item => item.Relative, PathOrder))
                    {
                        if (format == ModFormat.Demaster && relative.Equals(TextureLayoutManifest.FileName, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }
                        FileInfo info = new(physical);
                        ModFileKey key = new(id, relative, physical);
                        visitedFiles.Add(key);
                        FileStamp stamp = new(info.Length, info.LastWriteTimeUtc.Ticks);
                        bool localizationManifest = hasLocalization && relative.Equals("Localization/localization.manifest.json", StringComparison.OrdinalIgnoreCase);
                        long localizationEpoch = localizationManifest ? localizationChangeEpoch : 0;
                        textureLayouts.Entries.TryGetValue(relative, out TextureLayoutMetadata? textureLayout);
                        if (!fileEntries.TryGetValue(key, out FileEntry? previous) || previous.Stamp != stamp || previous.LocalizationEpoch != localizationEpoch || previous.TextureLayoutIdentity != textureLayouts.Identity || forceRevalidate)
                        {
                            long revision = ++fileRevision;
                            ModFileReadOptions readOptions = ModFileReadOptions.None;
                            if (format == ModFormat.Memoria && MoviePackagePaths.IsNativeMovieVideo(relative))
                            {
                                readOptions |= ModFileReadOptions.StreamCopy;
                            }
                            if (format == ModFormat.Demaster && relative.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
                            {
                                readOptions |= ModFileReadOptions.OpenPhysicalVersion;
                            }
                            if (format == ModFormat.Demaster && (DemasterTextureResolver.IsGfAtlasImageFile(relative) || DemasterTextureResolver.IsContentUploadImageFile(relative)))
                            {
                                readOptions |= ModFileReadOptions.OpenTextureVersion;
                            }
                            previous = new(stamp, new ModFile(id, format, relative, revision, packageRoot, physical, stamp, readOptions, textureContentCache)
                            {
                                ContentStamp = localizationManifest ? (localizationEpoch, 0) : (stamp.Length, stamp.LastWriteTicks),
                                TextureLayout = textureLayout
                            }, localizationEpoch, textureLayouts.Identity);
                            fileEntries[key] = previous;
                        }
                        identities.AddFile(previous.File.Revision);
                        if (requested && compatible)
                        {
                            files.Add(previous.File);
                        }
                    }
                }
            }
        }
        foreach (ModFileKey key in fileEntries.Keys.Where(key => !visitedFiles.Contains(key)).ToArray())
        {
            fileEntries.Remove(key);
        }
        ApplyCompatibility(packages, files, notices, identities, compatibilityIndex, profileAdmissions);
        identity = identities;
        forceRevalidate = false;
        return new(catalog.Generation + 1, packages, OrderFiles(files, packages), notices) { Hardcore = hardcore, StatusPreferences = memoriaSettings.StatusSettings.ToImmutableDictionary(StringComparer.Ordinal) };
    }

    private static IEnumerable<ModFile> OrderFiles(IEnumerable<ModFile> files, IEnumerable<ModPackage> packages)
    {
        Dictionary<string, ModPackage> packagesById = packages.ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        return files.OrderBy(file => file.CompatibilityContract is null ? file.Format : packagesById[file.PackageId].Format)
            .ThenBy(file => file.PackageId == InstalledDemasterPackageId)
            .ThenByDescending(file => packagesById[file.PackageId].Priority)
            .ThenBy(file => packagesById[file.PackageId].Descriptor?.Id ?? string.Empty, StringComparer.Ordinal);
    }

    private sealed class PackageDescriptorException(string packageId, string message) : IOException(message)
    {
        public string PackageId { get; } = packageId;
        public string RelativePath => NativeModDescriptor.FileName;
    }

    internal static void EnumerateFiles(string packageRoot, string directory, string prefix, string id, HashSet<string> ancestors, List<(string Physical, string Relative)> files, List<ModDiagnostic> diagnostics, bool localizationPayload = false, CancellationToken cancellationToken = default)
    {
        string actualDirectory = Path.GetFullPath(directory);
        if (!ancestors.Add(actualDirectory))
        {
            diagnostics.Add(new("link-cycle", "A package directory link forms a cycle.", id, prefix));
            return;
        }
        foreach (FileSystemInfo entry in new DirectoryInfo(directory).EnumerateFileSystemInfos().OrderBy(item => item.Name, PathOrder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            string relative = ModCatalogSnapshot.NormalizePath(prefix + entry.Name);
            if (id == InstalledDemasterPackageId && !IsInstalledDemasterEntry(relative, (entry.Attributes & FileAttributes.Directory) != 0))
            {
                continue;
            }
            string physical = entry.FullName;
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                FileSystemInfo? target = entry.ResolveLinkTarget(true);
                if (target is null || !IsWithin(packageRoot, target.FullName))
                {
                    diagnostics.Add(new("escaping-link-rejected", "A package link resolves outside its package.", id, relative));
                    continue;
                }
                physical = target.FullName;
            }
            if ((entry.Attributes & FileAttributes.Directory) != 0)
            {
                if (localizationPayload && relative.Equals("Localization", StringComparison.OrdinalIgnoreCase))
                {
                    // Payload inventory and snapshots belong to the background localization reader.
                    string manifest = Path.Combine(physical, "localization.manifest.json");
                    if (File.Exists(manifest))
                    {
                        files.Add((manifest, relative + "/localization.manifest.json"));
                    }
                }
                else
                {
                    EnumerateFiles(packageRoot, physical, relative + "/", id, ancestors, files, diagnostics, localizationPayload, cancellationToken);
                }
            }
            else
            {
                files.Add((physical, relative));
            }
        }
        ancestors.Remove(actualDirectory);
    }

    private static bool IsInstalledDemasterEntry(string path, bool directory)
    {
        string family = path.Split('/', 2)[0];
        if (family.Equals("textures", StringComparison.OrdinalIgnoreCase) || family.Equals("hashOutput", StringComparison.OrdinalIgnoreCase))
        {
            return directory || Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) || Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase) || DemasterSceneLighting.IsInput(path);
        }
        if (family.Equals("layout_pc", StringComparison.OrdinalIgnoreCase))
        {
            return directory
                ? path.Equals("layout_pc", StringComparison.OrdinalIgnoreCase) || path.Equals("layout_pc/logo", StringComparison.OrdinalIgnoreCase)
                : ShellArtworkMods.IsInput(ModFormat.Demaster, path) || DemasterTextureResolver.IsUnboundShellPath(path);
        }
        return family.Equals("data", StringComparison.OrdinalIgnoreCase) ||
            family.Equals("lut", StringComparison.OrdinalIgnoreCase) ||
            family.Equals("shaders", StringComparison.OrdinalIgnoreCase) ||
            !directory && (path.Equals(TextureLayoutManifest.FileName, StringComparison.OrdinalIgnoreCase) ||
                path.Equals("demaster.conf", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("field_time.txt", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("scene_light.txt", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("ffviii_en.exe.dat", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("ff8_en.exe.dat", StringComparison.OrdinalIgnoreCase) ||
                DemasterTextureResolver.IsUnboundShellPath(path));
    }

    private static bool IsWithin(string root, string path)
    {
        string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase);
    }

    internal static byte[] ReadVersion(string packageRoot, string path, FileStamp expected)
    {
        ValidateContentPath(packageRoot, path);
        ValidateFileVersion(path, expected);
        byte[] bytes = File.ReadAllBytes(path);
        ValidateFileVersion(path, expected);
        return bytes;
    }

    internal static FileStream OpenFileVersion(string packageRoot, string path, FileStamp expected)
    {
        ValidateContentPath(packageRoot, path);
        FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            ValidateFileVersion(path, expected);
            if (stream.Length != expected.Length)
            {
                throw new IOException($"Mod content changed during preparation: {path}.");
            }
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal static void CopyFileVersion(string packageRoot, string path, FileStamp expected, Stream destination)
    {
        ValidateContentPath(packageRoot, path);
        ValidateFileVersion(path, expected);
        using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        input.CopyTo(destination);
        ValidateFileVersion(path, expected);
    }

    private static void ValidateFileVersion(string path, FileStamp expected)
    {
        FileInfo file = new(path);
        if (!file.Exists || new FileStamp(file.Length, file.LastWriteTimeUtc.Ticks) != expected)
        {
            throw new IOException($"Mod content changed during preparation: {path}.");
        }
    }

    internal static void ValidateContentPath(string packageRoot, string path)
    {
        string current = packageRoot;
        foreach (string segment in new[] { string.Empty }.Concat(Path.GetRelativePath(packageRoot, path).Split(Path.DirectorySeparatorChar)))
        {
            current = Path.Combine(current, segment);
            FileAttributes attributes = File.GetAttributes(current);
            if ((attributes & FileAttributes.ReparsePoint) == 0)
            {
                continue;
            }
            FileSystemInfo entry = (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(current) : new FileInfo(current);
            FileSystemInfo? target = entry.ResolveLinkTarget(true);
            if (target is null || !IsWithin(packageRoot, target.FullName))
            {
                throw new IOException($"A mod content link now escapes its package: {current}.");
            }
        }
    }

    private void RequestRefreshCore(DateTime time)
    {
        deferredPreparation?.Discard?.Invoke();
        deferredPreparation = null;
        memoriaSettingsViews.Clear();
        deferredDiscovery = null;
        localizationChangeEpoch++;
        if (!reloadRequested)
        {
            firstRequestedAt = time;
        }
        reloadRequested = true;
        updateOutcome = ModUpdateOutcome.Updating;
        diagnostics = Array.AsReadOnly(diagnostics.Where(diagnostic => diagnostic.Code is not ("reload-failed" or "configuration-write-failed" or "configuration-rollback-failed" or "Memoria.GuardianForceReview" or "Memoria.GuardianForceBoundary")).ToArray());
        requestedAt = time;
        retryAttempt = 0;
        retryDue = DateTime.MinValue;
    }

    private void ScheduleRetry()
    {
        deferredPreparation?.Discard?.Invoke();
        deferredPreparation = null;
        deferredDiscovery = null;
        int[] delays = [100, 250, 500, 1000];
        if (retryAttempt >= delays.Length)
        {
            return;
        }
        retryDue = DateTime.UtcNow.AddMilliseconds(delays[retryAttempt++]);
        forceRevalidate = true;
        requestedAt = DateTime.MinValue;
        firstRequestedAt = DateTime.MinValue;
        reloadRequested = true;
    }

    private void ConfigureWatcher()
    {
        foreach ((string root, FileSystemWatcher watcher) in watchers)
        {
            bool exists = Directory.Exists(root);
            string path = ExistingWatchDirectory(root);
            bool recursive = exists || !string.Equals(Path.GetDirectoryName(root), path, StringComparison.OrdinalIgnoreCase);
            string filter = recursive ? "*" : Path.GetFileName(root);
            if (!watcher.EnableRaisingEvents || !watcher.Path.Equals(path, StringComparison.OrdinalIgnoreCase) || watcher.IncludeSubdirectories != recursive || watcher.Filter != filter)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Path = path;
                watcher.IncludeSubdirectories = recursive;
                watcher.Filter = filter;
                watcher.EnableRaisingEvents = true;
            }
        }
    }

    private static string ExistingWatchDirectory(string directory)
    {
        while (!Directory.Exists(directory))
        {
            directory = Path.GetDirectoryName(directory) ?? throw new DirectoryNotFoundException($"No existing parent directory for mod path: {directory}");
        }
        return directory;
    }

    private void OnFileChanged(object sender, FileSystemEventArgs args)
    {
        if (args.FullPath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment.StartsWith(".texture-stage-", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }
        lock (gate)
        {
            if (!disposed)
            {
                RequestRefreshCore(DateTime.UtcNow);
            }
        }
    }

    private void OnWatcherError(object sender, ErrorEventArgs args)
    {
        lock (gate)
        {
            if (!disposed)
            {
                watcherErrors.Enqueue(args.GetException().Message);
                backingValidationRevision++;
                forceRevalidate = true;
                RequestRefreshCore(DateTime.UtcNow);
            }
        }
    }

    private void ReconcilePreferences(List<ModDiagnostic>? errors = null)
    {
        try
        {
            autoEnable = ModConfiguration.ReadBoolean(Path.Combine(preferenceRoot, "mods.ini"), "auto_enable_new_mods") ?? true;
            MemoriaSettings memoriaSettings = ReadMemoriaSettings();
            installedPackages = Array.AsReadOnly(installedPackages.Select(package =>
            {
                bool? enabled = ReadPackageEnabled(package);
                if (IsMemoriaComponent(package))
                {
                    enabled = MemoriaComponentPreference(memoriaSettings, package.Id, package.Official, package.Descriptor) ?? enabled;
                }
                return package with
                {
                    ExplicitEnabled = enabled,
                    RequestedEnabled = LanguagePackages.IsDependency(package) ? package.RequestedEnabled : RequiredPackageReason(package.Id) is not null || (enabled ?? (!IsOptInLanguage(package) && autoEnable))
                };
            }).ToArray());
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            errors?.Add(new("configuration-read-failed", exception.Message));
        }
    }

    private string InstalledDemasterPreferencePath => Path.Combine(preferenceRoot, InstalledDemasterPreferenceFile);

    private string PreferencePath(ModPackage package)
    {
        if (package.Id == InstalledDemasterPackageId)
        {
            return InstalledDemasterPreferencePath;
        }
        string root = package.Format == ModFormat.Memoria && IsWithin(bundledModsRoot, package.RootDirectory) ? Path.Combine(preferenceRoot, nameof(ModFormat.Memoria), Path.GetFileName(package.RootDirectory)) : package.RootDirectory;
        return ConfigurationPath(root, package.Format);
    }

    private bool? ReadPackageEnabled(ModPackage package)
    {
        if (package.Descriptor is not null)
        {
            return ModConfiguration.ReadBoolean(Path.Combine(package.RootDirectory, "mod.ini"), "enabled");
        }
        bool? enabled = ModConfiguration.ReadBoolean(PreferencePath(package), "enabled");
        if (enabled is null && package.Format == ModFormat.Memoria)
        {
            string bundled = Path.Combine(bundledModsRoot, nameof(ModFormat.Memoria), Path.GetFileName(package.RootDirectory), "mod.ini");
            enabled = ModConfiguration.ReadBoolean(bundled, "enabled");
        }
        return enabled;
    }

    private void ValidatePreferencePath(string path)
    {
        string? root = IsWithin(preferenceRoot, path) ? preferenceRoot : ModsDirectories.FirstOrDefault(directory => IsWithin(directory, path));
        if (root is null)
        {
            return;
        }
        if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Mod preference files must not be symbolic links.");
        }
        DirectoryInfo? directory = Directory.GetParent(path);
        while (directory is not null && (IsWithin(root, directory.FullName) || ApplicationInstallation.ModPathComparer.Equals(directory.FullName, root)))
        {
            if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Mod preference directories must not be symbolic links.");
            }
            directory = directory.Parent;
        }
    }

    private void ValidatePreferenceTarget(ModPackage package)
    {
        if ((!Directory.Exists(package.RootDirectory) && !File.Exists(package.RootDirectory)) || (File.GetAttributes(package.RootDirectory) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("The discovered package directory changed. Refresh mods before changing its setting.");
        }
        if (catalog.Packages.Any(committed => committed.Id.Equals(package.Id, StringComparison.OrdinalIgnoreCase) && committed.RootDirectory.Equals(package.RootDirectory, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }
        foreach ((ModFileKey key, FileEntry entry) in fileEntries.Where(item => item.Key.PackageId.Equals(package.Id, StringComparison.OrdinalIgnoreCase)))
        {
            string path = key.PhysicalPath;
            FileInfo file = new(path);
            if (!file.Exists || new FileStamp(file.Length, file.LastWriteTimeUtc.Ticks) != entry.Stamp)
            {
                throw new IOException("The discovered package content changed. Refresh mods before changing its setting.");
            }
            if (package.Format.IsCatalogPackage())
            {
                ValidateJunctionVersion(package.ResourceRoot, path, entry.Stamp);
            }
            else if (IsWithin(package.ResourceRoot, path))
            {
                ValidateContentPath(package.ResourceRoot, path);
            }
        }
    }

    private ModOperationResult OperationFailed(Exception exception, string? packageId = null)
    {
        updateOutcome = ModUpdateOutcome.Failed;
        diagnostics = Array.AsReadOnly(new[] { new ModDiagnostic("configuration-write-failed", exception.Message, packageId) });
        return new(false, exception.Message);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
    }

    private static bool IsFileError(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException;
    }

    private static bool IsPreparationError(Exception exception)
    {
        return exception is not OutOfMemoryException and not StackOverflowException and not AccessViolationException;
    }

    private readonly record struct ModFileKey(string PackageId, string RelativePath, string PhysicalPath, string? SourcePath = null, string? Condition = null);
    private sealed record FileEntry(FileStamp Stamp, ModFile File, long LocalizationEpoch = 0, string? TextureLayoutIdentity = null);
    internal readonly record struct FileStamp(long Length, long LastWriteTicks);

    private sealed class Subscription(ModRuntime owner, Action<ModCatalogSnapshot> callback) : IDisposable
    {
        private ModRuntime? runtime = owner;

        public void Dispose()
        {
            ModRuntime? current = Interlocked.Exchange(ref runtime, null);
            if (current is not null)
            {
                lock (current.gate)
                {
                    current.subscribers.Remove(callback);
                }
            }
        }
    }
}
