using System.Diagnostics;
using System.Security.Cryptography;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

/// <summary>Runs in the downloaded release, whose inventory and install layout it understands.</summary>
internal static class TargetVersionUpdate
{
    internal const string InstallCommand = "--install-update-v2";
    internal const string ApplyCommand = "--apply-update-v2";
    private const string LaunchSwitch = "--launch";
    private const string DesktopInstallScript = "Data/Desktop/install-desktop.sh";

    internal static void Run(string[] arguments)
    {
        if (!LauncherCapabilities.CanUpdate)
        {
            throw new InvalidOperationException("Automatic installation is unavailable in this launcher session.");
        }
        bool interactive = arguments[0] == ApplyCommand;
        if (arguments.Length < 4 || (interactive ? arguments.Length != 7 : arguments.Length > 4 && arguments[4] != LaunchSwitch) ||
            !Path.IsPathFullyQualified(arguments[1]))
        {
            throw new ArgumentException("Expected an absolute installation destination, runtime identifier and release build ID.");
        }
        string destination = MacBundleUpdate.NormalizeRoot(arguments[1]);
        string rid = arguments[2];
        string build = arguments[3];
        string source = MacBundleUpdate.NormalizeRoot(AppContext.BaseDirectory);
        PackageManifest incoming = ValidateSource(source, destination, rid, build);
        if (interactive)
        {
            UpdateBootstrapWorkspace.RunHandoff(source, destination, incoming, arguments[4], arguments[5], arguments[6]);
            return;
        }
        InstallWithLease(source, destination, incoming, TimeSpan.Zero);
        if (arguments.Length > 4)
        {
            LaunchInstalled(destination, incoming, arguments[5..]);
        }
    }

