using Memoria.FF8.Platform;

namespace Memoria.FF8.Media;

/// <summary>Identifies a local movie source version, including the container of an archive payload.</summary>
public sealed record MovieFileVersion(string Path, long Length, long ModifiedTicks)
{
    private VerifiedFileRevision? Revision { get; init; }

    public static MovieFileVersion? Capture(string source)
    {
        bool archive = source.StartsWith("subfile,", StringComparison.Ordinal);
        if (archive)
        {
            const string marker = ",:file:";
            int markerIndex = source.IndexOf(marker, StringComparison.Ordinal);
            if (markerIndex < 0)
            {
                throw new NotSupportedException("Movie archive sources require a local file payload.");
            }
            source = source[(markerIndex + marker.Length)..];
        }
        if (!archive && !File.Exists(source))
        {
            return null;
        }
        FileInfo file = new(source);
        return new MovieFileVersion(file.FullName, file.Length, file.LastWriteTimeUtc.Ticks);
    }

    internal static MovieFileVersion CaptureVerifiedFile(string path)
    {
        string fullPath = System.IO.Path.GetFullPath(path);
        using FileStream stream = File.OpenRead(fullPath);
        VerifiedFileRevision revision = VerifiedFileRevision.Capture(stream);
        return new(fullPath, revision.Length, revision.ModifiedTicks) { Revision = revision };
    }

    public void Validate()
    {
        if (Revision is not null)
        {
            if (CaptureVerifiedFile(Path) != this)
            {
                throw Changed();
            }
            return;
        }
        FileInfo file = new(Path);
        if (!file.Exists || file.Length != Length || file.LastWriteTimeUtc.Ticks != ModifiedTicks)
        {
            throw Changed();
        }
    }

    private static IOException Changed()
    {
        return new IOException("The movie source changed after its presentation metadata was prepared. Prepare the movie again before decoding.");
    }
}
