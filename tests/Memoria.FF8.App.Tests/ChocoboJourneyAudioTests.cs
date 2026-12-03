using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Audio;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ChocoboJourneyAudioTests
{
    [Fact]
    public void Effect_waves_use_the_shared_mixer_gain_and_release_on_pause()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        int reads = 0;
        using ChocoboJourneyAudio audio = new(output, _ =>
        {
            reads++;
            return TestWave();
        });
        short[] frames = new short[64];
        audio.Play(113, 0);
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
        Assert.Equal(0, reads);

        audio.Play(113, 100);
        mixer.Render(frames);
        short full = frames.Max();
        Assert.True(full > 0);
        audio.Update(50);
        mixer.Render(frames);
        Assert.InRange(frames.Max(), (short)1, (short)(full - 1));
        audio.Stop();
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
        audio.Play(113, 25);
        Assert.Equal(1, reads);
        audio.Update(0);
        mixer.Render(frames);
        Assert.All(frames, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void Audio_is_triggered_by_simulation_changes_instead_of_repeated_draws()
    {
        byte[] image = new byte[512];
        image[1] = 1;
        image[47] = 3;
        image[52] = 2;
        ChocoboWorldPlayState waiting = new() { World = ImmutableArray.CreateRange(image), RandomSeed = 17 };
        ChocoboWorldPlayState strike = waiting with { World = waiting.World.SetItem(52, 5).SetItem(56, 4) };
        Assert.NotNull(ChocoboJourneyAudio.Cue(waiting, strike));
        Assert.Null(ChocoboJourneyAudio.Cue(strike, strike));
        ChocoboWorldPlayState encounter = waiting with { World = waiting.World.SetItem(47, 2).SetItem(48, 6) };
        ChocoboWorldPlayState found = encounter with { World = encounter.World.SetItem(47, 1).SetItem(20, 1) };
        Assert.NotNull(ChocoboJourneyAudio.Cue(encounter, found));
        ChocoboWorldPlayState levelUp = found with { World = found.World.SetItem(1, 2) };
        Assert.NotNull(ChocoboJourneyAudio.Cue(found, levelUp));
        Assert.NotEqual(ChocoboJourneyAudio.Cue(encounter, found), ChocoboJourneyAudio.Cue(found, levelUp));
    }

    private static ImmutableArray<byte> TestWave()
    {
        byte[] wave = new byte[44 + 512];
        "RIFF"u8.CopyTo(wave);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), wave.Length - 8);
        "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), 44100);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), 88200);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(34), 16);
        "data"u8.CopyTo(wave.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), wave.Length - 44);
        for (int offset = 44; offset < wave.Length; offset += 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(offset), 8000);
        }
        return ImmutableArray.CreateRange(wave);
    }
}
