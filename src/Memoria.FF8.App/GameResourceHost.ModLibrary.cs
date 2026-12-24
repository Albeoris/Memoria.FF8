using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.FF8;

internal sealed partial class GameResourceHost
{
    internal const string BattlePublicationBoundary = "Saved mod changes will apply after the current battle.";
    internal const string MoviePublicationBoundary = "Saved mod changes will apply after the current movie.";

    private ModLibraryService? modLibrary;
    private ModPackageInstaller? modInstaller;
    private string? modLibraryCache;
    private string? modLibraryTarget;
    private bool modLibrarySupported;
    private bool holdingStartupCaptures = true;
    private DateTime nextLiveModValidation;
    private readonly Dictionary<string, (string Publication, long Generation, ModUpdateOutcome Outcome)> completedLiveValidations = new(ApplicationInstallation.ModPathComparer);
    private Task<LiveValidationResult>? liveValidation;
    private readonly Dictionary<string, string?> recoveredTransactions = new(ApplicationInstallation.ModPathComparer);
    private Task<LiveRecoveryResult>? liveRecovery;
    private sealed record LiveRecoveryResult(IReadOnlyList<(ModPackageInstaller Installer, string Marker)> Recovered, IReadOnlyList<ModDiagnostic> Diagnostics);
    private sealed record LiveValidationRequest(ModPackageInstaller Installer, string Publication, long Generation, ModUpdateOutcome Outcome);
    private sealed record LiveValidationResult(IReadOnlyList<LiveValidationRequest> Completed, IReadOnlyList<ModDiagnostic> Diagnostics);
    private bool officialModLibrarySupported;
    private readonly List<ModPackageInstaller> previousModInstallers = [];
    private readonly List<(string Root, ModPackageInstaller Installer, IReadOnlyList<ModPackageInstallResult> Results)> modLibraryRecovery = [];
    private readonly Dictionary<string, ModDirectoryResourceLease> modLibraryLeases = new(ApplicationInstallation.ModPathComparer);
    private readonly HashSet<string> unleasedModRoots = new(ApplicationInstallation.ModPathComparer);
    private string? modLibraryUnavailableReason;
    private readonly List<ModDiagnostic> modLibraryStartupDiagnostics = [];
    internal ModPackageInstaller PackageInstaller => modInstaller!;
    internal IModLibraryService? ExistingModLibrary => modLibrary;

    // Creation starts only local worker initialization. Network access begins with a catalog command.
    public IModLibraryService ModLibrary => modLibrary ??= CreateModLibrary();

    internal static ModLibraryService CreateFf7ModLibrary(ModRuntime mods, string directory, string language)
    {
        string root = mods.PrimaryModsDirectory;
        string identity = ModLibraryProfile.Identity(mods.LegacyModsDirectory, directory, ModLibraryProfile.Ff7Edition, language);
        string profile = $"{ModLibraryProfile.Ff7Edition}/{language}/{identity}";
        ModPackageInstaller Installer(string path) => ModLibraryProfile.CreateInstaller(path, directory, ModLibraryProfile.Ff7Edition, language, false, mods.PreferencesDirectory);
        ModPackageInstaller installer = Installer(root);
        ModPackageInstaller[] previous = mods.ModsDirectories
            .Where(path => !ApplicationInstallation.ModPathComparer.Equals(path, root) && Directory.Exists(ModPackageInstaller.StateDirectoryFor(path)))
            .Select(Installer).ToArray();
        ModPackageInstaller[] installers = previous.Prepend(installer).OrderBy(item => item.ModsRoot, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.ModsRoot, StringComparer.Ordinal).ToArray();
        string cache = Path.Combine(ApplicationPaths.Current.Cache, "mod-library", identity);
        return new ModLibraryService(cache, installer, mods, profile, false, openDownloadPage: OpenModDownloadPage, officialCacheDirectory: OfficialModCatalog.DefaultCacheDirectory, officialSupported: true, applyPendingChanges: token => ApplyLiveModInstallationsAsync(installers, token), previousInstallers: previous, officialDownloadsDirectory: ModLibraryProfile.OfficialDownloadsDirectory(mods.LegacyModsDirectory, ApplicationPaths.Current));
    }