    internal static PackageManifest ValidateSource(string source, string destination, string rid, string build)
    {
        if (rid != ReleaseClient.CurrentRuntimeIdentifier || build.Length is not (40 or 64) || !build.All(Uri.IsHexDigit))
        {
            throw new InvalidDataException("The update does not identify this runtime and a valid release build.");
        }
        if (Path.GetDirectoryName(destination) is null || MaintenanceStorage.Within(source, destination) || MaintenanceStorage.Within(destination, source))
        {
            throw new ArgumentException("The destination must be separate from the extracted update package.");
        }
        bool mac = HostPlatforms.IsMacRuntime(rid);
        if (MacBundleUpdate.IsBundleRoot(source) != mac || MacBundleUpdate.IsBundleRoot(destination) != mac)
        {
            throw new InvalidDataException("The source and destination must match the package's platform layout.");
        }
        PackageManifest package = PackageManifest.Read(source);
        package.ValidateTarget(rid);
        if (!package.BuildId.Equals(build, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The extracted distribution does not match the selected release build.");
        }
        Verify(source, package);
        return package;
    }

    internal static void InstallWithLease(string source, string destination, PackageManifest incoming, TimeSpan wait, Action<string>? beforeInstall = null)
    {
        using Mutex mutex = new(false, UpdateInstaller.MutexName(destination));
        bool acquired;
        try
        {
            acquired = mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }
        if (!acquired)
        {
            throw new IOException("Close the current Memoria launcher before installing the update.");
        }
        try
        {
            using IDisposable gameLease = MaintenanceStorageLease.BeginMaintenance();
            Install(source, destination, incoming, beforeInstall);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    internal static void Install(string source, string destination, PackageManifest incoming, Action<string>? beforeInstall = null)
    {
        UpdateInstaller.RejectLinks(destination);
        UpdateInstaller.RejectLinks(MacBundleUpdate.WorkPath(destination));
        bool needsRecovery = UpdateInstaller.NeedsRecovery(destination);
        if (Directory.Exists(destination) || needsRecovery)
        {
            PackageManifest? previous = PackageManifest.LoadOptional(destination);
            // Loose installs replace their inventory atomically. A missing bundle can be
            // legitimate during recovery because the previous app has moved to its backup.
            if (previous is null && !(needsRecovery && MacBundleUpdate.IsBundleRoot(destination)))
            {
                throw new IOException("The destination already exists without a Memoria distribution inventory. Choose an unused directory.");
            }
            previous?.ValidateTarget(incoming.RuntimeIdentifier);
            if (needsRecovery)
            {
                UpdateInstaller.Recover(destination);
                previous = PackageManifest.Read(destination);
                previous.ValidateTarget(incoming.RuntimeIdentifier);
            }
            if (previous!.BuildId.Equals(incoming.BuildId, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            string work = UpdateInstaller.Prepare(destination);
            string stage = MacBundleUpdate.StagingPath(destination);
            string pending = Path.Combine(work, "copying");
            string copy = Path.Combine(pending, Path.GetFileName(stage));
            CopyPackage(source, copy, incoming);
            Directory.Move(copy, stage);
            Directory.Delete(pending);
            UpdateInstaller.Apply(destination, beforeInstall);
            return;
        }
        if (File.Exists(destination))
        {
            throw new IOException("A file already occupies the requested installation path.");
        }
        InstallNew(source, destination, incoming);
    }

    private static void InstallNew(string source, string destination, PackageManifest incoming)
    {
        string parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        UpdateInstaller.RejectLinks(parent);
        string stage = Path.Combine(parent, ".memoria-install-v2-" + Guid.NewGuid().ToString("N") + (MacBundleUpdate.IsBundleRoot(destination) ? ".app" : ""));
        try
        {
            CopyPackage(source, stage, incoming);
            Directory.Move(stage, destination);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                UpdateInstaller.ValidateCleanupTree(stage);
                Directory.Delete(stage, recursive: true);
            }
        }
    }

    private static void CopyPackage(string source, string stage, PackageManifest manifest)
    {
        UpdateInstaller.RejectLinks(stage);
        Directory.CreateDirectory(stage);
        IEnumerable<string> paths = manifest.Files.Select(file => file.Path).Append(PackageManifest.ManifestRelativePath(source));
        if (manifest.SchemaVersion == 3)
        {
            paths = paths.Append(MacCodeSigning.ResourceEnvelope);
        }
        foreach (string relative in paths)
        {
            string original = PackageManifest.ResolvePath(source, relative);
            string target = PackageManifest.ResolvePath(stage, relative);
            UpdateInstaller.RejectLinks(original);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(original, target);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(target, File.GetUnixFileMode(original));
            }
        }
        Verify(stage, manifest);
    }

    private static void Verify(string root, PackageManifest manifest)
    {
        if (MacBundleUpdate.IsBundleRoot(root))
        {
            MacBundleUpdate.VerifyExact(root, manifest);
        }
        else
        {
            PackageManifest.Verify(root, manifest);
        }
    }

    private static void LaunchInstalled(string destination, PackageManifest manifest, string[] arguments)
    {
        if (MacBundleUpdate.IsBundleRoot(destination))
        {
            MacBundleUpdate.VerifyExact(destination, manifest);
        }
        else
        {
            VerifyInstalledFile(destination, manifest, manifest.LauncherEntryPoint);
            if (OperatingSystem.IsLinux() && manifest.Files.Any(file => file.Path == DesktopInstallScript))
            {
                try
                {
                    string script = VerifyInstalledFile(destination, manifest, DesktopInstallScript);
                    ProcessStartInfo register = new("/bin/sh") { UseShellExecute = false, WorkingDirectory = destination };
                    register.ArgumentList.Add(script);
                    using Process process = Process.Start(register) ?? throw new IOException("Could not start desktop entry registration.");
                    process.WaitForExit();
                    if (process.ExitCode != 0)
                    {
                        throw new IOException("Desktop entry registration exited with code " + process.ExitCode);
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.ComponentModel.Win32Exception)
                {
                    Console.Error.WriteLine("Could not register the desktop entry. " + exception.Message);
                }
            }
        }
        using Process launched = Process.Start(CreateInstalledStartInfo(destination, manifest, arguments))
            ?? throw new IOException("The installation completed but its launcher did not start.");
    }

    internal static ProcessStartInfo CreateInstalledStartInfo(string destination, PackageManifest manifest, string[] arguments)
    {
        ProcessStartInfo start;
        if (MacBundleUpdate.IsBundleRoot(destination))
        {
            start = new("/usr/bin/open") { UseShellExecute = false, WorkingDirectory = destination };
            start.ArgumentList.Add("-a");
            start.ArgumentList.Add(destination);
            if (arguments.Length > 0)
            {
                start.ArgumentList.Add("--args");
            }
        }
        else
        {
            start = new(PackageManifest.ResolvePath(destination, manifest.LauncherEntryPoint)) { UseShellExecute = false, WorkingDirectory = destination };
        }
        foreach (string value in arguments)
        {
            start.ArgumentList.Add(value);
        }
        return start;
    }

    private static string VerifyInstalledFile(string destination, PackageManifest manifest, string relative)
    {
        PackageFile expected = manifest.GetInstalledFiles().Single(file => file.Path == relative);
        string path = PackageManifest.ResolvePath(destination, relative);
        UpdateInstaller.RejectLinks(path);
        using FileStream stream = File.OpenRead(path);
        if (stream.Length != expected.Size || !Convert.ToHexString(SHA256.HashData(stream)).Equals(expected.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The installed file does not match the verified archive: " + relative);
        }
        return path;
    }
}
