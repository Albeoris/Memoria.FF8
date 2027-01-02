using System.Buffers.Binary;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;

namespace Memoria.FF8;

/// <summary>Native resident channels, the global streamed owner and separately owned direct cached SFX buffers.</summary>
internal sealed class Ff7SoundChannels(Func<double>? elapsedSeconds = null) : IDisposable
{
    private readonly Dictionary<int, Voice>[] owners = [[], []];
    private Dictionary<int, Voice> Voices => owners[0];
    private Dictionary<int, Voice> CachedVoices => owners[1];
    private double tempo = 1;

    public static (int Start, int End) ConvertLoopBounds(Ff7SoundSample sample, int outputRate, int outputChannels)
    {
        ReadOnlySpan<byte> format = RiffChunk.Read(sample.WaveBytes, "WAVE").Required("fmt ").Data.Span;
        int tag = BinaryPrimitives.ReadUInt16LittleEndian(format);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(format[2..]);
        int rate = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(format[4..]));
        int bits = tag == 2 ? 16 : BinaryPrimitives.ReadUInt16LittleEndian(format[14..]);
        if (rate <= 0 || channels is not (1 or 2) || bits is not (8 or 16) || outputRate <= 0 || outputChannels is not (1 or 2))
        {
            throw new InvalidDataException("FFVII loop conversion requires a supported native PCM frame width and output format.");
        }
        int nativeFrameBytes = channels * bits / 8;
        if (sample.LoopStartPcmByte % nativeFrameBytes != 0 || sample.LoopEndPcmByte % nativeFrameBytes != 0)
        {
            throw new InvalidDataException("FFVII native loop bounds split an original PCM frame.");
        }
        int Convert(uint position) => checked((int)(position / nativeFrameBytes * (long)outputRate / rate * outputChannels * sizeof(short)));
        return (Convert(sample.LoopStartPcmByte), Convert(sample.LoopEndPcmByte));
    }

    public void Play(PcmAudioOutput output, byte[] pcm, int rate, int channels, bool stream, int pan, int gain, int sampleIndex = -1, bool loop = false, int loopStart = 0, int loopEnd = 0, string fingerprint = "", int channel = 1, Ff7SoundVoicePosition? resume = null, bool stopStream = true, int nativeVolume = 127, int nativeSampleRate = 0, int nativePitch = 0, double? nativeLoopDelaySeconds = null, long nativePanVersion = 0, long nativeFrequencyVersion = 0, long nativeGainVersion = 0)
    {
        if (channels is not (1 or 2) || rate <= 0 || channel is < 1 or > 5 || nativeVolume is < 0 or > 127)
        {
            throw new InvalidDataException("FFVII sound requires a supported PCM format and native channel.");
        }
        int alignment = channels * sizeof(short);
        if (loop && (stream || loopStart < 0 || loopEnd <= loopStart || loopEnd > pcm.Length || loopStart % alignment != 0 || loopEnd % alignment != 0))
        {
            throw new InvalidDataException("FFVII resident loop requires aligned decoded PCM start/end bounds.");
        }
        if (resume is null && (stopStream || stream))
        {
            Stop(0);
        }
        if (resume is null && stream)
        {
            Stop(2);
            if (!stopStream)
            {
                Stop(channel);
            }
        }
        int owner = stream ? 0 : channel;
        if (resume is null && !stream && loop && sampleIndex >= 0 && Voices.TryGetValue(owner, out Voice? active) && active.Sample == sampleIndex && active.Loop && active.IsPlaying)
        {
            return;
        }
        Stop(owner);
        if (resume is null && owner == 1 && Voices.TryGetValue(0, out Voice? activeStream))
        {
            activeStream.PublishPan(pan, nativePanVersion);
        }
        Voice voice = new(output, pcm, rate, channels, pan, gain, sampleIndex, loop, loopStart, loopEnd, fingerprint, resume, nativeVolume, nativeSampleRate == 0 ? rate : nativeSampleRate, nativePitch, nativeLoopDelaySeconds, elapsedSeconds, nativePanVersion, nativeFrequencyVersion, nativeGainVersion);
        voice.SetTempo(tempo);
        Voices.Add(owner, voice);
    }

    public Ff7SoundVoicePosition[] Capture(int queuedFrames)
    {
        return Voices.OrderBy(pair => pair.Key).Select(pair => pair.Value.Capture(pair.Key, queuedFrames)).Concat(CachedVoices.OrderBy(pair => pair.Key).Select(pair => pair.Value.Capture(0, queuedFrames) is { } position ? position with { Cached = true } : null)).Where(position => position is not null).Select(position => position!).ToArray();
    }

    public void PlayCached(PcmAudioOutput output, byte[] pcm, int rate, int channels, int pan, int gain, int sampleIndex, bool loop = false, int loopStart = 0, int loopEnd = 0, string fingerprint = "", Ff7SoundVoicePosition? resume = null, int nativeVolume = 127, int nativeSampleRate = 0, double? nativeLoopDelaySeconds = null)
    {
        int alignment = channels * sizeof(short);
        if (channels is not (1 or 2) || rate <= 0 || sampleIndex < 1 || nativeVolume is < 0 or > 127 || loop && (loopStart < 0 || loopEnd <= loopStart || loopEnd > pcm.Length || loopStart % alignment != 0 || loopEnd % alignment != 0))
        {
            throw new InvalidDataException("FFVII cached sound requires its sample identity and supported PCM format.");
        }
        ReleaseCached(sampleIndex);
        Voice voice = new(output, pcm, rate, channels, pan, gain, sampleIndex, loop, loopStart, loopEnd, fingerprint, resume, nativeVolume, nativeSampleRate == 0 ? rate : nativeSampleRate, 0, nativeLoopDelaySeconds, elapsedSeconds, 0, 0, 0);
        voice.SetTempo(tempo);
        CachedVoices.Add(sampleIndex, voice);
    }

    public void ReleaseCached(int sampleIndex)
    {
        if (sampleIndex < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleIndex));
        }
        if (CachedVoices.Remove(sampleIndex, out Voice? voice))
        {
            voice.Dispose();
        }
    }

    public bool RestoreVoice(PcmAudioOutput output, byte[] pcm, int rate, int channels, int sample, bool stream, bool loop, int start, int end, string fingerprint, Ff7SoundVoicePosition saved, int nativeSampleRate = 0, double? nativeLoopDelaySeconds = null)
    {
        int alignment = channels * sizeof(short);
        int terminal = (loop ? end : pcm.Length) / alignment;
        if (saved.SoundId != sample || !saved.Fingerprint.Equals(fingerprint, StringComparison.OrdinalIgnoreCase) || saved.SampleRate != rate || saved.Channels != channels || saved.Loop != loop || saved.LoopStartFrames != (loop ? start / alignment : 0) || saved.LoopEndFrames != terminal || saved.PositionFrames < 0 || !double.IsFinite(saved.FractionalFrame) || saved.FractionalFrame is < 0 or >= 1 || (saved.PositionFrames > terminal || saved.PositionFrames == terminal && saved.LoopHandoffRemainingSeconds is null) || saved.NativeSampleRate != 0 && saved.NativeSampleRate != (nativeSampleRate == 0 ? rate : nativeSampleRate) || saved.LoopStarted && (!loop || start == 0 || saved.PositionFrames < start / alignment) || saved.Cached && saved.Channel != 0 || !saved.Cached && stream != (saved.Channel == 0))
        {
            return false;
        }
        if (saved.Cached)
        {
            PlayCached(output, pcm, rate, channels, saved.Pan, saved.Gain, sample, loop, start, end, fingerprint, saved, saved.NativeVolume, nativeSampleRate, nativeLoopDelaySeconds);
        }
        else
        {
            Play(output, pcm, rate, channels, stream, saved.Pan, saved.Gain, sample, loop, start, end, fingerprint, saved.Channel == 0 ? 1 : saved.Channel, saved, nativeVolume: saved.NativeVolume, nativeSampleRate: nativeSampleRate, nativeLoopDelaySeconds: nativeLoopDelaySeconds);
        }
        return true;
    }

    public void RetireFinished(bool paused, double? loopElapsedSeconds = null)
    {
        foreach (Dictionary<int, Voice> owner in owners)
        {
            foreach ((int key, Voice voice) in owner)
            {
                voice.Update(loopElapsedSeconds);
                if (!paused && !voice.Loop && !voice.IsPlaying)
                {
                    owner.Remove(key);
                    voice.Dispose();
                }
            }
        }
    }

    public void Pause(bool paused)
    {
        foreach (Dictionary<int, Voice> owner in owners)
        {
            foreach (Voice voice in owner.Values)
            {
                voice.Pause(paused);
            }
        }
    }

    public void SetTempo(double speed)
    {
        if (!double.IsFinite(speed) || speed is < 0.5 or > 30)
        {
            throw new ArgumentOutOfRangeException(nameof(speed));
        }
        if (tempo == speed)
        {
            return;
        }
        tempo = speed;
        foreach (Dictionary<int, Voice> owner in owners)
        {
            foreach (Voice voice in owner.Values)
            {
                voice.SetTempo(speed);
            }
        }
    }

    public static Ff7SoundVoicePosition[] FilterStoppedResidentPositions(Ff7SoundVoicePosition[] positions, bool[] stopped)
    {
        return positions.Where(voice => voice.Channel == 0 || !stopped[voice.Channel - 1]).ToArray();
    }

    public void StopResidentChannel(int channel)
    {
        if (channel is < 1 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(channel));
        }
        Stop(channel);
    }

    public void StopNativeChannel(int channel)
    {
        if (channel is < 1 or > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(channel));
        }
        Stop(channel);
        Stop(0);
    }

    public double NextHandoffSeconds()
    {
        double remaining = double.PositiveInfinity;
        foreach (Dictionary<int, Voice> owner in owners)
        {
            foreach (Voice voice in owner.Values)
            {
                remaining = Math.Min(remaining, voice.HandoffRemainingSeconds);
            }
        }
        return remaining;
    }

    public bool IsLoopPlaying(int channel, int sample)
    {
        return Voices.TryGetValue(channel, out Voice? voice) && voice.Sample == sample && voice.Loop && voice.IsPlaying;
    }

    public bool CanLoadResident(int channel, int sample, bool paused)
    {
        return !Voices.TryGetValue(0, out Voice? stream) || !paused && !stream.IsPlaying || CachedVoices.ContainsKey(sample) || Voices.TryGetValue(channel, out Voice? voice) && voice.Sample == sample;
    }

    public void SetNativeFrequency(int channel, int frequency)
    {
        if (!Ff7NativeSoundFrequency.Accepted(frequency))
        {
            return;
        }
        if (Voices.TryGetValue(channel, out Voice? resident))
        {
            resident.SetPrimaryFrequency(frequency);
        }
        if (channel == 1 && Voices.TryGetValue(0, out Voice? stream))
        {
            stream.SetPrimaryFrequency(frequency);
        }
    }

    public void SetGain(int channel, int gain, int? nativeVolume = null)
    {
        if (channel is < 1 or > 5 || nativeVolume is < 0 or > 127)
        {
            throw new ArgumentOutOfRangeException(nameof(channel));
        }
        if (Voices.TryGetValue(channel, out Voice? voice))
        {
            voice.SetGain(gain, nativeVolume ?? voice.NativeVolume);
        }
        if (channel == 1 && Voices.TryGetValue(0, out Voice? stream))
        {
            stream.SetGain(gain, nativeVolume ?? stream.NativeVolume);
        }
    }

    public void RefreshFrequencies(IReadOnlyList<int> frequencies, IReadOnlyList<long> versions)
    {
        if (frequencies.Count != 5 || versions.Count != 5 || frequencies.Any(frequency => frequency < 0) || versions.Any(version => version < 0))
        {
            throw new InvalidDataException("FFVII frequency publication requires bounded native channel state.");
        }
        foreach (var pair in Voices)
        {
            int index = pair.Key == 0 ? 0 : pair.Key - 1;
            pair.Value.PublishFrequency(frequencies[index], versions[index]);
        }
    }

    public void RefreshPans(IReadOnlyList<int> pans, IReadOnlyList<long> versions, IReadOnlyList<int> table)
    {
        if (pans.Count != 5 || versions.Count != 5 || table.Count != 128 || pans.Any(pan => pan is < 0 or > 127) || versions.Any(version => version < 0))
        {
            throw new InvalidDataException("FFVII pan publication requires bounded native channel state.");
        }
        foreach (var pair in Voices)
        {
            int index = pair.Key == 0 ? 0 : pair.Key - 1;
            pair.Value.PublishPan(table[pans[index]], versions[index]);
        }
    }

    public void RefreshNativeGains(IReadOnlyList<int> volumes, IReadOnlyList<long> versions, Func<int, int> outputGain)
    {
        if (volumes.Count != 5 || versions.Count != 5 || volumes.Any(volume => volume is < 0 or > 127) || versions.Any(version => version < 0))
        {
            throw new InvalidDataException("FFVII gain publication requires bounded native channel state.");
        }
        foreach (var pair in Voices)
        {
            int index = pair.Key == 0 ? 0 : pair.Key - 1;
            pair.Value.PublishGain(volumes[index], versions[index], outputGain);
        }
    }

    public void RefreshGains(Func<int, int> outputGain)
    {
        ArgumentNullException.ThrowIfNull(outputGain);
        foreach (Dictionary<int, Voice> owner in owners)
        {
            foreach (Voice voice in owner.Values)
            {
                voice.SetGain(outputGain(voice.NativeVolume), voice.NativeVolume);
            }
        }
    }

    public void StopAll()
    {
        foreach (Dictionary<int, Voice> owner in owners)
        {
            foreach (Voice voice in owner.Values)
            {
                voice.Dispose();
            }
            owner.Clear();
        }
    }

    public void Dispose()
    {
        StopAll();
    }

    private void Stop(int channel)
    {
        if (Voices.Remove(channel, out Voice? voice))
        {
            voice.Dispose();
        }
    }

    private sealed class Voice : IDisposable
    {
        private readonly PcmAudioOutput.Buffer primary;
        private readonly PcmAudioOutput.Buffer? repeat;
        private readonly PcmLoopPlayback? playback;
        private readonly int rate;
        private readonly int channels;
        private readonly int nativeRate;
        private int primaryFrequency;
        private readonly int secondaryFrequency;
        private long nativePanVersion;
        private long nativeFrequencyVersion;
        private long nativeGainVersion;
        private readonly int start;
        private readonly int end;
        private readonly string fingerprint;
        public int Sample { get; }
        public int NativeVolume { get; private set; }
        public bool Loop { get; }
        public double HandoffRemainingSeconds => playback is { LoopStarted: false } ? playback.CaptureHandoffRemainingSeconds(0, 44100) : double.PositiveInfinity;
        public bool IsPlaying => primary.IsPlaying || repeat?.IsPlaying == true;

        public Voice(PcmAudioOutput output, byte[] pcm, int rate, int channels, int pan, int gain, int sample, bool loop, int start, int end, string fingerprint, Ff7SoundVoicePosition? resume, int nativeVolume, int nativeRate, int nativePitch, double? nativeLoopDelaySeconds, Func<double>? elapsedSeconds, long nativePanVersion, long nativeFrequencyVersion, long nativeGainVersion)
        {
            this.nativeGainVersion = resume?.NativeGainVersion ?? nativeGainVersion;
            this.nativeFrequencyVersion = resume?.NativeFrequencyVersion ?? nativeFrequencyVersion;
            this.nativePanVersion = resume?.NativePanVersion ?? nativePanVersion;
            this.rate = rate;
            this.channels = channels;
            this.nativeRate = nativeRate;
            int requestedFrequency = Ff7NativeSoundFrequency.Frequency(nativeRate, nativePitch);
            int initialFrequency = Ff7NativeSoundFrequency.Accepted(requestedFrequency) ? requestedFrequency : nativeRate;
            primaryFrequency = resume?.PrimaryFrequency is > 0 ? resume.PrimaryFrequency : resume is not null ? nativeRate : initialFrequency;
            secondaryFrequency = resume?.SecondaryFrequency is > 0 ? resume.SecondaryFrequency : resume is not null ? nativeRate : initialFrequency;
            this.start = loop ? start : 0;
            this.end = loop ? end : pcm.Length;
            this.fingerprint = fingerprint;
            Sample = sample;
            NativeVolume = nativeVolume;
            Loop = loop;
            int alignment = channels * sizeof(short);
            int position = checked((int)(resume?.PositionFrames ?? 0) * alignment);
            double fractional = resume?.FractionalFrame ?? 0;
            primary = output.Create(loop && end != pcm.Length ? pcm.AsSpan(0, end).ToArray() : pcm, rate, channels);
            primary.FrequencyRatio(primaryFrequency / (double)nativeRate);
            primary.Pan(pan);
            primary.Volume(gain);
            if (loop && start != 0)
            {
                repeat = output.Create(pcm.AsSpan(start, end - start).ToArray(), rate, channels);
                repeat.FrequencyRatio(secondaryFrequency / (double)nativeRate);
                repeat.Pan(resume?.SecondaryPan ?? 0);
                repeat.Volume(gain);
                int bytesPerSecond = checked(rate * alignment);
                bool repeating = resume?.LoopStarted == true;
                playback = new PcmLoopPlayback(primary, repeat, 127, resume?.LoopHandoffRemainingSeconds ?? nativeLoopDelaySeconds ?? (start - position) / (double)bytesPerSecond, bytesPerSecond, end - start, restoredLoop: repeating, blockAlignment: alignment, elapsedSeconds: elapsedSeconds);
                if (repeating)
                {
                    repeat.PositionFrames((position - start) / alignment + fractional);
                    repeat.Play(true);
                }
                else
                {
                    if (position == end)
                    {
                        primary.PositionAtEnd();
                    }
                    else
                    {
                        primary.PositionFrames(position / alignment + fractional);
                        primary.Play(false);
                    }
                }
            }
            else
            {
                primary.PositionFrames(position / alignment + fractional);
                primary.Play(loop);
            }
        }

        public Ff7SoundVoicePosition? Capture(int owner, int queued)
        {
            if (Sample < 1 || fingerprint.Length != 64)
            {
                return null;
            }
            int alignment = channels * sizeof(short);
            (int bytes, bool repeating) = playback?.CapturePosition(queued, start) ?? (primary.PositionBytesBeforeQueuedFrames(queued), false);
            if (bytes >= end)
            {
                if (!Loop)
                {
                    return null;
                }
                if (repeating || playback is null)
                {
                    bytes = start + (bytes - start) % (end - start);
                }
            }
            double? handoff = playback is not null && !repeating ? playback.CaptureHandoffRemainingSeconds(queued, 44100) : null;
            double frame = repeating ? start / alignment + repeat!.PositionFramesBeforeQueuedFrames(queued) : primary.PositionFramesBeforeQueuedFrames(queued);
            long wholeFrame = (long)frame;
            return new(owner, Sample, fingerprint, rate, channels, wholeFrame, Loop, start / alignment, end / alignment, repeating, primary.PanValue, primary.GainValue, NativeVolume, nativeRate, primaryFrequency, secondaryFrequency, handoff, nativePanVersion, repeat?.PanValue, nativeFrequencyVersion, nativeGainVersion) { FractionalFrame = frame - wholeFrame };
        }

        public void PublishGain(int volume, long version, Func<int, int> outputGain)
        {
            if (nativeGainVersion == version)
            {
                return;
            }
            SetGain(outputGain(volume), volume);
            nativeGainVersion = version;
        }

        public void PublishFrequency(int frequency, long version)
        {
            if (nativeFrequencyVersion == version)
            {
                return;
            }
            if (Ff7NativeSoundFrequency.Accepted(frequency))
            {
                SetPrimaryFrequency(frequency);
            }
            nativeFrequencyVersion = version;
        }

        public void PublishPan(int pan, long version)
        {
            if (nativePanVersion == version)
            {
                return;
            }
            primary.Pan(pan);
            nativePanVersion = version;
        }

        public void Update(double? elapsed)
        {
            if (elapsed is double seconds)
            {
                playback?.UpdateAt(seconds);
            }
            else
            {
                playback?.Update();
            }
        }

        public void Pause(bool paused)
        {
            if (playback is not null)
            {
                playback.Pause(paused);
            }
            else if (paused)
            {
                primary.Pause();
            }
            else
            {
                primary.Resume();
            }
        }

        public void SetTempo(double speed)
        {
            if (playback is not null)
            {
                playback.SetTempo(speed);
            }
            else
            {
                primary.Tempo(speed);
            }
        }

        public void SetPrimaryFrequency(int frequency)
        {
            primaryFrequency = frequency;
            primary.FrequencyRatio(frequency / (double)nativeRate);
        }

        public void SetGain(int gain, int nativeVolume)
        {
            NativeVolume = nativeVolume;
            if (primary.GainValue == gain)
            {
                return;
            }
            primary.Volume(gain);
            repeat?.Volume(gain);
        }

        public void Dispose()
        {
            if (playback is not null)
            {
                playback.Dispose();
            }
            else
            {
                primary.Stop();
                primary.Dispose();
            }
        }
    }
}
