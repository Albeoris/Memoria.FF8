namespace Memoria.FF8;

internal interface IExternalMusicOutput : IDisposable
{
    int Volume { get; }
    void Update()
    {
    }
    void SetGain(int gain);
    void Pause(bool paused);
}

internal sealed class PcmMusicPlayback(PcmAudioOutput.Buffer voice, int volume) : IExternalMusicOutput
{
    public int Volume { get; } = volume;

    public (double PositionFrames, bool Repeating) CaptureFramePosition(int queuedFrames)
    {
        return voice.CaptureLoopPosition(queuedFrames);
    }

    public void SetGain(int gain)
    {
        voice.Volume(gain);
    }

    public void Pause(bool paused)
    {
        if (paused)
        {
            voice.Pause();
        }
        else
        {
            voice.Resume();
        }
    }

    public void Dispose()
    {
        voice.Dispose();
    }
}
