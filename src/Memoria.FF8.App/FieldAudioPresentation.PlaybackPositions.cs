using System.Security.Cryptography;
using System.Text;
using Memoria.FF8.Runtime;
using Memoria.FF8.Audio;

namespace Memoria.FF8;

internal sealed partial class FieldAudioPresentation
{
    private readonly Dictionary<int, Func<int, GameplaySaveAudioPosition[]?>> musicPositionCaptures = [];
    private GameplaySaveAudioPresentation? playbackResumePositions;
    private readonly Dictionary<MusicKind, int?> musicBackendOwners = [];

    public void SetPlaybackResumePositions(GameplaySaveAudioPresentation? saved)
    {
        playbackResumePositions = saved?.Version == 1 ? saved : null;
    }

    public GameplaySaveAudioPresentation? CapturePlaybackPositions()
    {
        try
        {
            GameplaySaveAudioPresentation Capture(int queued)
            {
                List<GameplaySaveAudioTrack> tracks = [];
                for (int slot = 0; slot < musicIds.Length; slot++)
                {
                    if (musicIds[slot] >= 0 && musicPositionCaptures.TryGetValue(slot, out var capture) && capture(queued) is { Length: > 0 } positions)
                    {
                        tracks.Add(new(slot, musicIds[slot], positions));
                    }
                }
                List<GameplaySaveAudioVoice> ambient = [];
                foreach (var pair in engine?.Scene.GameplayLoopSounds ?? System.Collections.Immutable.ImmutableDictionary<int, GameplaySaveFieldLoopSound>.Empty)
                {
                    if (voices.TryGetValue(pair.Key, out Voice? voice) && voice.PlaybackPosition is { } read)
                    {
                        ambient.Add(new(pair.Key, pair.Value.EffectId, read(queued)));
                    }
                }
                return new(1, tracks.ToArray(), ambient.ToArray())
                {
                    MusicBackends = CaptureMusicBackends()
                };
            }
            return sound is null ? Capture(0) : sound.CapturePlaybackPosition(Capture);
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException or ArgumentOutOfRangeException or TimeoutException or System.Text.Json.JsonException)
        {
            Console.WriteLine($"audio-position=NotCaptured reason={exception.Message}");
            return null;
        }
    }

    private GameplaySaveMusicBackend[]? CaptureMusicBackends()
    {
        GameplaySaveMusicBackend[] backends = musicBackendOwners.Where(pair => pair.Value is not int owner || musicKinds[owner] == pair.Key && musicIds[owner] >= 0).OrderBy(pair => pair.Key).Select(pair => new GameplaySaveMusicBackend(pair.Key == MusicKind.Midi ? NativeMusicPlaybackMode.Midi : NativeMusicPlaybackMode.Wave, musicKinds[0] == pair.Key ? musicIds[0] : null, musicKinds[1] == pair.Key ? musicIds[1] : null, pair.Value)).ToArray();
        return backends.Length == 0 ? null : backends;
    }

    private GameplaySaveAudioPosition? ResumeMusicPosition(int slot, int track, int part, string backend, string fingerprint)
    {
        GameplaySaveAudioTrack? saved = playbackResumePositions?.Music?.FirstOrDefault(item => item is not null && item.Slot == slot && item.MusicId == track);
        GameplaySaveAudioPosition? position = saved?.Positions?.ElementAtOrDefault(part);
        return CompatiblePosition(position, backend, fingerprint) ? position : null;
    }

    private void DiscardMusicResumePosition(int slot)
    {
        if (playbackResumePositions is { } saved)
        {
            playbackResumePositions = saved with { Music = saved.Music?.Where(track => track is not null && track.Slot != slot).ToArray() ?? [] };
        }
    }

    private void DiscardAmbientResumePosition(int voice)
    {
        if (playbackResumePositions is { } saved)
        {
            playbackResumePositions = saved with { Ambient = saved.Ambient?.Where(sound => sound is not null && sound.Voice != voice).ToArray() ?? [] };
        }
    }

    private GameplaySaveAudioPosition? ResumeAmbientPosition(int voice, string fingerprint)
    {
        uint? effect = engine?.Scene.GameplayLoopSounds?.GetValueOrDefault(voice)?.EffectId;
        GameplaySaveAudioPosition? saved = playbackResumePositions?.Ambient?.FirstOrDefault(item => item is not null && item.Voice == voice && item.EffectId == effect)?.Position;
        return CompatiblePosition(saved, "pcm16-v1", fingerprint) ? saved : null;
    }

    internal static bool CompatiblePosition(GameplaySaveAudioPosition? saved, string backend, string fingerprint)
    {
        return saved is not null && saved.Backend == backend && saved.Fingerprint == fingerprint && saved.Unit == "source-frames" && saved.Position >= 0 && saved.SampleRate > 0 && saved.Channels is 1 or 2 && saved.LoopStart >= 0 && saved.LoopEnd >= saved.LoopStart;
    }

