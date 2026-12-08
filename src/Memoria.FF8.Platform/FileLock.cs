namespace Memoria.FF8.Platform;

internal static class FileLock
{
    internal static bool IsConflict(IOException exception)
    {
        int code = exception.HResult & 0xffff;
        // Darwin reports EWOULDBLOCK as 35 when another participant holds a conflicting lock.
        return code is 32 or 33 || !OperatingSystem.IsWindows() && code is 11 or 13 || OperatingSystem.IsMacOS() && code == 35;
    }
}
