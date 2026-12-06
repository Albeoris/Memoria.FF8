using System.Buffers.Binary;
using System.IO.Compression;
using System.IO.Enumeration;

static class DistributionArchives
{
    public static void CreateZip(string package, string archive, string rid)
    {
        string root = Path.GetFullPath(package);
        bool unix = rid != "win-x64";
        FileSystemEnumerable<(string Path, FileAttributes Attributes)> entries = new(root,
            (ref FileSystemEntry entry) => (entry.ToFullPath(), entry.Attributes),
            new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 });
        entries.ShouldRecursePredicate = (ref FileSystemEntry entry) => (entry.Attributes & FileAttributes.ReparsePoint) == 0;
        using FileStream output = new(archive, FileMode.CreateNew, FileAccess.ReadWrite);
        using (ZipArchive zip = new(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, FileAttributes attributes) in entries.OrderBy(entry => entry.Path, StringComparer.Ordinal))
            {
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidDataException("Package creation cannot follow links: " + path);
                }
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    if (!unix && !Directory.EnumerateFileSystemEntries(path).Any())
                    {
                        zip.CreateEntry(relative + "/");
                    }
                    continue;
                }
                ZipArchiveEntry entry = zip.CreateEntryFromFile(path, relative, CompressionLevel.Optimal);
                if (unix)
                {
                    entry.ExternalAttributes = (0x8000 | PackagedDistribution.ExpectedUnixMode(relative)) << 16;
                }
            }
        }
        if (unix && OperatingSystem.IsWindows())
        {
            SetUnixZipCreator(output);
        }
    }

    private static void SetUnixZipCreator(FileStream archive)
    {
        // A Windows ZIP creator marks its attributes as DOS. Unix tools interpret
        // the executable modes only when the central directory identifies Unix.
        Span<byte> end = stackalloc byte[22];
        long endOffset = archive.Length - end.Length;
        archive.Position = endOffset;
        archive.ReadExactly(end);
        uint directoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(end[16..]);
        ushort count = BinaryPrimitives.ReadUInt16LittleEndian(end[10..]);
        if (BinaryPrimitives.ReadUInt32LittleEndian(end) != 0x06054b50 || directoryOffset == uint.MaxValue || count == ushort.MaxValue)
        {
            throw new InvalidDataException("The generated ZIP exceeds the supported cross-packaging directory size.");
        }
        Span<byte> entry = stackalloc byte[46];
        long offset = directoryOffset;
        for (int i = 0; i < count; i++)
        {
            archive.Position = offset;
            archive.ReadExactly(entry);
            if (BinaryPrimitives.ReadUInt32LittleEndian(entry) != 0x02014b50)
            {
                throw new InvalidDataException("The generated ZIP central directory is invalid.");
            }
            archive.Position = offset + 5;
            archive.WriteByte(3);
            offset += entry.Length + BinaryPrimitives.ReadUInt16LittleEndian(entry[28..]) + BinaryPrimitives.ReadUInt16LittleEndian(entry[30..]) + BinaryPrimitives.ReadUInt16LittleEndian(entry[32..]);
        }
        if (offset != endOffset)
        {
            throw new InvalidDataException("The generated ZIP central directory length is invalid.");
        }
    }
}
