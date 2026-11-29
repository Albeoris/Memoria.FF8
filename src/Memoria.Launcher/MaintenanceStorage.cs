using System.Globalization;
using System.Text.Json;
using Memoria.FF8;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

internal sealed record MaintenanceLocation(string Name, string? Description, string Path, long Bytes, bool CanOpen, bool Incomplete, bool External = false);
internal sealed record MaintenanceDownload(string Name, long Bytes, DateTime LastWriteTimeUtc);
internal sealed record MaintenanceReport(string? DistributionRoot, IReadOnlyList<MaintenanceLocation> Locations, IReadOnlyList<MaintenanceDownload> Downloads, bool Incomplete)
{
    internal long TotalBytes => Locations.Sum(location => location.Bytes);
}
internal sealed record MaintenanceCleanup(long Bytes, int Removed, int Skipped);

internal sealed class MaintenanceStorage
{
    private static readonly TimeSpan MinimumTemporaryDownloadAge = TimeSpan.FromHours(24);
    private static readonly StringComparer PathComparer = ApplicationInstallation.ModPathComparer;
    private static readonly EnumerationOptions Entries = new() { AttributesToSkip = 0, IgnoreInaccessible = false };
    private static readonly string[] SettingsFiles = ["launcher.json", "ui-settings.json", "controls.json", "model-import-directory.txt", "model-export-directory.txt", "triple-triad-decks.json", "save-banks.json", "ff7-save-banks.json", "texture-tools.json"];
    private static readonly string[] ModFormats = [.. Enum.GetNames<ModFormat>(), "Demastered"];

    private readonly DateTime staleDownloadCutoff = DateTime.UtcNow - MinimumTemporaryDownloadAge;
    private readonly CancellationToken cancellation;
    private readonly List<MaintenanceLocation> locations = [];
    private readonly List<MaintenanceDownload> downloads = [];
    private readonly HashSet<string> measuredFiles = new(PathComparer);
    private readonly HashSet<string> measuredDirectories = new(PathComparer);
    private bool incomplete;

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
        string? distributionRoot = null;
        try
        {
            distributionRoot = MacBundleUpdate.NormalizeRoot(launcherDirectory);
            Add("Engine installation", "Files listed in the installed package inventory.", distributionRoot, row => MeasurePackage(row, distributionRoot), showMissing: true);
            Add("Engine update downloads", "Cached installers and temporary downloads.", UpdatePackageCache.DirectoryFor(distributionRoot), row => Tree(row, row.Path, file =>
            {
                if (PathComparer.Equals(file.DirectoryName, row.Path) && IsRemovableDownload(file.Name, file.Length, file.LastWriteTimeUtc, staleDownloadCutoff))
                {
                    downloads.Add(new(file.Name, file.Length, file.LastWriteTimeUtc));
                }
            }));
            AddDirectory("Engine update staging and backups", "Used to install or recover an update.", DistributionUpdateBackup.WorkPath(distributionRoot));
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            incomplete = true;
        }

        AddDirectory("Player saves", "Memoria saves, including FFVII saves and autosaves.", paths.Saves, showMissing: true);
        Add("Standalone checkpoint", null, Path.GetDirectoryName(paths.DefaultCheckpoint)!, row => MeasureFile(row, paths.DefaultCheckpoint));
        AddDirectory("Automatic update saves", "Game sessions preserved for restart.", updateSaves);

        string? configuredSettings = NormalizeOptional(settingsOverride);
        foreach (string directory in new[] { paths.Configuration, configuredSettings }.OfType<string>().Distinct(PathComparer))
        {
            Add("Settings", "Launcher and game preferences.", directory, row =>
            {
                foreach (string filename in SettingsFiles)
                {
                    MeasureFile(row, Path.Combine(row.Path, filename));
                }
                Tree(row, Path.Combine(row.Path, "achievements"));
            }, showMissing: PathComparer.Equals(directory, paths.Configuration));
            AddOriginalSaveBank(directory, "save-banks.json", "Original FFVIII saves");
            AddOriginalSaveBank(directory, "ff7-save-banks.json", "Original FFVII saves");
        }
        Add("Other user data", "Triple Triad practice and engine preferences.", paths.LegacyState, row =>
        {
            MeasureFile(row, Path.Combine(row.Path, "triple-triad-practice.json"));
            MeasureFile(row, Path.Combine(row.Path, "native-execution-stack.json"));
        });

