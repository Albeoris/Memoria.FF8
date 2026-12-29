using Memoria.FF8.Audio;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

/// <summary>Field sound voices. Commands, decoder completions and the cache are owned by the presentation thread.</summary>
internal sealed partial class Ff9FieldAudio : IDisposable
{
    private const int CacheLimit = 16 * 1024 * 1024;
    private readonly PcmAudioOutput output;
    private readonly Ff9Resources? resources;
    private readonly Func<Ff9SoundBank, int, Ff9AudioSource?> find;
    private readonly Func<Ff9AudioSource, CancellationToken, Task<byte[]>> decode;
    private readonly Action<Exception> report;
    private readonly AudioDecodeQueue effects;
    private readonly AudioDecodeQueue music;
    private readonly List<Channel> channels = [];
    private readonly Dictionary<Key, Sample> samples = [];
    private readonly Queue<Key> cached = [];
    private int cachedBytes;
    private double movieGain;
    private double movieVolume = 1;
    private FieldMusicState musicState;
    private int streamVolume = 127;
    private double time;
    private bool suspended;
    private bool effectsPaused;

    private readonly record struct Key(Ff9SoundBank Bank, int Id, Ff9VoiceKey? Voice = null)
    {
        public bool IsMusic => Bank is Ff9SoundBank.Music or Ff9SoundBank.Movie;
    }

    private sealed record Sample(byte[] Bytes, int Rate, int Channels, int LoopStart, bool Loop);

    private sealed class Channel(Key key, int slot, int volume, int pan)
    {
        public Key Key { get; } = key;
        public int Slot { get; } = slot;
        public Ramp Volume { get; set; } = new(volume);
        public int Pan { get; set; } = pan;
        public int Pitch { get; set; }
        public bool Held { get; set; }
        public bool FadingOut { get; set; }
        public Action? Completed { get; init; }
        public int Priority { get; init; }
        public PcmAudioOutput.Buffer? Voice { get; set; }
    }

    private readonly record struct Ramp(double Initial, double Target, double Start, double End)
    {
        public Ramp(double value) : this(value, value, 0, 0)
        {
        }

        public double At(double now)
        {
            return now >= End ? Target : Initial + (Target - Initial) * Math.Clamp((now - Start) / (End - Start), 0, 1);
        }
    }

    public Ff9FieldAudio(PcmAudioOutput output, Ff9Resources resources, string mediaToolsDirectory, Action<Exception> report)
        : this(output, resources.FindAudio, (source, token) => PcmAudioDecoder.DecodeAsync(mediaToolsDirectory, DecoderInput(source), null, source.Format.SampleRate, source.Format.Channels, token), report)
    {
        this.resources = resources;
    }

    internal Ff9FieldAudio(PcmAudioOutput output, Func<Ff9SoundBank, int, Ff9AudioSource?> find, Func<Ff9AudioSource, CancellationToken, Task<byte[]>> decode, Action<Exception> report)
    {
        this.output = output;
        movieGain = output.Movie.Gain;
        this.find = find;
        this.decode = decode;
        this.report = report;
        effects = new AudioDecodeQueue(report);
        music = new AudioDecodeQueue(report);
    }

    internal static string DecoderInput(Ff9AudioSource source)
    {
        long end = checked(source.Offset + source.Format.EncodedLength);
        return FormattableString.Invariant($"subfile,,start,{source.Offset},end,{end},,:file:{source.Path}");
    }

    internal void SetMovieGain(double gain)
    {
        movieGain = gain;
        output.Movie.Gain = movieVolume * movieGain;
    }

    public int? MusicId => channels.Find(channel => channel.Key.Bank == Ff9SoundBank.Music && !channel.Held)?.Key.Id;

    internal void PlayMovieMusic(int id)
    {
        Play(Ff9SoundBank.Movie, id, 127);
    }

