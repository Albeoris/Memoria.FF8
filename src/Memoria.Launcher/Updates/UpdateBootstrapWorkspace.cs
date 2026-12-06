using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Memoria.FF8.Platform;

namespace Memoria.Launcher;

/// <summary>Transfers a verified extraction from the current launcher to the downloaded updater.</summary>
internal sealed class UpdateBootstrapWorkspace : IDisposable
{
    internal const string FinishCommand = "--finish-update-v2";
    private const string Ready = "ready";
    private const string Accepted = "accepted";
    private const string Failure = "failure.txt";
    private const string Result = "result.json";
    private const string Payload = "payload";
    private const string RuntimeCache = "dotnet";
    private static readonly TimeSpan HandoffTimeout = TimeSpan.FromMinutes(3);
    private static string WorkspaceBase => Path.Combine(ApplicationPaths.Current.UpdateStaging, "bootstrap-v2");
    private readonly string id;
    private readonly string directory;
    private readonly string executable;
    private readonly UpdateRelease release;
    private Process? helper;
    private bool accepted;

    private sealed record Completion(string Installation, int ProcessId, long Started, string? Error);

    private UpdateBootstrapWorkspace(string id, string directory, string executable, UpdateRelease release)
    {
        this.id = id;
        this.directory = directory;
        this.executable = executable;
        this.release = release;
    }

