using System.Text.Json;
using Memoria.FF8;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed record MaintenanceLocation(string Name, string? Description, string Path, long Bytes, bool CanOpen, bool Incomplete, bool External = false)
{
    internal MaintenanceConsequence Consequence { get; init; }
    internal IReadOnlyList<MaintenanceFile> Files { get; init; } = [];
}
internal sealed record MaintenanceReport(IReadOnlyList<MaintenanceLocation> Locations, bool Incomplete)
{
    internal long TotalBytes => Locations.Sum(location => location.Bytes);
}
internal sealed partial class MaintenanceStorage
{
    private static readonly TimeSpan MinimumTemporaryDownloadAge = TimeSpan.FromHours(24);
    private static readonly StringComparer PathComparer = ApplicationInstallation.ModPathComparer;
    private static readonly EnumerationOptions Entries = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
    private static readonly string[] SettingsFiles = ["launcher.json", "ui-settings.json", "controls.json", "model-import-directory.txt", "model-export-directory.txt", "triple-triad-decks.json", "save-banks.json", "ff7-save-banks.json", "texture-tools.json", "localization-authoring.json", "lighting-authoring.json", "scene-lighting-clock.txt"];
    private static readonly string[] ModFormats = [.. Enum.GetNames<ModFormat>(), "Demastered"];

    private readonly DateTime staleDownloadCutoff = DateTime.UtcNow - MinimumTemporaryDownloadAge;
    private readonly CancellationToken cancellation;
    private readonly List<MaintenanceLocation> locations = [];
    private readonly HashSet<string> measuredFiles = new(PathComparer);
    private readonly HashSet<string> measuredDirectories = new(PathComparer);
    private bool incomplete;
    private readonly HashSet<string> protectedRoots = new(PathComparer);
    private readonly HashSet<string> gameRoots = new(PathComparer);
    private string? engineInstallationRoot;
    private readonly HashSet<string> modStorageRoots = new(PathComparer);
    private readonly HashSet<string> virtualMachineRoots = new(PathComparer);
    private bool protectionIncomplete;
    private bool pendingReportInventoryIncomplete;

    private MaintenanceStorage(CancellationToken cancellation)
    {
        this.cancellation = cancellation;
    }

    internal static MaintenanceReport Scan(ApplicationPaths paths, string launcherDirectory, IReadOnlyList<string> gameDirectories, string updateSaves, string temporaryDirectory, string? settingsOverride, string? mediaOverride, string? extractionOverride, CancellationToken cancellation = default)
    {
        return new MaintenanceStorage(cancellation).Read(paths, launcherDirectory, gameDirectories, updateSaves, temporaryDirectory, settingsOverride, mediaOverride, extractionOverride);
    }

