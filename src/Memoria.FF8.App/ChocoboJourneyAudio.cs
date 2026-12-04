using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyAudio(PcmAudioOutput output, Func<int, ImmutableArray<byte>> readWave, Func<ChocoboWorldMusic, ImmutableArray<byte>>? readMusic = null, Func<CancellationToken, Task<byte[]>>? readInstrumentBank = null) : IDisposable
{
    private const int MusicTicksPerQuarter = 480;
    // Keep the installed bank's battle mix below full-scale PCM at 100% music volume.
    internal const int MusicBankGain = -200;
    private const int BattleStartWave = 115;
    private const int WinWave = 110;
    private const int RecoveryWave = 113;
    private const int RestWave = 117;
    private const int SceneJingleWave = 118;
    private const int MogArrivalWave = 119;
    private const int MogSceneWave = 120;
    private const int FindWave = 121;
    private const int LevelUpWave = 111;

    private readonly Dictionary<int, DecodedWave?> effects = [];
    private PcmAudioOutput.Buffer? playing;
    private bool unavailable;
    private ChocoboWorldMusic? desiredMusic;
    private AudioDecodeQueue? musicQueue;
    private SegmentMusicBank? musicBank;
    private SegmentMusicSource? music;
    private int musicGain;
    private bool musicUnavailable;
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
        if (playing is null)
        {
            return;
        }
        if (percent == 0 || !playing.IsPlaying)
        {
            Stop();
            return;
        }
        int gain = FieldAudioPresentation.OutputGain(0, percent);
        if (playing.GainValue != gain)
        {
            playing.Volume(gain);
        }
    }

    internal void UpdatePlaybackState(ChocoboWorldPlayState? before, ChocoboWorldPlayState after, int soundVolume)
    {
        int? wave = Cue(before, after, sceneJingleReady);
        ChocoboWorldMusic? desired = desiredMusic;
        if (wave is SceneJingleWave or MogArrivalWave or WinWave)
        {
            desired = null;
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
            Play(id, soundVolume);
        }
    }

    internal void UpdateMusic(int percent)
    {
        if (musicUnavailable || desiredMusic is not { } track || readMusic is null || readInstrumentBank is null)
        {
            return;
        }
        musicGain = FieldAudioPresentation.OutputGain(MusicBankGain, percent);
        musicQueue?.Pump();
        if (music is { } active)
        {
            if (active.Error is { } error)
            {
                MusicFailed(error);
                return;
            }
            active.Volume(musicGain);
            active.Resume();
            return;
        }
        if (musicUnavailable || percent == 0 || musicQueue?.IsPending(this) == true)
        {
            return;
        }
        ImmutableArray<byte> bytes = readMusic(track);
        if (bytes.IsDefaultOrEmpty)
        {
            return;
        }
        musicQueue ??= new AudioDecodeQueue(MusicFailed);
        musicQueue.Queue(this, async token =>
        {
            musicBank ??= new SegmentMusicBank(await readInstrumentBank(token).ConfigureAwait(false));
            token.ThrowIfCancellationRequested();
            return musicBank.PrepareMidiStream(bytes.AsSpan(), MusicTicksPerQuarter, output.SampleRate, 0);
        }, prepared =>
        {
            prepared.Volume(musicGain);
            output.AddSource(prepared, output.Music);
            music = prepared;
        });
    }

    private void MusicFailed(Exception exception)
    {
        RemoveMusic();
        musicUnavailable = true;
        Console.Error.WriteLine(exception.Message);
    }

    private void RemoveMusic()
    {
        if (music is { } active)
        {
            output.RemoveSource(active);
            music = null;
        }
    }

    internal void Play(int id, int percent)
    {
        if (unavailable || percent == 0)
        {
            return;
        }
        try
        {
            if (!effects.TryGetValue(id, out DecodedWave? effect))
            {
                ImmutableArray<byte> content = readWave(id);
                effect = content.IsDefaultOrEmpty ? null : WaveFileDecoder.Read(content.ToArray());
                effects.Add(id, effect);
            }
            if (effect is not null)
            {
                Stop();
                playing = output.Create(effect.Pcm, effect.SampleRate, effect.Channels, output.Effects);
                playing.Volume(FieldAudioPresentation.OutputGain(0, percent));
                playing.Play(loop: false);
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or InvalidOperationException or NotSupportedException or DllNotFoundException)
        {
            Stop();
            unavailable = true;
            Console.Error.WriteLine(exception.Message);
        }
    }

    internal void Stop()
    {
        playing?.Dispose();
        playing = null;
    }

    internal void Pause()
    {
        Stop();
        music?.Pause();
    }

    public void Dispose()
    {
        Stop();
        RemoveMusic();
        musicQueue?.Dispose();
        musicQueue = null;
        effects.Clear();
    }
}
