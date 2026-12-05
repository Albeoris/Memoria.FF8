using System.Diagnostics;
using Memoria.Launcher;

namespace Memoria.FF8.Platform;

public static class EngineUpdateStartup
{
    public static bool StartRecoveryIfNeeded(string applicationDataDirectory)
    {
        if (RecompLauncherEnvironment.IsActive)
        {
            return false;
        }
        string applicationData = Path.TrimEndingDirectorySeparator(DistributionPaths.GetFullPath(applicationDataDirectory));
        string root = DistributionUpdateBackup.GameDistributionRoot(applicationData);
        if (!DistributionUpdateBackup.NeedsRecovery(root))
        {
            return false;
        }
        using Process process = Process.Start(ApplicationInstallation.CreateLauncherStartInfo(root)) ?? throw new IOException("Could not start the launcher to recover the interrupted engine update.");
        return true;
    }
}
