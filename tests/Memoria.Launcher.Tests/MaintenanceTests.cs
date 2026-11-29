using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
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
        Assert.Equal(4, report.Downloads.Count);
        Assert.Equal(67, Assert.Single(report.Locations, location => location.Name == "Engine update downloads").Bytes);

        Write(changed, 10);
        string newer = Path.Combine(cache, $"download-{Guid.NewGuid():N}.tmp");
        Write(newer, 15);
        using FileStream writer = File.Open(opened, FileMode.Open, FileAccess.Write, FileShare.Read);
        MaintenanceCleanup cleanup = MaintenanceStorage.RemoveDownloads(launcher, [.. report.Downloads, new("../" + Path.GetFileName(backup), 16, File.GetLastWriteTimeUtc(backup))], TestContext.Current.CancellationToken);

        Assert.Equal(new MaintenanceCleanup(18, 2, 3), cleanup);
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

        MaintenanceCleanup cleanup = MaintenanceStorage.RemoveDownloads(launcher, report.Downloads, TestContext.Current.CancellationToken);

        Assert.Equal(new MaintenanceCleanup(0, 0, 1), cleanup);
        Assert.True(File.Exists(Path.Combine(target, filename)));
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

public sealed class MaintenanceNavigationTests(LauncherHeadlessFixture fixture) : IClassFixture<LauncherHeadlessFixture>
{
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

            window.ShowMaintenanceReport(new(null, [new("Player saves", null, "sample path", 1_234_000_000, true, false)], [], false));

            Assert.Equal($"Maintenance, {MaintenanceStorage.FormatGigabytes(1_234_000_000)}", AutomationProperties.GetName(maintenance));
            Assert.NotSame(maintenance, pages.SelectedItem);
            Assert.Contains(((Control)maintenance.Content!).GetLogicalDescendants().OfType<Button>(), button => AutomationProperties.GetName(button) == "Open folder for Player saves");
        }, TestContext.Current.CancellationToken);
    }
}
