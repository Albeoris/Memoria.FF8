using System.Buffers.Binary;
using Memoria.FF8.Audio;

namespace Memoria.FF8;

internal enum PcmMusicRepeat
{
    None,
    OnlyTagged,
    WholeTrackIfUntagged
}

internal interface IPreparedMusic
{
    IMusicPlayback Start(PcmAudioOutput output, int gain, bool paused);
}

/// <summary>Preserves source PCM coordinates through the authored music loop.</summary>
internal sealed class PreparedPcmMusic : IPreparedMusic
{
    private readonly int alignment;

    public PreparedPcmMusic(PcmAudio pcm, ExternalMusicLoop loop, bool repeats)
    {
        alignment = checked(pcm.Channels * sizeof(short));
        Pcm = pcm.Bytes.Length == loop.EndByte ? pcm : new(pcm.Bytes.AsSpan(0, loop.EndByte).ToArray(), pcm.SampleRate, pcm.Channels);
        Loop = loop;
        Repeats = repeats;
    }

    public PcmAudio Pcm { get; }
    public ExternalMusicLoop Loop { get; }
    public bool Repeats { get; }
    public int LoopStartFrames => Loop.StartByte / alignment;
    public int EndFrames => Loop.EndByte / alignment;

    public static PreparedPcmMusic FromVorbis(PcmAudio pcm, byte[] encoded, PcmMusicRepeat repeat)
    {
        ExternalMusicLoop loop = ExternalMusicLoop.Read(encoded, pcm, out bool authored);
        bool repeats = repeat == PcmMusicRepeat.WholeTrackIfUntagged || repeat == PcmMusicRepeat.OnlyTagged && authored;
        return new(pcm, loop, repeats);
    }

    public static PreparedPcmMusic FromWave(PcmAudio pcm, byte[] encoded, PcmMusicRepeat repeat)
    {
        RiffChunk wave = RiffChunk.Read(encoded, "WAVE");
        ReadOnlySpan<byte> format = wave.Required("fmt ").Data.Span;
        if (format.Length < 16)
        {
            throw new InvalidDataException("Waveform music format is truncated.");
        }
        int sourceRate = BinaryPrimitives.ReadInt32LittleEndian(format[4..]);
        uint? loopStart = null;
        uint loopEnd = 0;
        RiffChunk[] samplers = wave.Children.Where(chunk => chunk.Id == "smpl").ToArray();
        if (samplers.Length > 1)
        {
            throw new InvalidDataException("Waveform music sampler loop is ambiguous.");
        }
        if (samplers.Length == 1)
        {
            ReadOnlySpan<byte> sampler = samplers[0].Data.Span;
            if (sampler.Length < 60 || BinaryPrimitives.ReadUInt32LittleEndian(sampler[28..]) != 1 || BinaryPrimitives.ReadUInt32LittleEndian(sampler[40..]) != 0 || BinaryPrimitives.ReadUInt32LittleEndian(sampler[56..]) != 0)
            {
                throw new InvalidDataException("Waveform music requires one forward infinite sampler loop.");
            }
            loopStart = BinaryPrimitives.ReadUInt32LittleEndian(sampler[44..]);
            loopEnd = BinaryPrimitives.ReadUInt32LittleEndian(sampler[48..]);
        }
        if (sourceRate <= 0)
        {
            throw new InvalidDataException("Waveform music has no valid sample rate.");
        }
        int alignment = checked(pcm.Channels * sizeof(short));
        int startByte = 0;
        int endByte = pcm.Bytes.Length;
        if (loopStart is uint start)
        {
            // Native waveform playback uses the stored sampler end directly as its exclusive PCM boundary.
            long first = (long)Math.Round(start * (double)pcm.SampleRate / sourceRate);
            long end = (long)Math.Round(loopEnd * (double)pcm.SampleRate / sourceRate);
            if (first < 0 || first >= end || end > pcm.Bytes.Length / alignment)
            {
                throw new InvalidDataException("Waveform music sampler loop exceeds its decoded PCM.");
            }
            startByte = checked((int)first * alignment);
            endByte = checked((int)end * alignment);
        }
        bool repeats = repeat == PcmMusicRepeat.WholeTrackIfUntagged || repeat == PcmMusicRepeat.OnlyTagged && loopStart.HasValue;
        return new(pcm, new(startByte, endByte), repeats);
    }

    IMusicPlayback IPreparedMusic.Start(PcmAudioOutput output, int gain, bool paused) => Start(output, 0, false, gain, 100, paused);

    public PcmMusicPlayback Start(PcmAudioOutput output, double positionFrames, bool loopStarted, int gain, int volume, bool paused)
    {
        PcmAudioOutput.Buffer voice = output.Create(Pcm.Bytes, Pcm.SampleRate, Pcm.Channels, output.Music);
        try
        {
            voice.Volume(gain);
            if (!Repeats && positionFrames >= EndFrames)
            {
                voice.PositionAtEnd();
            }
            else
            {
                bool repeating = Repeats && (loopStarted || positionFrames >= EndFrames);
                if (repeating)
                {
                    positionFrames = LoopStartFrames + (positionFrames - LoopStartFrames) % (EndFrames - LoopStartFrames);
                }
                voice.PositionFrames(positionFrames);
                voice.Play(Repeats, LoopStartFrames, repeating, paused);
            }
            return new(voice, volume);
        }
        catch
        {
            voice.Dispose();
            throw;
        }
    }
}
