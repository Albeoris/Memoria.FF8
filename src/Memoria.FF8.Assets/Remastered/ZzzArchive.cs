using System.Collections.ObjectModel;
using System.Text;
using Memoria.FF8.Platform;
using Microsoft.Win32.SafeHandles;

namespace Memoria.FF8.Assets.Remastered;

public sealed record ZzzArchiveEntry(string Path, long Offset, long Length);

/// <summary>Reads the Remastered ZZZ index and opens independent, bounded entry streams.</summary>
public sealed class ZzzArchive : IDisposable
{
    private const int RetainedIndexLimit = 4;
    private const long RetainedIndexByteLimit = 4L * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly object IndexGate = new();
    private static readonly Dictionary<VerifiedFileRevision, (WeakReference<ArchiveBacking> Backing, long Bytes)> RetainedIndexes = [];
    private static readonly LinkedList<VerifiedFileRevision> IndexOrder = new();
    private static long retainedIndexBytes;
    private readonly object ownerGate = new();
    private ArchiveBacking? archive;

    public ZzzArchive(string path)
    {
        FileStream file = new(System.IO.Path.GetFullPath(path), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            archive = SelectBacking(file);
            Entries = archive.Entries;
            if (!ReferenceEquals(archive.Handle, file.SafeFileHandle))
            {
                file.Dispose();
            }
        }
        catch
        {
            if (archive is { } backing)
            {
                backing.Release();
            }
            file.Dispose();
            throw;
        }
    }

    private static ArchiveBacking SelectBacking(FileStream file)
    {
        // Consider metadata only while the matching file is pinned read-only by a live owner.
        // A rapid in-place rewrite between owners can preserve both Windows timestamps.
        if (VerifiedFileRevision.CaptureMetadata(file) is not { } revision)
        {
            return new ArchiveBacking(file, ReadIndex(file));
        }
        lock (IndexGate)
        {
            if (TryRetainBacking(revision) is { } existing)
            {
                return existing;
            }
        }
        IReadOnlyDictionary<string, ZzzArchiveEntry> index = ReadIndex(file);
        if (VerifiedFileRevision.CaptureMetadata(file) != revision)
        {
            throw new IOException("The ZZZ archive changed while its index was being read.");
        }
        long bytes = file.Position;
        if (bytes > RetainedIndexByteLimit)
        {
            return new ArchiveBacking(file, index);
        }
        lock (IndexGate)
        {
            if (TryRetainBacking(revision) is { } existing)
            {
                return existing;
            }
            while (IndexOrder.Count == RetainedIndexLimit || retainedIndexBytes + bytes > RetainedIndexByteLimit)
            {
                VerifiedFileRevision oldest = IndexOrder.First!.Value;
                retainedIndexBytes -= RetainedIndexes[oldest].Bytes;
                RetainedIndexes.Remove(oldest);
                IndexOrder.RemoveFirst();
            }
            ArchiveBacking backing = new(file, index);
            RetainedIndexes.Add(revision, (new(backing), bytes));
            IndexOrder.AddLast(revision);
            retainedIndexBytes += bytes;
            return backing;
        }
    }

    private static ArchiveBacking? TryRetainBacking(VerifiedFileRevision revision)
    {
        if (!RetainedIndexes.TryGetValue(revision, out var cached))
        {
            return null;
        }
        if (cached.Backing.TryGetTarget(out ArchiveBacking? backing) && backing.TryRetain())
        {
            return backing;
        }
        RetainedIndexes.Remove(revision);
        IndexOrder.Remove(revision);
        retainedIndexBytes -= cached.Bytes;
        return null;
    }

    private static IReadOnlyDictionary<string, ZzzArchiveEntry> ReadIndex(FileStream archive)
    {
        using BinaryReader reader = new(archive, StrictUtf8, true);
        RequireRemaining(archive, 4);
        uint count = reader.ReadUInt32();
        if (count > int.MaxValue || count > (ulong)(archive.Length - archive.Position) / 17)
        {
            throw new InvalidDataException("ZZZ entry count exceeds the index bounds.");
        }
        Dictionary<string, ZzzArchiveEntry> entries = new(StringComparer.OrdinalIgnoreCase);
        for (uint index = 0; index < count; index++)
        {
            RequireRemaining(archive, 4);
            uint nameLength = reader.ReadUInt32();
            if (nameLength == 0 || nameLength > 32767 || nameLength > (ulong)Math.Max(0, archive.Length - archive.Position - 12))
            {
                throw new InvalidDataException("ZZZ entry name exceeds the supported path or index bounds.");
            }
            string name;
            try
            {
                name = NormalizePath(StrictUtf8.GetString(reader.ReadBytes((int)nameLength)));
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException("ZZZ entry name is not valid UTF-8.", exception);
            }
            ulong offset = reader.ReadUInt64();
            uint length = reader.ReadUInt32();
            if (offset > (ulong)archive.Length || length > (ulong)archive.Length - offset)
            {
                throw new InvalidDataException($"ZZZ entry {name} exceeds the archive bounds.");
            }
            if (!entries.TryAdd(name, new ZzzArchiveEntry(name, (long)offset, length)))
            {
                throw new InvalidDataException($"Duplicate ZZZ entry {name}.");
            }
        }
        long previousEnd = archive.Position;
        foreach (ZzzArchiveEntry entry in entries.Values.OrderBy(entry => entry.Offset).ThenBy(entry => entry.Length))
        {
            if (entry.Offset < previousEnd)
            {
                throw new InvalidDataException($"ZZZ entry {entry.Path} overlaps the index or another entry.");
            }
            previousEnd = entry.Offset + entry.Length;
        }
        return new ReadOnlyDictionary<string, ZzzArchiveEntry>(entries);
    }

