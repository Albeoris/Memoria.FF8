using System.Buffers.Binary;
using System.Diagnostics;
using Memoria.FF8.Audio;
using Memoria.FF8.Media;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9FieldAudioTests
{
    [Fact]
    public void EncounterTablesKeepUnmappedMusicAndDistinguishTrackZero()
    {
        EncounterMusic table = EncounterMusic.Read("""{"40":{"22":"0"},"45":{}}"""u8.ToArray());
        Assert.Equal(0, table.Track(40, 22));
        Assert.Null(table.Track(45, 22));
        Assert.Null(table.Track(40, 21));
        Assert.Throws<InvalidDataException>(() => EncounterMusic.Read("""{"20":{"11":"2","11":"3"}}"""u8.ToArray()));
    }

    [Fact]
    public void InstalledEncounterAudioResolvesBothTablesAndThreeEntryCues()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        EncounterMusic field = resources.ReadEncounterMusic(false);
        EncounterMusic world = resources.ReadEncounterMusic(true);
        Assert.Equal(486, field.Count);
        Assert.Equal(3562, world.Count);
        Assert.Equal(0, field.Track(50, 336));
        Assert.Equal(35, field.Track(707, 326));
        Assert.Equal(0, world.Track(9000, 5));
        Assert.Null(field.Track(51, 336));
        foreach (int id in new[] { 634, 635, 636 })
        {
            Assert.NotNull(resources.FindAudio(Ff9SoundBank.Effect, id));
        }
    }

    [Fact]
    public void UnmappedOpeningCueStopsTheCurrentTrackWithoutAMissingFileNotice()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipUnless(Directory.Exists(path) && Directory.Exists(tools), "Select installed FFIX resources and FFmpeg tools.");
        using Ff9Resources resources = new(path);
        Assert.False(resources.HasMusicEntry(136));
        using PcmAudioOutput output = new(new PcmMixer());
        List<Exception> errors = [];
        using Ff9FieldAudio audio = new(output, resources, tools, errors.Add);
        audio.Dispatch(new FieldSound(0, 0, 0, 0, 0));
        Assert.Equal(0, audio.MusicId);
        audio.Dispatch(new FieldSound(0, 136, 0, 0, 0));
        Assert.Null(audio.MusicId);
        audio.RestoreMusic(new FieldMusicState(new FieldTrack(136), null));
        Assert.Null(audio.MusicId);
        Assert.Empty(errors);
        audio.Dispatch(new FieldSound(0, 1, 0, 0, 0));
        Assert.Equal(1, audio.MusicId);
        Assert.NotNull(resources.MovieAudio("FMV001"));
    }

    [Fact]
    public async Task ContinuingTheSameTrackSuspendsEffectsWithoutRestartingTheMusic()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using Ff9FieldAudio audio = new(output, Resolve, Decode, Fail);
        audio.Dispatch(new FieldSound(0, 0, 0, 0, 0));
        Assert.Equal((3000, 3000), await FirstFrame(audio, mixer));
        Assert.Equal(0, audio.MusicId);
        audio.Update(TimeSpan.Zero, true);
        audio.Dispatch(new FieldSound(0xd080, 7, 0, 128, 127));
        Assert.Equal((0, 0), Read(mixer));
        audio.Update(TimeSpan.Zero, false, pauseEffects: true);
        Assert.Equal((4000, 4000), Read(mixer));
        audio.Update(TimeSpan.Zero, true, pauseEffects: true);
        Assert.Equal((0, 0), Read(mixer));
        audio.Update(TimeSpan.Zero, false, pauseEffects: true);
        Assert.Equal((5000, 5000), Read(mixer));
        audio.Dispatch(new FieldSound(0x0800, 0, 0, 0, 0));
        Assert.Null(audio.MusicId);
        Assert.Equal((3000, 3000), await FirstFrame(audio, mixer));
    }

    [Fact]
    public async Task MusicResumeRestoresTheHeldTrackWithoutReplayingEffects()
    {
        FieldMusicState state = default;
        state = state.Apply(new FieldSound(0, 7, 0, 0, 0));
        state = state.Apply(new FieldSound(unchecked((short)0xc401), 7, 30, 0, 63));
        state = state.Apply(new FieldSound(0x0800, -1, 0, 0, 0));
        state = state.Apply(new FieldSound(0x0700, 0, 0, 0, 0));
        state = state.Apply(new FieldSound(0xd000, 7, 0, 128, 127));
        Assert.Equal(new FieldTrack(7, 63, Held: true), state.Suspended);
        Assert.Equal(new FieldTrack(0, Held: true), state.Current);

        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using Ff9FieldAudio audio = new(output, Resolve, Decode, Fail);
        audio.RestoreMusic(state);
        Assert.Null(audio.MusicId);
        Assert.Equal((0, 0), Read(mixer));
        audio.Dispatch(new FieldSound(0, 0, 0, 0, 0));
        Assert.Equal(0, audio.MusicId);
        Assert.Equal((3000, 3000), await FirstFrame(audio, mixer));
        audio.Dispatch(new FieldSound(0x0109, -1, 0, 0, 0));
        Assert.Null(audio.MusicId);
        audio.Dispatch(new FieldSound(0x0900, -1, 0, 0, 0));
        Assert.Equal(7, audio.MusicId);
        Assert.InRange((await FirstFrame(audio, mixer)).Left, 1486, 1491);
        audio.Dispatch(new FieldSound(0x8601, 0, 30, 0, 0));
        audio.Update(TimeSpan.FromSeconds(0.25), false);
        Assert.InRange(Read(mixer).Left, 990, 994);
        audio.Update(TimeSpan.FromSeconds(0.25), false);
        Assert.Equal((0, 0), Read(mixer));
    }

    [Fact]
    public async Task StartingAudioAfterABattleFadeKeepsTheFieldChannelSilent()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, new byte[2048], retainEffectGraphics: false);
        byte[] entry = [0, 1, 0, 0, 4, 0, 0x4a, 0, 40, 0, 0, 4];
        byte[] program = [(byte)'E', (byte)'V', 2, 1, .. new byte[124], 8, 0, (byte)entry.Length, 0, 0, 0, 0, 0, .. entry];
        EventMachine machine = new(EventProgram.Parse(program), battle, new byte[2048]);
        machine.Tick();
        Assert.True(battle.MusicFaded);

        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using Ff9FieldAudio audio = new(output, Resolve, Decode, Fail);
        audio.RestoreMusic(new FieldMusicState(new FieldTrack(0), null));
        Assert.Equal((3000, 3000), await FirstFrame(audio, mixer));
        using Ff9BattleAudio presentation = new(battle, output, string.Empty, Fail);
        presentation.StartMusic(0, audio);
        Assert.False(presentation.ReplacesMusic);
        Assert.Equal((0, 0), Read(mixer));
        audio.Dispatch(new FieldSound(0x4201, 0, 127, 0, 0));
        Assert.Equal((5000, 5000), Read(mixer));
    }

    [Fact]
    public void AkbRangesIncludeOnlyTheEmbeddedVorbisStream()
    {
        byte[] source = new byte[AkbAudio.PayloadOffset + 64];
        "AKB2"u8.CopyTo(source);
        BinaryPrimitives.WriteInt32LittleEndian(source.AsSpan(8), source.Length);
        source[0xe2] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0xe6), 44100);
        source[0xe8] = 58;
        source[0xf0] = 3;
        source[0xf4] = 12;
        Span<byte> ogg = source.AsSpan(AkbAudio.PayloadOffset);
        "OggS"u8.CopyTo(ogg);
        ogg[26] = 1;
        ogg[27] = 30;
        "\x01vorbis"u8.CopyTo(ogg[28..]);
        ogg[39] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(ogg[40..], 44100);
        Assert.Equal(new AkbAudio(2, 44100, 58, 3, 12), AkbAudio.Parse(source));
        ogg[39] = 1;
        Assert.Throws<InvalidDataException>(() => AkbAudio.Parse(source));
        Assert.Equal(new AkbAudio(1, 44100, 58, 0, 0), AkbAudio.ParseVoice(source));
        BinaryPrimitives.WriteInt32LittleEndian(ogg[40..], 48000);
        Assert.Throws<InvalidDataException>(() => AkbAudio.ParseVoice(source));
        BinaryPrimitives.WriteInt32LittleEndian(ogg[40..], 44100);
        ogg[39] = 2;
        Assert.Throws<InvalidDataException>(() => AkbAudio.Parse(source.AsSpan(0, 100)));
        source[0xe8] = 65;
        Assert.Throws<InvalidDataException>(() => AkbAudio.Parse(source));
        Assert.Throws<InvalidDataException>(() => AkbAudio.ParseVoice(source));
        source[0xe8] = 58;
        source[0xf4] = 1;
        Assert.Throws<InvalidDataException>(() => AkbAudio.Parse(source));
    }

    [Fact]
    public async Task ResidentLoopFollowsEnvelopeAndPauseWithoutRestarting()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using Ff9FieldAudio audio = new(output, Resolve, Decode, Fail);
        audio.Dispatch(new FieldSound(unchecked((short)0xd0c0), 7, 0, 128, 127));
        Assert.Equal((3000, 3000), await FirstFrame(audio, mixer));
        Assert.Equal((4000, 4000), Read(mixer));
        audio.Dispatch(new FieldSound(0xd0c0, 7, 0, 128, 127));
        Assert.Equal((5000, 5000), Read(mixer));
        Assert.Equal((4000, 4000), Read(mixer));
        audio.Dispatch(new FieldSound(0xd381, 7, 0, 60, 0));
        audio.Update(TimeSpan.FromMilliseconds(500), false);
        Assert.InRange(Read(mixer).Left, 2499, 2501);
        audio.Update(TimeSpan.FromSeconds(3), true);
        Assert.Equal((0, 0), Read(mixer));
        audio.Update(TimeSpan.Zero, false);
        Assert.InRange(Read(mixer).Left, 1999, 2001);
        audio.Update(TimeSpan.FromMilliseconds(500), false);
        Assert.Equal((0, 0), Read(mixer));
        audio.Dispatch(new FieldSound(0x9281, 7, 0, 127, 0));
        Assert.Equal((4000, 4000), Read(mixer));
        audio.Dispatch(new FieldSound(0x5180, 7, 0, 0, 0));
        Assert.Equal((0, 0), Read(mixer));
    }

    [Fact]
    public async Task OneShotPanStopAndPreloadUseSeparateChannels()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using Ff9FieldAudio audio = new(output, Resolve, Decode, Fail);
        audio.Dispatch(new FieldSound(0x0700, 7, 0, 0, 0));
        audio.Dispatch(new FieldSound(0xd000, 7, 0, 0, 127));
        Assert.Equal((3000, 0), await FirstFrame(audio, mixer));
        audio.Dispatch(new FieldSound(0x5100, 7, 0, 0, 0));
        Assert.Equal((0, 0), Read(mixer));
        audio.Dispatch(new FieldSound(0, 7, 0, 0, 0));
        Assert.Equal((3000, 3000), await FirstFrame(audio, mixer));
        audio.Dispatch(new FieldSound(0x0800, 7, 0, 0, 0));
        Assert.Equal((0, 0), Read(mixer));
        audio.Dispatch(new FieldSound(0, 8, 0, 0, 0));
        Assert.Equal((3000, 3000), await FirstFrame(audio, mixer));
        audio.Dispatch(new FieldSound(0x0900, -1, 0, 0, 0));
        Assert.Equal((4000, 4000), Read(mixer));
        audio.Dispatch(new FieldSound(0x0109, -1, 0, 0, 0));
        Assert.Equal((0, 0), Read(mixer));
        audio.Dispatch(new FieldSound(0x620a, -1, 0, 0, 0));
        Assert.Equal(0, output.Movie.Gain);
    }

    [Fact]
    public async Task SceneSharesEffectBuffersAcrossPlayersButNotMusicOrTheNextInstallation()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        var samples = Ff9FieldAudio.CreateEffectCache();
        int requests = 0;
        FieldSound effect = new(0xd000, 7, 0, 128, 127);
        using (Ff9FieldAudio field = new(output, Resolve, CountDecode, Fail, samples))
        {
            field.Dispatch(effect);
            Assert.Equal((3000, 3000), await FirstFrame(field, mixer));
        }
        using (Ff9FieldAudio menu = new(output, Resolve, CountDecode, Fail, samples))
        {
            menu.Dispatch(effect);
            Assert.Equal((3000, 3000), Read(mixer));
            Assert.Equal(1, requests);
            menu.Dispatch(new FieldSound(0x5100, 7, 0, 0, 0));
            menu.Dispatch(new FieldSound(0, 7, 0, 0, 0));
            Assert.Equal((3000, 3000), await FirstFrame(menu, mixer));
            Assert.Equal(2, requests);
        }
        using Ff9FieldAudio next = new(output, Resolve, CountDecode, Fail);
        next.Dispatch(effect);
        Assert.Equal((3000, 3000), await FirstFrame(next, mixer));
        Assert.Equal(3, requests);

        Task<byte[]> CountDecode(Ff9AudioSource source, CancellationToken token)
        {
            Interlocked.Increment(ref requests);
            return Decode(source, token);
        }
    }

    [Fact]
    public async Task StopCancelsPendingDecodeBeforeReplayingTheSameSound()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        TaskCompletionSource active = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int requested = 0;
        using Ff9FieldAudio audio = new(output, Resolve, DecodeWithDelay, Fail);
        audio.Dispatch(new FieldSound(0xd000, 7, 0, 128, 127));
        await active.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        audio.Dispatch(new FieldSound(0x5100, 7, 0, 0, 0));
        audio.Dispatch(new FieldSound(0xd000, 7, 0, 128, 127));
        Assert.Equal((3000, 3000), await FirstFrame(audio, mixer));
        Assert.Equal(2, requested);

        async Task<byte[]> DecodeWithDelay(Ff9AudioSource source, CancellationToken token)
        {
            if (++requested == 1)
            {
                active.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            return await Decode(source, token);
        }
    }

    private static Ff9AudioSource Resolve(Ff9SoundBank bank, int id) => new("synthetic", 0, new AkbAudio(1, 44100, 0, 1, 3));

    private static Task<byte[]> Decode(Ff9AudioSource source, CancellationToken token)
    {
        byte[] frames = new byte[8];
        BinaryPrimitives.WriteInt16LittleEndian(frames, 3000);
        BinaryPrimitives.WriteInt16LittleEndian(frames.AsSpan(2), 4000);
        BinaryPrimitives.WriteInt16LittleEndian(frames.AsSpan(4), 5000);
        BinaryPrimitives.WriteInt16LittleEndian(frames.AsSpan(6), 9000);
        return Task.FromResult(frames);
    }

    private static void Fail(Exception error) => Assert.Fail(error.Message);

    private static (int Left, int Right) Read(PcmMixer mixer)
    {
        Span<short> samples = stackalloc short[2];
        mixer.Render(samples);
        return (samples[0], samples[1]);
    }

    private static async Task<(int Left, int Right)> FirstFrame(Ff9FieldAudio audio, PcmMixer mixer)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(5))
        {
            audio.Update(TimeSpan.Zero, false);
            var pair = Read(mixer);
            if (pair != (0, 0))
            {
                return pair;
            }
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
        throw new TimeoutException("No audible field sample reached the mixer.");
    }

    [Fact]
    public async Task InstalledEffectsAndMovieAudioDecodeFromBundleRanges()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(tools), "Select an FFIX installation and FFmpeg tools.");
        using Ff9Resources resources = new(game);
        Ff9AudioSource effect = Assert.IsType<Ff9AudioSource>(resources.FindAudio(Ff9SoundBank.Effect, 643));
        Assert.True(effect.Format.LoopEnd > effect.Format.LoopStart);
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        using Ff9FieldAudio audio = new(output, resources, tools, Fail);
        Ff9Session session = Ff9Session.NewGame(resources);
        session.Sound += audio.Dispatch;
        // A field command with a 16-bit code and ID, a 24-bit attribute, pan and volume.
        byte[] entry = [0, 1, 0, 0, 4, 0, 0xc8, 0, 0x80, 0xd0, 0x83, 2, 0, 0, 0, 128, 125, 4];
        byte[] binary = [(byte)'E', (byte)'V', 2, 1, .. new byte[124], 8, 0, (byte)entry.Length, 0, 0, 0, 0, 0, .. entry];
        EventMachine machine = new(EventProgram.Parse(binary), session, new byte[2048]);
        machine.Tick();
        session.Sound -= audio.Dispatch;
        short[] frames = new short[4096];
        Stopwatch timer = Stopwatch.StartNew();
        do
        {
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), "Field sound did not reach the mixer.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
            audio.Update(TimeSpan.Zero, false);
            mixer.Render(frames);
        }
        while (!frames.Any(value => value != 0));

        int movie = resources.Catalog.Movies.First(pair => pair.Value.Equals("FMV001", StringComparison.OrdinalIgnoreCase)).Key;
        await CheckMovie(resources, tools, movie);
    }

    [Theory]
    [InlineData("US", 269)]
    [InlineData("US", 1042)]
    [InlineData("US", 1043)]
    [InlineData("JP", 1043)]
    public async Task InstalledMovieAliasesDecodeFromTheSelectedLanguageBank(string language, int movie)
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        string? tools = Environment.GetEnvironmentVariable("MEMORIA_FF8_MEDIA_TOOLS");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(game) || string.IsNullOrWhiteSpace(tools), "Select an FFIX installation and FFmpeg tools.");
        using Ff9Resources resources = new(game, language);
        await CheckMovie(resources, tools, movie);
    }

    private static async Task CheckMovie(Ff9Resources resources, string tools, int movie)
    {
        Ff9AudioSource track = Assert.IsType<Ff9AudioSource>(resources.MovieAudio(movie));
        string path = resources.MoviePath(movie);
        MovieInformation information = FfmpegMovieDecoder.Probe(tools, path);
        using FfmpegMovieDecoder decoder = new(tools, path, 1, information, selected: null, externalAudioPath: Ff9FieldAudio.DecoderInput(track));
        Stopwatch timer = Stopwatch.StartNew();
        while (true)
        {
            if (decoder.TryGetAudio(out byte[]? pcm))
            {
                Assert.NotEmpty(pcm!);
                break;
            }
            Assert.Null(decoder.Error);
            Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), "Movie audio seek timed out.");
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }
}