    private ModLibraryService CreateModLibrary()
    {
        ModPackageInstaller[] eligible = previousModInstallers.Prepend(modInstaller!)
            .Where(installer => modLibraryLeases.ContainsKey(installer.ModsRoot) && !unleasedModRoots.Contains(installer.ModsRoot))
            .OrderBy(installer => installer.ModsRoot, StringComparer.OrdinalIgnoreCase).ThenBy(installer => installer.ModsRoot, StringComparer.Ordinal).ToArray();
        return new ModLibraryService(modLibraryCache!, modInstaller!, Mods, modLibraryTarget!, modLibrarySupported, unavailableReason: modLibraryUnavailableReason, openDownloadPage: OpenModDownloadPage, officialCacheDirectory: OfficialModCatalog.DefaultCacheDirectory, officialSupported: officialModLibrarySupported, applyPendingChanges: cancellationToken => ApplyLiveModInstallationsAsync(eligible, cancellationToken), previousInstallers: previousModInstallers, officialDownloadsDirectory: ModLibraryProfile.OfficialDownloadsDirectory(Mods.LegacyModsDirectory, ApplicationPaths.Current));
    }

    internal void TransferModLibrary(GameResourceHost selected)
    {
        if (modLibrary is null)
        {
            return;
        }
        if (selected.modLibrary is not null || !string.Equals(modLibraryTarget, selected.modLibraryTarget, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The selected resource host already owns a mod library or uses a different library profile.");
        }
        modLibrary.RebindRuntime(selected.Mods);
        selected.modLibrary = modLibrary;
        modLibrary = null;
    }

    private static void OpenModDownloadPage(Uri uri)
    {
        if (uri.Scheme is not ("https" or "http") || !string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new InvalidOperationException("This download page address is unsupported.");
        }
        System.Diagnostics.ProcessStartInfo start;
        if (OperatingSystem.IsWindows())
        {
            start = new(uri.AbsoluteUri) { UseShellExecute = true };
        }
        else
        {
            start = new(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add(uri.AbsoluteUri);
        }
        System.Diagnostics.Process.Start(start)?.Dispose();
    }

    private void RecoverModLibrary(string applicationDataDirectory, bool waitForStartupCapture)
    {
        string root = Mods.PrimaryModsDirectory;
        string preferences = Mods.PreferencesDirectory;
        string legacyRoot = Mods.LegacyModsDirectory;
        string edition = source.Descriptor.Edition.ToString();
        string language = resourceLanguage ?? source.Descriptor.Language;
        string identity = ModLibraryProfile.Identity(legacyRoot, gameDirectory, edition, language);
        modLibraryTarget = $"{edition}/{language}/{identity}";
        modLibrarySupported = ModCompatibility.IsCompatible(source.Descriptor.Edition, ModFormat.Junction) && language.Equals("en", StringComparison.OrdinalIgnoreCase);
        modLibraryUnavailableReason = null;
        modLibraryCache = Path.Combine(ApplicationPaths.Current.Cache, "mod-library", identity);
        bool junctionSupported = modLibrarySupported;
        if (Path.GetDirectoryName(root) is null)
        {
            modLibrarySupported = false;
            modLibraryUnavailableReason = "Choose a mod directory below the volume root to use managed installation.";
            modInstaller = new ModPackageInstaller(Path.Combine(modLibraryCache, "disabled-state"), Path.Combine(modLibraryCache, "disabled-mods"), modLibraryTarget, false);
            return;
        }
        modInstaller = ModLibraryProfile.CreateInstaller(root, gameDirectory, edition, language, junctionSupported, preferences);
        string bundledRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(applicationDataDirectory, "BundledMods")));
        foreach (string directory in Mods.ModsDirectories.OrderBy(directory => directory, StringComparer.OrdinalIgnoreCase).ThenBy(directory => directory, StringComparer.Ordinal))
        {
            bool primary = ApplicationInstallation.ModPathComparer.Equals(directory, root);
            bool legacy = ApplicationInstallation.ModPathComparer.Equals(directory, legacyRoot);
            if (!primary && (ApplicationInstallation.ModPathComparer.Equals(directory, bundledRoot) || Path.GetDirectoryName(directory) is null
                || !legacy && !Directory.Exists(directory) && !Directory.Exists(ModPackageInstaller.StateDirectoryFor(directory))))
            {
                continue;
            }
            ModPackageInstaller installer = primary ? modInstaller : ModLibraryProfile.CreateInstaller(directory, gameDirectory, edition, language, junctionSupported, preferences);
            if (!primary)
            {
                previousModInstallers.Add(installer);
            }
            ModDirectoryResourceLease? captured = null;
            try
            {
                captured = waitForStartupCapture
                    ? ModDirectoryResourceLease.Acquire(directory, requestWriter: true, retainStartupForReader: true, generationReader: true)
                    : ModDirectoryResourceLease.TryAcquire(directory, requestWriter: true, retainStartupForReader: true, generationReader: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
            {
                unleasedModRoots.Add(directory);
                modLibraryStartupDiagnostics.Add(new("library-resource-lease", "Managed packages in this directory cannot be read safely: " + exception.Message));
                continue;
            }
            modLibraryLeases.Add(directory, captured ?? throw new IOException("Another process is publishing changes to the mods directory. Try loading again when the update finishes."));
        }
        officialModLibrarySupported = modLibraryLeases.ContainsKey(root);
        if (!officialModLibrarySupported)
        {
            modLibrarySupported = false;
            modLibraryUnavailableReason = "Cannot access the managed mod directory. Check its permissions; other local mods remain available.";
            modLibraryStartupDiagnostics.Add(new("library-recovery", modLibraryUnavailableReason));
        }
        try
        {
            if (ApplicationPaths.Current.RecompLauncherData is null && modLibraryLeases.TryGetValue(legacyRoot, out ModDirectoryResourceLease? lease) && lease.IsWriter)
            {
                GirlNextDoorMigration.FromGame(applicationDataDirectory, legacyRoot);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            modLibraryStartupDiagnostics.Add(new("library-migration", "Girl Next Door migration will retry on the next start: " + exception.Message, "Memoria/Girl Next Door"));
        }
        RecoverModRelocations();
        foreach (ModPackageInstaller installer in previousModInstallers.Prepend(modInstaller))
        {
            if (!modLibraryLeases.TryGetValue(installer.ModsRoot, out ModDirectoryResourceLease? lease))
            {
                continue;
            }
            try
            {
                IReadOnlyList<ModPackageInstallResult> results = lease.IsWriter ? installer.RecoverAndApply() : installer.ApplyLiveChanges();
                if (lease.IsWriter)
                {
                    modLibraryRecovery.Add((installer.ModsRoot, installer, results));
                }
                foreach (ModPackageInstallResult result in results)
                {
                    if (result.Error is not null)
                    {
                        modLibraryStartupDiagnostics.Add(new("library-recovery", result.Error, result.PackageId));
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                if (ReferenceEquals(installer, modInstaller))
                {
                    modLibrarySupported = false;
                    officialModLibrarySupported = false;
                    modLibraryUnavailableReason = "Cannot manage this mod directory. Close other game instances and check its access permissions; installed mods remain available.";
                }
                modLibraryStartupDiagnostics.Add(new("library-recovery", "Mod library recovery is unavailable: " + exception.Message));
            }
        }
    }

    private static Task<bool> ApplyLiveModInstallationsAsync(IReadOnlyList<ModPackageInstaller> installers, CancellationToken cancellationToken)
    {
        bool applied = false;
        string? failure = null;
        foreach (ModPackageInstaller installer in installers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using ModDirectoryResourceLease lease = ModDirectoryResourceLease.Acquire(installer.ModsRoot, requestWriter: false, retainStartupForReader: true, generationReader: true);
            IReadOnlyList<ModPackageInstallResult> results = installer.ApplyLiveChanges();
            failure ??= results.FirstOrDefault(result => result.Error is not null)?.Error;
            if (results.Any(result => result.Error is null))
            {
                applied = true;
            }
        }
        if (failure is not null)
        {
            throw new IOException(failure);
        }
        return Task.FromResult(applied);
    }

    private void ValidateLiveModLibraryApplications()
    {
        if (liveValidation is { IsCompletedSuccessfully: true } completed)
        {
            foreach (LiveValidationRequest item in completed.Result.Completed)
            {
                completedLiveValidations[item.Installer.ModsRoot] = (item.Publication, item.Generation, item.Outcome);
            }
            foreach (ModDiagnostic diagnostic in completed.Result.Diagnostics)
            {
                Mods.ReportResourceRejection(diagnostic);
            }
            liveValidation = null;
        }
        DateTime now = DateTime.UtcNow;
        if (holdingStartupCaptures || now < nextLiveModValidation)
        {
            return;
        }
        nextLiveModValidation = now + TimeSpan.FromMilliseconds(500);
        RecoverLiveModLibraryTransactions();
        if (liveValidation is not null)
        {
            return;
        }
        ModServiceView view = Mods.View;
        if (view.Outcome is not (ModUpdateOutcome.Idle or ModUpdateOutcome.PublishedWithWarnings or ModUpdateOutcome.Failed)
            || view.Diagnostics.Any(diagnostic => diagnostic.Code is "resource-reload-required" or "resource-rebind-required"))
        {
            return;
        }

        ModCatalogSnapshot catalog = Mods.Catalog;
        List<LiveValidationRequest> requests = [];
        foreach (ModPackageInstaller installer in previousModInstallers.Prepend(modInstaller!))
        {
            if (!unleasedModRoots.Contains(installer.ModsRoot) && Mods.GetObservedPackagePublication(installer.ModsRoot) is { } publication
                && completedLiveValidations.GetValueOrDefault(installer.ModsRoot) != (publication, catalog.Generation, view.Outcome))
            {
                requests.Add(new(installer, publication, catalog.Generation, view.Outcome));
            }
        }
        if (requests.Count != 0)
        {
            IReadOnlyList<ModPackage> installed = Mods.InstalledPackages;
            IReadOnlyList<string> changed = view.Outcome == ModUpdateOutcome.Failed ? Mods.ReadChangedPackageIds() : [];
            liveValidation = Task.Run(() => CompleteLiveModLibraryApplications(requests, catalog, installed, changed, view.Diagnostics));
        }
    }

    private static LiveValidationResult CompleteLiveModLibraryApplications(IReadOnlyList<LiveValidationRequest> requests, ModCatalogSnapshot catalog, IReadOnlyList<ModPackage> installed, IReadOnlyList<string> changed, IReadOnlyList<ModDiagnostic> notices)
    {
        List<LiveValidationRequest> completed = [];
        List<ModDiagnostic> diagnostics = [];
        foreach (LiveValidationRequest request in requests)
        {
            ModPackageInstaller installer = request.Installer;
            try
            {
                using IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(installer.ModsRoot);
                if (capture is null || ModRuntime.ReadPublicationMarker(installer.ModsRoot) != request.Publication)
                {
                    continue;
                }

                List<Guid> accepted = [];
                List<Guid> rejected = [];
                foreach (ModPackageLiveApplication application in installer.ReadPendingLiveApplications())
                {
                    ModPackage? committed = catalog.Packages.FirstOrDefault(package => MatchesApplication(package, application));
                    if (request.Outcome == ModUpdateOutcome.Failed)
                    {
                        bool attributed = notices.Any(diagnostic => string.Equals(diagnostic.PackageId, application.PackageId, StringComparison.OrdinalIgnoreCase));
                        bool soleFailedChange = changed.Count == 1 && string.Equals(changed[0], application.PackageId, StringComparison.OrdinalIgnoreCase)
                            && notices.Any(diagnostic => diagnostic.Code == "reload-failed" && diagnostic.PackageId is null);
                        if (attributed || soleFailedChange)
                        {
                            rejected.Add(application.TransactionId);
                        }
                        continue;
                    }
                    if (committed is { Status: ModEffectiveStatus.Active or ModEffectiveStatus.Disabled or ModEffectiveStatus.JunctionCompatibilityBlocked }
                        && !notices.Any(diagnostic => string.Equals(diagnostic.PackageId, application.PackageId, StringComparison.OrdinalIgnoreCase) && diagnostic.Code is "native-availability" or "resource-rejected"))
                    {
                        accepted.Add(application.TransactionId);
                    }
                    else if (committed is not null || installed.Any(package => MatchesApplication(package, application)))
                    {
                        rejected.Add(application.TransactionId);
                    }
                }
                if (accepted.Count == 0 && rejected.Count == 0)
                {
                    completed.Add(request);
                    continue;
                }
                IReadOnlyList<ModPackageInstallResult> results = installer.CompleteLiveApplications(accepted, rejected);
                if (results.Count != 0)
                {
                    completed.Add(request);
                }
                foreach (ModPackageInstallResult result in results)
                {
                    if (result.Error is not null)
                    {
                        diagnostics.Add(new("library-activation", result.Error, result.PackageId));
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
            {
                completed.Add(request);
                diagnostics.Add(new("library-activation", exception.Message));
            }
        }
        return new(completed, diagnostics);
    }

    private void RecoverLiveModLibraryTransactions()
    {
        if (liveRecovery is { IsCompletedSuccessfully: true } completed)
        {
            foreach ((ModPackageInstaller installer, string marker) in completed.Result.Recovered)
            {
                recoveredTransactions[installer.ModsRoot] = marker;
            }
            foreach (ModDiagnostic diagnostic in completed.Result.Diagnostics)
            {
                Mods.ReportResourceRejection(diagnostic);
            }
            liveRecovery = null;
        }
        if (liveRecovery is not null)
        {
            return;
        }
        ModPackageInstaller[] eligible = previousModInstallers.Prepend(modInstaller!)
            .Where(installer => modLibraryLeases.ContainsKey(installer.ModsRoot) && !unleasedModRoots.Contains(installer.ModsRoot))
            .OrderBy(installer => installer.ModsRoot, StringComparer.OrdinalIgnoreCase).ThenBy(installer => installer.ModsRoot, StringComparer.Ordinal).ToArray();
        List<(ModPackageInstaller Installer, string Marker)> changed = [];
        foreach (ModPackageInstaller installer in eligible)
        {
            try
            {
                string? marker = ModRuntime.ReadPublicationMarkerFile(ModPackageInstaller.TransactionMarkerFor(installer.ModsRoot));
                if (marker is not null && marker != recoveredTransactions.GetValueOrDefault(installer.ModsRoot))
                {
                    changed.Add((installer, marker));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Retry a marker that was temporarily inaccessible on the next poll.
            }
        }
        if (changed.Count != 0)
        {
            liveRecovery = Task.Run(() => RecoverLiveModLibraryTransactions(eligible, changed));
        }
    }

    private static LiveRecoveryResult RecoverLiveModLibraryTransactions(ModPackageInstaller[] installers, IReadOnlyList<(ModPackageInstaller Installer, string Marker)> changed)
    {
        List<IDisposable> captures = [];
        List<ModDiagnostic> diagnostics = [];
        try
        {
            foreach (ModPackageInstaller installer in installers)
            {
                IDisposable? capture = ModDirectoryResourceLease.TryAcquireGenerationCapture(installer.ModsRoot);
                if (capture is null)
                {
                    return new([], []);
                }
                captures.Add(capture);
            }
            foreach ((ModPackageInstaller installer, _) in changed)
            {
                foreach (ModPackageInstallResult result in installer.ApplyLiveChanges().Where(result => result.Error is not null))
                {
                    diagnostics.Add(new("library-recovery", result.Error!, result.PackageId));
                }
            }
            if (installers.Any(installer => installer.HasPendingRelocations()))
            {
                foreach (ModPackageInstallResult result in ModPackageInstaller.RecoverLiveRelocations(installers).Where(result => result.Error is not null))
                {
                    diagnostics.Add(new("library-relocation", result.Error!, result.PackageId));
                }
            }
            return new(changed.Where(item => !item.Installer.HasPendingRelocations()).ToArray(), diagnostics);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
        {
            return new(changed, [new("library-recovery", exception.Message)]);
        }
        finally
        {
            foreach (IDisposable capture in captures)
            {
                capture.Dispose();
            }
        }
    }

    private static bool MatchesApplication(ModPackage package, ModPackageLiveApplication application)
    {
        return string.Equals(package.Id, application.PackageId, StringComparison.OrdinalIgnoreCase)
            && ApplicationInstallation.ModPathComparer.Equals(package.RootDirectory, application.Destination);
    }

    private void ValidateModLibraryStartup(CancellationToken cancellationToken, bool waitForStartupCapture = true)
    {
        try
        {
            bool rolledBack = ValidateModLibraryApplications();
            bool relocated = RecoverModRelocations();
            if (rolledBack || relocated)
            {
                Mods.Refresh();
                CompleteStartupPreparation(cancellationToken, waitForStartupCapture);
                if (relocated && Mods.Catalog.Packages.Any(package => package.Status == ModEffectiveStatus.Active && !Directory.Exists(package.RootDirectory) && !File.Exists(package.RootDirectory)))
                {
                    throw new InvalidDataException("The relocated mod packages could not be reloaded. Restart the game to load them from their new directory.");
                }
            }
        }
        finally
        {
            bool discoveryChanged = false;
            foreach ((string root, ModDirectoryResourceLease lease) in modLibraryLeases)
            {
                try
                {
                    lease.FinishStartup();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    unleasedModRoots.Add(root);
                    discoveryChanged = true;
                    modLibrarySupported = false;
                    officialModLibrarySupported = false;
                    modLibraryUnavailableReason = "A managed resource lease could not be retained. Restart after checking directory permissions.";
                    modLibraryStartupDiagnostics.Add(new("library-resource-lease", modLibraryUnavailableReason + " " + exception.Message));
                }
            }
            holdingStartupCaptures = false;
            if (discoveryChanged)
            {
                Mods.Refresh();
                Pump(true);
            }
            ReportModLibraryStartupDiagnostics();
        }
    }

    private bool RecoverModRelocations()
    {
        ModPackageInstaller[] writable = previousModInstallers.Prepend(modInstaller!)
            .Where(installer => modLibraryLeases.TryGetValue(installer.ModsRoot, out ModDirectoryResourceLease? lease) && lease.IsWriter).ToArray();
        bool relocated = false;
        foreach (ModPackageInstaller installer in writable)
        {
            try
            {
                foreach (ModPackageInstallResult result in installer.RecoverRelocations(writable))
                {
                    relocated |= result.Relocated;
                    if (result.Error is not null)
                    {
                        modLibraryStartupDiagnostics.Add(new("library-relocation", result.Error, result.PackageId));
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                modLibraryStartupDiagnostics.Add(new("library-relocation", "Mod relocation recovery is unavailable: " + exception.Message));
            }
        }
        return relocated;
    }

    private bool ValidateModLibraryApplications()
    {
        bool rolledBack = false;
        ModServiceView view = Mods.View;
        foreach ((string root, ModPackageInstaller installer, IReadOnlyList<ModPackageInstallResult> applications) in modLibraryRecovery)
        {
            HashSet<string> accepted = view.Packages
                .Where(package => !package.Package.RequestedEnabled || package.CommittedStatus == ModEffectiveStatus.JunctionCompatibilityBlocked || package.CommittedStatus == ModEffectiveStatus.Active && !package.NeedsAttention)
                .Where(package => !(package.Package.Format is ModFormat.Junction or ModFormat.SeventhHeaven && package.Package.Id.StartsWith(package.Package.Format + "/managed-", StringComparison.OrdinalIgnoreCase)) || ApplicationInstallation.ModPathComparer.Equals(Path.GetFullPath(package.Package.RootDirectory), Path.GetFullPath(Path.Combine(root, package.Package.Id.Replace('/', Path.DirectorySeparatorChar)))))
                .Select(package => package.Package.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (ModPackageInstallResult application in applications.Where(result => result.Installed && result.NativeDestinationName is not null))
            {
                string destination = Path.Combine(root, "Memoria", application.NativeDestinationName!);
                ModPackage? package = Mods.InstalledPackages.FirstOrDefault(package => package.Official is not null && package.Id == application.PackageId && ApplicationInstallation.ModPathComparer.Equals(Path.GetFullPath(package.RootDirectory), destination));
                if (package is not null && (package.Status == ModEffectiveStatus.Disabled || Mods.Catalog.Packages.Any(active => active.Id == package.Id && active.Status == ModEffectiveStatus.Active) && !view.Diagnostics.Any(error => error.PackageId == package.Id && error.Code is "native-availability" or "resource-rejected")))
                {
                    accepted.Add(package.Id);
                }
            }
            foreach (ModPackageInstallResult result in installer.CompleteStartupApplications(accepted))
            {
                if (result.Error is not null)
                {
                    rolledBack = true;
                    modLibraryStartupDiagnostics.Add(new("library-activation", result.Error, result.PackageId));
                }
            }
        }
        return rolledBack;
    }

    private string? NativeRootUnavailable(string root)
    {
        return unleasedModRoots.Contains(root) ? "This official mod cannot be read safely while its directory is in use." : null;
    }

    private bool CanReadJunctionPackage(string path)
    {
        if (!Path.GetFileName(path).StartsWith("managed-", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return !unleasedModRoots.Any(root => path.StartsWith(Path.Combine(root, "Junction") + Path.DirectorySeparatorChar, comparison) || path.StartsWith(Path.Combine(root, "SeventhHeaven") + Path.DirectorySeparatorChar, comparison));
    }

    private void ReportModLibraryStartupDiagnostics()
    {
        foreach (ModDiagnostic diagnostic in modLibraryStartupDiagnostics)
        {
            Mods.ReportFailure(diagnostic);
        }
    }
}
