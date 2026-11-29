using System.Globalization;
using System.Text.Json;
using Memoria.FF8;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Microsoft.Win32;

namespace Memoria.Launcher;

internal enum MaintenanceConsequence { Protected, Disposable, Rebuildable, Review, Delete, Mods }
internal enum MaintenanceFileKind { Ordinary, EngineDownload, ModDownload, RetiredStaging, RemoteCatalog, InstalledMod }
internal sealed record MaintenanceFile(string Path, long Bytes, DateTime LastWriteTimeUtc, DateTime CreationTimeUtc, bool CanDelete, MaintenanceConsequence Consequence, MaintenanceFileKind Kind, string? Owner);
internal sealed record MaintenanceDeletion(long Bytes, int Removed, IReadOnlyList<string> Failures);
internal sealed record MaintenanceProgress(int Completed, string Message);

internal sealed partial class MaintenanceStorage
{
    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "wsl", "private-recovery", "replay-journals", "report-snapshots", "reports.pending", "world-transfer",
        "auto-update", "official-mod-notifications", "media-tools", "player-saves", "saves", "mods", "achievements",
        "installation", "original-resources", "user-resources"
    };

    private static readonly HashSet<string> ProtectedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".vhd", ".vhdx", ".vmdk", ".qcow", ".qcow2", ".vdi", ".avhd", ".avhdx", ".lock"
    };

    private void RegisterPendingReportFiles(string root)
    {
        Location row = new() { Path = root };
        VisitDirectory(row, root, entry =>
        {
            if (entry is DirectoryInfo directory && ReadSmallMetadata(Path.Combine(directory.FullName, "incident.json")) is { } incident)
            {
                using (incident)
                {
                    ProtectPathArray(incident.RootElement, "LogPaths", protectedRoots);
                }
            }
        });
        if (row.Incomplete)
        {
            incomplete = true;
            pendingReportInventoryIncomplete = true;
        }
    }

    private void RegisterConfiguredPaths(string directory)
    {
        try
        {
            JsonDocument? launcher = ReadSmallMetadata(Path.Combine(directory, "launcher.json"));
            using (launcher)
            {
                if (launcher is not null)
                {
                    foreach (string property in new[] { "ModelSourceDirectory" })
                    {
                        ProtectJsonPath(launcher.RootElement, property);
                    }
                    foreach (string property in new[] { "LastGameDirectory", "Ff7GameDirectory", "CustomModsDirectory" })
                    {
                        if (launcher.RootElement.TryGetProperty(property, out JsonElement element) && element.ValueKind == JsonValueKind.String && NormalizeOptional(element.GetString()) is string path)
                        {
                            if (property == "CustomModsDirectory")
                            {
                                modStorageRoots.Add(path);
                            }
                            else
                            {
                                gameRoots.Add(path);
                            }
                        }
                    }
                    ProtectPathArray(launcher.RootElement, "PreviousCustomModsDirectories", modStorageRoots);
                }
            }
            foreach (string file in new[] { "model-import-directory.txt", "model-export-directory.txt" })
            {
                string path = Path.Combine(directory, file);
                if (ReadAttributes(path) is not null)
                {
                    using FileStream stream = OpenSmallMetadata(path);
                    using StreamReader reader = new(stream);
                    AddProtectedPath(reader.ReadToEnd().Trim(), protectedRoots);
                }
            }
            using JsonDocument? textures = ReadSmallMetadata(Path.Combine(directory, "texture-tools.json"));
            if (textures is not null)
            {
                foreach (string property in new[] { "ExportDirectory", "ImportDirectory", "Destination" })
                {
                    ProtectJsonPath(textures.RootElement, property);
                }
                ProtectPathArray(textures.RootElement, "ImportFiles", protectedRoots);
            }
        }
        catch (Exception exception) when (IsStorageError(exception) || exception is InvalidOperationException)
        {
            protectionIncomplete = true;
            incomplete = true;
        }
    }

    private void ProtectJsonPath(JsonElement root, string property)
    {
        if (root.TryGetProperty(property, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
        {
            AddProtectedPath(element.GetString(), protectedRoots);
        }
    }

    private void ProtectPathArray(JsonElement root, string property, HashSet<string> collection)
    {
        if (root.TryGetProperty(property, out JsonElement element) && element.ValueKind != JsonValueKind.Null)
        {
            foreach (JsonElement path in element.EnumerateArray())
            {
                AddProtectedPath(path.GetString(), collection);
            }
        }
    }

    private void AddProtectedPath(string? path, HashSet<string> collection)
    {
        if (NormalizeOptional(path) is string normalized)
        {
            collection.Add(normalized);
        }
    }

    private static JsonDocument? ReadSmallMetadata(string path)
    {
        if (ReadAttributes(path) is null)
        {
            return null;
        }
        using FileStream input = OpenSmallMetadata(path);
        return JsonDocument.Parse(input);
    }

    private static FileStream OpenSmallMetadata(string path)
    {
        FileStream stream = File.OpenRead(path);
        if (stream.Length <= 4 * 1024 * 1024)
        {
            return stream;
        }
        stream.Dispose();
        throw new InvalidDataException("The storage metadata exceeds its supported size.");
    }

    private static bool HasProtectedExtension(string path) => ProtectedExtensions.Contains(Path.GetExtension(path));

    internal static void ValidateModSelection(IReadOnlyCollection<string> installed, IReadOnlyList<MaintenanceFile> selected)
    {
        HashSet<string> reviewed = new(selected.Select(file => file.Path), PathComparer);
        if (!reviewed.SetEquals(installed))
        {
            throw new IOException("The mod files changed after review.");
        }
        foreach (MaintenanceFile file in selected)
        {
            FileInfo current = new(file.Path);
            if (HasProtectedExtension(file.Path) || current.Length != file.Bytes || current.LastWriteTimeUtc != file.LastWriteTimeUtc || current.CreationTimeUtc != file.CreationTimeUtc)
            {
                throw new IOException("The mod files changed or include protected data.");
            }
        }
    }

    internal static bool Within(string directory, string path)
    {
        string relative = Path.GetRelativePath(directory, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private void RegisterProtectedPaths(ApplicationPaths paths, IReadOnlyList<string> games, string updateSaves, string? settingsOverride, string? mediaOverride, string? extractionOverride)
    {
        foreach (string path in games)
        {
            if (NormalizeOptional(path) is string full)
            {
                gameRoots.Add(full);
            }
        }
        foreach (string path in new[] { updateSaves, ErrorIncident.PendingRoot(paths.Reports), settingsOverride, mediaOverride, extractionOverride,
            Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_SOURCE_DIR"), Environment.GetEnvironmentVariable("MEMORIA_FF8_HOST_DIAGNOSTICS_DIRECTORY") }.OfType<string>())
        {
            if (NormalizeOptional(path) is string full && !PathComparer.Equals(full, Normalize(paths.Configuration)) && !PathComparer.Equals(full, Normalize(paths.LegacyState)))
            {
                protectedRoots.Add(full);
            }
        }
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using RegistryKey? distributions = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
                foreach (string id in distributions?.GetSubKeyNames() ?? [])
                {
                    using RegistryKey? entry = distributions!.OpenSubKey(id);
                    if (entry?.GetValue("BasePath") is string path && NormalizeOptional(path) is string full)
                    {
                        virtualMachineRoots.Add(full);
                    }
                }
            }
            catch (Exception exception) when (IsStorageError(exception))
            {
                protectionIncomplete = true;
                incomplete = true;
            }
        }
    }

    private bool IsProtectedFile(string path, string scope, MaintenanceConsequence consequence, MaintenanceFileKind kind)
    {
        if (HasProtectedExtension(path) || virtualMachineRoots.Any(root => Within(root, path)) ||
            protectedRoots.Any(root => Within(root, path)))
        {
            return true;
        }

        bool hasOwner = kind is MaintenanceFileKind.EngineDownload or MaintenanceFileKind.ModDownload or MaintenanceFileKind.RetiredStaging or MaintenanceFileKind.InstalledMod;
        if (gameRoots.Any(root => Within(root, path) && (!hasOwner || Within(scope, root))) ||
            modStorageRoots.Any(root => Within(root, path) && (!hasOwner || Within(scope, root) &&
                !((kind is MaintenanceFileKind.InstalledMod or MaintenanceFileKind.RetiredStaging) && PathComparer.Equals(scope, root)))))
        {
            return true;
        }
        if (consequence == MaintenanceConsequence.Review)
        {
            return protectionIncomplete ||
                path.Split(Path.DirectorySeparatorChar).Any(ProtectedNames.Contains) ||
                Path.GetFileName(path).Contains("checkpoint", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(path).Contains("recovery", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(path).Contains("replay", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(path).Contains("journal", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(path).Equals(".ffsave", StringComparison.OrdinalIgnoreCase) ||
                Path.GetExtension(path).Equals(".ff8save", StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    private bool IsLog(FileInfo file)
    {
        return !pendingReportInventoryIncomplete && (file.Extension.Equals(".log", StringComparison.OrdinalIgnoreCase) ||
            file.DirectoryName is not null && file.DirectoryName.Split(Path.DirectorySeparatorChar).Contains("graphics", StringComparer.OrdinalIgnoreCase) &&
            file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPlayerSave(string root, FileInfo file)
    {
        if (!PathComparer.Equals(file.DirectoryName, Normalize(root)) && !PathComparer.Equals(file.DirectoryName, Normalize(Path.Combine(root, "ff7"))))
        {
            return false;
        }
        if (!file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        string name = Path.GetFileNameWithoutExtension(file.Name);
        if (name.Equals("quick", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        foreach (string prefix in new[] { "slot-", "quick-", "autosave-location-", "autosave-interval-" })
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                int.TryParse(name.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int slot) && slot > 0 &&
                (prefix == "slot-" ? slot <= 100 && name.Length == prefix.Length + (slot == 100 ? 3 : 2) : name.Length == prefix.Length + 10))
            {
                return true;
            }
        }
        return false;
    }

    private void AddModLibraryCache(string library)
    {
        Location row = new() { Path = library };
        VisitDirectory(row, library, entry =>
        {
            if (entry is DirectoryInfo directory)
            {
                string catalog = Path.Combine(directory.FullName, "catalog");
                AddDirectory("Junction catalog cache", "Memoria downloads this catalog again when it refreshes. Offline browsing may be unavailable until then.", catalog,
                    consequence: MaintenanceConsequence.Rebuildable, eligible: file => PathComparer.Equals(file.DirectoryName, catalog) && RemoteModCatalogCoordinator.IsRebuildableCacheFile(file.Name), kind: MaintenanceFileKind.RemoteCatalog);
                foreach (string name in new[] { "downloads", "official-downloads" })
                {
                    AddModDownloads(Path.Combine(directory.FullName, name), "Mod package downloads");
                }
            }
        });
        incomplete |= row.Incomplete;
        AddDirectory("Mod catalogs and download records", "Catalogs preserve verified release metadata. Queue records and unfinished downloads retain progress.", library);
    }

    private void AddModDownloads(string directory, string name)
    {
        Add(name, "Completed downloads can be downloaded again while their sources are available. Clearing them removes the offline copies.", directory,
            row => Tree(row, row.Path), consequence: MaintenanceConsequence.Disposable,
            eligible: file => IsCachedModDownload(file, directory), kind: MaintenanceFileKind.ModDownload, owner: directory);
    }

    private static bool IsCachedModDownload(FileInfo file, string queue)
    {
        if (file.Name != "package.download" || file.Length == 0 || file.DirectoryName is not string jobDirectory ||
            !PathComparer.Equals(Path.GetDirectoryName(jobDirectory), Normalize(queue)) ||
            !Guid.TryParseExact(Path.GetFileName(jobDirectory), "N", out Guid id))
        {
            return false;
        }
        string jobPath = Path.Combine(jobDirectory, "job.json");
        if (ReadAttributes(jobPath) is not { } attributes || attributes.HasFlag(FileAttributes.Directory))
        {
            return false;
        }
        using FileStream input = File.OpenRead(jobPath);
        if (input.Length > 1024 * 1024)
        {
            return false;
        }
        DownloadJobSnapshot? job = JsonSerializer.Deserialize<DownloadJobSnapshot>(input);
        return job is { SchemaVersion: 1, Phase: ModDownloadPhase.ReadyToInstall, InstallAfterDownload: false } &&
            job.JobId == id && job.CompletedBytes == file.Length && PathComparer.Equals(job.ArchivePath, file.FullName);
    }

    private void AddRetiredStaging(string root, string library)
    {
        try
        {
            IReadOnlyList<string> retired = ModPackageInstaller.InspectRetiredStaging(root);
            Add("Unused mod installation files", "Old preparations and rollbacks that no installation or recovery operation owns.", library, row =>
            {
                foreach (string directory in retired)
                {
                    Tree(row, directory);
                }
            }, consequence: MaintenanceConsequence.Disposable, kind: MaintenanceFileKind.RetiredStaging, owner: root);
        }
        catch (Exception exception) when (IsStorageError(exception))
        {
            if (Directory.Exists(library))
            {
                incomplete = true;
            }
        }
    }

    internal static MaintenanceDeletion DeleteFiles(MaintenanceReport current, IReadOnlyCollection<MaintenanceFile> reviewed, Action checkIdle, IProgress<MaintenanceProgress>? progress, CancellationToken cancellation, IReadOnlyCollection<string>? reviewedFolders = null)
    {
        Dictionary<string, (MaintenanceFile File, MaintenanceLocation Location)> allowed = new(PathComparer);
        foreach (MaintenanceLocation location in current.Locations)
        {
            foreach (MaintenanceFile file in location.Files.Where(file => file.CanDelete && file.Consequence != MaintenanceConsequence.Mods))
            {
                allowed.Add(file.Path, (file, location));
            }
        }

        List<string> failures = [];
        HashSet<string> emptyFolderCandidates = new(PathComparer);
        long bytes = 0;
        int removed = 0;
        int completed = 0;
        foreach (IGrouping<MaintenanceLocation?, MaintenanceFile> selection in reviewed.DistinctBy(file => file.Path, PathComparer)
            .GroupBy(file => allowed.TryGetValue(file.Path, out var currentFile) && currentFile.File == file ? currentFile.Location : null))
        {
            cancellation.ThrowIfCancellationRequested();
            if (selection.Key is not { } location)
            {
                failures.AddRange(selection.Select(file => $"{file.Path}: changed or is no longer eligible."));
                completed += selection.Count();
                continue;
            }
            string message = $"Removing selected files from {location.Name}…";
            int groupEnd = completed + selection.Count();
            try
            {
                checkIdle();
            }
            catch (InvalidOperationException exception)
            {
                failures.Add(exception.Message);
                break;
            }
            progress?.Report(new(completed, message));
            try
            {
                if (selection.First().Kind == MaintenanceFileKind.RetiredStaging)
                {
                    foreach (IGrouping<string, MaintenanceFile> staging in selection.GroupBy(file => StagingDirectory(location.Path, file.Path), PathComparer))
                    {
                        try
                        {
                            ModPackageInstaller.WithRetiredStaging(staging.First().Owner!, staging.Key, () => DeleteSelection(staging, staging.Key));
                        }
                        catch (Exception exception) when (IsStorageError(exception) || exception is InvalidOperationException)
                        {
                            failures.Add($"{staging.Key}: {exception.Message}");
                        }
                    }
                }
                else if (selection.First().Kind == MaintenanceFileKind.ModDownload && selection.First().Owner is string queue)
                {
                    string lockPath = Path.Combine(queue, "queue.lock");
                    ReadAttributes(lockPath);
                    using FileStream queueLock = new(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    DeleteSelection(selection);
                }
                else
                {
                    DeleteSelection(selection);
                }
            }
            catch (Exception exception) when (IsStorageError(exception) || exception is InvalidOperationException)
            {
                failures.Add($"{location.Path}: {exception.Message}");
            }

            completed = groupEnd;
            progress?.Report(new(completed, message));

            void DeleteSelection(IEnumerable<MaintenanceFile> files, string? stagingRoot = null)
            {
                HashSet<string>? emptyStagingFolders = stagingRoot is null ? null : new(PathComparer);
                // Compare the original selection again with the live file while excluding other readers and writers.
                foreach (MaintenanceFile selected in files)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (completed % 128 == 0)
                    {
                        checkIdle();
                        progress?.Report(new(completed, message));
                    }
                    completed++;
                    try
                    {
                        if (ReadAttributes(selected.Path) is not { } attributes || attributes.HasFlag(FileAttributes.Directory))
                        {
                            throw new IOException("The file disappeared or changed type.");
                        }
                        FileInfo file = new(selected.Path);
                        if (selected.Kind == MaintenanceFileKind.ModDownload && !IsCachedModDownload(file, selected.Owner!))
                        {
                            throw new IOException("The download is no longer eligible.");
                        }
                        // Windows requires delete sharing to remove the open file. Unix permits unlink under an exclusive lock.
                        FileShare share = OperatingSystem.IsWindows() ? FileShare.Delete : FileShare.None;
                        using FileStream handle = file.Open(FileMode.Open, FileAccess.Read, share);
                        file.Refresh();
                        if (handle.Length != selected.Bytes || file.LastWriteTimeUtc != selected.LastWriteTimeUtc || file.CreationTimeUtc != selected.CreationTimeUtc)
                        {
                            throw new IOException("The file changed after review.");
                        }
                        ReadAttributes(file.FullName);
                        file.Delete();
                        bytes += selected.Bytes;
                        removed++;
                        if (stagingRoot is not null)
                        {
                            for (string? parent = file.DirectoryName; parent is not null && Within(stagingRoot, parent); parent = Path.GetDirectoryName(parent))
                            {
                                emptyStagingFolders!.Add(parent);
                            }
                        }
                        if (selected.Consequence == MaintenanceConsequence.Review && reviewedFolders is { Count: > 0 })
                        {
                            for (string? parent = file.DirectoryName; parent is not null && !PathComparer.Equals(parent, location.Path) &&
                                reviewedFolders.Any(folder => Within(folder, parent)); parent = Path.GetDirectoryName(parent))
                            {
                                emptyFolderCandidates.Add(parent);
                            }
                        }
                    }
                    catch (Exception exception) when (IsStorageError(exception))
                    {
                        failures.Add($"{selected.Path}: {exception.Message}");
                    }
                }
                if (emptyStagingFolders is not null)
                {
                    RemoveEmptyFolders(emptyStagingFolders);
                }
            }
        }
        RemoveEmptyFolders(emptyFolderCandidates);
        return new(bytes, removed, failures);

        void RemoveEmptyFolders(IEnumerable<string> folders)
        {
            foreach (string directory in folders.OrderByDescending(path => path.Length))
            {
                cancellation.ThrowIfCancellationRequested();
                try
                {
                    if (ReadAttributes(directory) is { } attributes && attributes.HasFlag(FileAttributes.Directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                    }
                }
                catch (Exception exception) when (IsStorageError(exception))
                {
                    failures.Add($"{directory}: {exception.Message}");
                }
            }
        }
    }

    private static string StagingDirectory(string root, string file)
    {
        string[] parts = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar);
        return Path.Combine(root, parts[0], parts[1]);
    }
}