    private MaintenanceReport Read(ApplicationPaths paths, string launcherDirectory, IReadOnlyList<string> gameDirectories, string updateSaves, string temporaryDirectory, string? settingsOverride, string? mediaOverride, string? extractionOverride)
    {
        RegisterProtectedPaths(paths, gameDirectories, updateSaves, settingsOverride, mediaOverride, extractionOverride);
        string? distributionRoot = null;
        try
        {
            distributionRoot = MacBundleUpdate.NormalizeRoot(launcherDirectory);
            engineInstallationRoot = distributionRoot;
            Add(Ui.Get("Maintenance.EngineInstallation"), Ui.Get("Maintenance.EngineInventory"), distributionRoot, row => MeasurePackage(row, distributionRoot), showMissing: true);
            string downloadCache = UpdatePackageCache.DirectoryFor(distributionRoot);
            AddDirectory(Ui.Get("Maintenance.EngineDownloads"), Ui.Get("Maintenance.EngineDownloadsDescription"), downloadCache,
                consequence: MaintenanceConsequence.Disposable, eligible: file => PathComparer.Equals(file.DirectoryName, downloadCache) && IsRemovableDownload(file.Name, file.Length, file.LastWriteTimeUtc, staleDownloadCutoff), kind: MaintenanceFileKind.EngineDownload);
            AddDirectory(Ui.Get("Maintenance.EngineBackups"), Ui.Get("Maintenance.EngineBackupsDescription"), DistributionUpdateBackup.WorkPath(distributionRoot));
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            incomplete = true;
        }

        AddDirectory(Ui.Get("Maintenance.PlayerSaves"), Ui.Get("Maintenance.PlayerSavesDescription"), paths.Saves, showMissing: true, consequence: MaintenanceConsequence.Delete, eligible: file => IsPlayerSave(paths.Saves, file));
        Add(Ui.Get("Maintenance.StandaloneCheckpoint"), Ui.Get("Maintenance.StandaloneCheckpointDescription"), Path.GetDirectoryName(paths.DefaultCheckpoint)!, row => MeasureFile(row, paths.DefaultCheckpoint), consequence: MaintenanceConsequence.Delete);
        AddDirectory(Ui.Get("Maintenance.UpdateSaves"), Ui.Get("Maintenance.UpdateSavesDescription"), updateSaves);

        string? configuredSettings = NormalizeOptional(settingsOverride);
        foreach (string directory in new[] { paths.Configuration, configuredSettings }.OfType<string>().Distinct(PathComparer))
        {
            RegisterConfiguredPaths(directory);
            Add(Ui.Get("Maintenance.Settings"), Ui.Get("Maintenance.SettingsDescription"), directory, row =>
            {
                foreach (string filename in SettingsFiles)
                {
                    MeasureFile(row, Path.Combine(row.Path, filename));
                }
                Tree(row, Path.Combine(row.Path, "achievements"));
                Tree(row, Path.Combine(row.Path, "official-mod-notifications"));
            }, showMissing: PathComparer.Equals(directory, paths.Configuration));
            AddOriginalSaveBank(directory, "save-banks.json", Ui.Get("Maintenance.OriginalFf8Saves"));
            AddOriginalSaveBank(directory, "ff7-save-banks.json", Ui.Get("Maintenance.OriginalFf7Saves"));
        }
        Add(Ui.Get("Maintenance.OtherData"), Ui.Get("Maintenance.OtherDataDescription"), paths.LegacyState, row =>
        {
            MeasureFile(row, Path.Combine(row.Path, "triple-triad-practice.json"));
            MeasureFile(row, Path.Combine(row.Path, "native-execution-stack.json"));
        });

        RegisterPendingReportFiles(ErrorIncident.PendingRoot(paths.Reports));
        string? managedLogs = paths.RecompLauncherData is not null ? paths.Logs : null;
        bool logsInManagedInstall = managedLogs is not null && engineInstallationRoot is { } engine && PathComparer.Equals(managedLogs, Path.Combine(engine, "recompdata", "logs"));
        AddDirectory(Ui.Get("Maintenance.Logs"), Ui.Get("Maintenance.LogsDescription"), paths.Logs, showMissing: true, consequence: MaintenanceConsequence.Disposable, eligible: file => IsLog(file, managedLogs), kind: logsInManagedInstall ? MaintenanceFileKind.ManagedGameLog : MaintenanceFileKind.Ordinary);
        AddDirectory(Ui.Get("Maintenance.FallbackLogs"), Ui.Get("Maintenance.FallbackLogsDescription"), Path.Combine(temporaryDirectory, "Memoria.FF8", "logs"), consequence: MaintenanceConsequence.Disposable, eligible: file => IsLog(file, null));
        AddDirectory(Ui.Get("Maintenance.PerformanceReports"), Ui.Get("Maintenance.PerformanceDescription"), paths.PerformanceReports, consequence: MaintenanceConsequence.Disposable, eligible: file => file.Extension is ".csv" or ".json");
        AddDirectory(Ui.Get("Maintenance.DiagnosticReports"), Ui.Get("Maintenance.DiagnosticsDescription"), paths.Reports);
        AddDirectory(Ui.Get("Maintenance.PendingDiagnostics"), Ui.Get("Maintenance.PendingDiagnosticsDescription"), ErrorIncident.PendingRoot(paths.Reports));
        AddDirectory(Ui.Get("Maintenance.UpdateStagingCache"), null, paths.UpdateStaging);
        AddModLibraryCache(Path.Combine(paths.Cache, "mod-library"));
        AddDirectory(Ui.Get("Maintenance.ModPreviews"), Ui.Get("Maintenance.ModPreviewsDescription"), Path.Combine(paths.Cache, "mod-previews"), consequence: MaintenanceConsequence.Rebuildable);
        AddDirectory(Ui.Get("Maintenance.ExtractionCache"), Ui.Get("Maintenance.ExtractionDescription"), Path.Combine(temporaryDirectory, "Memoria.FF8.Resources"), consequence: MaintenanceConsequence.Rebuildable);
        AddDirectory(Ui.Get("Maintenance.JunctionCache"), Ui.Get("Maintenance.JunctionDescription"), Path.Combine(temporaryDirectory, "Memoria.FF8.Junction"), consequence: MaintenanceConsequence.Rebuildable);
        AddDirectory(Ui.Get("Maintenance.WorldTransfer"), Ui.Get("Maintenance.WorldTransferDescription"), Path.Combine(temporaryDirectory, "Memoria", "world-transfer"));

        if (OperatingSystem.IsWindows() || !string.IsNullOrWhiteSpace(extractionOverride))
        {
            string extraction = NormalizeOptional(extractionOverride) ?? Path.Combine(temporaryDirectory, ".net");
            AddDirectory(Ui.Get("Maintenance.LauncherRuntimes"), Ui.Get("Maintenance.LauncherRuntimesDescription"), Path.Combine(extraction, "Memoria.Launcher"));
        }

        string managedMedia = MediaToolsInstallation.ManagedDirectory(paths);
        AddDirectory(Ui.Get("Maintenance.MediaTools"), Ui.Get("Maintenance.MediaDescription"), managedMedia);
        string? configuredMedia = NormalizeOptional(mediaOverride);
        if (configuredMedia is not null && !PathComparer.Equals(managedMedia, configuredMedia))
        {
            Add(Ui.Get("Maintenance.ConfiguredMedia"), Ui.Get("Maintenance.ConfiguredMediaDescription"), configuredMedia, MeasureConfiguredMedia);
        }

        AddMods(paths, launcherDirectory, gameDirectories, configuredSettings, distributionRoot);
        AddDirectory(Ui.Get("Maintenance.OtherCaches"), Ui.Get("Maintenance.UnidentifiedDescription"), paths.Cache, showMissing: true, consequence: MaintenanceConsequence.Review);
        foreach (string directory in new[] { paths.Configuration, paths.LegacyState }.Distinct(PathComparer))
        {
            foreach (string name in new[] { "wsl", "private-recovery", "replay-journals" })
            {
                AddDirectory(Ui.Get("Maintenance.RecoveryFiles"), Ui.Get("Maintenance.RecoveryDescription"), Path.Combine(directory, name));
            }
            AddDirectory(Ui.Get("Maintenance.OtherFiles"), Ui.Get("Maintenance.UnidentifiedDescription"), directory, consequence: MaintenanceConsequence.Review);
        }
        MaintenanceLocation[] ordered = locations.Select(ApplyFileProtection).OrderByDescending(location => location.Bytes).ThenBy(location => !location.CanOpen)
            .ThenBy(location => location.External).ThenBy(location => location.Name, StringComparer.CurrentCulture).ThenBy(location => location.Path, PathComparer).ToArray();
        return new(ordered, incomplete || locations.Any(location => location.Incomplete));
    }

