using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Memoria.FF8.Mods;

public sealed partial class ModPackageInstaller
{
    private const string InventoryPrefix = "inventory-v1-";

    private static bool PayloadMatches(string path, string? expected, CancellationToken cancellationToken = default)
    {
        if (expected?.StartsWith(InventoryPrefix, StringComparison.Ordinal) == true)
        {
            return InventoryStamp(path, cancellationToken) == expected;
        }
        // Official packages and earlier transactions use a fingerprint of the file contents.
        return OfficialModCatalog.IsDigest(expected) && Fingerprint(path, false, cancellationToken) == expected;
    }

    private static string InventoryStamp(string path, CancellationToken cancellationToken = default)
    {
        return InventoryStamp(path, out _, cancellationToken);
    }

    // Detect ordinary local edits without rereading the payload. Changes that preserve both length and write time are invisible here.
    private static string InventoryStamp(string path, out long payloadBytes, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EnsureNoLinks(path);
        bool folder = Directory.Exists(path);
        payloadBytes = 0;
        List<(string Path, long Length, long WriteTicks)> inventory = [];
        if (folder)
        {
            Stack<(DirectoryInfo Directory, string Prefix)> pending = new();
            pending.Push((new DirectoryInfo(path), ""));
            while (pending.TryPop(out var current))
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (FileSystemInfo entry in current.Directory.EnumerateFileSystemInfos())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    RejectLink(entry.Attributes);
                    string relative = current.Prefix + entry.Name;
                    if (entry is DirectoryInfo directory)
                    {
                        pending.Push((directory, relative + "/"));
                    }
                    else if (entry is FileInfo file)
                    {
                        long length = file.Length;
                        payloadBytes = checked(payloadBytes + length);
                        if (!relative.Equals("mod.ini", StringComparison.OrdinalIgnoreCase))
                        {
                            inventory.Add((relative, length, file.LastWriteTimeUtc.Ticks));
                        }
                    }
                }
            }
            inventory.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.Path, right.Path));
        }
        else
        {
            FileInfo file = new(path);
            payloadBytes = file.Length;
            inventory.Add(("payload", payloadBytes, file.LastWriteTimeUtc.Ticks));
        }

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(folder ? "folder\0"u8 : "file\0"u8);
        Span<byte> metadata = stackalloc byte[16];
        foreach (var item in inventory)
        {
            cancellationToken.ThrowIfCancellationRequested();
            hash.AppendData(Encoding.UTF8.GetBytes(item.Path + "\0"));
            BinaryPrimitives.WriteInt64LittleEndian(metadata, item.Length);
            BinaryPrimitives.WriteInt64LittleEndian(metadata[8..], item.WriteTicks);
            hash.AppendData(metadata);
        }
        return InventoryPrefix + Convert.ToHexString(hash.GetHashAndReset());
    }
}
