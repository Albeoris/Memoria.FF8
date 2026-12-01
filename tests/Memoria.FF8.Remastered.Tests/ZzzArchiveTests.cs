using System.Buffers.Binary;
using System.Text;
using Memoria.FF8.Assets.Remastered;

namespace Memoria.FF8.Remastered.Tests;

public sealed class ZzzArchiveTests
{
    [Fact]
    public void ExistingCatalogAndStreamsFollowTheirOpenedFileAfterRename()
    {
        using SyntheticResources files = new();
        string path = files.Write(SyntheticResources.Zzz(("data/entry.bin", [1, 2, 3]), ("data/other.bin", [4, 5])));
        using ZzzArchive previous = new(path);
        using Stream retained = previous.Open("data/entry.bin");
        Assert.Equal(1, retained.ReadByte());
        File.Move(path, path + ".previous");
        File.WriteAllBytes(path, SyntheticResources.Zzz(("data/entry.bin", [6, 7, 8]), ("data/other.bin", [9, 0])));
        using ZzzArchive current = new(path);
        using Stream previousOther = previous.Open("data/other.bin");
        using Stream currentEntry = current.Open("data/entry.bin");
        previous.Dispose();
        Assert.Equal(6, currentEntry.ReadByte());
        Assert.Equal(4, previousOther.ReadByte());
        Assert.Equal(2, retained.ReadByte());
        Assert.Equal(3, retained.Seek(-1, SeekOrigin.End) + 1);
        Assert.Equal(3, retained.ReadByte());
        Assert.Equal(7, currentEntry.ReadByte());
        Assert.Equal(-1, retained.ReadByte());
    }

    [Fact]
    public void ReopenedCatalogRejectsSameLengthReplacementsEvenWithRestoredWriteTime()
    {
        using SyntheticResources files = new();
        string path = files.Write(SyntheticResources.Zzz(("original.bin", [1, 2, 3])));
        DateTime priorWriteTime = File.GetLastWriteTimeUtc(path);
        IReadOnlyDictionary<string, ZzzArchiveEntry> previous;
        using (ZzzArchive first = new(path))
        using (ZzzArchive second = new(path))
        {
            previous = first.Entries;
            if (OperatingSystem.IsWindows() && Path.GetPathRoot(path) is { Length: 3 } root && new DriveInfo(root) is { DriveType: DriveType.Fixed, DriveFormat: "NTFS" })
            {
                Assert.Same(previous, second.Entries);
            }
            using Stream firstEntry = first.Open("original.bin");
            using Stream secondEntry = second.Open("original.bin");
            first.Dispose();
            Assert.Equal(1, firstEntry.ReadByte());
            Assert.Equal(0, secondEntry.Position);
            Assert.Equal(1, secondEntry.ReadByte());
        }
        byte[] replacement = SyntheticResources.Zzz(("replaced.bin", [7, 8, 9]));
        Assert.Equal(new FileInfo(path).Length, replacement.LongLength);
        File.WriteAllBytes(path, replacement);
        File.SetLastWriteTimeUtc(path, priorWriteTime);
        using (ZzzArchive reopened = new(path))
        {
            Assert.NotSame(previous, reopened.Entries);
            Assert.Null(reopened.Find("original.bin"));
            using Stream entry = reopened.Open("replaced.bin");
            Assert.Equal(7, entry.ReadByte());
        }
        replacement[8] = 0xFF;
        File.WriteAllBytes(path, replacement);
        File.SetLastWriteTimeUtc(path, priorWriteTime);
        Assert.Throws<InvalidDataException>(() => new ZzzArchive(path));
    }

    [Fact]
    public void EntryStreamsAreIndependentSeekableBoundedAndSurviveArchiveDisposal()
    {
        using SyntheticResources files = new();
        using ZzzArchive archive = new(files.Write(SyntheticResources.Zzz(("data\\Example.bin", [1, 2, 3]), ("next.bin", [4, 5]))));
        ZzzArchiveEntry entry = Assert.IsType<ZzzArchiveEntry>(archive.Find("DATA/example.bin"));
        Assert.Equal("data/Example.bin", entry.Path);
        using Stream first = archive.Open(entry);
        using Stream second = archive.Open("data/example.bin");
        Assert.True(first.CanSeek);
        Assert.False(first.CanWrite);
        Assert.Equal(1, first.ReadByte());
        Assert.Equal(0, second.Position);
        Assert.Equal(3, first.Seek(-1, SeekOrigin.End) + 1);
        Assert.Equal(3, first.ReadByte());
        Assert.Equal(-1, first.ReadByte());
        Assert.Throws<IOException>(() => first.Seek(1, SeekOrigin.End));
        Assert.Throws<IOException>(() => first.Seek(-1, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => first.WriteByte(6));
        Assert.Null(archive.Find("missing.bin"));
        Assert.Throws<FileNotFoundException>(() => archive.Open("missing.bin"));
        archive.Dispose();
        Assert.Equal(1, second.ReadByte());
        Assert.Throws<ObjectDisposedException>(() => archive.Open(entry));
    }

    [Theory]
    [InlineData("../file")]
    [InlineData("data/../file")]
    [InlineData("data\\..\\file")]
    [InlineData("/file")]
    [InlineData("\\\\server\\file")]
    [InlineData("C:/file")]
    [InlineData("data//file")]
    [InlineData("data/./file")]
    [InlineData("data/file\0")]
    public void RejectsNonRelativeOrTraversalPaths(string name)
    {
        using SyntheticResources files = new();
        Assert.Throws<InvalidDataException>(() => new ZzzArchive(files.Write(SyntheticResources.Zzz((name, [1])))));
    }

    [Fact]
    public void RejectsDuplicateNormalizedPaths()
    {
        using SyntheticResources files = new();
        byte[] bytes = SyntheticResources.Zzz(("data\\file", [1]), ("DATA/file", [2]));
        Assert.Throws<InvalidDataException>(() => new ZzzArchive(files.Write(bytes)));
    }

    [Theory]
    [InlineData("count")]
    [InlineData("name-length")]
    [InlineData("truncated-index")]
    [InlineData("utf8")]
    [InlineData("offset")]
    [InlineData("length")]
    [InlineData("index-overlap")]
    [InlineData("entry-overlap")]
    public void RejectsMalformedIndexAndPayloadBounds(string corruption)
    {
        using SyntheticResources files = new();
        byte[] bytes = SyntheticResources.Zzz(("a", [1, 2]), ("b", [3, 4]));
        switch (corruption)
        {
            case "count":
                BinaryPrimitives.WriteUInt32LittleEndian(bytes, uint.MaxValue);
                break;
            case "name-length":
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), uint.MaxValue);
                break;
            case "truncated-index":
                bytes = bytes[..10];
                break;
            case "utf8":
                bytes[8] = 0xFF;
                break;
            case "offset":
                BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(9), ulong.MaxValue);
                break;
            case "length":
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(17), uint.MaxValue);
                break;
            case "index-overlap":
                BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(9), 0);
                break;
            case "entry-overlap":
                BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(26), BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(9)) + 1);
                break;
            default:
                throw new ArgumentException("Unknown synthetic corruption.", nameof(corruption));
        }
        Assert.Throws<InvalidDataException>(() => new ZzzArchive(files.Write(bytes)));
    }
}
