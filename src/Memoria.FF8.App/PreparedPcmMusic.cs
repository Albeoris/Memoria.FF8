namespace Memoria.FF8;

internal enum PcmMusicRepeat
{
    None,
    OnlyTagged,
    WholeTrackIfUntagged
}

/// <summary>Preserves source PCM coordinates through the authored music loop.</summary>
internal sealed class PreparedPcmMusic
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
