using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Memoria.FF8;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.Launcher.Tests;

public sealed class MaintenanceStorageTests : IDisposable
{
    private readonly List<string> links = [];
    private readonly string directory = Path.Combine(DistributionPaths.GetFullPath(Path.GetTempPath()), "Memoria.Maintenance.Tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void MeasuresPackageAndOwnedRootsWithoutIncludingOriginalAssetsOrDoubleCountingNestedFolders()
    {
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        string game = Path.Combine(directory, "original game");
        string custom = Path.Combine(directory, "custom mods");
        string previous = Path.Combine(directory, "previous mods");
        string empty = Path.Combine(directory, "another game");
        string externalBank = Path.Combine(directory, "external bank");
        string settingsOverride = Path.Combine(directory, "settings override");
        string overrideMods = Path.Combine(directory, "override mods");
        string extraction = Path.Combine(directory, "bundle extraction");
        new LauncherSettings(game) { ModLocation = ModInstallationLocation.Custom, CustomModsDirectory = custom, PreviousCustomModsDirectories = [previous, Path.Combine(game, "Mods")] }
            .Save(paths.LauncherSettings);
        Write(Path.Combine(launcher, "Memoria.Launcher.exe"), 4);
        Write(Path.Combine(launcher, "Data", "Memoria.FF8.exe"), 6);
        string manifest = Path.Combine(launcher, "Data", "distribution.json");
        const string presentTransient = "Data/compatibility-present.dll";
        const string absentTransient = "Data/compatibility-absent.dll";
        Write(Path.Combine(launcher, presentTransient), 7);
        File.WriteAllText(manifest, JsonSerializer.Serialize(new PackageManifest(1, "synthetic", "1", DateTimeOffset.UnixEpoch,
            [new("Memoria.Launcher.exe", 4, new string('a', 64)), new("Data/Memoria.FF8.exe", 6, new string('b', 64)), new(presentTransient, 7, new string('c', 64)), new(absentTransient, 8, new string('d', 64))])
        {
            TransientFiles = [presentTransient, absentTransient]
        }));
        Write(Path.Combine(launcher, "Data", "unlisted.original"), 1000);
        Write(Path.Combine(game, "original.fs"), 1000);
        Write(Path.Combine(game, "Mods", "Memoria", "shape", "asset"), 9);
        Write(Path.Combine(custom, "Demastered", "textures", "texture"), 13);
        Write(Path.Combine(custom, "unrelated.bin"), 1000);
        Write(Path.Combine(custom, "Demastered", "unrelated.bin"), 1000);
        Write(Path.Combine(previous, "Junction", "mod.iroj"), 2);
        Write(Path.Combine(ModPackageInstaller.StateDirectoryFor(custom), "rollback", "old-mod"), 15);
        Write(Path.Combine(ModPackageInstaller.StateDirectoryFor(custom), "official-downloads", "mod"), 1);
        Directory.CreateDirectory(Path.Combine(empty, "Mods", "Memoria"));
        Write(Path.Combine(paths.Saves, "ff7", "slot.ffsave"), 14);
        Write(paths.DefaultCheckpoint, 12);
        Write(Path.Combine(updateSaves, "session", "auto-update.json"), 16);
        Write(Path.Combine(paths.Cache, "mod-library", "archive"), 17);
        Write(Path.Combine(paths.Cache, "mod-previews", "preview"), 18);
        Write(Path.Combine(paths.Cache, "other", "other"), 19);
        Write(Path.Combine(paths.Logs, "graphics", "host.log"), 20);
        Write(Path.Combine(paths.PerformanceReports, "capture.json"), 21);
        Write(Path.Combine(ErrorIncident.PendingRoot(paths.Reports), "crash", "save"), 22);
        Write(Path.Combine(paths.Configuration, "legacy-preference"), 23);
        Write(Path.Combine(settingsOverride, "ui-settings.json"), 25);
        string overrideLauncherSettings = Path.Combine(settingsOverride, "launcher.json");
        new LauncherSettings { ModLocation = ModInstallationLocation.Custom, CustomModsDirectory = overrideMods }.Save(overrideLauncherSettings);
        Write(Path.Combine(overrideMods, "Memoria", "mod", "owned"), 8);
        Write(Path.Combine(overrideMods, "unrelated.bin"), 1000);
        Write(Path.Combine(settingsOverride, "unrelated.bin"), 1000);
        Write(Path.Combine(externalBank, "slot1_save01.ff8"), 1000);
        string overridePreferences = Path.Combine(settingsOverride, "save-banks.json");
        File.WriteAllText(overridePreferences, JsonSerializer.Serialize(new { OriginalDirectory = externalBank }));
        Write(Path.Combine(temporary, "Memoria.FF8.Resources", "session", "resource"), 31);
        Write(Path.Combine(temporary, "Memoria.FF8.Junction", "session", "entry"), 32);
        Write(Path.Combine(extraction, "Memoria.Launcher", "build", "renderer"), 34);
        Write(Path.Combine(extraction, "OtherProgram", "build", "renderer"), 1000);
        Write(Path.Combine(MediaToolsInstallation.ManagedDirectory(paths), "ffmpeg"), 35);

        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [game, empty], updateSaves, temporary, settingsOverride, null, extraction, TestContext.Current.CancellationToken);

        Assert.False(report.Incomplete);
        Assert.Equal(new FileInfo(manifest).Length + 17, Row("Engine installation").Bytes);
        Assert.Equal(9 + 13 + 2 + 8, report.Locations.Where(location => location.Name == "Installed mods").Sum(location => location.Bytes));
        Assert.Contains(report.Locations, location => location.Name == "Installed mods" && location.Path == Path.Combine(empty, "Mods") && location.CanOpen && location.Bytes == 0);
        Assert.Contains(report.Locations, location => location.Name == "Installed mods" && location.Path == overrideMods && location.Bytes == 8);
        Assert.Equal(15, Row("Mod library manifests and rollbacks").Bytes);
        Assert.Equal(1, Row("Mod library downloads").Bytes);
        Assert.Equal(19, Row("Other engine caches").Bytes);
        Assert.Equal(23, Row("Other files in the Memoria data folder").Bytes);
        Assert.True(Row("Original FFVIII saves").External);
        Assert.Equal(0, Row("Original FFVIII saves").Bytes);
        long expected = new FileInfo(manifest).Length + new FileInfo(overridePreferences).Length + new FileInfo(paths.LauncherSettings).Length + new FileInfo(overrideLauncherSettings).Length;
        expected += 17 + 9 + 13 + 2 + 15 + 1 + 14 + 12 + 16 + 17 + 18 + 19 + 20 + 21 + 22 + 23 + 25 + 8 + 31 + 32 + 34 + 35;
        Assert.Equal(expected, report.TotalBytes);

        MaintenanceLocation Row(string name) => Assert.Single(report.Locations, location => location.Name == name);
    }

