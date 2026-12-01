using System.Security.Cryptography;
using Memoria.FF7.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7MusicCacheTests
{
    [Fact]
    public async Task OriginalTracksReturnTheExactPcmLoopAndFingerprintWhenRevisited()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select original FFVII music and the media tools directory.");
        string directory = Ff7Installation.Discover(game!).GetRequired(Ff7ResourceRole.Music).Path;
        string first = Path.Combine(directory, "bat.ogg");
        string second = Path.Combine(directory, "tifa.ogg");
        Ff7MusicCache cache = new();
        var original = await cache.ReadAsync(tools!, first, PcmMusicRepeat.WholeTrackIfUntagged, CancellationToken.None);
        await CompareFile(first, original);
        var other = await cache.ReadAsync(tools!, second, PcmMusicRepeat.WholeTrackIfUntagged, CancellationToken.None);
        await CompareFile(second, other);
        var returned = await cache.ReadAsync(tools!, first, PcmMusicRepeat.None, CancellationToken.None);
        Assert.Same(original.Music.Pcm, returned.Music.Pcm);
        Assert.Equal(original.Fingerprint, returned.Fingerprint);
        Assert.False(returned.Music.Repeats);
        Assert.True(original.Music.Repeats);
        Ff7MusicCache limited = new(32 * 1024 * 1024);
        var evicted = await limited.ReadAsync(tools!, first, PcmMusicRepeat.None, CancellationToken.None);
        await limited.ReadAsync(tools!, second, PcmMusicRepeat.None, CancellationToken.None);
        var reloaded = await limited.ReadAsync(tools!, first, PcmMusicRepeat.None, CancellationToken.None);
        Assert.NotSame(evicted.Music.Pcm, reloaded.Music.Pcm);
        Assert.Equal(evicted.Fingerprint, reloaded.Fingerprint);
        Assert.True(evicted.Music.Pcm.Bytes.AsSpan().SequenceEqual(reloaded.Music.Pcm.Bytes));
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.ReadAsync(tools!, first, PcmMusicRepeat.None, cancelled.Token));

        async Task CompareFile(string path, (PreparedPcmMusic Music, string Fingerprint) measured)
        {
            byte[] encoded = await File.ReadAllBytesAsync(path);
            PcmAudio pcm = await PcmAudioDecoder.ReadFileAsync(tools!, path, CancellationToken.None);
            PreparedPcmMusic expected = PreparedPcmMusic.FromVorbis(pcm, encoded, PcmMusicRepeat.WholeTrackIfUntagged);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(encoded)), measured.Fingerprint);
            Assert.Equal(expected.Loop, measured.Music.Loop);
            Assert.Equal(expected.EndFrames, measured.Music.EndFrames);
            Assert.True(expected.Pcm.Bytes.AsSpan().SequenceEqual(measured.Music.Pcm.Bytes));
        }
    }

    [Fact]
    public async Task EqualLengthReplacementMustBeVerifiedBeforeReturningCachedMusic()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select original FFVII music and the media tools directory.");
        string original = Path.Combine(Ff7Installation.Discover(game!).GetRequired(Ff7ResourceRole.Music).Path, "bat.ogg");
        string path = Path.GetTempFileName();
        try
        {
            File.Copy(original, path, overwrite: true);
            DateTime stamp = File.GetLastWriteTimeUtc(path);
            Ff7MusicCache cache = new();
            await cache.ReadAsync(tools!, path, PcmMusicRepeat.None, CancellationToken.None);
            using (FileStream changed = File.Create(path))
            {
                changed.SetLength(new FileInfo(original).Length);
            }
            File.SetLastWriteTimeUtc(path, stamp);
            await Assert.ThrowsAsync<InvalidDataException>(() => cache.ReadAsync(tools!, path, PcmMusicRepeat.None, CancellationToken.None));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
