using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Memoria.FF7.Formats;

public sealed record LgpEntry(int Index, string Name, string ConflictPath, long HeaderOffset, int Length, byte Check, ushort ConflictGroup)
{
    public string FullPath => string.IsNullOrEmpty(ConflictPath) ? Name : $"{ConflictPath}/{Name}";
    public long DataOffset => HeaderOffset + 24;
}

public sealed class LgpArchive : IDisposable
{
    private static readonly IReadOnlyList<LgpEntry> NoEntries = Array.AsReadOnly<LgpEntry>([]);
    private readonly Stream source;
    private readonly bool leaveOpen;
    private readonly object sync = new();
    private readonly string? lockedPath;
    private readonly DirectoryCatalog catalog;
    private bool disposed;

    public LgpArchive(Stream source, bool leaveOpen = false, int maximumEntries = 1_000_000)
        : this(source, leaveOpen, maximumEntries, null, null)
    {
    }

    private LgpArchive(Stream source, bool leaveOpen, int maximumEntries, string? lockedPath, DirectoryCatalog? catalog)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumEntries);
        if (!source.CanRead || !source.CanSeek)
        {
            throw new ArgumentException("An LGP source must be readable and seekable.", nameof(source));
        }
        this.source = source;
        this.leaveOpen = leaveOpen;
        this.lockedPath = lockedPath;
        try
        {
            this.catalog = catalog ?? new DirectoryCatalog(ReadDirectory(maximumEntries));
        }
        catch
        {
            if (!leaveOpen)
            {
                source.Dispose();
            }
            throw;
        }
    }

    public IReadOnlyList<LgpEntry> Entries => catalog.Entries;
    public bool IsDisposed => Volatile.Read(ref disposed);

    public static LgpArchive Open(string path, int maximumEntries = 1_000_000)
    {
        string fullPath = Path.GetFullPath(path);
        return new LgpArchive(File.OpenRead(fullPath), false, maximumEntries, fullPath, null);
    }

    /// <summary>Opens an independently owned reader within the source archive's read-locked file epoch.</summary>
    public LgpArchive ForkReader()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (lockedPath is null)
            {
                throw new NotSupportedException("Independent LGP readers require a file-backed archive opened with read-only sharing.");
            }
            if (!OperatingSystem.IsWindows())
            {
                return Open(lockedPath, Entries.Count);
            }
            FileStream reader = File.OpenRead(lockedPath);
            try
            {
                if (reader.Length != source.Length || !SameFile((FileStream)source, reader))
                {
                    throw new InvalidDataException("The independent LGP reader does not match its validated source catalog.");
                }
                return new LgpArchive(reader, false, Entries.Count, lockedPath, catalog);
            }
            catch
            {
                reader.Dispose();
                throw;
            }
        }
    }

    private static bool SameFile(FileStream first, FileStream second)
    {
        if (!GetFileInformationByHandle(first.SafeFileHandle, out FileInformation left) || !GetFileInformationByHandle(second.SafeFileHandle, out FileInformation right))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        return left.VolumeSerialNumber == right.VolumeSerialNumber && left.FileIndexHigh == right.FileIndexHigh && left.FileIndexLow == right.FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        internal uint Attributes;
        internal System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
        internal System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
        internal System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
        internal uint VolumeSerialNumber;
        internal uint FileSizeHigh;
        internal uint FileSizeLow;
        internal uint NumberOfLinks;
        internal uint FileIndexHigh;
        internal uint FileIndexLow;
    }

    public IReadOnlyList<LgpEntry> Find(string fullPath)
    {
        ArgumentNullException.ThrowIfNull(fullPath);
        return catalog.Find(fullPath.Replace('\\', '/'));
    }

    private sealed class DirectoryCatalog(IReadOnlyList<LgpEntry> entries)
    {
        private readonly Lazy<Dictionary<string, IReadOnlyList<LgpEntry>>> byPath = new(() => entries
            .GroupBy(entry => entry.FullPath, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => (IReadOnlyList<LgpEntry>)Array.AsReadOnly(group.ToArray()), StringComparer.OrdinalIgnoreCase));

        internal IReadOnlyList<LgpEntry> Entries { get; } = entries;

        internal IReadOnlyList<LgpEntry> Find(string path) => byPath.Value.TryGetValue(path, out IReadOnlyList<LgpEntry>? matches) ? matches : NoEntries;
    }

    public byte[] ReadEntry(LgpEntry entry, int maximumBytes = 64 * 1024 * 1024)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        ValidateEntry(entry);
        if (entry.Length > maximumBytes)
        {
            throw new InvalidDataException($"LGP member {entry.Index} exceeds read limit {maximumBytes}.");
        }
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            source.Position = entry.DataOffset;
            byte[] data = new byte[entry.Length];
            source.ReadExactly(data);
            return data;
        }
    }

    public void ReadEntryPrefix(LgpEntry entry, Span<byte> destination)
    {
        ValidateEntry(entry);
        if (destination.Length > entry.Length)
        {
            throw new ArgumentException("The prefix exceeds the LGP member.", nameof(destination));
        }
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            source.Position = entry.DataOffset;
            source.ReadExactly(destination);
        }
    }

    private void ValidateEntry(LgpEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Index < 0 || entry.Index >= Entries.Count || !ReferenceEquals(Entries[entry.Index], entry))
        {
            throw new ArgumentException("The entry belongs to a different LGP directory.", nameof(entry));
        }
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            if (!leaveOpen)
            {
                source.Dispose();
            }
        }
    }

    private IReadOnlyList<LgpEntry> ReadDirectory(int maximumEntries)
    {
        source.Position = 0;
        using BinaryReader reader = new(source, Encoding.ASCII, true);
        try
        {
            if (reader.ReadUInt16() != 0 || ReadName(reader, 10) != "SQUARESOFT")
            {
                throw new InvalidDataException("Invalid FF7 LGP signature.");
            }
            uint count = reader.ReadUInt32();
            if (count > maximumEntries || 16L + count * 27L + 3602 > source.Length)
            {
                throw new InvalidDataException("LGP directory count exceeds the input or configured limit.");
            }
            LgpEntry[] entries = new LgpEntry[(int)count];
            for (int i = 0; i < entries.Length; i++)
            {
                string name = ReadName(reader, 20);
                long offset = reader.ReadUInt32();
                byte check = reader.ReadByte();
                ushort conflict = reader.ReadUInt16();
                entries[i] = new LgpEntry(i, name, "", offset, 0, check, conflict);
            }
            source.Seek(3600, SeekOrigin.Current);
            ushort groups = reader.ReadUInt16();
            HashSet<int> assignedPaths = new();
            for (int group = 1; group <= groups; group++)
            {
                ushort conflicts = reader.ReadUInt16();
                for (int i = 0; i < conflicts; i++)
                {
                    string path = ReadName(reader, 128).Replace('\\', '/').TrimEnd('/');
                    ushort index = reader.ReadUInt16();
                    if (index >= entries.Length || entries[index].ConflictGroup != group || !assignedPaths.Add(index))
                    {
                        throw new InvalidDataException("LGP conflict table references an invalid or repeated directory entry.");
                    }
                    entries[index] = entries[index] with { ConflictPath = path };
                }
            }
            long directoryEnd = source.Position;
            foreach (LgpEntry entry in entries)
            {
                if (entry.ConflictGroup > groups || (entry.ConflictGroup != 0 && !assignedPaths.Contains(entry.Index)))
                {
                    throw new InvalidDataException($"LGP member {entry.Index} has no matching conflict path.");
                }
                if (entry.HeaderOffset < directoryEnd || entry.HeaderOffset + 24 > source.Length)
                {
                    throw new InvalidDataException($"LGP member {entry.Index} header is outside the data area.");
                }
                source.Position = entry.HeaderOffset;
                string storedName = ReadName(reader, 20);
                uint length = reader.ReadUInt32();
                if (!StringComparer.OrdinalIgnoreCase.Equals(storedName, entry.Name) || length > int.MaxValue || entry.DataOffset + length > source.Length)
                {
                    throw new InvalidDataException($"LGP member {entry.Index} name or length is invalid.");
                }
                entries[entry.Index] = entry with { Length = (int)length };
            }
            return Array.AsReadOnly(entries);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("FF7 LGP directory or member header is truncated.", exception);
        }
    }

    private static string ReadName(BinaryReader reader, int length)
    {
        byte[] bytes = reader.ReadBytes(length);
        if (bytes.Length != length)
        {
            throw new EndOfStreamException();
        }
        int end = Array.IndexOf(bytes, (byte)0);
        return Encoding.ASCII.GetString(bytes, 0, end < 0 ? length : end).TrimEnd(' ');
    }
}