    [Theory]
    [InlineData(true, "recompdata", true)]
    [InlineData(false, "recompdata", true)]
    [InlineData(true, "Data", false)]
    public void ManagedLogCleanupOffersKnownLogsAndProtectsUnrelatedFiles(bool insideInstallation, string folder, bool eligible)
    {
        (_, string launcher, string temporary, string updateSaves) = CreateRoots();
        string managed = Path.Combine(insideInstallation ? launcher : directory, folder);
        ApplicationPaths paths = ApplicationPaths.Resolve(HostPlatforms.Current, directory, directory, variable => variable == "RECOMPLAUNCHER_DATA" ? managed : null);
        string attempt = Path.Combine(paths.Logs, $"Vulkan-{Guid.NewGuid():N}");
        string[] disposable = ["stdout.log", "ready.json", "failure.json", "restart.json", "result.json"];
        foreach (string receipt in disposable)
        {
            Write(Path.Combine(attempt, receipt), 1);
        }
        string crashLog = Path.Combine(attempt, "stderr.log");
        Write(crashLog, 1);
        string incident = Path.Combine(ErrorIncident.PendingRoot(paths.Reports), Guid.NewGuid().ToString("N"), "incident.json");
        Directory.CreateDirectory(Path.GetDirectoryName(incident)!);
        File.WriteAllText(incident, JsonSerializer.Serialize(new { LogPaths = new[] { crashLog } }));
        Write(Path.Combine(attempt, "player.json"), 1);
        Write(Path.Combine(attempt, "player.log"), 1);
        Write(Path.Combine(paths.Logs, "Vulkan-personal", "result.json"), 1);
        string launcherLog = $"game-20261205-201210-0000000-{Guid.NewGuid():N}.log";
        Write(Path.Combine(paths.Logs, launcherLog), 1);

        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);