        AddDirectory("Logs", "Launcher and game process logs, including graphics diagnostics.", paths.Logs, showMissing: true);
        AddDirectory("Fallback logs", null, Path.Combine(temporaryDirectory, "Memoria.FF8", "logs"));
        AddDirectory("Performance reports", null, paths.PerformanceReports);
        AddDirectory("Diagnostic reports", "Saved incident reports and attachments.", paths.Reports);
        AddDirectory("Pending diagnostic reports", "Reports and snapshots awaiting review.", ErrorIncident.PendingRoot(paths.Reports));
        AddDirectory("Update staging cache", null, paths.UpdateStaging);
        AddDirectory("Mod downloads and catalogs", null, Path.Combine(paths.Cache, "mod-library"));
        AddDirectory("Mod previews", null, Path.Combine(paths.Cache, "mod-previews"));
        AddDirectory("Resource extraction cache", "Temporary files used while the game is running.", Path.Combine(temporaryDirectory, "Memoria.FF8.Resources"));
        AddDirectory("Junction resource cache", "Temporary files used while the game is running.", Path.Combine(temporaryDirectory, "Memoria.FF8.Junction"));
        AddDirectory("World transfer snapshots", "Temporary data used when changing worlds.", Path.Combine(temporaryDirectory, "Memoria", "world-transfer"));

        if (OperatingSystem.IsWindows() || !string.IsNullOrWhiteSpace(extractionOverride))
        {
            string extraction = NormalizeOptional(extractionOverride) ?? Path.Combine(temporaryDirectory, ".net");
            AddDirectory("Extracted launcher runtimes", "Native libraries unpacked by the .NET launcher.", Path.Combine(extraction, "Memoria.Launcher"));
        }

        string managedMedia = MediaToolsInstallation.ManagedDirectory(paths);
        AddDirectory("Media tools", "FFmpeg and its supporting files.", managedMedia);
        string? configuredMedia = NormalizeOptional(mediaOverride);
        if (configuredMedia is not null && !PathComparer.Equals(managedMedia, configuredMedia))
        {
            Add("Configured media tools", "FFmpeg, FFprobe and files recorded by Memoria media setup.", configuredMedia, MeasureConfiguredMedia);
        }