    internal static string PcmFingerprint(PcmAudio pcm, long loopStart, long loopEnd)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.UTF8.GetBytes($"pcm16-v1:{pcm.SampleRate}:{pcm.Channels}:{loopStart}:{loopEnd}:"));
        hash.AppendData(pcm.Bytes);
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private MusicPlaybackPosition? ResumeSegmentPosition(int slot, int track)
    {
        GameplaySaveAudioPosition? position = playbackResumePositions?.Music?.FirstOrDefault(item => item is not null && item.Slot == slot && item.MusicId == track)?.Positions?.FirstOrDefault();
        if (position is null || position.Backend != "sgt-dls-v1" || position.Unit != "rendered-frames" || position.Fingerprint is not { Length: 64 } || position.Position < 0 || position.SampleRate <= 0 || position.StartPoint < 0 || !double.IsFinite(position.InitialSystemGain))
        {
            return null;
        }
        return new(position.Fingerprint, new(position.Position, position.SampleRate, position.StartPoint, position.InitialSystemGain, focusPaused || nativeMidiPaused));
    }

    private void RegisterSegmentPosition(int slot, SegmentMusicSource source)
    {
        musicPositionCaptures[slot] = queued =>
        {
            MusicPlaybackPosition? position = source.CapturePosition(queued);
            return position is null ? null : [new("sgt-dls-v1", position.ContentSha256, "rendered-frames", position.Position.Frames, position.Position.SampleRate, 2, 0, 0, position.Position.StartPoint, position.Position.InitialSystemGain, position.Position.Paused)];
        };
    }

    private PcmMusicPlayback StartPcmMusic(PreparedPcmMusic prepared, int slot, int track, int gain, int volume, double positionFrames = 0)
    {
        PcmAudio pcm = prepared.Pcm;
        ExternalMusicLoop loop = prepared.Loop;
        string fingerprint = PcmFingerprint(pcm, loop.StartByte, loop.EndByte);
        GameplaySaveAudioPosition? saved = ResumeMusicPosition(slot, track, 0, "pcm16-v1", fingerprint);
        bool restoreLoop = false;
        if (ValidPcmPosition(saved, pcm, loop.StartByte, loop.EndByte, allowEnd: !prepared.Repeats))
        {
            positionFrames = saved!.Position + saved.FractionalFrame;
            restoreLoop = saved.StartPoint == 1;
        }
        PcmMusicPlayback output = prepared.Start(Sound, positionFrames, restoreLoop, gain, volume, focusPaused || nativeMidiPaused);
        DiscardMusicResumePosition(slot);
        musicPositionCaptures[slot] = queued =>
        {
            (double frames, bool repeating) = output.CaptureFramePosition(queued);
            return [CreatePcmPosition(frames, repeating && loop.StartByte > 0, pcm, fingerprint, loop.StartByte, loop.EndByte)];
        };
        return output;
    }

    private static GameplaySaveAudioPosition CapturePcmPosition(PcmAudioOutput.Buffer primary, PcmAudioOutput.Buffer? loop, bool loopStarted, PcmAudio pcm, string fingerprint, int loopStart, int loopEnd, int queued)
    {
        bool repeating = loopStarted && loop?.HasStartedBeforeQueuedFrames(queued) == true;
        double frames = repeating ? loopStart / (pcm.Channels * 2) + loop!.PositionFramesBeforeQueuedFrames(queued) : primary.PositionFramesBeforeQueuedFrames(queued);
        return CreatePcmPosition(frames, repeating, pcm, fingerprint, loopStart, loopEnd);
    }

    private static GameplaySaveAudioPosition CreatePcmPosition(double frames, bool repeating, PcmAudio pcm, string fingerprint, int loopStart, int loopEnd)
    {
        long whole = (long)frames;
        return new("pcm16-v1", fingerprint, "source-frames", whole, pcm.SampleRate, pcm.Channels, loopStart / (pcm.Channels * 2), loopEnd / (pcm.Channels * 2), repeating ? 1 : 0) { FractionalFrame = frames - whole };
    }

    private static bool ValidPcmPosition(GameplaySaveAudioPosition? saved, PcmAudio pcm, int loopStart, int loopEnd, bool allowEnd = false)
    {
        int frameBytes = pcm.Channels * sizeof(short);
        int endFrames = loopEnd / frameBytes;
        if (saved is null || !double.IsFinite(saved.FractionalFrame) || saved.FractionalFrame is < 0 or >= 1 || saved.SampleRate != pcm.SampleRate || saved.Channels != pcm.Channels || saved.LoopStart != loopStart / frameBytes || saved.LoopEnd != endFrames)
        {
            return false;
        }
        if (allowEnd && saved.Position == endFrames)
        {
            return saved.StartPoint == 0 && saved.FractionalFrame == 0;
        }
        return saved.Position < endFrames && (saved.StartPoint == 0 || saved.StartPoint == 1 && loopStart > 0 && saved.Position >= loopStart / frameBytes);
    }
}
