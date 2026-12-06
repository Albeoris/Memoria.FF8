using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class RemasteredMusicLoopTests
{
    [Fact]
    public async Task TitleRepeatsAnUntaggedTrackAndCanBeSilencedImmediately()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_DIR");
        Assert.SkipUnless(Directory.Exists(directory), "Set MEMORIA_FF8_REMASTERED_DIR to the installed Remastered resources.");
        string tools = MediaToolsInstallation.ResolveDirectory();
        Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "Set MEMORIA_FF8_MEDIA_TOOLS to the FFmpeg directory.");

        PcmMixer mixer = new();
        using FieldAudioPresentation presentation = new(directory!, tools) { OutputFactory = () => new(mixer) };
        presentation.PlayTitleMusic(7);
        GameplaySaveAudioPosition position = await WaitForMusic(presentation);
        Assert.Equal(0, position.LoopStart);
        short[] frame = new short[2];
        short[] block = new short[8192];
        for (long frames = position.LoopEnd; frames > 0;)
        {
            int count = (int)Math.Min(block.Length / 2, frames);
            mixer.Render(block.AsSpan(0, count * 2));
            frames -= count;
        }
        mixer.Render(frame);
        position = Assert.Single(Assert.Single(presentation.CapturePlaybackPositions()!.Music).Positions);
        Assert.Equal(1, position.Position);

        presentation.PlayTitleMusic(17);
        await WaitForMusic(presentation);
        Assert.Equal(17, Assert.Single(presentation.CapturePlaybackPositions()!.Music).MusicId);
        presentation.PlayTitleMusic(null);
        Assert.Empty(presentation.CapturePlaybackPositions()!.Music);
        mixer.Render(frame);
        Assert.Equal(new short[2], frame);
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(26, true)]
    [InlineData(7, false)]
    public async Task InstalledMusicRendersItsAuthoredBoundaryWithoutAGameUpdate(int track, bool repeats)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_DIR");
        string tools = MediaToolsInstallation.ResolveDirectory();
        Assert.SkipUnless(directory is not null && File.Exists(Path.Combine(directory, "main.zzz")), "Set MEMORIA_FF8_REMASTERED_DIR to the installed Remastered resources.");
        Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "Set MEMORIA_FF8_MEDIA_TOOLS to the FFmpeg directory.");

        using GameFileResources resources = new(directory!);
        NativeMusicCatalog catalog = new(resources.Resources);
        string path = resources.ResolveInstallationFile(catalog.MusicFileResolved(track));
        Assert.Equal(".ogg", Path.GetExtension(path));
        PcmAudio decoded = PcmAudioDecoder.ReadFile(tools, path);
        ExternalMusicLoop loop = ExternalMusicLoop.Read(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken), decoded);
        const int frameBytes = 2 * sizeof(short);
        int start = loop.StartByte / frameBytes;
        int end = loop.EndByte / frameBytes;
        Assert.Equal(repeats, start > 0);

        PcmMixer mixer = new();
        using FieldAudioPresentation presentation = new(directory!, tools) { OutputFactory = () => new(mixer) };
        presentation.PlayMusic(track, 0, 127, -1, identityResolved: true);
        await WaitForMusic(presentation);

        const int before = 32;
        const int after = 64;
        short[] block = new short[8192];
        for (int frame = 0; frame < end - before;)
        {
            int count = Math.Min(block.Length / 2, end - before - frame);
            mixer.Render(block.AsSpan(0, count * 2));
            frame += count;
        }
        short[] boundary = new short[(before + after) * 2];
        mixer.Render(boundary);

        double gain = Math.Pow(10, FieldAudioPresentation.OutputGain(catalog.SoundVolume(127), 100) / 2000d);
        for (int sample = 0; sample < boundary.Length; sample++)
        {
            int source = sample < before * 2 ? (end - before) * 2 + sample : start * 2 + sample - before * 2;
            short expected = sample >= before * 2 && !repeats ? (short)0 : (short)(BinaryPrimitives.ReadInt16LittleEndian(decoded.Bytes.AsSpan(source * sizeof(short))) * gain);
            Assert.Equal(expected, boundary[sample]);
        }
        GameplaySaveAudioPresentation captured = Assert.IsType<GameplaySaveAudioPresentation>(presentation.CapturePlaybackPositions());
        GameplaySaveAudioPosition position = Assert.Single(Assert.Single(captured.Music).Positions);
        Assert.Equal(start, position.LoopStart);
        Assert.Equal(end, position.LoopEnd);
        Assert.Equal(repeats ? start + after : end, position.Position);
        Assert.Equal(repeats ? 1 : 0, position.StartPoint);

        PcmMixer restoredMixer = new();
        using FieldAudioPresentation restored = new(directory!, tools) { OutputFactory = () => new(restoredMixer) };
        restored.SetPlaybackResumePositions(captured);
        restored.PlayMusic(track, 0, 127, -1, identityResolved: true);
        Assert.Equal(position, await WaitForMusic(restored));
        short[] uninterrupted = new short[128];
        short[] resumed = new short[uninterrupted.Length];
        mixer.Render(uninterrupted);
        restoredMixer.Render(resumed);
        Assert.Equal(uninterrupted, resumed);
    }

    private static async Task<GameplaySaveAudioPosition> WaitForMusic(FieldAudioPresentation presentation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            presentation.Update();
            Assert.Null(presentation.Error);
            if (presentation.CapturePlaybackPositions()?.Music.SingleOrDefault()?.Positions.Single() is GameplaySaveAudioPosition position)
            {
                return position;
            }
            await Task.Delay(5, timeout.Token);
        }
    }
}
