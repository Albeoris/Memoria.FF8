using Memoria.FF8.Assets;
using Memoria.FF8.Events;

namespace Memoria.FF8;

internal sealed partial class FieldAudioPresentation
{
    private const int MaximumPreparedBattleSamples = 64;
    private const int MaximumPreparedBattleSoundBytes = 4 * 1024 * 1024;
    private Dictionary<int, SoundSample> preparedBattleSamples = [];

    internal Func<IReadOnlyCollection<uint>, Action> CaptureBattleSoundPreparation()
    {
        HashSet<int> resident = [.. samples.Keys];
        Dictionary<int, SoundSample> previous = new(preparedBattleSamples);
        return effects =>
        {
            int[] pending = effects.Select(EventEngine.MapGlobalSoundSample).Where(index => !resident.Contains(index)).Distinct().Take(MaximumPreparedBattleSamples).ToArray();
            using GameFileResources files = gameFiles.OpenIndependent();
            Dictionary<int, SoundSample> ready = [];
            int bytes = 0;
            foreach (int index in pending)
            {
                if (previous.TryGetValue(index, out SoundSample? retained) && retained.Pcm is { } retainedPcm && retainedPcm.Bytes.Length <= MaximumPreparedBattleSoundBytes - bytes)
                {
                    ready.Add(index, retained);
                    bytes += retainedPcm.Bytes.Length;
                    continue;
                }
                try
                {
                    GlobalAudioSampleDescriptor descriptor = GlobalAudioFormat.Read(files.Resources, index);
                    SoundSample sample = new(descriptor);
                    // PCM8 expands twofold and each compressed ADPCM byte produces at most four PCM bytes.
                    if (sample.Resource is null || descriptor.CompressedLength == 0 || descriptor.CompressedLength > (MaximumPreparedBattleSoundBytes - bytes) / 4)
                    {
                        continue;
                    }
                    PcmAudio pcm = PcmAudioDecoder.ReadSample(files.Resources, descriptor);
                    if (pcm.Bytes.Length <= MaximumPreparedBattleSoundBytes - bytes)
                    {
                        sample.Pcm = pcm;
                        ready.Add(index, sample);
                        bytes += pcm.Bytes.Length;
                    }
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException)
                {
                    // The original playback path owns audio failures for sounds the battle actually emits.
                }
            }
            return () =>
            {
                if (audioDisposed)
                {
                    return;
                }
                // A field or menu voice can have loaded this sample while the entry worker was preparing it.
                foreach (int index in pending)
                {
                    if (samples.ContainsKey(index))
                    {
                        ready.Remove(index);
                    }
                }
                preparedBattleSamples = ready;
            };
        };
    }
}