    private MaintenanceLocation ApplyFileProtection(MaintenanceLocation location)
    {
        MaintenanceFile[] files = location.Files.Select(file => file.CanDelete && IsProtectedFile(file.Path, location.Path, location.Consequence, file.Kind)
            ? file with { CanDelete = false } : file).ToArray();
        if (files.Length != 0 && files[0].Kind == MaintenanceFileKind.ModReadGeneration)
        {
            HashSet<string> protectedGenerations = files.Where(file => !file.CanDelete).Select(file => ReadGenerationDirectory(location.Path, file.Path)).ToHashSet(PathComparer);
            files = files.Select(file => file.CanDelete && protectedGenerations.Contains(ReadGenerationDirectory(location.Path, file.Path))
                ? file with { CanDelete = false } : file).ToArray();
        }
        return location with { Files = files };
    }

    private static bool IsStorageError(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException or System.Security.SecurityException or JsonException;
    }

    private string? NormalizeOptional(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }
        try
        {
            return Normalize(path);
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            incomplete = true;
            return null;
        }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(DistributionPaths.GetFullPath(path));

    private void MeasurePackage(Location row, string root)
    {
        string manifestPath = PackageManifest.ManifestRelativePath(root);
        PackageManifest? manifest = PackageManifest.LoadOptional(root);
        if (manifest is null)
        {
            row.Incomplete = true;
            string payload = MacBundleUpdate.IsBundleRoot(root) ? Path.Combine(root, "Contents", "Resources", "Data") : Path.Combine(root, "Data");
            MeasureFile(row, Path.Combine(root, MacBundleUpdate.IsBundleRoot(root) ? "Contents/MacOS/Memoria.Launcher" : HostPlatforms.Current.ExecutableName("Memoria.Launcher")));
            MeasureFile(row, Path.Combine(payload, HostPlatforms.Current.ExecutableName("Memoria.FF8")));
            return;
        }
        foreach (PackageFile file in manifest.GetInstalledFiles())
        {
            MeasureFile(row, PackageManifest.ResolvePath(root, file.Path), expected: true);
        }
        foreach (PackageFile file in manifest.GetTransientFiles())
        {
            MeasureFile(row, PackageManifest.ResolvePath(root, file.Path));
        }
        MeasureFile(row, PackageManifest.ResolvePath(root, manifestPath), expected: true);
        if (MacBundleUpdate.IsBundleRoot(root))
        {
            MeasureFile(row, Path.Combine(root, "Contents", "_CodeSignature", "CodeResources"));
        }
    }

