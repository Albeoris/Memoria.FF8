using Memoria.FF8.Platform;

namespace Memoria.FF8.Media;

/// <summary>Identifies a local movie source version, including the container of an archive payload.</summary>
public sealed record MovieFileVersion(string Path, long Length, long ModifiedTicks)
{
    private VerifiedFileRevision? Revision { get; init; }
    internal bool IsVerified => Revision is not null;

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
        using FileStream stream = File.OpenRead(System.IO.Path.GetFullPath(path));
        return CaptureVerifiedFile(stream);
    }

    internal static MovieFileVersion CaptureVerifiedFile(FileStream stream)
    {
        VerifiedFileRevision revision = VerifiedFileRevision.Capture(stream);
        return new(stream.Name, revision.Length, revision.ModifiedTicks) { Revision = revision };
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

    internal static IOException Changed()
    {
        return new IOException("The movie source changed after its presentation metadata was prepared. Prepare the movie again before decoding.");
    }
}

/// <summary>Protects the exact file selected for one synchronous movie preparation and decoder handoff.</summary>
internal sealed class MovieFileRead : IDisposable
{
    private FileStream? stream;

    internal MovieFileRead(string path)
    {
        stream = File.OpenRead(System.IO.Path.GetFullPath(path));
        try
        {
            Version = MovieFileVersion.CaptureVerifiedFile(stream);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal MovieFileVersion Version { get; }

    internal void Validate(string path, MovieFileVersion version)
    {
        ObjectDisposedException.ThrowIf(stream is null, this);
        if (!string.Equals(System.IO.Path.GetFullPath(path), Version.Path, StringComparison.Ordinal) || version != Version)
        {
            throw MovieFileVersion.Changed();
        }
        // Windows FileShare.Read excludes writers and replacement throughout this scope.
        if (!OperatingSystem.IsWindows())
        {
            version.Validate();
        }
    }

    internal FileStream? MoveHandleToDecoder() => OperatingSystem.IsWindows() ? Interlocked.Exchange(ref stream, null) : null;

    public void Dispose() => Interlocked.Exchange(ref stream, null)?.Dispose();
}
