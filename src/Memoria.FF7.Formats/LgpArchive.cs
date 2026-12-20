using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Memoria.FF7.Formats;

public sealed record LgpEntry(int Index, string Name, string ConflictPath, long HeaderOffset, int Length, byte Check, ushort ConflictGroup)
{
    public string FullPath => string.IsNullOrEmpty(ConflictPath) ? Name : $"{ConflictPath}/{Name}";
    public long DataOffset => HeaderOffset < 0 ? -1 : HeaderOffset + 24;
    internal string? ReplacementPath { get; init; }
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

    private LgpArchive(Stream source, bool leaveOpen, int maximumEntries, string? lockedPath, DirectoryCatalog? catalog, LgpReplacements? replacements = null)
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
            this.catalog = catalog ?? new DirectoryCatalog(ReadDirectory(maximumEntries), replacements, maximumEntries);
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
    internal IReadOnlyDictionary<string, string>? Sidecars => catalog.Replacements?.Sidecars;

    public PcFieldTextureSet? GetFieldTextures(string field) => catalog.Replacements?.FieldTextures?.GetValueOrDefault(field);

    public PcTexture BindTexture(PcTexture texture, string name)
    {
        return catalog.Replacements?.TextureBinding?.Invoke(texture, name) ?? texture;
    }

    public PcTexture ReadTexture(LgpEntry entry, string? name = null)
    {
        return BindTexture(PcTexture.Read(ReadEntry(entry)), name ?? entry.FullPath);
    }

    public static LgpArchive Open(string path, int maximumEntries = 1_000_000, LgpReplacements? replacements = null)
    {
        string fullPath = Path.GetFullPath(path);
        return new LgpArchive(File.OpenRead(fullPath), false, maximumEntries, fullPath, null, replacements);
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
                return Open(lockedPath, Entries.Count, catalog.Replacements);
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

    private sealed class DirectoryCatalog
    {
        private readonly Lazy<Dictionary<string, IReadOnlyList<LgpEntry>>> byPath;

        internal DirectoryCatalog(IReadOnlyList<LgpEntry> entries, LgpReplacements? replacements, int maximumEntries)
        {
            Replacements = replacements;
            Entries = replacements?.Apply(entries, maximumEntries) ?? entries;
            byPath = new(() => IndexPaths(Entries));
        }

        internal IReadOnlyList<LgpEntry> Entries { get; }
        internal LgpReplacements? Replacements { get; }

        internal IReadOnlyList<LgpEntry> Find(string path) => byPath.Value.TryGetValue(path, out IReadOnlyList<LgpEntry>? matches) ? matches : NoEntries;

        private static Dictionary<string, IReadOnlyList<LgpEntry>> IndexPaths(IReadOnlyList<LgpEntry> entries)
        {
            Dictionary<string, IReadOnlyList<LgpEntry>> paths = new(StringComparer.OrdinalIgnoreCase);
            List<(string Path, List<LgpEntry> Entries)> duplicates = [];
            foreach (LgpEntry entry in entries)
            {
                string path = entry.FullPath;
                ref IReadOnlyList<LgpEntry>? matches = ref CollectionsMarshal.GetValueRefOrAddDefault(paths, path, out _);
                if (matches is null)
                {
                    matches = Array.AsReadOnly(new[] { entry });
                }
                else if (matches is List<LgpEntry> multiple)
                {
                    multiple.Add(entry);
                }
                else
                {
                    List<LgpEntry> group = [matches[0], entry];
                    matches = group;
                    duplicates.Add((path, group));
                }
            }
            foreach (var duplicate in duplicates)
            {
                paths[duplicate.Path] = duplicate.Entries.AsReadOnly();
            }
            return paths;
        }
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
            byte[] data = new byte[entry.Length];
            ReadBytes(entry, data);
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
            ReadBytes(entry, destination);
        }
    }