    public IReadOnlyDictionary<string, ZzzArchiveEntry> Entries { get; }

    public ZzzArchiveEntry? Find(string path)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref archive) is null, this);
        return Entries.GetValueOrDefault(NormalizePath(path));
    }

    public Stream Open(string path)
    {
        ZzzArchiveEntry entry = Find(path) ?? throw new FileNotFoundException($"ZZZ entry {path} was not found.");
        return Open(entry);
    }

    public Stream Open(ZzzArchiveEntry entry)
    {
        lock (ownerGate)
        {
            ObjectDisposedException.ThrowIf(archive is null, this);
            ArgumentNullException.ThrowIfNull(entry);
            if (!Entries.TryGetValue(entry.Path, out ZzzArchiveEntry? stored) || stored != entry)
            {
                throw new ArgumentException("The entry does not belong to this ZZZ archive.", nameof(entry));
            }
            long fileLength = RandomAccess.GetLength(archive.Handle);
            if (entry.Offset > fileLength || entry.Length > fileLength - entry.Offset)
            {
                throw new InvalidDataException($"ZZZ entry {entry.Path} exceeds the archive bounds.");
            }
            EntryStream stream = new(archive, entry.Offset, entry.Length);
            try
            {
                return new BufferedStream(stream);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
    }

    public void Dispose()
    {
        lock (ownerGate)
        {
            ArchiveBacking? backing = archive;
            Volatile.Write(ref archive, null);
            backing?.Release();
        }
    }

    private static string NormalizePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string normalized = path.Replace('\\', '/');
        string[] parts = normalized.Split('/');
        if (normalized.Length == 0 || parts.Any(part => part.Length == 0 || part is "." or "..") || normalized.Any(character => char.IsControl(character) || character is ':' or '<' or '>' or '"' or '|' or '?' or '*'))
        {
            throw new InvalidDataException("ZZZ paths must be relative paths without traversal or invalid characters.");
        }
        return normalized;
    }

    private static void RequireRemaining(Stream stream, long count)
    {
        if (count > stream.Length - stream.Position)
        {
            throw new InvalidDataException("Truncated ZZZ index.");
        }
    }

    // The catalog and each independent stream hold one reference to the selected file.
    private sealed class ArchiveBacking(FileStream file, IReadOnlyDictionary<string, ZzzArchiveEntry> entries)
    {
        private int references = 1;
        public SafeFileHandle Handle { get; } = file.SafeFileHandle;
        public IReadOnlyDictionary<string, ZzzArchiveEntry> Entries { get; } = entries;

        public void Retain() => Interlocked.Increment(ref references);

        public bool TryRetain()
        {
            int current = Volatile.Read(ref references);
            while (current > 0)
            {
                int observed = Interlocked.CompareExchange(ref references, current + 1, current);
                if (observed == current)
                {
                    return true;
                }
                current = observed;
            }
            return false;
        }

        public void Release()
        {
            if (Interlocked.Decrement(ref references) == 0)
            {
                file.Dispose();
            }
        }
    }

    private sealed class EntryStream : Stream
    {
        private ArchiveBacking? archive;
        private readonly long offset;
        private readonly long length;
        private long position;

        public EntryStream(ArchiveBacking archive, long offset, long length)
        {
            this.archive = archive;
            this.offset = offset;
            this.length = length;
            archive.Retain();
        }

        public override bool CanRead => archive is not null;
        public override bool CanSeek => archive is not null;
        public override bool CanWrite => false;
        public override long Length
        {
            get
            {
                ObjectDisposedException.ThrowIf(archive is null, this);
                return length;
            }
        }
        public override long Position
        {
            get
            {
                ObjectDisposedException.ThrowIf(archive is null, this);
                return position;
            }
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            ArchiveBacking? backing = archive;
            ObjectDisposedException.ThrowIf(backing is null, this);
            int count = (int)Math.Min(buffer.Length, length - position);
            int read = count == 0 ? 0 : RandomAccess.Read(backing.Handle, buffer[..count], offset + position);
            if (read == 0 && count != 0)
            {
                throw new InvalidDataException("Truncated ZZZ entry payload.");
            }
            position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            ObjectDisposedException.ThrowIf(archive is null, this);
            long basis = origin switch
            {
                SeekOrigin.Begin => 0,
                SeekOrigin.Current => position,
                SeekOrigin.End => length,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (offset < -basis || offset > length - basis)
            {
                throw new IOException("Cannot seek outside the ZZZ entry.");
            }
            position = basis + offset;
            return position;
        }

        public override void Flush()
        {
            ObjectDisposedException.ThrowIf(archive is null, this);
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Interlocked.Exchange(ref archive, null)?.Release();
            }
            base.Dispose(disposing);
        }
    }
}
