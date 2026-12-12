using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyAudio(PcmAudioOutput output, ChocoboWorldPresentationAssets resources, string toolsDirectory, ChocoboJourneyInstalledAudio? installed = null, ChocoboAudioSettings? settings = null) : IDisposable
{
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

    private readonly Dictionary<ChocoboAudioCue, ResourceContent> customTracks = ResolveCustomTracks(installed, settings);
    private bool UseMemoriaPreset => settings?.Preset == ChocoboAudioPreset.Memoria && installed is not null;
    private int soundVolume;
    private bool jinglesPreloaded;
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
    private SegmentMusicSource? music;
    private PcmMusicPlayback? streamedMusic;
    private int musicGain;
    private bool sceneJingleReady = true;

    private static Dictionary<ChocoboAudioCue, ResourceContent> ResolveCustomTracks(ChocoboJourneyInstalledAudio? installed, ChocoboAudioSettings? settings)
    {
        Dictionary<ChocoboAudioCue, ResourceContent> tracks = [];
        if (installed is not null && settings?.Preset == ChocoboAudioPreset.Custom)
        {
            foreach (ChocoboAudioCue cue in Enum.GetValues<ChocoboAudioCue>())
            {
                if (settings.Track(cue) is not int track)
                {
                    continue;
                }
                try
                {
                    if (installed.FindTrack(track) is { } content)
                    {
                        tracks.Add(cue, content);
                    }
                }
                catch (Exception exception) when (IsAudioError(exception))
                {
                    ReportFailure(exception);
                }
            }
        }
        return tracks;
    }

    private ResourceContent? FindWaveTrack(int id)
    {
        ChocoboAudioCue? cue = id == WinWave ? ChocoboAudioCue.Victory : ChocoboAudioSettings.Jingle(id);
        if (cue is not { } slot)
        {
            return null;
        }
        if (customTracks.TryGetValue(slot, out var selected))
        {
            return selected;
        }
        if (!UseMemoriaPreset || resources.TryGetWaveReplacement(id, out _))
        {
            return null;
        }
        return slot == ChocoboAudioCue.Victory ? installed!.FindMusic(ChocoboWorldMusic.Victory) : installed!.FindTrack(ChocoboJourneyInstalledAudio.JingleTrack(slot));
    }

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
        soundVolume = percent;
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
        this.soundVolume = soundVolume;
        int? wave = Cue(before, after, sceneJingleReady);
        ChocoboWorldMusic? desired = desiredMusic;
        if (wave is SceneJingleWave or MogArrivalWave)
        {
            desired = null;
        }
        if (wave == WinWave)
        {
            bool useInstalledFanfare = !unavailableTracks.Contains(ChocoboWorldMusic.Victory) && FindWaveTrack(WinWave) is not null;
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
                _ => desired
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
            if (id != WinWave && !unavailableJingles.Contains(id) && FindWaveTrack(id) is { } jingle)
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

    private void PreloadJingles()
    {
        foreach (int id in new[] { SceneJingleWave, MogArrivalWave, MogSceneWave })
        {
            if (FindWaveTrack(id) is { } jingle)
            {
                QueueJingle(id, jingle);
            }
        }
    }

    private void QueueJingle(int id, ResourceContent content)
    {
        if (installed is null || jingles.ContainsKey(id) || unavailableJingles.Contains(id))
        {
            return;
        }
        jingleQueue ??= new AudioDecodeQueue(ReportFailure);
        if (!jingleQueue.IsPending(id))
        {
            jingleQueue.Queue(id, token => installed.DecodeJingle(toolsDirectory, id, content, token), clip => jingles[id] = clip, exception =>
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
        if (unavailableJingles.Contains(id))
        {
            pendingJingle = null;
            Play(id, soundVolume);
        }
        else if (percent == 0)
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
        if (!jinglesPreloaded)
        {
            PreloadJingles();
            jinglesPreloaded = true;
        }
        UpdateJingle(percent);
        if (desiredMusic is not { } track)
        {
            return;
        }
        musicGain = FieldAudioPresentation.OutputGain(MusicBankGain, percent);
        musicQueue?.Pump();
        if (desiredMusic != track)
        {
            return;
        }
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
        musicQueue ??= new AudioDecodeQueue(ReportFailure);
        musicQueue.Queue(this, token => PrepareMusic(track, token), prepared =>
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
                desiredMusic = null;
                Play(WinWave, soundVolume);
            }
        }, failed: exception => MusicFailed(track, exception));
    }

    private async Task<(SegmentMusicSource? Midi, PreparedPcmMusic? Stream)> PrepareMusic(ChocoboWorldMusic track, CancellationToken token)
    {
        if (customTracks.GetValueOrDefault(ChocoboAudioSettings.Music(track)) is { } selected)
        {
            try
            {
                return await DecodeTrack(track, selected, token).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsAudioError(exception))
            {
                ReportFailure(exception);
            }
        }
        if (resources.FindMusicReplacement(track) is { } replacement)
        {
            try
            {
                return (null, await ChocoboJourneyInstalledAudio.DecodeMusic(toolsDirectory, track, replacement, token).ConfigureAwait(false));
            }
            catch (Exception exception) when (IsAudioError(exception))
            {
                ReportFailure(exception);
            }
        }
        if (UseMemoriaPreset && installed!.FindMusic(track) is { } memoria)
        {
            return await DecodeTrack(track, memoria, token).ConfigureAwait(false);
        }
        if (track == ChocoboWorldMusic.Victory)
        {
            return (null, null);
        }
        if (!resources.TryGetMusicStream(track, out var events) || resources.InstrumentBank is not { } bank)
        {
            throw new InvalidDataException($"Missing Chocobo World music stream or instrument bank for {track}.");
        }
        token.ThrowIfCancellationRequested();
        return (bank.PrepareMidiStream(events.AsSpan(), ChocoboWorldPresentationAssets.MusicTicksPerQuarter, output.SampleRate, 0), null);
    }

    private async Task<(SegmentMusicSource? Midi, PreparedPcmMusic? Stream)> DecodeTrack(ChocoboWorldMusic track, ResourceContent content, CancellationToken token)
    {
        if (Path.GetExtension(content.Key.Path).Equals(".sgt", StringComparison.OrdinalIgnoreCase))
        {
            return (await installed!.DecodeSegment(content, output.SampleRate, track == ChocoboWorldMusic.Victory ? 0 : uint.MaxValue, token).ConfigureAwait(false), null);
        }
        return (null, await ChocoboJourneyInstalledAudio.DecodeMusic(toolsDirectory, track, content, token).ConfigureAwait(false));
    }

    private void MusicFailed(ChocoboWorldMusic track, Exception exception)
    {
        RemoveMusic();
        unavailableTracks.Add(track);
        if (track == ChocoboWorldMusic.Victory)
        {
            desiredMusic = null;
            Play(WinWave, soundVolume);
        }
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
        if (UseMemoriaPreset && !resources.TryGetWaveReplacement(id, out _))
        {
            return installed!.ReadEffect(id);
        }
        if (!resources.TryGetWave(id, out var content))
        {
            throw new InvalidDataException($"Missing Chocobo World WAVE {id}.");
        }
        DecodedWave wave = WaveFileDecoder.Read(content.ToArray());
        return [new(wave.Pcm, wave.SampleRate, wave.Channels)];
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
        destination.desiredMusic = desiredMusic == ChocoboWorldMusic.Victory && destination.FindWaveTrack(WinWave) is null ? null : desiredMusic;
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