    internal void PlayMenuSound(GameUi.MenuSound sound)
    {
        PlayTitleEffect(sound switch
        {
            GameUi.MenuSound.Cancel => Ff9TitleSound.Cancel,
            GameUi.MenuSound.Error => Ff9TitleSound.Unavailable,
            GameUi.MenuSound.SaveLoadComplete => Ff9TitleSound.Continue,
            _ => Ff9TitleSound.Select
        });
    }

    internal void PlayTitleEffect(Ff9TitleSound sound)
    {
        Play(Ff9SoundBank.Effect, (int)sound, 127);
    }

    public void Update(TimeSpan elapsed, bool pause, bool pauseEffects = false)
    {
        if (suspended != pause || effectsPaused != pauseEffects)
        {
            suspended = pause;
            effectsPaused = pauseEffects;
            foreach (Channel channel in channels)
            {
                UpdatePause(channel);
            }
        }

        if (!suspended)
        {
            time += elapsed.TotalSeconds;
        }
        effects.Pump();
        music.Pump();
        for (int i = channels.Count - 1; i >= 0; i--)
        {
            Channel channel = channels[i];
            if (channel.FadingOut && time >= channel.Volume.End || !Paused(channel) && channel.Voice is { IsPlaying: false })
            {
                Remove(i);
                if (!channel.FadingOut)
                {
                    channel.Completed?.Invoke();
                }
            }
            else if (channel.Voice != null && channel.Volume.Start != channel.Volume.End)
            {
                SetVolume(channel);
                if (time >= channel.Volume.End)
                {
                    channel.Volume = new Ramp(channel.Volume.Target);
                }
            }
        }
    }

    private void Play(Ff9SoundBank bank, int id, int volume, int pan = 128, int slot = -1, bool held = false, int pitch = 0, Ff9VoiceKey? voice = null, Action? completed = null, int priority = 0)
    {
        Key key = new(bank, id, voice);
        if (bank != Ff9SoundBank.Effect || slot >= 0)
        {
            for (int i = channels.Count - 1; i >= 0; i--)
            {
                Channel previous = channels[i];
                if (previous.Key.Bank != bank || previous.Slot != slot)
                {
                    continue;
                }
                if (previous.Key == key && bank is not (Ff9SoundBank.Stream or Ff9SoundBank.Voice))
                {
                    if (!held)
                    {
                        previous.Held = false;
                        UpdatePause(previous);
                    }
                    return;
                }
                Remove(i);
            }
        }

        Channel channel = new(key, slot, volume, pan) { Held = held, Pitch = pitch, Completed = completed, Priority = priority };
        channels.Add(channel);
        AudioDecodeQueue queue = Decoder(key);
        if (queue.IsPending(key))
        {
            return;
        }

        try
        {
            if (samples.TryGetValue(key, out Sample? cachedSample))
            {
                Start(channel, cachedSample);
                return;
            }

            Ff9AudioSource? source = voice == null ? find(bank, id) : resources?.FindVoice(voice);
            if (source is null)
            {
                // The original scripts can request music absent from the PC index. The previous track
                // has stopped, and a movie may still be playing its own independent soundtrack.
                if (bank == Ff9SoundBank.Music && resources?.HasMusicEntry(id) == false)
                {
                    Remove(channels.IndexOf(channel));
                    return;
                }
                throw new InvalidDataException(voice == null ? $"Missing FFIX {bank} sound {id}." : "Missing FFIX voice in the current resource generation.");
            }
            queue.Queue(key, token => Decode(source, token, bank != Ff9SoundBank.Voice), sample => Ready(key, sample), error => Failed(key, error));
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or InvalidDataException or NotSupportedException or System.ComponentModel.Win32Exception or System.Text.Json.JsonException)
        {
            Failed(key, ex);
        }
    }

    private AudioDecodeQueue Decoder(Key key) => key.IsMusic ? music : effects;