    private void AddOriginalSaveBank(string configuration, string filename, string label)
    {
        try
        {
            string path = Path.Combine(configuration, filename);
            if (ReadAttributes(path) is not { } attributes || attributes.HasFlag(FileAttributes.Directory))
            {
                return;
            }
            using FileStream stream = File.OpenRead(path);
            if (stream.Length > 64 * 1024)
            {
                incomplete = true;
                protectionIncomplete = true;
                return;
            }
            using JsonDocument preferences = JsonDocument.Parse(stream);
            if (preferences.RootElement.ValueKind == JsonValueKind.Object
                && preferences.RootElement.TryGetProperty("OriginalDirectory", out JsonElement value) && value.ValueKind == JsonValueKind.String
                && NormalizeOptional(value.GetString()) is string directory)
            {
                protectedRoots.Add(directory);
                if (ReadAttributes(directory) is { } bank && bank.HasFlag(FileAttributes.Directory))
                {
                    locations.Add(new(label, Ui.Get("Maintenance.ExternalSaveBank"), directory, 0, true, false, External: true));
                }
            }
        }
        catch (Exception exception) when (IsStorageError(exception) || exception is InvalidOperationException)
        {
            incomplete = true;
            protectionIncomplete = true;
        }
    }

    private void AddMods(ApplicationPaths paths, string launcherDirectory, IReadOnlyList<string> gameDirectories, string? settingsOverride, string? distributionRoot)
    {
        HashSet<string> modRoots = new(PathComparer);
        CollectModRoots(paths, launcherDirectory, gameDirectories, modRoots);
        if (settingsOverride is not null && !PathComparer.Equals(paths.Configuration, settingsOverride))
        {
            CollectModRoots(paths with { Configuration = settingsOverride }, launcherDirectory, gameDirectories, modRoots);
        }
        if (distributionRoot is not null && MacBundleUpdate.IsBundleRoot(distributionRoot))
        {
            try
            {
                string payload = Path.Combine(distributionRoot, "Contents", "Resources", "Data");
                if (ReadAttributes(payload) is { } attributes && attributes.HasFlag(FileAttributes.Directory))
                {
                    modRoots.Add(Path.Combine(ApplicationInstallation.ResolveModPackageDirectory(payload), "Mods"));
                }
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                incomplete = true;
            }
        }
        foreach (string root in modRoots.Select(NormalizeOptional).OfType<string>().Distinct(PathComparer))
        {
            Add(Ui.Get("Maintenance.InstalledMods"), Ui.Get("Maintenance.InstalledModsDescription"), root, row =>
            {
                foreach (string format in ModFormats)
                {
                    MeasureModFormat(row, format);
                }
                MeasureFile(row, Path.Combine(row.Path, "mods.ini"));
                MeasureFile(row, Path.Combine(row.Path, "DEMASTER_EXP.ini"));
                MeasureFile(row, Path.Combine(row.Path, "localization-stack.json"));
                MeasureFile(row, Path.Combine(row.Path, "Memoria", "memoria-settings.json"));
            }, showEmpty: true, consequence: MaintenanceConsequence.Mods, kind: MaintenanceFileKind.InstalledMod);
            string library = ModPackageInstaller.StateDirectoryFor(root);
            AddModDownloads(Path.Combine(library, "official-downloads"), Ui.Get("Maintenance.LibraryDownloads"));
            AddRetiredStaging(root, library);
            AddModReadGenerations(root);
            AddDirectory(Ui.Get("Maintenance.LibraryRecords"), Ui.Get("Maintenance.LibraryRecordsDescription"), library);
            modStorageRoots.Add(root);
            modStorageRoots.Add(library);
        }
    }

