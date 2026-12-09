using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyAudio(PcmAudioOutput output, Func<int, ImmutableArray<byte>> readWave, Func<ChocoboWorldMusic, ImmutableArray<byte>>? readMusic = null, Func<CancellationToken, Task<byte[]>>? readInstrumentBank = null) : IDisposable
{
    private const int MusicTicksPerQuarter = 480;
    // Keep the installed bank's battle mix below full-scale PCM at 100% music volume.
    internal const int MusicBankGain = -200;
    internal const int BattleStartWave = 115;
    internal const int WinWave = 110;
    internal const int RecoveryWave = 113;
    internal const int RestWave = 117;
    internal const int SceneJingleWave = 118;
    internal const int MogArrivalWave = 119;
    internal const int MogSceneWave = 120;
    internal const int FindWave = 121;
    internal const int LevelUpWave = 111;

    internal Func<int, IReadOnlyList<PcmAudio>>? ReadFallbackEffect { get; init; }
    internal Func<ChocoboWorldMusic, ResourceContent?>? FindMusicReplacement { get; init; }
    internal Func<ChocoboWorldMusic, ResourceContent?>? FindFallbackMusic { get; init; }
    internal Func<ChocoboWorldMusic, ResourceContent, CancellationToken, Task<PreparedPcmMusic>>? DecodeVorbis { get; init; }
    internal Func<ChocoboWorldMusic, ResourceContent, CancellationToken, Task<SegmentMusicSource>>? DecodeSegment { get; init; }
    internal Func<int, ResourceContent?>? FindJingle { get; init; }
    internal Func<int, ResourceContent, CancellationToken, Task<PcmAudio>>? DecodeJingle { get; init; }

    private readonly Dictionary<int, PcmAudio> jingles = [];
    private readonly HashSet<int> unavailableJingles = [];
    private AudioDecodeQueue? jingleQueue;
    private int? pendingJingle;
    private PcmAudioOutput.Buffer? playingJingle;

    private readonly Dictionary<int, IReadOnlyList<PcmAudio>> effects = [];
    private readonly HashSet<ChocoboWorldMusic> unavailableTracks = [];
    private readonly List<PcmAudioOutput.Buffer> playing = [];
    private ChocoboWorldMusic? desiredMusic;
    private AudioDecodeQueue? musicQueue;
    private SegmentMusicBank? musicBank;
    private SegmentMusicSource? music;
    private PcmMusicPlayback? streamedMusic;
    private int musicGain;
    private bool sceneJingleReady = true;

    internal static int? Cue(ChocoboWorldPlayState? before, ChocoboWorldPlayState after, bool sceneJingleReady = true)
    {
        int phase = after.World[47];
        if (before?.World[47] != phase)
        {
            switch (phase)
            {
                case 3:
                    return BattleStartWave;
                case 8:
                    return RecoveryWave;
                case >= 9 and <= 16:
                    return RestWave;
            }
        }
        if (before is null)
        {
            return null;
        }
        if (after.Level > before.Level)
        {
            return LevelUpWave;
        }
        if (phase == 3 && after.World[52] == 16 && before.World[52] != 16)
        {
            return WinWave;
        }
        if (before.World[47] != 2 || before.World[52] != 1)
        {
            return null;
        }
        return (before.EventKind, before.World[55], before.AnimationTicks) switch
        {
            (0, 1, 163) => MogArrivalWave,
            (0, 1, 105) => MogSceneWave,
            (4 or 10, 1, _) when sceneJingleReady => SceneJingleWave,
            (5 or 6, 2, 0) => FindWave,
            (11, 1, 173) => SceneJingleWave,
            _ => null
        };
    }

    internal void Update(int percent)
    {
        if (playing.Count == 0)
        {
            return;
        }
        if (percent == 0)
        {
            StopEffects();
            return;
        }
        int gain = FieldAudioPresentation.OutputGain(0, percent);
        for (int index = playing.Count - 1; index >= 0; index--)
        {
            PcmAudioOutput.Buffer voice = playing[index];
            if (!voice.IsPlaying)
            {
                voice.Dispose();
                playing.RemoveAt(index);
            }
            else if (voice.GainValue != gain)
            {
                voice.Volume(gain);
            }
        }
    }

    internal void UpdatePlaybackState(ChocoboWorldPlayState? before, ChocoboWorldPlayState after, int soundVolume)
    {
        int? wave = Cue(before, after, sceneJingleReady);
        ChocoboWorldMusic? desired = desiredMusic;
        if (wave is SceneJingleWave or MogArrivalWave)
        {
            desired = null;
        }
        if (wave == WinWave)
        {
            bool useInstalledFanfare = FindFallbackMusic is not null && readWave(WinWave).IsDefaultOrEmpty;
            desired = useInstalledFanfare ? ChocoboWorldMusic.Victory : null;
            if (useInstalledFanfare)
            {
                wave = null;
                Stop();
            }
        }
        int phase = after.World[47];
        if (before?.World[47] != phase)
        {
            desired = phase switch
            {
                1 => ChocoboWorldMusic.Travel,
                3 => ChocoboWorldMusic.Battle,
                >= 8 and <= 16 => null,
                _ => desiredMusic
            };
        }
        if (desired != desiredMusic)
        {
            musicQueue?.CancelAll();
            RemoveMusic();
            desiredMusic = desired;
        }
        if (wave == SceneJingleWave && before?.EventKind is 4 or 10)
        {
            sceneJingleReady = false;
        }
        if (before?.World[47] == 2 && before.World[52] is 1 or 6 && phase != 2)
        {
            sceneJingleReady = true;
        }
        if (wave is int id)
        {
            if (FindJingle?.Invoke(id) is { } jingle)
            {
                Stop();
                pendingJingle = id;
                QueueJingle(id, jingle);
            }
            else
            {
                Play(id, soundVolume);
            }
        }
    }

    internal void PreloadJingles()
    {
        foreach (int id in new[] { SceneJingleWave, MogArrivalWave, MogSceneWave })
        {
            if (FindJingle?.Invoke(id) is { } jingle)
            {
                QueueJingle(id, jingle);
            }
        }
    }

    private void QueueJingle(int id, ResourceContent content)
    {
        if (DecodeJingle is not { } decode || jingles.ContainsKey(id) || unavailableJingles.Contains(id))
        {
            return;
        }
        jingleQueue ??= new AudioDecodeQueue(ReportFailure);
        if (!jingleQueue.IsPending(id))
        {
            jingleQueue.Queue(id, token => decode(id, content, token), clip => jingles[id] = clip, exception =>
            {
                unavailableJingles.Add(id);
                ReportFailure(exception);
            });
        }
    }

    private void UpdateJingle(int percent)
    {
        jingleQueue?.Pump();
        int gain = FieldAudioPresentation.OutputGain(0, percent);
        if (playingJingle is { } voice)
        {
            voice.Volume(gain);
            voice.Resume();
            if (!voice.IsPlaying)
            {
                voice.Dispose();
                playingJingle = null;
            }
        }
        if (pendingJingle is not int id)
        {
            return;
        }
        if (percent == 0 || unavailableJingles.Contains(id))
        {
            pendingJingle = null;
        }
        else if (jingles.TryGetValue(id, out PcmAudio? clip))
        {
            pendingJingle = null;
            playingJingle = output.Create(clip.Bytes, clip.SampleRate, clip.Channels, output.Music);
            playingJingle.Volume(gain);
            playingJingle.Play(loop: false);
        }
    }

    internal void UpdateMusic(int percent)
    {
        UpdateJingle(percent);
        if (desiredMusic is not { } track)
        {
            return;
        }
        musicGain = FieldAudioPresentation.OutputGain(MusicBankGain, percent);
        musicQueue?.Pump();
        if (music is { } active)
        {
            if (active.Error is { } error)
            {
                MusicFailed(track, error);
                return;
            }
            active.Volume(musicGain);
            active.Resume();
            return;
        }
        if (streamedMusic is { } streamed)
        {
            streamed.SetGain(musicGain);
            streamed.Pause(false);
            return;
        }
        if (percent == 0 || unavailableTracks.Contains(track) || musicQueue?.IsPending(this) == true)
        {
            return;
        }
        ResourceContent? replacement = FindMusicReplacement?.Invoke(track);
        ResourceContent? fallback = FindFallbackMusic?.Invoke(track);
        ImmutableArray<byte> midi = readMusic?.Invoke(track) ?? default;
        if (replacement is null && fallback is null && (midi.IsDefaultOrEmpty || readInstrumentBank is null))
        {
            unavailableTracks.Add(track);
            return;
        }
        musicQueue ??= new AudioDecodeQueue(ReportFailure);
        musicQueue.Queue(this, token => PrepareMusic(track, replacement, midi, fallback, token), prepared =>
        {
            if (prepared.Midi is { } original)
            {
                original.Volume(musicGain);
                output.AddSource(original, output.Music);
                music = original;
            }
            else if (prepared.Stream is { } pcm)
            {
                streamedMusic = pcm.Start(output, 0, loopStarted: false, musicGain, volume: 100, paused: false);
            }
            else
            {
                unavailableTracks.Add(track);
            }
        }, failed: exception => MusicFailed(track, exception));
    }

    private async Task<(SegmentMusicSource? Midi, PreparedPcmMusic? Stream)> PrepareMusic(ChocoboWorldMusic track, ResourceContent? replacement, ImmutableArray<byte> midi, ResourceContent? fallback, CancellationToken token)
    {
        if (replacement is not null && DecodeVorbis is { } decode)
        {
            try
            {
                return (null, await decode(track, replacement, token).ConfigureAwait(false));
            }
            catch (Exception exception) when (IsAudioError(exception))
            {
                ReportFailure(exception);
            }
        }
        if (!midi.IsDefaultOrEmpty && readInstrumentBank is not null)
        {
            try
            {
                musicBank ??= new SegmentMusicBank(await readInstrumentBank(token).ConfigureAwait(false));
                token.ThrowIfCancellationRequested();
                return (musicBank.PrepareMidiStream(midi.AsSpan(), MusicTicksPerQuarter, output.SampleRate, 0), null);
            }
            catch (Exception exception) when (IsAudioError(exception))
            {
                ReportFailure(exception);
            }
        }
        if (fallback is null)
        {
            return (null, null);
        }
        if (Path.GetExtension(fallback.Key.Path) == ".sgt" && DecodeSegment is { } decodeSegment)
        {
            return (await decodeSegment(track, fallback, token).ConfigureAwait(false), null);
        }
        return DecodeVorbis is { } decodeFallback ? (null, await decodeFallback(track, fallback, token).ConfigureAwait(false)) : (null, null);
    }

    private void MusicFailed(ChocoboWorldMusic track, Exception exception)
    {
        RemoveMusic();
        unavailableTracks.Add(track);
        ReportFailure(exception);
    }

    private void RemoveMusic()
    {
        streamedMusic?.Dispose();
        streamedMusic = null;
        if (music is { } active)
        {
            output.RemoveSource(active);
            music = null;
        }
    }

    internal void Play(int id, int percent)
    {
        if (percent == 0)
        {
            return;
        }
        try
        {
            if (!effects.TryGetValue(id, out var clips))
            {
                clips = ReadEffect(id);
                effects.Add(id, clips);
            }
            if (clips.Count == 0)
            {
                return;
            }
            Stop();
            int gain = FieldAudioPresentation.OutputGain(0, percent);
            foreach (PcmAudio clip in clips)
            {
                PcmAudioOutput.Buffer voice = output.Create(clip.Bytes, clip.SampleRate, clip.Channels, output.Effects);
                playing.Add(voice);
                voice.Volume(gain);
                voice.Play(loop: false);
            }
        }
        catch (Exception exception) when (IsAudioError(exception))
        {
            Stop();
            ReportFailure(exception);
        }
    }

    private IReadOnlyList<PcmAudio> ReadEffect(int id)
    {
        try
        {
            ImmutableArray<byte> content = readWave(id);
            if (!content.IsDefaultOrEmpty)
            {
                DecodedWave wave = WaveFileDecoder.Read(content.ToArray());
                return [new(wave.Pcm, wave.SampleRate, wave.Channels)];
            }
        }
        catch (Exception exception) when (IsAudioError(exception))
        {
            ReportFailure(exception);
        }
        try
        {
            return ReadFallbackEffect?.Invoke(id) ?? [];
        }
        catch (Exception exception) when (IsAudioError(exception))
        {
            ReportFailure(exception);
            return [];
        }
    }

    private static bool IsAudioError(Exception exception) => exception is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or DllNotFoundException or System.ComponentModel.Win32Exception;

    private static void ReportFailure(Exception exception) => Console.Error.WriteLine($"Chocobo World audio: {exception.Message}");

    internal void Stop()
    {
        pendingJingle = null;
        playingJingle?.Dispose();
        playingJingle = null;
        StopEffects();
    }

    private void StopEffects()
    {
        foreach (PcmAudioOutput.Buffer voice in playing)
        {
            voice.Dispose();
        }
        playing.Clear();
    }

    internal void CopyPlaybackStateTo(ChocoboJourneyAudio destination)
    {
        destination.desiredMusic = desiredMusic;
        destination.sceneJingleReady = sceneJingleReady;
    }

    internal void Pause()
    {
        StopEffects();
        playingJingle?.Pause();
        music?.Pause();
        streamedMusic?.Pause(true);
    }

    public void Dispose()
    {
        Stop();
        RemoveMusic();
        musicQueue?.Dispose();
        jingleQueue?.Dispose();
        musicQueue = null;
        effects.Clear();
    }
}
