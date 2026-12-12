using System.Security.Cryptography;
using Memoria.FF7.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7MusicCacheTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WaveformPreparationKeepsNativeLoopBoundaryAndFiniteUntaggedPlayback(bool authored)
    {
        using MemoryStream stream = new();
        using (BinaryWriter writer = new(stream, System.Text.Encoding.ASCII, true))
        {
            writer.Write("RIFF"u8);
            writer.Write(authored ? 96 : 28);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((ushort)1);
            writer.Write((ushort)2);
            writer.Write(44100);
            writer.Write(176400);
            writer.Write((ushort)4);
            writer.Write((ushort)16);
            if (authored)
            {
                writer.Write("smpl"u8);
                writer.Write(60);
                writer.Write(new byte[28]);
                writer.Write(1);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(2);
                writer.Write(8);
                writer.Write(0);
                writer.Write(0);
            }
        }
        byte[] source = stream.ToArray();
        PcmAudio pcm = new(new byte[40], 44100, 2);
        PreparedPcmMusic prepared = PreparedPcmMusic.FromWave(pcm, source, PcmMusicRepeat.OnlyTagged);
        Assert.Equal(authored, prepared.Repeats);
        Assert.Equal(authored ? 2 : 0, prepared.LoopStartFrames);
        Assert.Equal(authored ? 8 : 10, prepared.EndFrames);
        Assert.False(PreparedPcmMusic.FromWave(pcm, source, PcmMusicRepeat.None).Repeats);
        if (authored)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(92), 11);
            Assert.Throws<InvalidDataException>(() => PreparedPcmMusic.FromWave(pcm, source, PcmMusicRepeat.OnlyTagged));
        }
    }

    [Fact]
    public async Task InstalledWaveformCatalogTracksPrepareTheirNativeLoopsAndReuseExactPcm()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select installed FFVII music and media tools.");
        Ff7Installation installation = Ff7Installation.Discover(game!);
        Ff7MusicCache cache = new();
        foreach ((string name, int track, int start, int end) in new[] { ("sato", 15, 0, 0), ("wind", 65, 729088, 1353759), ("sensui", 88, 0, 49975), ("heart", 97, 0, 60846) })
        {
            string path = Ff7MusicResources.ResolvePath(installation, name);
            Assert.Equal(".wav", Path.GetExtension(path));
            var prepared = await cache.PrepareAsync(tools!, installation, name, PcmMusicRepeat.None, TestContext.Current.CancellationToken);
            Assert.NotEmpty(prepared.Music.Pcm.Bytes);
            Assert.Equal(start, prepared.Music.LoopStartFrames);
            Assert.Equal(name != "sato", prepared.Music.Repeats);
            if (end != 0)
            {
                Assert.Equal(end, prepared.Music.EndFrames);
            }
            var restored = await cache.ReadAsync(tools!, path, PcmMusicRepeat.OnlyTagged, CancellationToken.None);
            Assert.Same(prepared.Music.Pcm, restored.Music.Pcm);
            Assert.Equal(restored.Music.Repeats, prepared.Music.Repeats);
            Assert.Equal(restored.Music.Loop, prepared.Music.Loop);
            Assert.DoesNotContain(TitleMusicTrack.ReadFf7(installation, ["", name]), track => track.Key == "track:" + name);
            Assert.Equal(prepared.Fingerprint, restored.Fingerprint);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken))), prepared.Fingerprint);
            Ff7NativeMusicTimeline timeline = Ff7NativeMusicTimeline.Load(installation, track);
            Assert.False(timeline.IsPlaying(0));
            if (prepared.Music.Repeats)
            {
                Memoria.FF7.Runtime.Ff7MusicVoicePosition position = new(track, prepared.Fingerprint, 44100, 2, start + 5, start, prepared.Music.EndFrames, true);
                Assert.Equal(start + 5, Ff7Scene.ResolveNativeMusicResumeFrames(position, timeline, 9999, 44100, prepared.Music.EndFrames, false, prepared.Music.Repeats));
            }
        }
    }

    [Fact]
    public async Task OriginalTracksReturnTheExactPcmLoopAndFingerprintWhenRevisited()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && Directory.Exists(tools), "Select original FFVII music and the media tools directory.");
        Ff7Installation installation = Ff7Installation.Discover(game!);
        string directory = installation.GetRequired(Ff7ResourceRole.Music).Path;
        string first = Path.Combine(directory, "bat.ogg");
        string second = Path.Combine(directory, "tifa.ogg");
        Ff7MusicCache cache = new();
        var original = await cache.ReadAsync(tools!, first, PcmMusicRepeat.WholeTrackIfUntagged, CancellationToken.None);
        await CompareFile(first, original);
        var selected = await cache.PrepareAsync(tools!, installation, "bat", PcmMusicRepeat.WholeTrackIfUntagged, TestContext.Current.CancellationToken);
        Assert.Same(original.Music.Pcm, selected.Music.Pcm);
        Assert.Equal(original.Music.Loop, selected.Music.Loop);
        Assert.Equal(original.Music.Repeats, selected.Music.Repeats);
        Assert.Equal(original.Fingerprint, selected.Fingerprint);
        Assert.Contains(TitleMusicTrack.ReadFf7(installation, ["", "bat"]), track => track.Key == "track:bat");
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
            byte[] encoded = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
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
