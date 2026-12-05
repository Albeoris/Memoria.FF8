using System.Diagnostics;
using Memoria.FF8.Platform;
using Memoria.Launcher;

namespace Memoria.FF8.Bootstrap;

internal static class NativeLauncher
{
    internal static async Task<int> RunAsync(string dataDirectory, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string applicationData = Path.TrimEndingDirectorySeparator(DistributionPaths.GetFullPath(dataDirectory));
        string root = DistributionUpdateBackup.GameDistributionRoot(applicationData);
        ProcessStartInfo start = ApplicationInstallation.CreateLauncherStartInfo(root);
        bool unixSession = !OperatingSystem.IsWindows();
        if (unixSession)
        {
            start = UnixHostProcess.Wrap(start);
        }
        using Process process = Process.Start(start) ?? throw new IOException("Could not start the Memoria launcher.");
        try
        {
            using IDisposable? owner = OwnedChildProcess.Attach(process, unixSession);
            await process.WaitForExitAsync(token);
            return process.ExitCode;
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
    }
}
