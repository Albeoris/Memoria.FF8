using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7ExternalSoundTests
{
    [Fact]
    public void InstalledBankRoutesStepsAndAmbienceAndRestoresTheSelectedSample()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_SFX_MOD");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(game) && File.Exists(path) && Directory.Exists(tools), "Select FFVII, media tools and an external sound archive with world and field steps and ambience.");
        DirectoryInfo work = Directory.CreateTempSubdirectory();
        try
        {
            string mods = Path.Combine(work.FullName, "Mods");
            string folder = Directory.CreateDirectory(Path.Combine(mods, "SeventhHeaven")).FullName;
            File.Copy(path!, Path.Combine(folder, "Sound.iro"));
            using SeventhHeavenMount mount = new();
            Ff7Installation installation = mount.Open(new LaunchOptions { GameDirectory = work.FullName, Ff7GameDirectory = game!, ModsDirectory = mods });
            Assert.True(installation.ModOptions.ExternalSfx && installation.ModOptions.Footsteps);
            Ff7SoundMap sounds = Ff7SoundMap.Load(installation, false);
            Ff7SoundMap ambient = Ff7SoundMap.Load(installation, true);
            Ff7ExternalSampleCache cache = new();
            foreach (var sample in new[] { sounds.SelectFieldSound(installation, "md1stin", 0, 159), sounds.SelectWorldStep(installation, 0, 0), ambient.Select(installation, "field_66"), ambient.Select(installation, "bat_1") })
            {
                Assert.NotNull(sample);
                Assert.Contains(cache.Read(tools!, sample).Audio.Bytes, value => value != 0);
            }
            using AudioDecodeQueue decoder = new(exception => throw exception);
            PcmAudio? step = null;
            Ff7ExternalSound nextStep = Assert.IsType<Ff7ExternalSound>(sounds.SelectFieldSound(installation, "md1stin", 0, 159));
            cache.ReadStep(decoder, this, tools!, nextStep, pcm => step = pcm);
            Assert.True(SpinWait.SpinUntil(() => decoder.ReadyCount == 1, TimeSpan.FromSeconds(10)));
            decoder.Pump();
            Assert.Same(cache.Read(tools!, nextStep).Audio.Bytes, step!.Bytes);
            Ff7ExternalSound selected = Assert.IsType<Ff7ExternalSound>(sounds.Select(installation, "1"));
            (PcmAudio audio, string fingerprint) = cache.Read(tools!, selected);
            PcmMixer mixer = new();
            using PcmAudioOutput output = new(mixer);
            using Ff7SoundChannels channels = new();
            channels.Play(output, audio.Bytes, audio.SampleRate, audio.Channels, false, 0, 0, 1, fingerprint: fingerprint);
            mixer.Render(new short[256]);
            Ff7SoundVoicePosition voice = Assert.Single(cache.Capture(channels.Capture(0)));
            Assert.Equal(selected.Name, voice.ExternalSample);
            short[] expected = new short[512];
            mixer.Render(expected);
            channels.StopAll();
            cache.Clear();
            string restored = Assert.IsType<string>(installation.ExternalSoundPath(voice.ExternalSample!, false));
            (PcmAudio next, string hash) = cache.Read(tools!, new(voice.ExternalSample!, restored));
            Assert.True(channels.RestoreVoice(output, next.Bytes, next.SampleRate, next.Channels, 1, false, false, 0, 0, hash, voice, voice.NativeSampleRate, null));
            short[] actual = new short[expected.Length];
            mixer.Render(actual);
            Assert.Equal(expected, actual);
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }
}
