using System.Security.Cryptography;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;

namespace Memoria.FF8;

/// <summary>One buffered PSF voice, owned by the decode queue until published to the scene.</summary>
internal sealed class Ff7PsfMusic : IPreparedMusic, IMusicPlayback
{
    private readonly PcmStreamSource source;
    private PcmAudioOutput? output;

    private Ff7PsfMusic(PcmStreamSource source, string fingerprint)
    {
        this.source = source;
        Fingerprint = fingerprint;
    }

    public string Fingerprint { get; }
    public int Volume => 100;

    internal static async Task<Ff7PsfMusic> PrepareAsync(Ff7Installation installation, string track, string path, bool repeat, Ff7MusicVoicePosition? saved, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        double speed = Ff7MusicResources.ReadRelativeSpeed(installation, track);
        byte[] file;
        using (Stream input = File.OpenRead(path))
        {
            file = Ff7MusicResources.ReadPsfBytes(input);
        }
        byte[] bios = Ff7MusicResources.ReadPsfBios(installation);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("ff7-psf-pcm16-v1"u8);
        hash.AppendData(BitConverter.GetBytes(speed));
        hash.AppendData(BitConverter.GetBytes(repeat));
        hash.AppendData(SHA256.HashData(file));
        hash.AppendData(SHA256.HashData(bios));
        string decoder = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Memoria.PsfDecoder.exe" : "Memoria.PsfDecoder");
        using (Stream executable = File.OpenRead(decoder))
        {
            hash.AppendData(SHA256.HashData(executable));
        }
        byte[] ReadLibrary(string requester, string name)
        {
            byte[] library = Ff7MusicResources.ReadPsfLibrary(installation, name);
            hash.AppendData(SHA256.HashData(library));
            return library;
        }
        Task<PsfPcmStream> Open() => PsfDecoder.OpenAsync(track + Path.GetExtension(path), file, ReadLibrary, bios, repeat, token, decoder);
        PsfPcmStream stream = await Open().ConfigureAwait(false);
        string fingerprint = Convert.ToHexString(hash.GetHashAndReset());
        long offset = 0;
        if (saved is { IsStreaming: true } && fingerprint.Equals(saved.Fingerprint, StringComparison.OrdinalIgnoreCase))
        {
            offset = saved.PositionFrames;
        }
        else if (saved is not null)
        {
            Console.Error.WriteLine("FFVII compatibility: the selected PSF music differs from the saved source. Playback restarts from the beginning.");
        }
        // A PSF seek emulates the preceding samples. Bound the work for long sessions.
        if (offset > 0)
        {
            using CancellationTokenSource seek = CancellationTokenSource.CreateLinkedTokenSource(token);
            seek.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                return new(await PcmStreamSource.CreateAtFrameAsync(stream, offset, seek.Token, amplitude: 3.2, relativeSpeed: speed).ConfigureAwait(false), fingerprint);
            }
            catch (Exception exception) when (!token.IsCancellationRequested && exception is OperationCanceledException or EndOfStreamException or ArgumentOutOfRangeException)
            {
                stream.Dispose();
                Console.Error.WriteLine("FFVII compatibility: the saved PSF position could not be reached in time. Playback restarts from the beginning.");
                stream = await Open().ConfigureAwait(false);
            }
        }
        return new(await PcmStreamSource.CreateAtFrameAsync(stream, 0, token, amplitude: 3.2, relativeSpeed: speed).ConfigureAwait(false), fingerprint);
    }

    public IMusicPlayback Start(PcmAudioOutput output, int gain, bool paused)
    {
        SetGain(gain);
        Pause(paused);
        output.AddSource(source, output.Music);
        this.output = output;
        return this;
    }

    public (double PositionFrames, bool Repeating) CaptureFramePosition(int queuedFrames) => (source.PositionBeforeQueuedFrames(queuedFrames), false);

    public void SetGain(int gain)
    {
        source.ThrowIfFailed();
        source.Volume(gain);
    }

    public void Pause(bool paused) => source.Pause(paused);

    public void Dispose()
    {
        output?.RemoveSource(source);
        output = null;
        source.Dispose();
    }
}
