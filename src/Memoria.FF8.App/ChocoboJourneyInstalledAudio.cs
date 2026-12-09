using System.Buffers.Binary;
using Memoria.FF8.Audio;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyInstalledAudio(ResourceService resources, Func<string, ResourceContent?> findMusic)
{
    private const int VictoryTrack = 1;
    private const int BattleTrack = 5;
    private const int ChocoboTrack = 64;
    private const int ChocoboWorldTrack = 110;
    internal const int SampleRate = 44100;
    private const int Channels = 2;
    private const int FrameBytes = Channels * sizeof(short);
    private NativeMusicCatalog? catalog;
    private readonly Lazy<SegmentMusicBank> segmentBank = new(() =>
    {
        IGameFileSource files = GetFiles(resources);
        return new SegmentMusicBank(File.ReadAllBytes(files.ResolveFile("music/dmusic/FF8.dls")));
    });
    private NativeMusicCatalog Catalog => catalog ??= new(resources);

    internal ResourceContent? FindMusic(ChocoboWorldMusic track) => track switch
    {
        ChocoboWorldMusic.Travel => FindTrack(ChocoboWorldTrack) ?? FindTrack(ChocoboTrack),
        ChocoboWorldMusic.Battle => FindTrack(BattleTrack),
        ChocoboWorldMusic.Victory => FindTrack(VictoryTrack),
        _ => throw new ArgumentOutOfRangeException(nameof(track))
    };

    internal ResourceContent? FindTrack(int track)
    {
        if (track is < 0)
        {
            return null;
        }
        var entry = Catalog.MusicFiles().FirstOrDefault(candidate => candidate.Id == track);
        return entry.Filename is { } filename ? FindFile(GameFileResources.DataPath(filename)) : null;
    }

    private ResourceContent? FindFile(string relativePath)
    {
        if (findMusic(relativePath) is { } vorbis)
        {
            return vorbis;
        }
        IGameFileSource? files = resources.GetSource<IGameFileSource>();
        if (files is null || !files.FileExists(relativePath))
        {
            return null;
        }
        return new(new ResourceKey(relativePath), Path.GetExtension(relativePath), 0, relativePath, () => File.OpenRead(files.ResolveFile(relativePath)));
    }

    internal (int Id, string Label)[] Tracks()
    {
        return Catalog.MusicFiles()
            .Where(track => FindFile(GameFileResources.DataPath(track.Filename)) is not null)
            .Select(track => (track.Id, TrackLabel(track.Id, track.Filename)))
            .ToArray();
    }

    private static string TrackLabel(int track, string filename) => track switch
    {
        0 => "The Loser",
        1 => "The Winner",
        5 => "Don't Be Afraid",
        13 => "The Man with the Machine Gun",
        59 => "Only a Plank Between One and Perdition",
        64 => "ODEKA de Chocobo",
        110 => "Chocoworld",
        _ => Path.GetFileNameWithoutExtension(filename)
    };

    internal static int JingleTrack(ChocoboAudioCue cue) => cue switch
    {
        ChocoboAudioCue.SceneJingle => 0,
        ChocoboAudioCue.MogArrival => 13,
        ChocoboAudioCue.MogScene => 59,
        _ => throw new ArgumentOutOfRangeException(nameof(cue))
    };

    // Original WAVE sample lengths converted to 44.1 kHz.
    internal static int JingleFrames(int id) => id switch
    {
        ChocoboJourneyAudio.SceneJingleWave => 322556,
        ChocoboJourneyAudio.MogArrivalWave => 87656,
        ChocoboJourneyAudio.MogSceneWave => 175960,
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    internal async Task<SegmentMusicSource> DecodeSegment(ResourceContent content, int sampleRate, uint repeats, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        IGameFileSource files = GetFiles(resources);
        return await segmentBank.Value.PrepareAsync([files.ResolveFile(content.Key.Path)], sampleRate, 0, token: token, repeatOverride: repeats).ConfigureAwait(false);
    }

    private static IGameFileSource GetFiles(ResourceService source)
    {
        return source.GetSource<IGameFileSource>() ?? throw new NotSupportedException("The selected game has no DirectMusic file provider.");
    }

    internal async Task<PcmAudio> DecodeJingle(string toolsDirectory, int wave, ResourceContent content, CancellationToken token)
    {
        int frames = JingleFrames(wave);
        byte[] pcm = new byte[frames * FrameBytes];
        if (Path.GetExtension(content.Key.Path) == ".sgt")
        {
            SegmentMusicSource segment = await DecodeSegment(content, SampleRate, 0, token).ConfigureAwait(false);
            for (int frame = 0; frame < frames; frame++)
            {
                if (frame % 1024 == 0)
                {
                    token.ThrowIfCancellationRequested();
                }
                segment.RenderFrame(out double left, out double right);
                int offset = frame * FrameBytes;
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset), Sample(left));
                BinaryPrimitives.WriteInt16LittleEndian(pcm.AsSpan(offset + sizeof(short)), Sample(right));
            }
            if (segment.Error is { } error)
            {
                throw new InvalidDataException("Unable to render a Chocobo World jingle.", error);
            }
        }
        else
        {
            string relativePath = content.Key.Path.StartsWith("data/", StringComparison.Ordinal) ? GameFileResources.DataPath(content.Key.Path) : content.Key.Path;
            string path = GetFiles(resources).ResolveFile(relativePath);
            int seconds = (frames + SampleRate - 1) / SampleRate;
            byte[] decoded = await PcmAudioDecoder.DecodeAsync(toolsDirectory, path, null, SampleRate, Channels, token, outputCapacity: seconds * SampleRate * FrameBytes, maximumSeconds: seconds).ConfigureAwait(false);
            decoded.AsSpan(0, Math.Min(decoded.Length, pcm.Length)).CopyTo(pcm);
        }

        FadeJingle(pcm);
        return new(pcm, SampleRate, Channels);
    }

    private static short Sample(double value) => (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);

    internal static void FadeJingle(Span<byte> pcm)
    {
        int fadeFrames = Math.Min(pcm.Length / FrameBytes, SampleRate);
        int start = pcm.Length - fadeFrames * FrameBytes;
        for (int frame = 0; frame < fadeFrames; frame++)
        {
            double gain = (double)(fadeFrames - frame - 1) / Math.Max(1, fadeFrames - 1);
            for (int channel = 0; channel < Channels; channel++)
            {
                Span<byte> sample = pcm[(start + frame * FrameBytes + channel * sizeof(short))..];
                BinaryPrimitives.WriteInt16LittleEndian(sample, Sample(BinaryPrimitives.ReadInt16LittleEndian(sample) * gain));
            }
        }
    }

    internal IReadOnlyList<PcmAudio> ReadEffect(int id)
    {
        if (id == ChocoboJourneyAudio.BattleStartWave)
        {
            ReadOnlySpan<uint> soundIds = NativeBattleMusicEntry.EncounterSoundIds(special: false);
            PcmAudio[] samples = new PcmAudio[soundIds.Length];
            for (int index = 0; index < samples.Length; index++)
            {
                samples[index] = ReadSound(soundIds[index]);
            }
            return samples;
        }
        MenuSound? cue = id switch
        {
            ChocoboJourneyAudio.LevelUpWave => MenuSound.LevelUp,
            ChocoboJourneyAudio.RecoveryWave => MenuSound.Recovery,
            ChocoboJourneyAudio.FindWave => MenuSound.ItemUsed,
            _ => null
        };
        // The original inn REST operation heals without issuing a sound request.
        return cue is { } menu ? [ReadSound(Catalog.MenuSound((int)menu))] : [];
    }

    private PcmAudio ReadSound(uint effect) => PcmAudioDecoder.ReadSample(resources, EventEngine.MapGlobalSoundSample(effect));

    internal static async Task<PreparedPcmMusic> DecodeMusic(string toolsDirectory, ChocoboWorldMusic track, ResourceContent content, CancellationToken token)
    {
        byte[] encoded = await ReadEncodedMusic(content, token).ConfigureAwait(false);
        byte[] pcm = await PcmAudioDecoder.DecodeAsync(toolsDirectory, "pipe:0", encoded, SampleRate, Channels, token).ConfigureAwait(false);
        PcmAudio sound = new(pcm, SampleRate, Channels);
        bool repeats = track != ChocoboWorldMusic.Victory;
        return repeats && encoded.AsSpan().StartsWith("OggS"u8)
            ? PreparedPcmMusic.FromVorbis(sound, encoded, PcmMusicRepeat.WholeTrackIfUntagged)
            : new(sound, new(0, pcm.Length), repeats);
    }

    private static async Task<byte[]> ReadEncodedMusic(ResourceContent content, CancellationToken token)
    {
        using Stream source = content.OpenRead();
        if (source.Length is <= 0 or > ChocoboWorldPresentationResource.MaximumMusicBytes)
        {
            throw new InvalidDataException($"Unsupported Chocobo World music size for {content.Provenance}.");
        }
        byte[] encoded = new byte[(int)source.Length];
        await source.ReadExactlyAsync(encoded, token).ConfigureAwait(false);
        return encoded;
    }
}
