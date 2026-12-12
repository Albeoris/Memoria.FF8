using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF8.Resources;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class MountedMusicBackendReplacementTests
{
    [Theory]
    [InlineData(42, 41, 0)]
    [InlineData(42, 41, 1)]
    [InlineData(3, 6, 0)]
    [InlineData(3, 6, 1)]
    public async Task Same_backend_replacement_captures_only_the_actual_owner_and_older_slot_stop_stops_it(int first, int second, int firstSlot)
    {
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = Create(mixer);
        audio.QueueStreamMusic("first.wav", firstSlot, first, 127, false);
        await Ready(audio, first);
        audio.QueueStreamMusic("second.wav", 1 - firstSlot, second, 127, false);
        await Ready(audio, second);
        GameplaySaveAudioTrack actual = Assert.Single(audio.CapturePlaybackPositions()!.Music);
        Assert.Equal(1 - firstSlot, actual.Slot);
        Assert.Equal(second, actual.MusicId);
        short[] frame = new short[200];
        mixer.Render(frame);
        Assert.Contains(frame, value => value != 0);
        GameplaySaveAudioPresentation saved = JsonSerializer.Deserialize<GameplaySaveAudioPresentation>(JsonSerializer.Serialize(audio.CapturePlaybackPositions()))!;
        NativeMusicPlaybackState facts = NativeMusicPlaybackState.FromColdProcess().PlayEncoded46B530(firstSlot, checked((byte)(first + 1)), 127).PlayEncoded46B530(1 - firstSlot, checked((byte)(second + 1)), 127);
        PcmMixer restoredMixer = new();
        using FieldAudioPresentation restored = Create(restoredMixer, mounted: true);
        restored.SetPlaybackResumePositions(saved);
        restored.ResumeMusic(facts);
        Assert.Null(restored.Error);
        await Ready(restored, second);
        Assert.Equal(Assert.Single(saved.Music).Positions[0].Position, Assert.Single(restored.CapturePlaybackPositions()!.Music).Positions[0].Position);
        short[] expected = new short[200];
        mixer.Render(expected);
        restoredMixer.Render(frame);
        Assert.Equal(expected, frame);
        restored.Execute(new NativeMusicStop(1, 0, 0, 0, 0, 0, (uint)firstSlot, firstSlot, firstSlot, true, GlobalSoundBackendStatus.Muted));
        restoredMixer.Render(frame);
        Assert.All(frame, value => Assert.Equal(0, value));
        Assert.Empty(restored.CapturePlaybackPositions()!.Music);
        audio.Execute(new NativeMusicStop(1, 0, 0, 0, 0, 0, (uint)firstSlot, firstSlot, firstSlot, true, GlobalSoundBackendStatus.Muted));
        mixer.Render(frame);
        Assert.All(frame, value => Assert.Equal(0, value));
        Assert.Empty(audio.CapturePlaybackPositions()!.Music);
        Assert.Null(audio.Error);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public async Task Mounted_midi_replaces_pending_or_live_native_segment_on_either_slot(bool active, int firstSlot)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "Data", "Music", "dmusic", "FF8.dls")), "An installed native segment and instrument bank are required.");
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = Create(mixer);
        audio.PlayMusic(42, firstSlot, 127, -1, identityResolved: true);
        if (active)
        {
            await Ready(audio, 42);
            Assert.True(audio.IsMidiPlaying);
        }
        audio.QueueStreamMusic("replacement.wav", 1 - firstSlot, 41, 127, false);
        Assert.False(audio.IsMidiPlaying);
        await Ready(audio, 41);
        for (int pump = 0; pump < 20; pump++)
        {
            audio.Update();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Assert.False(audio.IsMidiPlaying);
        GameplaySaveAudioTrack actual = Assert.Single(audio.CapturePlaybackPositions()!.Music);
        Assert.Equal(41, actual.MusicId);
        Assert.Equal(1 - firstSlot, actual.Slot);
        short[] frame = new short[200];
        mixer.Render(frame);
        Assert.Contains(frame, value => value != 0);
        Assert.Null(audio.Error);
    }

    [Theory]
    [InlineData(42, 41, 0)]
    [InlineData(42, 41, 1)]
    [InlineData(3, 6, 0)]
    [InlineData(3, 6, 1)]
    public async Task Explicit_older_slot_stop_survives_capture_reload_without_restarting_the_retained_logical_selection(int first, int second, int firstSlot)
    {
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = Create(mixer);
        audio.QueueStreamMusic("first.wav", firstSlot, first, 127, false);
        await Ready(audio, first);
        audio.QueueStreamMusic("second.wav", 1 - firstSlot, second, 127, false);
        await Ready(audio, second);
        audio.Execute(new NativeMusicStop(1, 0, 0, 0, 0, 0, (uint)firstSlot, firstSlot, firstSlot, true, GlobalSoundBackendStatus.Muted));
        NativeMusicPlaybackState facts = NativeMusicPlaybackState.FromColdProcess().PlayEncoded46B530(firstSlot, checked((byte)(first + 1)), 127).PlayEncoded46B530(1 - firstSlot, checked((byte)(second + 1)), 127).Stop46C060(firstSlot);
        GameplaySaveAudioPresentation saved = JsonSerializer.Deserialize<GameplaySaveAudioPresentation>(JsonSerializer.Serialize(audio.CapturePlaybackPositions()))!;
        Assert.Empty(saved.Music);
        PcmMixer restoredMixer = new();
        using FieldAudioPresentation restored = Create(restoredMixer, mounted: true);
        restored.SetPlaybackResumePositions(saved);
        restored.ResumeMusic(facts);
        Assert.Null(restored.Error);
        for (int pump = 0; pump < 20; pump++)
        {
            restored.Update();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Assert.Empty(restored.CapturePlaybackPositions()!.Music);
        short[] frame = new short[200];
        restoredMixer.Render(frame);
        Assert.All(frame, value => Assert.Equal(0, value));
        restored.ResumeMusic(facts);
        await Ready(restored, second);
        restoredMixer.Render(frame);
        Assert.Contains(frame, value => value != 0);
    }

    [Theory]
    [InlineData(42, 3, 6, 0)]
    [InlineData(42, 3, 6, 1)]
    [InlineData(3, 42, 41, 0)]
    [InlineData(3, 42, 41, 1)]
    public async Task Pending_decode_has_no_stopped_proof_and_preserves_the_other_backend(int first, int prior, int pendingTrack, int firstSlot)
    {
        PcmMixer mixer = new();
        TaskCompletionSource<PcmAudio> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using FieldAudioPresentation audio = Create(mixer, pending: pending);
        audio.QueueStreamMusic("first.wav", firstSlot, first, 127, false);
        await Ready(audio, first);
        audio.QueueStreamMusic("prior.wav", 1 - firstSlot, prior, 127, false);
        await Ready(audio, prior);
        audio.Execute(new NativeMusicStop(1, 0, 0, 0, 0, 0, (uint)(1 - firstSlot), 1 - firstSlot, 1 - firstSlot, true, GlobalSoundBackendStatus.Muted));
        NativeMusicPlaybackMode mode = NativeMusicRouting.Mode46B530(prior);
        Assert.Contains(audio.CapturePlaybackPositions()!.MusicBackends!, item => item.Mode == mode && item.SelectedSlot is null);
        audio.QueueStreamMusic("pending.wav", 1 - firstSlot, pendingTrack, 127, false);
        GameplaySaveAudioPresentation saved = JsonSerializer.Deserialize<GameplaySaveAudioPresentation>(JsonSerializer.Serialize(audio.CapturePlaybackPositions()))!;
        Assert.Equal(first, Assert.Single(saved.Music).MusicId);
        Assert.DoesNotContain(saved.MusicBackends ?? [], item => item.Mode == mode && item.SelectedSlot is null);
        Assert.Contains(saved.MusicBackends!, item => item.Mode == mode && item.SelectedSlot == 1 - firstSlot);
        short[] frame = new short[200];
        mixer.Render(frame);
        Assert.Contains(frame, value => value != 0);
        pending.SetResult(new PcmAudio(new byte[44100 * 4], 44100, 2));
        await Ready(audio, pendingTrack);
        Assert.Equal(2, audio.CapturePlaybackPositions()!.Music.Length);
        NativeMusicPlaybackState facts = NativeMusicPlaybackState.FromColdProcess().PlayEncoded46B530(firstSlot, checked((byte)(first + 1)), 127).PlayEncoded46B530(1 - firstSlot, checked((byte)(pendingTrack + 1)), 127);
        PcmMixer restoredMixer = new();
        using FieldAudioPresentation restored = Create(restoredMixer, mounted: true);
        restored.SetPlaybackResumePositions(saved);
        restored.ResumeMusic(facts);
        Assert.Null(restored.Error);
        await Ready(restored, first);
        await Ready(restored, pendingTrack);
        Assert.Equal(2, restored.CapturePlaybackPositions()!.Music.Length);
    }

    [Theory]
    [InlineData(42, 41, 0)]
    [InlineData(42, 41, 1)]
    [InlineData(3, 6, 0)]
    [InlineData(3, 6, 1)]
    public async Task Same_backend_pending_selection_resumes_its_actual_owner_without_a_synthetic_playhead(int first, int second, int firstSlot)
    {
        PcmMixer mixer = new();
        TaskCompletionSource<PcmAudio> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using FieldAudioPresentation audio = Create(mixer, pending: pending);
        audio.QueueStreamMusic("first.wav", firstSlot, first, 127, false);
        await Ready(audio, first);
        audio.QueueStreamMusic("pending.wav", 1 - firstSlot, second, 127, false);
        GameplaySaveAudioPresentation saved = JsonSerializer.Deserialize<GameplaySaveAudioPresentation>(JsonSerializer.Serialize(audio.CapturePlaybackPositions()))!;
        Assert.Empty(saved.Music);
        GameplaySaveMusicBackend owner = Assert.Single(saved.MusicBackends!);
        Assert.Equal(1 - firstSlot, owner.SelectedSlot);
        short[] frame = new short[200];
        mixer.Render(frame);
        Assert.All(frame, value => Assert.Equal(0, value));
        NativeMusicPlaybackState facts = NativeMusicPlaybackState.FromColdProcess().PlayEncoded46B530(firstSlot, checked((byte)(first + 1)), 127).PlayEncoded46B530(1 - firstSlot, checked((byte)(second + 1)), 127);
        PcmMixer restoredMixer = new();
        using FieldAudioPresentation restored = Create(restoredMixer, mounted: true);
        restored.SetPlaybackResumePositions(RecreateGame.CopySavedAudio(saved));
        restored.ResumeMusic(facts);
        Assert.Null(restored.Error);
        await Ready(restored, second);
        GameplaySaveAudioTrack actual = Assert.Single(restored.CapturePlaybackPositions()!.Music);
        Assert.Equal(1 - firstSlot, actual.Slot);
        Assert.Equal(0, Assert.Single(actual.Positions).Position);
        restoredMixer.Render(frame);
        Assert.Contains(frame, value => value != 0);
        restored.Execute(new NativeMusicStop(1, 0, 0, 0, 0, 0, (uint)firstSlot, firstSlot, firstSlot, true, GlobalSoundBackendStatus.Muted));
        restoredMixer.Render(frame);
        Assert.All(frame, value => Assert.Equal(0, value));
        Assert.Empty(restored.CapturePlaybackPositions()!.Music);
    }

    private static FieldAudioPresentation Create(PcmMixer mixer, bool mounted = false, TaskCompletionSource<PcmAudio>? pending = null)
    {
        byte[] pcm = new byte[44100 * 4];
        for (int offset = 0; offset < pcm.Length; offset += 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset), 1000);
        }
        return new(TestResources.GameDirectory, "")
        {
            OutputFactory = () => new(mixer),
            FindVorbisMusic = mounted ? _ => new ResourceContent(new ResourceKey("fixture.wav"), "audio", 0, "synthetic", () => new MemoryStream([])) : null,
            DecodeOverride = (path, _, token) => pending is not null && path == "pending.wav" ? pending.Task.WaitAsync(token) : Task.FromResult(new PcmAudio(pcm, 44100, 2))
        };
    }

    private static async Task Ready(FieldAudioPresentation audio, int track)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        while (audio.CapturePlaybackPositions()?.Music.Any(item => item.MusicId == track) != true)
        {
            audio.Update();
            Assert.Null(audio.Error);
            await Task.Delay(5, timeout.Token);
        }
    }
}