        AddMods(paths, launcherDirectory, gameDirectories, configuredSettings, distributionRoot);
        AddDirectory("Other engine caches", null, paths.Cache, showMissing: true);
        foreach (string directory in new[] { paths.Configuration, paths.LegacyState }.Distinct(PathComparer))
        {
            AddDirectory("Other files in the Memoria data folder", null, directory);
        }
        MaintenanceLocation[] ordered = locations.OrderByDescending(location => location.Bytes).ThenBy(location => !location.CanOpen)
            .ThenBy(location => location.External).ThenBy(location => location.Name, StringComparer.CurrentCulture).ThenBy(location => location.Path, PathComparer).ToArray();
        return new(distributionRoot, ordered, downloads, incomplete || locations.Any(location => location.Incomplete));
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
                return;
            }
            using JsonDocument preferences = JsonDocument.Parse(stream);
            if (preferences.RootElement.ValueKind == JsonValueKind.Object
                && preferences.RootElement.TryGetProperty("OriginalDirectory", out JsonElement value) && value.ValueKind == JsonValueKind.String
                && NormalizeOptional(value.GetString()) is string directory)
            {
                if (ReadAttributes(directory) is { } bank && bank.HasFlag(FileAttributes.Directory))
                {
                    locations.Add(new(label, "Configured save bank outside the Memoria total.", directory, 0, true, false, External: true));
                }
            }
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            incomplete = true;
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
            Add("Installed mods", "Package folders and mod preferences.", root, row =>
            {
                foreach (string format in ModFormats)
                {
                    MeasureModFormat(row, format);
                }
                MeasureFile(row, Path.Combine(row.Path, "mods.ini"));
                MeasureFile(row, Path.Combine(row.Path, "DEMASTER_EXP.ini"));
                MeasureFile(row, Path.Combine(row.Path, "localization-stack.json"));
                MeasureFile(row, Path.Combine(row.Path, "Memoria", "memoria-settings.json"));
            }, showEmpty: true);
            string library = ModPackageInstaller.StateDirectoryFor(root);
            AddDirectory("Mod library downloads", null, Path.Combine(library, "official-downloads"));
            AddDirectory("Mod library manifests and rollbacks", "Install receipts, recovery files and transaction state.", library);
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

    private void AddDirectory(string name, string? description, string path, bool showMissing = false)
    {
        Add(name, description, path, row => Tree(row, row.Path), showMissing);
    }

    private void Add(string name, string? description, string path, Action<Location> measure, bool showMissing = false, bool showEmpty = false)
    {
        cancellation.ThrowIfCancellationRequested();
        Location row = new() { Path = path };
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
            locations.Add(new(name, description, row.Path, row.Bytes, canOpen, row.Incomplete));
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
        }
    }

    private void Tree(Location row, string path, Action<FileInfo>? observeFile = null)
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
                    observeFile?.Invoke(file);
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

    internal static MaintenanceCleanup RemoveDownloads(string root, IReadOnlyList<MaintenanceDownload> confirmed, CancellationToken cancellation = default)
    {
        int removed = 0;
        int skipped = 0;
        long bytes = 0;
        string cache = UpdatePackageCache.DirectoryFor(root);
        DateTime cutoff = DateTime.UtcNow - MinimumTemporaryDownloadAge;
        foreach (MaintenanceDownload download in confirmed.DistinctBy(item => item.Name, PathComparer))
        {
            cancellation.ThrowIfCancellationRequested();
            if (!IsRemovableDownload(download.Name, download.Bytes, download.LastWriteTimeUtc, cutoff))
            {
                skipped++;
                continue;
            }
            try
            {
                string path = Path.Combine(cache, download.Name);
                if (ReadAttributes(path) is { } attributes && !attributes.HasFlag(FileAttributes.Directory))
                {
                    FileInfo file = new(path);
                    if (file.Length == download.Bytes && file.LastWriteTimeUtc == download.LastWriteTimeUtc)
                    {
                        if (UpdatePackageCache.IsTemporaryDownload(file.Name))
                        {
                            // The launcher and installer share a per-installation mutex. Also
                            // skip old partials that still have a file handle held by a writer.
                            using FileStream probe = file.Open(FileMode.Open, FileAccess.Read, FileShare.None);
                        }
                        file.Delete();
                        bytes += download.Bytes;
                        removed++;
                        continue;
                    }
                }
                skipped++;
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                skipped++;
            }
        }
        return new(bytes, removed, skipped);
    }

    internal static string FormatGigabytes(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_000_000_000m:F2} GB");

    internal static string FormatBytes(long bytes)
    {
        return bytes switch
        {
            >= 1_000_000_000 => FormatGigabytes(bytes),
            >= 1_000_000 => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1_000_000m:F2} MB"),
            >= 1_000 => string.Create(CultureInfo.CurrentCulture, $"{bytes / 1_000m:F2} kB"),
            _ => string.Create(CultureInfo.CurrentCulture, $"{bytes:N0} B")
        };
    }

    private sealed class Location
    {
        internal required string Path { get; set; }
        internal long Bytes { get; set; }
        internal bool Incomplete { get; set; }
    }
}
