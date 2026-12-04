namespace Memoria.FF8.Platform;

internal static class AtomicFile
{
    public static void WriteAllBytes(string path, ReadOnlySpan<byte> content, bool flushToDisk = false)
    {
        string destination = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                stream.Write(content);
                if (flushToDisk)
                {
                    stream.Flush(true);
                }
            }
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(temporary, destination, true);
                    break;
                }
                catch (Exception exception) when (OperatingSystem.IsWindows() && attempt < 6 && exception is IOException or UnauthorizedAccessException && (exception.HResult & 0xFFFF) is 5 or 32 or 33 && !Directory.Exists(destination))
                {
                    // A concurrent replacement can briefly deny delete access to the destination.
                    Thread.Sleep(5 << attempt);
                }
            }
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
