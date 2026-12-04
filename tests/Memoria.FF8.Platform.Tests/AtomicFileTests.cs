namespace Memoria.FF8.Platform.Tests;

public sealed class AtomicFileTests
{
    [Fact]
    public async Task ConcurrentWritersPublishACompleteFileAndCleanTheirStagingFiles()
    {
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = Path.Combine(directory, "settings.json");
            byte[][] payloads = [new byte[65536], Enumerable.Repeat((byte)79, 65536).ToArray()];
            await Task.WhenAll(payloads.Select(bytes => Task.Run(() => AtomicFile.WriteAllBytes(path, bytes))));
            byte[] written = File.ReadAllBytes(path);
            Assert.Contains(payloads, payload => payload.AsSpan().SequenceEqual(written));
            Assert.Equal(path, Assert.Single(Directory.GetFileSystemEntries(directory)));

            string occupied = Directory.CreateDirectory(Path.Combine(directory, "occupied")).FullName;
            Exception? error = Record.Exception(() => AtomicFile.WriteAllBytes(occupied, written));
            Assert.True(error is IOException or UnauthorizedAccessException);
            Assert.Single(Directory.GetFiles(directory));
            Assert.True(Directory.Exists(occupied));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
