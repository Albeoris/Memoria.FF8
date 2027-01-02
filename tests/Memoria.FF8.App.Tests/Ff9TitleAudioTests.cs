using System.Diagnostics;
using Memoria.FF8.Audio;
using Memoria.FF8.GameUi;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9TitleAudioTests
{
    [Fact]
    public async Task BrowserNavigationReachesTheMixerWhileTheGameIsSuspended()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(tools), "Select an FFIX installation and FFmpeg tools.");
        using Ff9Resources resources = new(game);
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using Ff9FieldAudio field = new(output, resources, tools, Fail);
        using Ff9FieldAudio menu = new(output, resources, tools, Fail);
        field.PlayTitleEffect(Ff9TitleSound.Select);
        field.Update(TimeSpan.Zero, true);
        string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        PlayerSaveStore store = new(Path.Combine(directory, "quick.ffsave"), directory: directory, discoverOriginalSaves: false, gameDirectory: game, game: FF7.Runtime.SessionGame.Ff9);
        PlayerSaveMenu browser = new(store);
        browser.SoundRequested += menu.PlayMenuSound;
        browser.Open(PlayerSaveMenuMode.Save);
        browser.Update(new() { MenuVertical = 1 }, _ => Assert.Fail(), _ => Assert.Fail());
        Assert.Equal(2, browser.SelectedSlot);
        AssertSilent(mixer);
        await WaitForSound(menu, mixer);
        menu.Update(TimeSpan.Zero, true);
        field.Update(TimeSpan.Zero, true);
        AssertSilent(mixer);
        Assert.True(browser.IsOpen);
    }

    [Fact]
    public async Task TitleMusicLoopsOnTheMusicBusAndStopsWithTheTitle()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        output.Effects.Gain = 0;
        using (Ff9FieldAudio audio = new(output, Resolve, Decode, Fail))
        {
            audio.PlayMovieMusic(9);
            await WaitForSound(audio, mixer);
            output.Music.Gain = 0;
            AssertSilent(mixer);
            output.Effects.Gain = 1;
            audio.PlayTitleEffect(Ff9TitleSound.Select);
            await WaitForSound(audio, mixer);
            output.Effects.Gain = 0;
            AssertSilent(mixer);
            output.Music.Gain = 1;
            audio.Update(TimeSpan.Zero, true);
            AssertSilent(mixer);
            audio.Update(TimeSpan.Zero, false);
            short[] resumed = new short[256];
            mixer.Render(resumed);
            Assert.All(resumed, sample => Assert.Equal(500, sample));
        }
        AssertSilent(mixer);

        static Ff9AudioSource Resolve(Ff9SoundBank bank, int id)
        {
            Assert.True((bank, id) is (Ff9SoundBank.Movie, 9) or (Ff9SoundBank.Effect, 103));
            return new("sample", 0, new AkbAudio(1, 44100, 0, 0, bank == Ff9SoundBank.Movie ? 2 : 0));
        }

        static Task<byte[]> Decode(Ff9AudioSource source, CancellationToken token)
        {
            return Task.FromResult<byte[]>([0xf4, 1, 0xf4, 1]);
        }
    }

    [Fact]
    public async Task InstalledTitleMusicAndNavigationReachTheMixerBeforeNewGame()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(tools), "Select an FFIX installation and FFmpeg tools.");
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        using Ff9GameStart start = new(game, "US", Path.Combine(root, "quick.ffsave"), Path.Combine(root, "Mods"));
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        output.Effects.Gain = 0;
        using (Ff9FieldAudio audio = new(output, start.Resources, tools, Fail))
        {
            start.PlayTitleMusic(audio);
            Assert.Null(start.Notice);
            await WaitForSound(audio, mixer);
            output.Music.Gain = 0;
            AssertSilent(mixer);
            output.Effects.Gain = 1;
            Assert.Null(start.UpdateTitle(new() { MenuVertical = 1 }, out Ff9TitleSound? sound));
            Assert.Equal(Ff9TitleSound.Select, sound);
            audio.PlayTitleEffect(Assert.IsType<Ff9TitleSound>(sound));
            await WaitForSound(audio, mixer);
            foreach (Ff9TitleSound cue in Enum.GetValues<Ff9TitleSound>())
            {
                Assert.NotNull(start.Resources.FindAudio(Ff9SoundBank.Effect, (int)cue));
            }
        }
        output.Music.Gain = 1;
        AssertSilent(mixer);
    }

    private static async Task WaitForSound(Ff9FieldAudio audio, PcmMixer mixer)
    {
        short[] frames = new short[4096];
        Stopwatch timer = Stopwatch.StartNew();
        do
        {
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), "Title sound did not reach the mixer.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
            audio.Update(TimeSpan.Zero, false);
            mixer.Render(frames);
        }
        while (!frames.Any(value => value != 0));
    }

    private static void AssertSilent(PcmMixer mixer)
    {
        short[] samples = new short[256];
        mixer.Render(samples);
        Assert.All(samples, sample => Assert.Equal(0, sample));
    }

    private static void Fail(Exception error)
    {
        Assert.Fail(error.Message);
    }
}
