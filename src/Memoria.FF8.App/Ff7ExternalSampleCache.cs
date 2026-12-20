using System.Security.Cryptography;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;

namespace Memoria.FF8;

internal sealed class Ff7ExternalSampleCache
{
    private readonly Dictionary<string, (PcmAudio Audio, string Fingerprint)> externalSamples = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> externalSampleNames = new(StringComparer.Ordinal);
    private readonly Queue<string> sampleOrder = new();
    private int sampleBytes;

    public void ReadStep(AudioDecodeQueue decoder, object owner, string mediaToolsDirectory, Ff7ExternalSound sample, Action<PcmAudio> play)
    {
        decoder.Cancel(owner);
        if (externalSamples.TryGetValue(sample.Path, out var cached))
        {
            play(cached.Audio);
            return;
        }
        decoder.Queue(owner, token => PcmAudioDecoder.ReadFileAsync(mediaToolsDirectory, sample.Path, token), pcm => play(Store(sample, pcm).Audio));
    }

    public (PcmAudio Audio, string Fingerprint) Read(string mediaToolsDirectory, Ff7ExternalSound sample)
    {
        if (externalSamples.TryGetValue(sample.Path, out var cached))
        {
            return cached;
        }
        return Store(sample, PcmAudioDecoder.ReadFile(mediaToolsDirectory, sample.Path));
    }

    private (PcmAudio Audio, string Fingerprint) Store(Ff7ExternalSound sample, PcmAudio pcm)
    {
        if (externalSamples.TryGetValue(sample.Path, out var cached))
        {
            return cached;
        }
        using FileStream file = File.OpenRead(sample.Path);
        string fingerprint = Convert.ToHexString(SHA256.HashData(file));
        externalSampleNames[fingerprint] = sample.Name;
        const int limit = 64 * 1024 * 1024;
        if (pcm.Bytes.Length <= limit)
        {
            while (sampleBytes + pcm.Bytes.Length > limit)
            {
                string oldest = sampleOrder.Dequeue();
                sampleBytes -= externalSamples[oldest].Audio.Bytes.Length;
                externalSamples.Remove(oldest);
            }
            sampleBytes += pcm.Bytes.Length;
            externalSamples.Add(sample.Path, (pcm, fingerprint));
            sampleOrder.Enqueue(sample.Path);
        }
        return (pcm, fingerprint);
    }

    public Ff7SoundVoicePosition[] Capture(Ff7SoundVoicePosition[] sounds)
    {
        for (int i = 0; i < sounds.Length; i++)
        {
            if (externalSampleNames.TryGetValue(sounds[i].Fingerprint, out string? name))
            {
                sounds[i] = sounds[i] with { ExternalSample = name };
            }
        }
        return sounds;
    }

    public void Clear()
    {
        externalSamples.Clear();
        externalSampleNames.Clear();
        sampleOrder.Clear();
        sampleBytes = 0;
    }
}
