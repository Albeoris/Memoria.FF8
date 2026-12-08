using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class FieldAudioPresentation
{
    private (ImmutableArray<byte> Source, SoundSample Sample)? selectedBattleSound;

    private SoundSample ReadSelectedBattleSound(NativeBattleModuleSound sound)
    {
        int index = NativeGlobalSoundProcess.MapSample(sound.Sound);
        if (selectedBattleSound is { } cached && cached.Source == sound.SelectedOgg && cached.Sample.Descriptor.SampleIndex == index)
        {
            return cached.Sample;
        }
        PcmAudio pcm = DecodeSelectedBattleSound(toolsDirectory, sound.SelectedOgg);
        GlobalAudioSampleDescriptor descriptor = new(index, 0, 0, (uint)pcm.Bytes.Length, 0, 0, 0, new(1, 2, 44100, 176400, 4, 16, 0, []));
        SoundSample sample = new(descriptor) { Pcm = pcm };
        selectedBattleSound = (sound.SelectedOgg, sample);
        return sample;
    }

    internal static PcmAudio DecodeSelectedBattleSound(string tools, ImmutableArray<byte> encoded)
    {
        NativeBattleModuleSound.ValidateSelectedOgg(encoded.AsSpan());
        const int seconds = 15;
        byte[] pcm = PcmAudioDecoder.DecodeAsync(tools, "pipe:0", encoded.ToArray(), 44100, 2, CancellationToken.None, TimeSpan.FromSeconds(10), maximumSeconds: seconds).GetAwaiter().GetResult();
        if (pcm.Length % 4 != 0 || pcm.Length >= seconds * 176400)
        {
            throw new InvalidDataException("The selected battle sound exceeds the bounded PCM one-shot extent.");
        }
        return new(pcm, 44100, 2);
    }
}
