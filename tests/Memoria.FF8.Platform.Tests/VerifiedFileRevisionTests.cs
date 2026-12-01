namespace Memoria.FF8.Platform.Tests;

public sealed class VerifiedFileRevisionTests
{
    [Fact]
    public void RepeatedSameSizeWritesWithRestoredTimestampsChangeTheRevision()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "input.bin");
            File.WriteAllBytes(path, new byte[8]);
            DateTime timestamp = File.GetLastWriteTimeUtc(path);
            VerifiedFileRevision previous = Read(path);
            for (int value = 1; value <= 100; value++)
            {
                using (BinaryWriter edit = new(new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read)))
                {
                    edit.Write((long)value);
                }
                File.SetLastWriteTimeUtc(path, timestamp);
                VerifiedFileRevision current = Read(path);
                Assert.NotEqual(previous, current);
                Assert.Equal(previous.Length, current.Length);
                Assert.Equal(previous.ModifiedTicks, current.ModifiedTicks);
                previous = current;
            }
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ConcurrentReadersAgreeAndKeepTheirOwnPositions()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "input.bin");
            File.WriteAllBytes(path, new byte[256 * 1024]);
            CancellationToken token = TestContext.Current.CancellationToken;
            VerifiedFileRevision[] revisions = await Task.WhenAll(Enumerable.Range(1, 8).Select(position => Task.Run(() =>
            {
                using FileStream stream = File.OpenRead(path);
                stream.Position = position;
                VerifiedFileRevision revision = VerifiedFileRevision.Capture(stream);
                Assert.Equal(position, stream.Position);
                return revision;
            }, token)));
            Assert.All(revisions, data => Assert.Equal(revisions[0], data));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void IdenticalBytesAndTimestampDoNotMaskAnNtfsFileReplacement()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows file identity is required for this equal-content replacement.");
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            Assert.SkipUnless(new DriveInfo(Path.GetPathRoot(temp.FullName)!).DriveFormat == "NTFS", "The fixture requires an NTFS file identity.");
            string path = Path.Combine(temp.FullName, "input.bin");
            string replacement = Path.Combine(temp.FullName, "replacement.bin");
            File.WriteAllBytes(path, [1, 2, 3]);
            File.WriteAllBytes(replacement, [1, 2, 3]);
            DateTime timestamp = File.GetLastWriteTimeUtc(path);
            File.SetLastWriteTimeUtc(replacement, timestamp);
            VerifiedFileRevision selected = Read(path);
            File.Move(replacement, path, overwrite: true);
            VerifiedFileRevision current = Read(path);
            Assert.Equal(selected.Length, current.Length);
            Assert.Equal(selected.ModifiedTicks, current.ModifiedTicks);
            Assert.NotEqual(selected, current);
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    private static VerifiedFileRevision Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        return VerifiedFileRevision.Capture(stream);
    }
}
