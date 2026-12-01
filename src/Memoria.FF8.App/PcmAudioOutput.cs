using System.Buffers.Binary;
using Memoria.FF8.Audio;

namespace Memoria.FF8;

/// <summary>Owns the game's shared PCM mixer and opens the SDL3 device on first playback.</summary>
internal sealed class PcmAudioOutput : IDisposable
{
    private readonly object gate = new();
    private readonly PcmMixer? offlineMixer;
    private SdlAudioOutput? output;
    private Buffer? referenceSample;
    private bool disposed;

    public PcmAudioOutput()
    {
    }

    internal PcmAudioOutput(PcmMixer mixer)
    {
        offlineMixer = mixer;
    }

    internal T CapturePlaybackPosition<T>(Func<int, T> capture)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return output is null ? capture(0) : output.CapturePlaybackPosition(capture);
        }
    }

    public PcmMixBus Music { get; } = new();
    public PcmMixBus Effects { get; } = new();
    public PcmMixBus Voice { get; } = new();
    public PcmMixBus Movie { get; } = new();

    internal int SampleRate => offlineMixer?.SampleRate ?? PcmMixer.DefaultSampleRate;

    public Exception? Error => Volatile.Read(ref output)?.Error;

    public Buffer Create(byte[] pcm, int rate, int channels, PcmMixBus? bus = null, bool incrementalHistory = false)
    {
        lock (gate)
        {
            return new Buffer(PlaybackMixer().Create(pcm, rate, channels, bus ?? Effects, incrementalHistory));
        }
    }

    internal void PlayReferenceSample(int percent)
    {
        const int rate = 22050;
        const int frames = rate / 3;
        lock (gate)
        {
            referenceSample?.Dispose();
            referenceSample = null;
            if (percent <= 0)
            {
                return;
            }
            byte[] wave = new byte[frames * sizeof(short)];
            for (int frame = 0; frame < frames; frame++)
            {
                double envelope = Math.Sin(Math.PI * frame / frames);
                short sample = (short)(4200 * percent / 100d * envelope * Math.Sin(2 * Math.PI * 440 * frame / rate));
                BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(frame * sizeof(short)), sample);
            }
            referenceSample = new(PlaybackMixer().Create(wave, rate, 1));
            referenceSample.Play(loop: false);
        }
    }

    internal void AddSource(IAudioSource source, PcmMixBus bus)
    {
        lock (gate)
        {
            PlaybackMixer().Add(source, bus);
        }
    }

    internal void RemoveSource(IAudioSource source)
    {
        lock (gate)
        {
            (offlineMixer ?? output?.Mixer)?.Remove(source);
        }
    }

    public void ThrowIfFailed()
    {
        Volatile.Read(ref output)?.ThrowIfFailed();
    }

    private PcmMixer PlaybackMixer()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (offlineMixer is not null)
        {
            return offlineMixer;
        }
        output ??= new SdlAudioOutput();
        output.ThrowIfFailed();
        return output.Mixer;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            referenceSample?.Dispose();
        }
        output?.Dispose();
    }

    internal sealed class Buffer(PcmMixer.Voice voice) : IDisposable
    {
        public bool IsPlaying => voice.IsPlaying;
        internal bool HasStartedBeforeQueuedFrames(int queuedFrames) => voice.HasStartedBeforeQueuedFrames(queuedFrames);
        internal int PositionBytesBeforeQueuedFrames(int queuedFrames) => voice.PositionBytesBeforeQueuedFrames(queuedFrames);
        internal double PositionFramesBeforeQueuedFrames(int queuedFrames) => voice.PositionFramesBeforeQueuedFrames(queuedFrames);
        internal void PositionFrames(double sourceFrame) => voice.PositionFrames(sourceFrame);
        internal int PositionBytes => voice.PositionBytes;
        internal int PanValue { get; private set; }
        internal int GainValue { get; private set; }
        internal bool IsDisposed { get; private set; }
        internal (double PositionFrames, bool Repeating) CaptureLoopPosition(int queuedFrames) => voice.CaptureLoopPosition(queuedFrames);

        public void Play(bool loop, int repeatStartFrame = 0, bool repeating = false, bool startPaused = false)
        {
            voice.Play(loop, repeatStartFrame, repeating, startPaused);
        }
        public void FrequencyRatio(double ratio)
        {
            voice.FrequencyRatio(ratio);
        }
        public void Tempo(double speed)
        {
            voice.Tempo(speed);
        }
        public void Stop()
        {
            voice.Stop();
        }
        public void Pause()
        {
            voice.Pause();
        }
        public void Resume()
        {
            voice.Resume();
        }
        public void Volume(int hundredthDecibels)
        {
            voice.Volume(hundredthDecibels);
            GainValue = hundredthDecibels;
        }
        public void PositionAtEnd()
        {
            voice.PositionAtEnd();
        }
        public void Position(int pcmByteOffset)
        {
            voice.Position(pcmByteOffset);
        }
        public void Pan(int hundredthDecibels)
        {
            voice.Pan(hundredthDecibels);
            PanValue = hundredthDecibels;
        }
        public void Dispose()
        {
            voice.Dispose();
            IsDisposed = true;
        }
    }
}