        MaintenanceLocation logs = Assert.Single(report.Locations, location => location.Path == paths.Logs);
        string[] expected = eligible ? [.. disposable.Append(launcherLog).Order()] : [];
        Assert.Equal(expected, logs.Files.Where(file => file.CanDelete).Select(file => Path.GetFileName(file.Path)).Order());
    }

    [Fact]
    public void ClearsOnlyConfirmedUnchangedDownloadFilesAndPreservesUpdateRecovery()
    {
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        string cache = UpdatePackageCache.DirectoryFor(launcher);
        string complete = Path.Combine(cache, "package-41-10-" + new string('a', 64) + ".zip");
        string temp = Path.Combine(cache, $"download-{Guid.NewGuid():N}.tmp");
        string changed = Path.Combine(cache, "package-42-9-" + new string('b', 64) + ".tar.gz");
        string unrelated = Path.Combine(cache, "package-personal.zip");
        string truncated = Path.Combine(cache, "package-43-99-" + new string('c', 64) + ".zip");
        string nested = Path.Combine(cache, "nested", $"download-{Guid.NewGuid():N}.tmp");
        string backup = Path.Combine(DistributionUpdateBackup.WorkPath(launcher), Path.GetFileName(complete));
        Write(complete, 10);
        Write(temp, 8);
        File.SetLastWriteTimeUtc(temp, DateTime.UtcNow.AddDays(-2));
        string active = Path.Combine(cache, $"download-{Guid.NewGuid():N}.tmp");
        Write(active, 6);
        string opened = Path.Combine(cache, $"download-{Guid.NewGuid():N}.tmp");
        Write(opened, 12);
        File.SetLastWriteTimeUtc(opened, DateTime.UtcNow.AddDays(-2));
        Write(changed, 9);
        Write(unrelated, 7);
        Write(truncated, 4);
        Write(nested, 11);
        Write(backup, 16);
        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        MaintenanceLocation downloads = Assert.Single(report.Locations, location => location.Name == "Engine update downloads");
        MaintenanceFile[] selected = downloads.Files.Where(file => file.CanDelete).ToArray();
        Assert.Equal(4, selected.Length);
        Assert.Equal(67, downloads.Bytes);

        Write(changed, 10);
        string newer = Path.Combine(cache, $"download-{Guid.NewGuid():N}.tmp");
        Write(newer, 15);
        using FileStream writer = File.Open(opened, FileMode.Open, FileAccess.Write, FileShare.Read);
        MaintenanceReport current = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        MaintenanceFile forged = Assert.Single(current.Locations.Single(location => location.Name == "Engine update staging and backups").Files) with { CanDelete = true };
        MaintenanceDeletion cleanup = MaintenanceStorage.DeleteFiles(current, [.. selected, forged], () => { }, null, TestContext.Current.CancellationToken);

        Assert.Equal(18, cleanup.Bytes);
        Assert.Equal(2, cleanup.Removed);
        Assert.Equal(3, cleanup.Failures.Count);
        Assert.False(File.Exists(complete));
        Assert.False(File.Exists(temp));
        foreach (string path in new[] { changed, active, opened, unrelated, truncated, nested, backup, newer })
        {
            Assert.True(File.Exists(path), path);
        }
    }

    [Fact]
    public void OneBadPackageOrLinkedRootDoesNotHideStorageFromOtherLocations()
    {
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        string manifest = Path.Combine(launcher, "Data", "distribution.json");
        Directory.CreateDirectory(Path.GetDirectoryName(manifest)!);
        File.WriteAllText(manifest, "{invalid");
        Write(Path.Combine(paths.Logs, "game.log"), 51);
        string target = Path.Combine(directory, "outside");
        Write(Path.Combine(target, "outside.bin"), 1024);
        LinkDirectory(paths.Cache, target);

        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);

        Assert.True(report.Incomplete);
        Assert.Equal(51, report.TotalBytes);
        Assert.Contains(report.Locations, location => location.Name == "Engine installation" && location.Incomplete);
        Assert.Contains(report.Locations, location => location.Name == "Other engine caches" && location.Incomplete && !location.CanOpen);
        Assert.True(File.Exists(Path.Combine(target, "outside.bin")));
    }

    [Fact]
    public void DoesNotClearFilesIfTheDownloadFolderWasReplacedByALink()
    {
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        string cache = UpdatePackageCache.DirectoryFor(launcher);
        string filename = $"download-{Guid.NewGuid():N}.tmp";
        Write(Path.Combine(cache, filename), 8);
        File.SetLastWriteTimeUtc(Path.Combine(cache, filename), DateTime.UtcNow.AddDays(-2));
        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        string target = Path.Combine(directory, "moved-downloads");
        Directory.Move(cache, target);
        LinkDirectory(cache, target);

        MaintenanceFile selected = Assert.Single(report.Locations.SelectMany(location => location.Files), file => file.CanDelete);
        MaintenanceReport current = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        MaintenanceDeletion cleanup = MaintenanceStorage.DeleteFiles(current, [selected], () => { }, null, TestContext.Current.CancellationToken);

        Assert.Equal(0, cleanup.Removed);
        Assert.Single(cleanup.Failures);
        Assert.True(File.Exists(Path.Combine(target, filename)));
    }

    [Fact]
    public void ReviewKeepsSystemRecoveryAndConfiguredContentAndOnlyDeletesSelectedFiles()
    {
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        string mixed = Path.Combine(paths.LegacyState, "mixed");
        string untracked = Path.Combine(mixed, "old-art.bin");
        string another = Path.Combine(mixed, "keep.bin");
        string vm = Path.Combine(mixed, "ext4.vhdx");
        string configured = Path.Combine(mixed, "model-source", "asset");
        string ff9 = Path.Combine(mixed, "ff9", "StreamingAssets", "p0data7.bin");
        string recovery = Path.Combine(paths.LegacyState, "private-recovery", "archive");
        string journal = Path.Combine(paths.LegacyState, "replay-journals", "pending.json");
        string original = Path.Combine(paths.LegacyState, "original-bank", "slot1_save01.ff8");
        string save = Path.Combine(paths.Saves, "ff7", "slot-01.json");
        string unknownSave = Path.Combine(paths.Saves, "manual.ffsave");
        string index = Path.Combine(paths.Cache, "mod-library", "official-catalog", "catalog-v1.json");
        string log = Path.Combine(paths.Logs, "used.log");
        string incident = Path.Combine(ErrorIncident.PendingRoot(paths.Reports), "incident", "incident.json");
        foreach (string path in new[] { untracked, another, vm, configured, ff9, recovery, journal, original, save, unknownSave, paths.Ff9QuickSave, index, log, incident })
        {
            Write(path, 16);
        }
        new LauncherSettings { ModelSourceDirectory = Path.GetDirectoryName(configured), Ff9GameDirectory = Path.Combine(mixed, "ff9") }.Save(paths.LauncherSettings);
        File.WriteAllText(Path.Combine(paths.Configuration, "save-banks.json"), JsonSerializer.Serialize(new { OriginalDirectory = Path.GetDirectoryName(original) }));
        File.WriteAllText(incident, JsonSerializer.Serialize(new { LogPaths = new[] { log } }));

        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        MaintenanceFile[] eligible = report.Locations.SelectMany(location => location.Files).Where(file => file.CanDelete).ToArray();
        Assert.Equal(new[] { another, save, untracked }.Order(), eligible.Select(file => file.Path).Order());
        Assert.Equal(MaintenanceConsequence.Delete, eligible.Single(file => file.Path == save).Consequence);
        Assert.Equal(MaintenanceConsequence.Review, eligible.Single(file => file.Path == untracked).Consequence);

        string added = Path.Combine(mixed, "created-since-review");
        Write(added, 3);
        MaintenanceReport current = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        MaintenanceDeletion result = MaintenanceStorage.DeleteFiles(current, [eligible.Single(file => file.Path == untracked)], () => { }, null, TestContext.Current.CancellationToken);
        Assert.Equal(16, result.Bytes);
        Assert.Equal(1, result.Removed);
        Assert.Empty(result.Failures);
        Assert.False(File.Exists(untracked));
        foreach (string path in new[] { another, vm, configured, ff9, recovery, journal, original, save, unknownSave, paths.Ff9QuickSave, index, log, incident, added })
        {
            Assert.True(File.Exists(path), path);
        }
    }

    [Fact]
    public void ModReadGenerationCleanupRequiresTheWholeUnpinnedSnapshot()
    {
        CancellationToken cancellation = TestContext.Current.CancellationToken;
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        string game = Path.Combine(directory, "game");
        string mods = Path.Combine(game, "Mods");
        string state = ModPackageReadGenerations.DirectoryFor(mods);
        string origin = Path.Combine(mods, "Demaster", "active", "texture.png");
        string receipt = Path.Combine(ModPackageInstaller.StateDirectoryFor(mods), "receipts", "keep.json");
        Write(origin, 15);
        Write(receipt, 10);
        using ModPackageReadGenerations reader = new();
        string active;
        using (IDisposable lease = Assert.IsAssignableFrom<IDisposable>(ModDirectoryResourceLease.TryAcquireGenerationCapture(mods)))
        {
            active = reader.Resolve(mods, Path.GetDirectoryName(origin)!);
        }
        string orphan = Path.Combine(state, new string('A', 64));
        string orphanPayload = Path.Combine(orphan, "content", "mod", "texture.png");
        string pin = Path.Combine(orphan, "pin.lock");
        Write(orphanPayload, 12);
        Write(pin, 0);
        string writing = Path.Combine(state, "writing-" + Guid.NewGuid().ToString("N"));
        Write(Path.Combine(writing, "partial"), 2);

        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [game], updateSaves, temporary, null, null, null, cancellation);
        MaintenanceLocation cache = Assert.Single(report.Locations, location => location.Path == state);
        Assert.Equal(MaintenanceConsequence.Disposable, cache.Consequence);
        Assert.Equal(29, cache.Bytes);
        MaintenanceFile[] selected = cache.Files.Where(file => file.CanDelete).ToArray();
        Assert.Equal(3, selected.Length);
        Assert.Contains(cache.Files, file => file.Path == Path.Combine(active, "texture.png") && !file.CanDelete);
        Assert.DoesNotContain(report.Locations.Where(location => location.Consequence == MaintenanceConsequence.Protected).SelectMany(location => location.Files),
            file => MaintenanceStorage.Within(state, file.Path));

        MaintenanceDeletion partial = MaintenanceStorage.DeleteFiles(report, [selected.Single(file => file.Path == orphanPayload)], () => { }, null, cancellation);
        Assert.Single(partial.Failures);
        Assert.True(File.Exists(orphanPayload));

        using (FileStream held = File.OpenRead(pin))
        {
            MaintenanceDeletion busy = MaintenanceStorage.DeleteFiles(report, selected.Where(file => MaintenanceStorage.Within(orphan, file.Path)).ToArray(), () => { }, null, cancellation);
            Assert.Single(busy.Failures);
            Assert.True(File.Exists(orphanPayload));
        }

        MaintenanceDeletion cleanup = MaintenanceStorage.DeleteFiles(report, selected, () => { }, null, cancellation);
        Assert.Empty(cleanup.Failures);
        Assert.Equal(14, cleanup.Bytes);
        Assert.False(Directory.Exists(orphan));
        Assert.False(Directory.Exists(writing));
        Assert.True(File.Exists(Path.Combine(active, "texture.png")));
        Assert.True(File.Exists(origin));
        Assert.True(File.Exists(receipt));
        reader.Dispose();
        Assert.False(Directory.Exists(active));
    }

    [Fact]
    public void CompletedModDownloadsRequireAnIdleQueueAndUnchangedInstallIntent()
    {
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        string queue = Path.Combine(paths.Cache, "mod-library", "profile", "downloads");
        RemoteModEntry entry = new("source", Guid.NewGuid(), "A mod", "1");
        string completed = MakeJob(ModDownloadPhase.ReadyToInstall, install: false);
        string pending = MakeJob(ModDownloadPhase.ReadyToInstall, install: true);
        string unfinished = MakeJob(ModDownloadPhase.Paused, install: false);
        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        MaintenanceFile selected = Assert.Single(report.Locations.SelectMany(location => location.Files), file => file.CanDelete);
        Assert.Equal(completed, selected.Path);

        string queueLockPath = Path.Combine(queue, "queue.lock");
        using (FileStream locked = new(queueLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            MaintenanceDeletion busy = MaintenanceStorage.DeleteFiles(report, [selected], () => { }, null, TestContext.Current.CancellationToken);
            Assert.Equal(0, busy.Removed);
            Assert.Single(busy.Failures);
        }

        string jobPath = Path.Combine(Path.GetDirectoryName(completed)!, "job.json");
        DownloadJobSnapshot job = JsonSerializer.Deserialize<DownloadJobSnapshot>(File.ReadAllText(jobPath))!;
        File.WriteAllText(jobPath, JsonSerializer.Serialize(job with { InstallAfterDownload = true }));
        MaintenanceDeletion changed = MaintenanceStorage.DeleteFiles(report, [selected], () => { }, null, TestContext.Current.CancellationToken);
        Assert.Equal(0, changed.Removed);
        Assert.Single(changed.Failures);
        Assert.True(File.Exists(completed));
        File.WriteAllText(jobPath, JsonSerializer.Serialize(job));
        MaintenanceDeletion cleanup = MaintenanceStorage.DeleteFiles(report, [selected], () => { }, null, TestContext.Current.CancellationToken);
        Assert.Empty(cleanup.Failures);
        Assert.Equal(1, cleanup.Removed);
        Assert.False(File.Exists(completed));
        Assert.True(File.Exists(pending));
        Assert.True(File.Exists(unfinished));

        string MakeJob(ModDownloadPhase phase, bool install)
        {
            Guid id = Guid.NewGuid();
            string jobDirectory = Path.Combine(queue, id.ToString("N"));
            string archive = Path.Combine(jobDirectory, "package.download");
            Write(archive, 24);
            File.WriteAllText(Path.Combine(jobDirectory, "job.json"), JsonSerializer.Serialize(new DownloadJobSnapshot(id, entry, "profile", install, phase)
            {
                CompletedBytes = 24,
                ArchivePath = archive
            }));
            return archive;
        }
    }

    [Fact]
    public void OwnedOrphanStagingInsideAGameIsEligibleWhileNestedOriginalSavesStayProtected()
    {
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        string game = Path.Combine(directory, "game");
        string mods = Path.Combine(game, "Mods");
        string library = ModPackageInstaller.StateDirectoryFor(mods);
        string staging = Path.Combine(library, "transactions", Guid.NewGuid().ToString("N"));
        string unused = Path.Combine(staging, "previous", "mod-asset");
        string originals = Path.Combine(staging, "original-save-bank");
        string originalSave = Path.Combine(originals, "slot1_save01.ff8");
        Write(unused, 9);
        Write(originalSave, 10);
        Directory.CreateDirectory(paths.Configuration);
        File.WriteAllText(Path.Combine(paths.Configuration, "save-banks.json"), JsonSerializer.Serialize(new { OriginalDirectory = originals }));

        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [game], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        MaintenanceLocation orphan = Assert.Single(report.Locations, location => location.Name == "Unused mod installation files");
        Assert.Equal(unused, Assert.Single(orphan.Files, file => file.CanDelete).Path);
        Assert.Contains(orphan.Files, file => file.Path == originalSave && !file.CanDelete);
        MaintenanceFile selected = Assert.Single(orphan.Files, file => file.CanDelete);
        MaintenanceDeletion result = MaintenanceStorage.DeleteFiles(report, [selected], () => { }, null, TestContext.Current.CancellationToken);
        Assert.Equal(1, result.Removed);
        Assert.False(File.Exists(unused));
        Assert.True(File.Exists(originalSave));
    }

    [Fact]
    public void UnreadableRootMetadataDisablesUntrackedDeletion()
    {
        (ApplicationPaths paths, string launcher, string temporary, string updateSaves) = CreateRoots();
        Write(paths.LauncherSettings, 8);
        Write(Path.Combine(paths.Configuration, "untracked.bin"), 16);
        MaintenanceReport report = MaintenanceStorage.Scan(paths, launcher, [], updateSaves, temporary, null, null, null, TestContext.Current.CancellationToken);
        Assert.True(report.Incomplete);
        Assert.DoesNotContain(report.Locations.SelectMany(location => location.Files), file => file.Consequence == MaintenanceConsequence.Review && file.CanDelete);
    }

    [Fact]
    public void GameReadersAndMaintenanceMutuallyExcludeEachOtherForTheWholeOperation()
    {
        using (MaintenanceStorageLease.Open(directory, writer: false))
        using (MaintenanceStorageLease.Open(directory, writer: false))
        {
            Assert.Throws<InvalidOperationException>(() => MaintenanceStorageLease.Open(directory, writer: true));
        }
        using (MaintenanceStorageLease.Open(directory, writer: true))
        {
            Assert.Throws<InvalidOperationException>(() => MaintenanceStorageLease.Open(directory, writer: false));
            Assert.Throws<InvalidOperationException>(() => MaintenanceStorageLease.Open(directory, writer: true));
        }
        using FileStream reopenedGame = MaintenanceStorageLease.Open(directory, writer: false);
        Assert.True(reopenedGame.CanRead);
    }

    [Fact]
    public void GigabyteLabelsUseTheSameDecimalPointInOtherCultures()
    {
        CultureInfo oldCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            Assert.Equal("0.00 GB", MaintenanceStorage.FormatGigabytes(0));
            Assert.Equal("1.24 GB", MaintenanceStorage.FormatGigabytes(1_235_000_000));
        }
        finally
        {
            CultureInfo.CurrentCulture = oldCulture;
        }
    }

    private (ApplicationPaths Paths, string Launcher, string Temporary, string UpdateSaves) CreateRoots()
    {
        string config = Path.Combine(directory, "config");
        string state = Path.Combine(directory, "state");
        ApplicationPaths paths = new(config, Path.Combine(state, "saves"), Path.Combine(config, "cache"), Path.Combine(config, "logs"), state);
        string launcher = Directory.CreateDirectory(Path.Combine(directory, "launcher")).FullName;
        return (paths, launcher, Path.Combine(directory, "temporary"), Path.Combine(directory, "update-saves"));
    }

    private void LinkDirectory(string path, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(path, target);
            links.Add(path);
            return;
        }
        ProcessStartInfo start = new("cmd.exe")
        {
            Arguments = "/d /v:off /c mklink /J \"%MEMORIA_TEST_LINK%\" \"%MEMORIA_TEST_TARGET%\"",
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["MEMORIA_TEST_LINK"] = path;
        start.Environment["MEMORIA_TEST_TARGET"] = target;
        using Process process = Process.Start(start)!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, process.StandardError.ReadToEnd());
        links.Add(path);
    }

    private static void Write(string path, int bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
    }

    public void Dispose()
    {
        foreach (string link in links)
        {
            Directory.Delete(link);
        }
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

[CollectionDefinition("Maintenance navigation", DisableParallelization = true)]
public sealed class MaintenanceNavigationCollection : ICollectionFixture<LauncherHeadlessFixture>;

[Collection("Maintenance navigation")]
public sealed class MaintenanceNavigationTests(LauncherHeadlessFixture fixture)
{
    [Theory]
    [InlineData("en", "Maintenance")]
    [InlineData("ru", "Обслуживание")]
    public async Task SidebarRendersMaintenanceTitleAndStorageStatus(string language, string title)
    {
        await fixture.Session.Dispatch(() =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            string previousLanguage = Ui.Culture.Name;
            Window host = new();
            try
            {
                Ui.Initialize(language);
                LauncherWindow launcher = new();
                object? content = launcher.Content;
                launcher.Content = null;
                host.Content = content;
                host.Show();
                host.UpdateLayout();

                TabItem maintenance = Assert.Single(host.GetVisualDescendants().OfType<TabItem>(), item => item.Name == "MaintenanceTab");
                TextBlock[] labels = maintenance.GetVisualDescendants().OfType<TextBlock>().ToArray();
                Assert.Contains(labels, label => label.Text == title);
                Assert.Contains(labels, label => label.Name == "MaintenanceSidebarTotal" && !string.IsNullOrWhiteSpace(label.Text));
            }
            finally
            {
                host.Close();
                Ui.Initialize(previousLanguage);
            }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task SidebarTotalUpdatesWhileAnotherPageIsSelected()
    {
        await fixture.Session.Dispatch(() =>
        {
            LauncherWindow window = new();
            TabControl pages = Assert.Single(((Control)window.Content!).GetLogicalDescendants().OfType<TabControl>(), tab => tab.Items.OfType<TabItem>().Any(item => item.Name == "MaintenanceTab"));
            TabItem maintenance = Assert.Single(pages.Items.OfType<TabItem>(), tab => tab.Name == "MaintenanceTab");
            Assert.NotSame(maintenance, pages.SelectedItem);
            Assert.StartsWith("Maintenance, Calculating", AutomationProperties.GetName(maintenance));

            window.ShowMaintenanceReport(new([new("Player saves", null, "sample path", 1_234_000_000, true, false)], false));

            Assert.Equal($"Maintenance, {MaintenanceStorage.FormatGigabytes(1_234_000_000)}", AutomationProperties.GetName(maintenance));
            Assert.NotSame(maintenance, pages.SelectedItem);
            Assert.Contains(((Control)maintenance.Content!).GetLogicalDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "Open folder for Player saves");
        }, TestContext.Current.CancellationToken);
    }
}