    internal static UpdateBootstrapWorkspace Extract(string archive, UpdateRelease release, CancellationToken token, string? workspaceBase = null)
    {
        string id = Guid.NewGuid().ToString("N");
        string directory = WorkspacePath(id, workspaceBase);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(directory)!);
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(directory);
            }
            else
            {
                Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            string executable = UpdateBootstrapZip.Extract(archive, Path.Combine(directory, Payload), release, token);
            if (OperatingSystem.IsMacOS())
            {
                if (EnclosingBundle(directory, executable) is string bundle)
                {
                    MacCodeSigning.VerifyBundle(bundle);
                }
                else
                {
                    MacCodeSigning.VerifyExecutable(executable);
                }
            }
            return new(id, directory, executable, release);
        }
        catch
        {
            RemoveWorkspace(directory);
            throw;
        }
    }

    internal static string? EnclosingBundle(string workspace, string executable)
    {
        for (DirectoryInfo? ancestor = new FileInfo(executable).Directory; ancestor is not null && ancestor.FullName != workspace; ancestor = ancestor.Parent)
        {
            if (MacBundleUpdate.IsBundleRoot(ancestor.FullName))
            {
                return ancestor.FullName;
            }
        }
        return null;
    }

    internal ProcessStartInfo CreateStartInfo(string destination, int parentId, long parentStarted)
    {
        UpdateInstaller.RejectLinks(executable);
        ProcessStartInfo start = new(executable) { WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = false, CreateNoWindow = true };
        foreach (string value in new[] { TargetVersionUpdate.ApplyCommand, destination, release.RuntimeIdentifier, release.BuildId!, id,
            parentId.ToString(CultureInfo.InvariantCulture), parentStarted.ToString(CultureInfo.InvariantCulture) })
        {
            start.ArgumentList.Add(value);
        }
        start.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(directory, RuntimeCache);
        return start;
    }

    internal async Task StartAsync(string destination, CancellationToken token)
    {
        using Process parent = Process.GetCurrentProcess();
        helper = Process.Start(CreateStartInfo(destination, parent.Id, parent.StartTime.ToUniversalTime().Ticks))
            ?? throw new IOException("Could not start the downloaded updater.");
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(HandoffTimeout);
        try
        {
            while (!File.Exists(Path.Combine(directory, Ready)))
            {
                if (helper.HasExited)
                {
                    string path = Path.Combine(directory, Failure);
                    throw new IOException(File.Exists(path) ? File.ReadAllText(path) : "The downloaded updater exited before validating the package.");
                }
                await Task.Delay(100, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("The downloaded updater did not finish validating the package. No installation files have changed.");
        }
    }

    internal void Accept()
    {
        if (helper is null || helper.HasExited || !File.Exists(Path.Combine(directory, Ready)))
        {
            throw new IOException("The downloaded updater is no longer ready.");
        }
        using (FileStream marker = new(Path.Combine(directory, Accepted), FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            marker.Flush(flushToDisk: true);
        }
        accepted = true;
    }

    internal static void RunHandoff(string source, string destination, PackageManifest incoming, string id, string parentId, string parentStarted)
    {
        string directory = WorkspacePath(id);
        string payload = Path.Combine(directory, Payload);
        if (!MaintenanceStorage.Within(payload, source) ||
            !int.TryParse(parentId, NumberStyles.None, CultureInfo.InvariantCulture, out int pid) || pid <= 0 ||
            !long.TryParse(parentStarted, NumberStyles.None, CultureInfo.InvariantCulture, out long started) || started <= 0)
        {
            throw new InvalidDataException("The updater was started outside its verified extraction workspace.");
        }
        using Process? parent = OperatingSystem.IsLinux() ? null : FindProcess(pid, started);
        if (!OperatingSystem.IsLinux() && parent is null)
        {
            throw new IOException("The launcher exited before handing off the update.");
        }
        File.WriteAllText(Path.Combine(directory, Ready), string.Empty);
        Stopwatch timer = Stopwatch.StartNew();
        while (!File.Exists(Path.Combine(directory, Accepted)))
        {
            if ((parent is not null && parent.HasExited) || timer.Elapsed >= HandoffTimeout)
            {
                return;
            }
            Thread.Sleep(100);
        }
        string? failure = null;
        try
        {
            if (parent is not null && !parent.WaitForExit((int)HandoffTimeout.TotalMilliseconds))
            {
                throw new TimeoutException("The old launcher is still running. No installation files have changed.");
            }
            TargetVersionUpdate.InstallWithLease(source, destination, incoming, HandoffTimeout);
        }
        catch (Exception exception)
        {
            failure = exception.Message;
        }
        using Process self = Process.GetCurrentProcess();
        File.WriteAllText(Path.Combine(directory, Result), JsonSerializer.Serialize(new Completion(destination, self.Id, self.StartTime.ToUniversalTime().Ticks, failure)));
        if (Directory.Exists(destination) && !UpdateInstaller.NeedsRecovery(destination))
        {
            ProcessStartInfo restart = UpdateInstaller.CreateRestartInfo(destination, recovery: false);
            restart.ArgumentList.Insert(0, id);
            restart.ArgumentList.Insert(0, FinishCommand);
            restart.Environment.Remove("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
            using Process? next = Process.Start(restart);
        }
        if (failure is not null)
        {
            throw new IOException(failure);
        }
    }

    internal static void RecordStartupFailure(string[] arguments, Exception exception)
    {
        if (arguments is not [TargetVersionUpdate.ApplyCommand, _, _, _, string id, _, _])
        {
            return;
        }
        try
        {
            string directory = WorkspacePath(id);
            if (MaintenanceStorage.Within(Path.Combine(directory, Payload), DistributionPaths.GetFullPath(AppContext.BaseDirectory)))
            {
                File.WriteAllText(Path.Combine(directory, Failure), exception.Message);
            }
        }
        catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Console.Error.WriteLine(writeError.Message);
        }
    }

    internal static string? ReadCompletion(string root, string id)
    {
        string directory = WorkspacePath(id);
        string path = Path.Combine(directory, Result);
        UpdateInstaller.RejectLinks(path);
        if (!File.Exists(path) || new FileInfo(path).Length > 16 * 1024)
        {
            throw new InvalidDataException("The updater did not provide a valid completion receipt.");
        }
        Completion result = JsonSerializer.Deserialize<Completion>(File.ReadAllText(path)) ?? throw new InvalidDataException("The updater completion receipt is empty.");
        if (!PackageManifest.FileSystemComparer.Equals(result.Installation, root))
        {
            throw new InvalidDataException("The updater receipt belongs to a different installation.");
        }
        using Process? process = OperatingSystem.IsLinux() ? null : FindProcess(result.ProcessId, result.Started);
        if (process is null || process.WaitForExit(5000))
        {
            RemoveWorkspace(directory);
        }
        return result.Error;
    }

    private static Process? FindProcess(int pid, long started)
    {
        try
        {
            Process process = Process.GetProcessById(pid);
            if (process.StartTime.ToUniversalTime().Ticks == started)
            {
                return process;
            }
            process.Dispose();
        }
        catch (ArgumentException)
        {
        }
        return null;
    }

    private static string WorkspacePath(string id, string? workspaceBase = null)
    {
        if (!Guid.TryParseExact(id, "N", out _))
        {
            throw new ArgumentException("Invalid update workspace ID.");
        }
        string directory = Path.Combine(workspaceBase ?? WorkspaceBase, id);
        UpdateInstaller.RejectLinks(directory);
        return directory;
    }

    private static void RemoveWorkspace(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                UpdateInstaller.ValidateCleanupTree(directory);
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The update workspace could not be retired: " + exception.Message);
        }
    }

    public void Dispose()
    {
        using Process? process = helper;
        if (accepted)
        {
            return;
        }
        if (process is { HasExited: false })
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException) when (process.HasExited)
            {
                // The updater may exit between the status check and cancellation.
            }
            if (!process.WaitForExit(5000))
            {
                return;
            }
        }
        RemoveWorkspace(directory);
    }
}