    private void ReadBytes(LgpEntry entry, Span<byte> destination)
    {
        if (entry.ReplacementPath is { } path)
        {
            using FileStream file = File.OpenRead(path);
            if (file.Length != entry.Length)
            {
                throw new InvalidDataException($"LGP replacement '{entry.FullPath}' changed length after selection.");
            }
            file.ReadExactly(destination);
            return;
        }
        source.Position = entry.DataOffset;
        source.ReadExactly(destination);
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
            Span<byte> nameBuffer = stackalloc byte[128];
            if (reader.ReadUInt16() != 0 || !ReadNameBytes(reader, nameBuffer[..10]).SequenceEqual("SQUARESOFT"u8))
            {
                throw new InvalidDataException("Invalid FF7 LGP signature.");
            }
            uint count = reader.ReadUInt32();
            if (count > maximumEntries || 16L + count * 27L + 3602 > source.Length)
            {
                throw new InvalidDataException("LGP directory count exceeds the input or configured limit.");
            }
            DirectoryRow[] rows = new DirectoryRow[(int)count];
            for (int i = 0; i < rows.Length; i++)
            {
                string name = Encoding.ASCII.GetString(ReadNameBytes(reader, nameBuffer[..20]));
                long offset = reader.ReadUInt32();
                byte check = reader.ReadByte();
                ushort conflict = reader.ReadUInt16();
                rows[i] = new(name, offset, check, conflict);
            }
            source.Seek(3600, SeekOrigin.Current);
            ushort groups = reader.ReadUInt16();
            for (int group = 1; group <= groups; group++)
            {
                ushort conflicts = reader.ReadUInt16();
                for (int i = 0; i < conflicts; i++)
                {
                    string path = Encoding.ASCII.GetString(ReadNameBytes(reader, nameBuffer)).Replace('\\', '/').TrimEnd('/');
                    ushort index = reader.ReadUInt16();
                    if (index >= rows.Length || rows[index].ConflictGroup != group || rows[index].ConflictPath is not null)
                    {
                        throw new InvalidDataException("LGP conflict table references an invalid or repeated directory entry.");
                    }
                    rows[index].ConflictPath = path;
                }
            }
            long directoryEnd = source.Position;
            LgpEntry[] entries = new LgpEntry[rows.Length];
            Span<char> headerName = stackalloc char[20];
            for (int index = 0; index < rows.Length; index++)
            {
                ref readonly DirectoryRow row = ref rows[index];
                if (row.ConflictGroup > groups || row.ConflictGroup != 0 && row.ConflictPath is null)
                {
                    throw new InvalidDataException($"LGP member {index} has no matching conflict path.");
                }
                if (row.HeaderOffset < directoryEnd || row.HeaderOffset + 24 > source.Length)
                {
                    throw new InvalidDataException($"LGP member {index} header is outside the data area.");
                }
                source.Position = row.HeaderOffset;
                int characters = Encoding.ASCII.GetChars(ReadNameBytes(reader, nameBuffer[..20]), headerName);
                uint length = reader.ReadUInt32();
                if (!row.Name.AsSpan().Equals(headerName[..characters], StringComparison.OrdinalIgnoreCase) || length > int.MaxValue || row.HeaderOffset + 24 + length > source.Length)
                {
                    throw new InvalidDataException($"LGP member {index} name or length is invalid.");
                }
                entries[index] = new(index, row.Name, row.ConflictPath ?? "", row.HeaderOffset, (int)length, row.Check, row.ConflictGroup);
            }
            return Array.AsReadOnly(entries);
        }
        catch (EndOfStreamException exception)
        {
            throw new InvalidDataException("FF7 LGP directory or member header is truncated.", exception);
        }
    }

    private struct DirectoryRow(string name, long headerOffset, byte check, ushort conflictGroup)
    {
        internal readonly string Name = name;
        internal readonly long HeaderOffset = headerOffset;
        internal readonly byte Check = check;
        internal readonly ushort ConflictGroup = conflictGroup;
        internal string? ConflictPath;
    }

    private static ReadOnlySpan<byte> ReadNameBytes(BinaryReader reader, Span<byte> bytes)
    {
        reader.BaseStream.ReadExactly(bytes);
        int end = bytes.IndexOf((byte)0);
        return (end < 0 ? bytes : bytes[..end]).TrimEnd((byte)' ');
    }
}