    private async Task<Sample> Decode(Ff9AudioSource source, CancellationToken token, bool allowLoop)
    {
        byte[] pcm = await decode(source, token).ConfigureAwait(false);
        int frameSize = source.Format.Channels * sizeof(short);
        if (pcm.Length == 0 || pcm.Length % frameSize != 0)
        {
            throw new InvalidDataException("A field sound did not produce complete PCM frames.");
        }
        int end = Math.Min(source.Format.LoopEnd, pcm.Length / frameSize);
        bool loop = allowLoop && end > source.Format.LoopStart;
        if (loop && end * frameSize < pcm.Length)
        {
            Array.Resize(ref pcm, end * frameSize);
        }
        return new Sample(pcm, source.Format.SampleRate, source.Format.Channels, loop ? source.Format.LoopStart : 0, loop);
    }

    private void Ready(Key key, Sample sample)
    {
        if (key.Bank == Ff9SoundBank.Effect && sample.Bytes.Length <= CacheLimit)
        {
            while (cachedBytes + sample.Bytes.Length > CacheLimit && cached.TryDequeue(out Key first))
            {
                cachedBytes -= samples[first].Bytes.Length;
                samples.Remove(first);
            }
            samples.Add(key, sample);
            cached.Enqueue(key);
            cachedBytes += sample.Bytes.Length;
        }

        foreach (Channel channel in channels)
        {
            if (channel.Key == key && channel.Voice == null)
            {
                Start(channel, sample);
            }
        }
    }

    private void Start(Channel channel, Sample sample)
    {
        PcmMixBus bus = channel.Key.IsMusic ? output.Music : channel.Key.Bank switch
        {
            Ff9SoundBank.Voice => output.Voice,
            _ => output.Effects
        };
        channel.Voice = output.Create(sample.Bytes, sample.Rate, sample.Channels, bus);
        SetVolume(channel);
        SetPan(channel);
        SetPitch(channel);
        channel.Voice.Play(sample.Loop, sample.LoopStart, startPaused: Paused(channel));
    }

    private void SetVolume(Channel channel)
    {
        channel.Voice?.Volume(Gain(channel.Volume.At(time) / 127));
    }

    private static int Gain(double level)
    {
        return level <= 0 ? -10000 : (int)Math.Clamp(Math.Round(2000 * Math.Log10(level)), -10000, 0);
    }

    private static void SetPan(Channel channel)
    {
        int position = Math.Clamp(channel.Pan, 0, 255);
        channel.Voice?.Pan(position < 128 ? Gain(position / 128d) : -Gain((255 - position) / 127d));
    }

    private static void SetPitch(Channel channel)
    {
        channel.Voice?.FrequencyRatio(1 + 2 * Math.Clamp(channel.Pitch, -127, 255) / 255d);
    }

    private bool Paused(Channel channel)
    {
        return suspended || channel.Held || effectsPaused && !channel.Key.IsMusic;
    }

    private void UpdatePause(Channel channel)
    {
        if (Paused(channel))
        {
            channel.Voice?.Pause();
        }
        else
        {
            channel.Voice?.Resume();
        }
    }

    private void Failed(Key key, Exception error)
    {
        for (int i = channels.Count - 1; i >= 0; i--)
        {
            if (channels[i].Key == key && channels[i].Voice == null)
            {
                Remove(i);
            }
        }
        report(error);
    }

    private void Remove(int index)
    {
        Channel channel = channels[index];
        channels.RemoveAt(index);
        channel.Voice?.Dispose();
        if (channel.Voice == null && !channels.Any(item => item.Key == channel.Key))
        {
            Decoder(channel.Key).Cancel(channel.Key);
        }
    }

    public void Dispose()
    {
        effects.Dispose();
        music.Dispose();
        foreach (Channel channel in channels)
        {
            channel.Voice?.Dispose();
        }
        channels.Clear();
        samples.Clear();
        cached.Clear();
        cachedBytes = 0;
    }
}
