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
            File.Move(temporary, destination, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
