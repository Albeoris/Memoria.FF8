using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8;
using Memoria.FF8.Mods;

namespace Memoria.Launcher.Tests;

public sealed class MacBundleUpdateTests : IDisposable
{
    private readonly string directory = DistributionPaths.GetFullPath(Path.Combine(Path.GetTempPath(), "Memoria Mac bundle tests", Guid.NewGuid().ToString("N")));
    private static string HostMacRid => OperatingSystem.IsMacOS() ? ReleaseClient.CurrentRuntimeIdentifier : "osx-x64";
    private string Root => Path.Combine(directory, "Memoria.FF8.app");

    [Fact]
    public void FixedBundleLayoutNormalizesThePackagedLauncherDirectory()
    {
        Assert.Equal(Root, MacBundleUpdate.NormalizeRoot(Path.Combine(Root, "Contents", "MacOS")));
        Assert.Equal(Root, MacBundleUpdate.NormalizeRoot(Path.Combine(Root, "Contents", "Resources")));
        Assert.Equal(Root, MacBundleUpdate.NormalizeRoot(Root));
        Assert.Throws<InvalidDataException>(() => MacBundleUpdate.NormalizeRoot(Path.Combine(directory, "not-bundle", "Contents", "MacOS")));
        Assert.Throws<InvalidDataException>(() => MacBundleUpdate.NormalizeRoot(Path.Combine(directory, "not-bundle", "Contents", "Resources")));
        Assert.Equal(Path.Combine(directory, ".Memoria.FF8.app.memoria-update"), MacBundleUpdate.WorkPath(Root));
    }