    private void CollectModRoots(ApplicationPaths paths, string launcherDirectory, IReadOnlyList<string> gameDirectories, HashSet<string> modRoots)
    {
        LauncherSettings settings = new();
        try
        {
            if (ReadAttributes(paths.LauncherSettings) is not null)
            {
                settings = LauncherSettings.Load(paths.LauncherSettings);
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            incomplete = true;
        }
        foreach (string gameDirectory in gameDirectories.Concat(new[] { settings.LastGameDirectory, settings.Ff7GameDirectory }.OfType<string>()).Distinct(PathComparer).DefaultIfEmpty(launcherDirectory))
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                ModDirectories mods;
                try
                {
                    mods = ApplicationInstallation.ResolveModDirectories(launcherDirectory, gameDirectory, paths, settings);
                }
                catch (ArgumentException) when (settings.ModLocation == ModInstallationLocation.Custom)
                {
                    incomplete = true;
                    mods = ApplicationInstallation.ResolveModDirectories(launcherDirectory, gameDirectory, paths, settings with { ModLocation = ModInstallationLocation.Default });
                }
                modRoots.UnionWith(mods.Discovery);
                modRoots.Add(mods.Preferences);
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                incomplete = true;
            }
        }
    }

    private void MeasureModFormat(Location row, string format)
    {
        bool junction = format == nameof(ModFormat.Junction);
        VisitDirectory(row, Path.Combine(row.Path, format), entry =>
        {
            if (entry is DirectoryInfo package)
            {
                if (!junction || ReadAttributes(Path.Combine(package.FullName, "mod.xml")) is not null)
                {
                    Tree(row, package.FullName);
                }
                else
                {
                    VisitDirectory(row, package.FullName, CountJunctionArchive);
                }
            }
            else if (junction)
            {
                CountJunctionArchive(entry);
            }
        });

        void CountJunctionArchive(FileSystemInfo entry)
        {
            if (entry is FileInfo archive && archive.Extension.Equals(".iroj", StringComparison.OrdinalIgnoreCase))
            {
                CountFile(row, archive);
                MeasureFile(row, archive.FullName + ".ini");
            }
        }
    }

    private void MeasureConfiguredMedia(Location row)
    {
        foreach (string tool in MediaToolsInstallation.ToolNames)
        {
            string name = HostPlatforms.Current.ExecutableName(tool);
            MeasureFile(row, Path.Combine(row.Path, name));
            MeasureFile(row, Path.Combine(row.Path, "bin", name));
        }
        string marker = Path.Combine(row.Path, MacFfmpegPrebuiltInstall.MarkerName);
        if (ReadAttributes(marker) is not null)
        {
            foreach (string entry in MacFfmpegPrebuiltInstall.InstalledEntries)
            {
                string path = Path.Combine(row.Path, entry);
                if (ReadAttributes(path) is { } attributes && attributes.HasFlag(FileAttributes.Directory))
                {
                    Tree(row, path);
                }
                else
                {
                    MeasureFile(row, path);
                }
            }
            MeasureFile(row, marker);
            MeasureFile(row, Path.Combine(row.Path, "download-source.txt"));
        }
    }

    private void AddDirectory(string name, string? description, string path, bool showMissing = false, MaintenanceConsequence consequence = MaintenanceConsequence.Protected, Func<FileInfo, bool>? eligible = null, MaintenanceFileKind kind = MaintenanceFileKind.Ordinary, string? owner = null)
    {
        Add(name, description, path, row => Tree(row, row.Path), showMissing, consequence: consequence, eligible: eligible, kind: kind, owner: owner);
    }

    private void Add(string name, string? description, string path, Action<Location> measure, bool showMissing = false, bool showEmpty = false, MaintenanceConsequence consequence = MaintenanceConsequence.Protected, Func<FileInfo, bool>? eligible = null, MaintenanceFileKind kind = MaintenanceFileKind.Ordinary, string? owner = null)
    {
        cancellation.ThrowIfCancellationRequested();
        Location row = new() { Path = path, Consequence = consequence, Eligible = eligible, Kind = kind, Owner = owner };
        bool canOpen = false;
        try
        {
            row.Path = Normalize(path);
            if (ReadAttributes(row.Path) is { } attributes)
            {
                canOpen = attributes.HasFlag(FileAttributes.Directory);
                row.Incomplete = !canOpen;
                if (canOpen)
                {
                    measure(row);
                }
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            row.Incomplete = true;
        }
        if (showMissing || (showEmpty && canOpen) || row.Bytes > 0 || row.Incomplete)
        {
            locations.Add(new(name, description, row.Path, row.Bytes, canOpen, row.Incomplete) { Consequence = consequence, Files = row.Files });
        }
    }

    private void MeasureFile(Location row, string path, bool expected = false)
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            if (ReadAttributes(path) is { } attributes && !attributes.HasFlag(FileAttributes.Directory))
            {
                CountFile(row, new FileInfo(path));
            }
            else
            {
                row.Incomplete |= expected;
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            row.Incomplete = true;
        }
    }

    private void CountFile(Location row, FileInfo file)
    {
        if (!measuredFiles.Contains(file.FullName))
        {
            long length = file.Length;
            measuredFiles.Add(file.FullName);
            row.Bytes += length;
            bool eligible = false;
            try
            {
                eligible = row.Consequence != MaintenanceConsequence.Protected
                    && !IsProtectedFile(file.FullName, row.Path, row.Consequence, row.Kind)
                    && (row.Eligible?.Invoke(file) ?? true);
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                row.Incomplete = true;
            }
            row.Files.Add(new(file.FullName, length, file.LastWriteTimeUtc, file.CreationTimeUtc, eligible, row.Consequence, row.Kind, row.Owner));
        }
    }

    private void Tree(Location row, string path)
    {
        Stack<string> pending = new();
        pending.Push(path);
        while (pending.TryPop(out string? directory))
        {
            if (!measuredDirectories.Add(directory))
            {
                continue;
            }
            VisitDirectory(row, directory, entry =>
            {
                if (entry is DirectoryInfo child)
                {
                    pending.Push(child.FullName);
                }
                else if (entry is FileInfo file)
                {
                    CountFile(row, file);
                }
            });
        }
    }

    private void VisitDirectory(Location row, string path, Action<FileSystemInfo> visit)
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            if (ReadAttributes(path) is not { } attributes)
            {
                return;
            }
            if (!attributes.HasFlag(FileAttributes.Directory))
            {
                row.Incomplete = true;
                return;
            }
            foreach (FileSystemInfo entry in new DirectoryInfo(path).EnumerateFileSystemInfos("*", Entries))
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        visit(entry);
                    }
                }
                catch (Exception exception) when (IsStorageError(exception))
                {
                    row.Incomplete = true;
                }
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            row.Incomplete = true;
        }
    }

    internal static FileAttributes? ReadAttributes(string path)
    {
        UpdateInstaller.RejectLinks(path);
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static bool IsRemovableDownload(string name, long bytes, DateTime lastWriteTimeUtc, DateTime cutoff)
    {
        return UpdatePackageCache.IsCompletedArchive(name, bytes) || (bytes > 0 && lastWriteTimeUtc <= cutoff && UpdatePackageCache.IsTemporaryDownload(name));
    }

    internal static string FormatGigabytes(long bytes) => Ui.Get("Maintenance.SizeGb", bytes / 1_000_000_000m);

    internal static string FormatBytes(long bytes)
    {
        return bytes switch
        {
            >= 1_000_000_000 => FormatGigabytes(bytes),
            >= 1_000_000 => Ui.Get("Maintenance.SizeMb", bytes / 1_000_000m),
            >= 1_000 => Ui.Get("Maintenance.SizeKb", bytes / 1_000m),
            _ => Ui.Get("Maintenance.SizeBytes", bytes)
        };
    }

    private sealed class Location
    {
        internal required string Path { get; set; }
        internal long Bytes { get; set; }
        internal bool Incomplete { get; set; }
        internal MaintenanceConsequence Consequence { get; init; }
        internal Func<FileInfo, bool>? Eligible { get; init; }
        internal MaintenanceFileKind Kind { get; init; }
        internal string? Owner { get; init; }
        internal List<MaintenanceFile> Files { get; } = [];
    }
}
