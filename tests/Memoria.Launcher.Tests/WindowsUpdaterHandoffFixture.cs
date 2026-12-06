using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime.Versioning;

namespace Memoria.Launcher.Tests;

[SupportedOSPlatform("windows")]
internal static class WindowsUpdaterHandoffFixture
{
    private const string Game = "Data/Memoria.FF8.exe";
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(60);

    internal static void Verify(string temporary, string distribution, PackageManifest verified)
    {
        string fixture = Directory.CreateDirectory(Path.Combine(temporary, "handoff")).FullName;
        string userRoot = Path.Combine(fixture, "user");
        string id = Guid.NewGuid().ToString("N");
        string workspace = Path.Combine(userRoot, "cache", "updates", "bootstrap-v2", id);
        string source = Directory.CreateDirectory(Path.Combine(workspace, "payload")).FullName;
        string destination = Directory.CreateDirectory(Path.Combine(fixture, "installed")).FullName;
        string extractedLauncher = PackageManifest.ResolvePath(distribution, PackageManifest.LauncherPath);
        string updater = PackageManifest.ResolvePath(source, PackageManifest.LauncherPath);
        // Reuse the published, already verified single-file runner. A small inventory avoids
        // installing a second complete copy of the large distribution during this probe.
        File.Move(extractedLauncher, updater);
        string oldBuild = new('a', 40);
        string newBuild = new('b', 40);
        WriteInventory(source, verified, newBuild, verified.Files.Single(file => file.Path == PackageManifest.LauncherPath),
            WriteFile(source, Game, "new engine"u8));
        WriteInventory(destination, verified, oldBuild,
            WriteFile(destination, PackageManifest.LauncherPath, "old launcher"u8),
            WriteFile(destination, Game, "old engine"u8));
        string save = Path.Combine(destination, "player.ffsave");
        File.WriteAllText(save, "pending save");
        UpdateResume resume = new(Path.Combine(fixture, "original game"), save);
        resume.Write(destination);

        Run(accept: false);
        Run(accept: true);

        void Run(bool accept)
        {
            string signals = Directory.CreateDirectory(Path.Combine(fixture, accept ? "accept" : "abort")).FullName;
            ProcessStartInfo parentStart = Start(signals);
            parentStart.Environment["MEMORIA_TEST_UPDATE_PARENT"] = destination;
            using Process parent = Process.Start(parentStart) ?? throw new IOException("Could not start the launcher process fixture.");
            Process? helper = null;
            try
            {
                WaitFor(() => File.Exists(Path.Combine(signals, "parent-ready")) || parent.HasExited);
                Assert.False(parent.HasExited);
                ProcessStartInfo helperStart = Start(signals);
                foreach (string value in new[] { TargetVersionUpdate.ApplyCommand, destination, "win-x64", newBuild, id,
                    parent.Id.ToString(CultureInfo.InvariantCulture), parent.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture) })
                {
                    helperStart.ArgumentList.Add(value);
                }
                helper = Process.Start(helperStart) ?? throw new IOException("Could not start the packaged target updater.");
                string ready = Path.Combine(workspace, "ready");
                WaitFor(() => File.Exists(ready) || helper.HasExited);
                Assert.True(File.Exists(ready), File.Exists(Path.Combine(workspace, "failure.txt")) ? File.ReadAllText(Path.Combine(workspace, "failure.txt")) : "The updater never became ready.");
                if (accept)
                {
                    File.WriteAllText(Path.Combine(workspace, "accepted"), "");
                }
                File.WriteAllText(Path.Combine(signals, "release-mutex"), "");
                WaitFor(() => File.Exists(Path.Combine(signals, "mutex-released")));
                // The old process has relinquished its mutex, but Windows still has its
                // installation file open. The updater must also wait for process exit.
                Assert.False(helper.WaitForExit(350));
                Assert.False(Directory.Exists(MacBundleUpdate.WorkPath(destination)));
                Assert.Equal(oldBuild, PackageManifest.Read(destination).BuildId);
                Assert.Equal("old engine", File.ReadAllText(Path.Combine(destination, Game)));
                File.WriteAllText(Path.Combine(signals, "exit-parent"), "");
                Assert.True(parent.WaitForExit((int)ProcessTimeout.TotalMilliseconds));
                Assert.Equal(0, parent.ExitCode);
                Assert.True(helper.WaitForExit((int)ProcessTimeout.TotalMilliseconds));
                Assert.Equal(0, helper.ExitCode);
                if (accept)
                {
                    string restart = Path.Combine(signals, "restarted");
                    WaitFor(() => File.Exists(restart));
                    Assert.Equal(newBuild, File.ReadAllText(restart));
                    Assert.Equal("new engine", File.ReadAllText(Path.Combine(destination, Game)));
                    Assert.Equal(resume, UpdateResume.Read(destination));
                    Assert.Equal("pending save", File.ReadAllText(save));
                    Assert.False(Directory.Exists(workspace));
                }
                else
                {
                    Assert.Equal(oldBuild, PackageManifest.Read(destination).BuildId);
                    Assert.False(Directory.Exists(MacBundleUpdate.WorkPath(destination)));
                    Assert.False(File.Exists(Path.Combine(workspace, "result.json")));
                    Assert.False(File.Exists(Path.Combine(signals, "restarted")));
                    File.Delete(ready);
                }
            }
            finally
            {
                Stop(helper);
                Stop(parent);
                helper?.Dispose();
            }
        }

        ProcessStartInfo Start(string signals)
        {
            ProcessStartInfo start = new(updater) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = source };
            start.Environment["DOTNET_STARTUP_HOOKS"] = typeof(WindowsUpdaterHandoffFixture).Assembly.Location;
            start.Environment["RECOMPLAUNCHER_DATA"] = userRoot;
            start.Environment.Remove("RECOMPLAUNCHER");
            start.Environment.Remove("MEMORIA_TEST_UPDATE_PARENT");
            start.Environment["MEMORIA_TEST_UPDATE_SIGNALS"] = signals;
            start.Environment["TEMP"] = fixture;
            start.Environment["TMP"] = fixture;
            return start;
        }
    }

    private static void WriteInventory(string root, PackageManifest verified, string build, params PackageFile[] files)
    {
        PackageManifest inventory = verified with { BuildId = build, Files = files, TransientFiles = [], RemoveFiles = [] };
        string path = PackageManifest.ResolvePath(root, PackageManifest.ManifestPath);
        File.WriteAllText(path, JsonSerializer.Serialize(inventory));
    }

    private static PackageFile WriteFile(string root, string relative, ReadOnlySpan<byte> contents)
    {
        string path = PackageManifest.ResolvePath(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, contents);
        return new(relative, contents.Length, Convert.ToHexString(SHA256.HashData(contents)));
    }

    private static void WaitFor(Func<bool> condition)
    {
        Assert.True(SpinWait.SpinUntil(condition, ProcessTimeout), "Timed out waiting for the packaged updater process.");
    }

    private static void Stop(Process? process)
    {
        if (process is { HasExited: false })
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
    }
}