    [Fact]
    public void ResumeIntentAndRestartEntrypointRemainOutsideAndInsideTheProperBundleBoundaries()
    {
        Prepare();
        string game = Path.Combine(directory, "game");
        string state = Path.Combine(directory, "game.ff8state");
        File.WriteAllText(state, "standalone state");
        new UpdateResume(game, state).Write(Root);
        Assert.False(UpdateResume.IntentPath(Root).StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        Assert.Equal(state, UpdateResume.Read(Root).SavePath);
        System.Diagnostics.ProcessStartInfo restart = UpdateInstaller.CreateRestartInfo(Root, recovery: false);
        Assert.Equal(Path.Combine(Root, "Contents", "MacOS", "Memoria.Launcher"), Path.GetFullPath(restart.FileName));
        Assert.Equal(["--resume-update"], restart.ArgumentList);
        Assert.Null(UpdateResume.TryDelete(Root));
    }

    [Theory]
    [InlineData("osx-x64")]
    [InlineData("osx-arm64")]
    public void WholeBundleSwapRetainsOriginalAndKeepsTransactionOutsideTheBundle(string rid)
    {
        Prepare(rid);
        if (OperatingSystem.IsMacOS() && rid != HostMacRid)
        {
            Assert.Throws<InvalidDataException>(() => UpdateInstaller.Apply(Root));
            Assert.Equal("old", PackageManifest.Read(Root).BuildId);
            return;
        }
        UpdateInstaller.Apply(Root);
        Assert.Equal("new", PackageManifest.Read(Root).BuildId);
        string backup = Path.Combine(MacBundleUpdate.WorkPath(Root), "backup.app");
        Assert.Equal("old", PackageManifest.Read(backup).BuildId);
        MacBundleUpdate.VerifyExact(Root, PackageManifest.Read(Root));
        Assert.False(UpdateInstaller.NeedsRecovery(Root));
        Assert.False(Directory.Exists(Path.Combine(Root, UpdateInstaller.WorkDirectory)));
    }

    [Fact]
    public void TargetVersionBundleSwapKeepsThePendingResumeIntentOutsideTheSignedBundle()
    {
        WriteBundle(Root, "old");
        string source = Path.Combine(directory, "Downloaded.app");
        WriteBundle(source, "new");
        string save = Path.Combine(directory, "pending.ff8save");
        File.WriteAllText(save, "pending standalone state");
        UpdateResume resume = new(Path.Combine(directory, "Original Game"), save);
        resume.Write(Root);

        TargetVersionUpdate.Install(source, Root, PackageManifest.Read(source));

        Assert.Equal("new", PackageManifest.Read(Root).BuildId);
        Assert.Equal(resume, UpdateResume.Read(Root));
        Assert.Equal("pending standalone state", File.ReadAllText(save));
        Assert.Equal(["--resume-update"], UpdateInstaller.CreateRestartInfo(Root, recovery: false).ArgumentList);
    }

    [Fact]
    public void DirectGameAdoptsArtworkFromTheCommittedBackupBundle()
    {
        const string artwork = "Contents/Resources/Data/BundledMods/Memoria/Girl Next Door/GirlNextDoor.png";
        WriteBundle(Root, "old", legacyArtwork: artwork);
        WriteBundle(MacBundleUpdate.StagingPath(Root), "new");
        UpdateInstaller.Apply(Root);
        string mods = Path.Combine(directory, "writable", "Mods");
        Directory.CreateDirectory(Path.GetDirectoryName(mods)!);
        using ModDirectoryResourceLease lease = ModDirectoryResourceLease.Acquire(mods, requestWriter: true);

        GirlNextDoorMigration.FromGame(Path.Combine(Root, "Contents/Resources/Data"), mods);

        Assert.Equal("legacy artwork", File.ReadAllText(Path.Combine(mods, "Memoria/Girl Next Door/GirlNextDoor.png")));
        Assert.Equal("legacy artwork", File.ReadAllText(Path.Combine(MacBundleUpdate.WorkPath(Root), "backup.app", artwork)));
        Assert.True(GirlNextDoorMigration.IsComplete(mods));
        MacBundleUpdate.VerifyExact(Root, PackageManifest.Read(Root));
    }

    [Theory]
    [InlineData("before-backup")]
    [InlineData("after-backup")]
    [InlineData("after-install")]
    public void InterruptedSwapRollsBackAnEntireBundle(string boundary)
    {
        Prepare();
        Assert.Throws<IOException>(() => UpdateInstaller.Apply(Root, phase =>
        {
            if (phase == boundary)
            {
                throw new IOException("Injected interruption");
            }
        }));
        Assert.Equal("old", PackageManifest.Read(Root).BuildId);
        MacBundleUpdate.VerifyExact(Root, PackageManifest.Read(Root));
        Assert.False(UpdateInstaller.NeedsRecovery(Root));
        UpdateInstaller.Recover(Root);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DurableJournalRecoversAfterProcessDeathBetweenRenames(bool installedNew)
    {
        Prepare();
        string work = MacBundleUpdate.WorkPath(Root);
        File.WriteAllText(Path.Combine(work, "bundle-journal.json"), JsonSerializer.Serialize(new MacBundleJournal(Root, "old", "new")));
        Directory.Move(Root, Path.Combine(work, "backup.app"));
        if (installedNew)
        {
            Directory.Move(MacBundleUpdate.StagingPath(Root), Root);
        }
        Assert.True(UpdateInstaller.NeedsRecovery(Root));
        UpdateInstaller.Recover(Root);
        Assert.Equal("old", PackageManifest.Read(Root).BuildId);
        Assert.False(UpdateInstaller.NeedsRecovery(Root));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("hash")]
    [InlineData("rid")]
    [InlineData("mode")]
    public void InvalidOrUnownedPayloadIsRejectedBeforeAnyBundleMove(string defect)
    {
        Prepare();
        string stage = MacBundleUpdate.StagingPath(Root);
        if (defect == "unknown")
        {
            File.WriteAllText(Path.Combine(Root, "Contents", "MacOS", "personal.txt"), "keep this");
        }
        else if (defect == "hash")
        {
            File.AppendAllText(Path.Combine(stage, "Contents", "Info.plist"), "tampered");
        }
        else
        {
            PackageManifest manifest = PackageManifest.Read(stage);
            manifest = defect == "rid" ? manifest with { RuntimeIdentifier = "linux-x64" } : manifest with { Files = manifest.Files.Select((file, index) => index == 0 ? file with { UnixMode = 511 } : file).ToArray() };
            File.WriteAllText(Path.Combine(stage, PackageManifest.MacManifestPath), JsonSerializer.Serialize(manifest));
        }
        Exception error = Record.Exception(() => UpdateInstaller.Apply(Root))!;
        Assert.True(error is IOException or InvalidDataException, error?.ToString());
        Assert.Equal("old", PackageManifest.Read(Root).BuildId);
        Assert.False(File.Exists(Path.Combine(MacBundleUpdate.WorkPath(Root), "bundle-journal.json")));
        if (defect == "unknown")
        {
            Assert.Equal("keep this", File.ReadAllText(Path.Combine(Root, "Contents", "MacOS", "personal.txt")));
        }
    }

    [Fact]
    public void DamagedIncomingBundleCannotPreventRestoringTheVerifiedOriginal()
    {
        Prepare();
        Assert.Throws<IOException>(() => UpdateInstaller.Apply(Root, phase =>
        {
            if (phase == "after-install")
            {
                File.WriteAllText(Path.Combine(Root, PackageManifest.MacManifestPath), "damaged descriptor");
                File.WriteAllText(Path.Combine(Root, "Contents", "MacOS", "personal.txt"), "retained user file");
                throw new IOException("Injected corruption after rename");
            }
        }));
        Assert.Equal("old", PackageManifest.Read(Root).BuildId);
        Assert.Equal("retained user file", File.ReadAllText(Path.Combine(MacBundleUpdate.StagingPath(Root), "Contents", "MacOS", "personal.txt")));
        Assert.Throws<InvalidDataException>(() => UpdateInstaller.Prepare(Root));
        Assert.True(File.Exists(Path.Combine(MacBundleUpdate.StagingPath(Root), "Contents", "MacOS", "personal.txt")));
    }

    [Fact]
    public void ForeignRecoveryJournalCannotMoveEitherBundle()
    {
        Prepare();
        File.WriteAllText(Path.Combine(MacBundleUpdate.WorkPath(Root), "bundle-journal.json"), JsonSerializer.Serialize(new MacBundleJournal(Path.Combine(directory, "other.app"), "old", "new")));
        Assert.Throws<InvalidDataException>(() => UpdateInstaller.Recover(Root));
        Assert.Equal("old", PackageManifest.Read(Root).BuildId);
        Assert.Equal("new", PackageManifest.Read(MacBundleUpdate.StagingPath(Root)).BuildId);
    }

    [Fact]
    public void MacArchiveStripsExactlyOneKnownBundlePrefixAndChecksInventory()
    {
        string source = Path.Combine(directory, "source.app");
        WriteBundle(source, "archive");
        string archive = Path.Combine(directory, "update.tar.gz");
        using (FileStream file = File.Create(archive))
        using (GZipStream gzip = new(file, CompressionMode.Compress))
        using (TarWriter writer = new(gzip, leaveOpen: false))
        {
            PackageManifest manifest = PackageManifest.Read(source);
            foreach (string path in manifest.Files.Select(file => file.Path).Append(PackageManifest.MacManifestPath))
            {
                byte[] bytes = File.ReadAllBytes(Path.Combine(source, path));
                PaxTarEntry entry = new(TarEntryType.RegularFile, "Memoria.FF8.app/" + path) { Mode = (UnixFileMode)(Path.GetFileName(path) is "Memoria.Launcher" or "Memoria.FF8" or "Memoria.FF8.Music" ? 493 : 420), DataStream = new MemoryStream(bytes) };
                writer.WriteEntry(entry);
                entry.DataStream.Dispose();
            }
        }
        string destination = Path.Combine(directory, "extracted.app");
        PackageManifest.Extract(archive, destination, HostMacRid);
        MacBundleUpdate.VerifyExact(destination, PackageManifest.Read(destination));
        Assert.Equal("archive", PackageManifest.Read(destination).BuildId);
        Assert.Throws<InvalidDataException>(() => PackageManifest.Extract(archive, Path.Combine(directory, "wrong"), "linux-x64"));
    }

    [Theory]
    [InlineData("osx-x64")]
    [InlineData("osx-arm64")]
    public void MacArchitecturesKeepMatchingBundlesAndRejectCrossArchitectureBeforeMoving(string rid)
    {
        WriteBundle(Root, "old", rid);
        string stage = MacBundleUpdate.StagingPath(Root);
        Directory.CreateDirectory(MacBundleUpdate.WorkPath(Root));
        WriteBundle(stage, "new", rid);
        if (OperatingSystem.IsMacOS() && rid != HostMacRid)
        {
            Assert.Throws<InvalidDataException>(() => MacBundleUpdate.ValidatePrepared(Root, PackageManifest.Read(stage)));
        }
        else
        {
            MacBundleUpdate.ValidatePrepared(Root, PackageManifest.Read(stage));
            MacBundleUpdate.VerifyExact(Root, PackageManifest.Read(Root));
        }
        string otherRid = rid == "osx-arm64" ? "osx-x64" : "osx-arm64";
        PackageManifest incoming = PackageManifest.Read(stage) with { RuntimeIdentifier = otherRid };
        File.WriteAllText(Path.Combine(stage, PackageManifest.MacManifestPath), JsonSerializer.Serialize(incoming));
        Assert.Throws<InvalidDataException>(() => UpdateInstaller.Apply(Root));
        Assert.Equal("old", PackageManifest.Read(Root).BuildId);
        Assert.Equal("new", PackageManifest.Read(stage).BuildId);
        Assert.False(File.Exists(Path.Combine(MacBundleUpdate.WorkPath(Root), "bundle-journal.json")));
    }

    [Fact]
    public void NativeHostReleaseSelectionAndUpdateCapabilityShareTheSupportedArchitectureContract()
    {
        Assert.Equal(Memoria.FF8.Platform.HostPlatforms.RuntimeIdentifier(Memoria.FF8.Platform.HostPlatforms.Current), ReleaseClient.CurrentRuntimeIdentifier);
        Assert.Equal(LauncherCapabilities.CanLaunchGame, LauncherCapabilities.CanUpdate);
    }

    private void Prepare(string? rid = null)
    {
        WriteBundle(Root, "old", rid);
        UpdateInstaller.Prepare(Root);
        WriteBundle(MacBundleUpdate.StagingPath(Root), "new", rid);
    }

    private static void WriteBundle(string root, string build, string? runtimeIdentifier = null, string? legacyArtwork = null)
    {
        Dictionary<string, string> files = new()
        {
            ["Contents/Info.plist"] = "plist " + build,
            ["Contents/MacOS/Memoria.Launcher"] = "launcher " + build,
            ["Contents/Resources/Memoria.Launcher"] = "helper " + build,
            ["Contents/Resources/Memoria.Launcher.dll"] = "runtime " + build,
            ["Contents/Resources/Data/Memoria.FF8"] = "bootstrap " + build,
            ["Contents/Resources/Data/audio-host/Memoria.FF8.Music"] = "music " + build
        };
        if (legacyArtwork is not null)
        {
            files.Add(legacyArtwork, "legacy artwork");
        }
        List<PackageFile> inventory = [];
        foreach ((string relative, string text) in files)
        {
            byte[] content = Encoding.UTF8.GetBytes(text);
            string path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, content);
            int mode = Path.GetFileName(path) is "Memoria.Launcher" or "Memoria.FF8" or "Memoria.FF8.Music" ? 493 : 420;
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, (UnixFileMode)mode);
            }
            inventory.Add(new PackageFile(relative, content.Length, Convert.ToHexString(SHA256.HashData(content)), mode));
        }
        PackageManifest manifest = new(2, build, "1.0", DateTimeOffset.UtcNow, inventory.ToArray()) { RuntimeIdentifier = runtimeIdentifier ?? HostMacRid };
        File.WriteAllText(Path.Combine(root, PackageManifest.MacManifestPath), JsonSerializer.Serialize(manifest));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
