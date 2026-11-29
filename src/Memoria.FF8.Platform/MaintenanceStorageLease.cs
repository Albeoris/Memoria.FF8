namespace Memoria.FF8.Platform;

/// <summary>Allows multiple game hosts to use player storage and excludes permanent maintenance changes.</summary>
public static class MaintenanceStorageLease
{
    public static IDisposable OpenGame()
    {
        return Open(ApplicationPaths.Current.Configuration, writer: false);
    }

    public static IDisposable BeginMaintenance()
    {
        return Open(ApplicationPaths.Current.Configuration, writer: true);
    }

    internal static FileStream Open(string directory, bool writer)
    {
        Directory.CreateDirectory(directory);
        RejectLink(directory);
        string path = Path.Combine(directory, "maintenance.lock");
        try
        {
            RejectLink(path);
        }
        catch (FileNotFoundException)
        {
            // The first participant creates the shared lock as part of opening it.
        }
        try
        {
            return writer
                ? new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
                : new(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
        }
        catch (IOException exception) when (IsLockConflict(exception))
        {
            throw new InvalidOperationException(writer
                ? "Close running Memoria games and other maintenance operations before changing storage."
                : "Wait until Memoria Maintenance finishes before starting the game.", exception);
        }
    }

    private static bool IsLockConflict(IOException exception)
    {
        int code = exception.HResult & 0xffff;
        // Darwin reports EWOULDBLOCK as 35 when another participant holds a conflicting lock.
        return code is 32 or 33 || !OperatingSystem.IsWindows() && code is 11 or 13 || OperatingSystem.IsMacOS() && code == 35;
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("The Memoria storage lock must be in an ordinary local directory.");
        }
    }
}
