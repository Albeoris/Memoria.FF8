using Memoria.FF8.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class BattleAudioPresentationTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR", BattleAtbMode.Normal, false)]
    [InlineData("MEMORIA_FF8_GAME_DIR", BattleAtbMode.TurnBased, true)]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR", BattleAtbMode.TurnBased, false)]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR", BattleAtbMode.Normal, true)]
    public void OpeningTheCommandCursorPlaysTheInstalledCueOnce(string directoryVariable, BattleAtbMode mode, bool limit)
    {
        string? directory = Environment.GetEnvironmentVariable(directoryVariable);
        Assert.SkipUnless(Directory.Exists(directory), $"Select installed resources with {directoryVariable}.");
        using GameAssets game = new(directory!);
        using BattleAssets assets = new(directory!, game.Resources);
        BattleDefinition definition = NativeBattleMusicSessionPresentationTests.CreateDefinition(game, assets, out NativeBattleGraphicsDefinition graphics);
        BattleCombatantDefinition player = definition.Combatants.Single(actor => actor.IsPlayer) with { InitialAtb = 9000, NativeLimit = assets.ReadNativeLimitDefinition(0) };
        if (limit)
        {
            player = player with { CurrentHp = 1, NativeStatus1 = 1u << ((int)NativeStatusId.Aura - 16) };
        }
        definition = definition with { Combatants = definition.Combatants.Select(actor => actor.IsPlayer ? player : actor).ToArray(), NativeLimitsDisabled = false };
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.Normal, graphics);
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        Assert.False(battle.CanChoosePlayerCommand("party"));

        battle.SetMode(mode);
        bool hidden = true;
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, readPresentationUi: () => hidden ? new(true, true, false, false) : battle.Presentation!.UiState);
        List<MenuSound> cues = [];
        hud.SoundRequested += cues.Add;
        for (int callback = 0; callback < 1000 && !battle.CanChoosePlayerCommand("party"); callback++)
        {
            battle.Tick();
            hud.AdvancePresentation(TimeSpan.Zero);
        }
        Assert.True(battle.CanChoosePlayerCommand("party"));
        Assert.Empty(cues);

        hidden = false;
        hud.AdvancePresentation(TimeSpan.Zero);
        Assert.Equal(limit, hud.NativeLimitAvailable);
        MenuSound cue = Assert.Single(cues);
        Assert.Equal(limit ? MenuSound.BattleLimitCursor : MenuSound.BattleCommandCursor, cue);
        uint sound = new NativeMusicCatalog(directory!).MenuSound((int)cue);
        Assert.Equal(limit ? 95u : 15u, sound);
        PcmAudio pcm = PcmAudioDecoder.ReadSample(directory!, EventEngine.MapGlobalSoundSample(sound));
        Assert.Contains(pcm.Bytes, value => value != 0);

        battle.Tick();
        hud.BuildView();
        hud.AdvancePresentation(TimeSpan.Zero);
        Assert.Single(cues);
    }

    [Fact]
    public void InstalledActorSoundsAndMusicResolveThroughOriginalTables()
    {
        string directory = InstalledGame();
        NativeMusicCatalog catalog = new(directory);
        Assert.Equal("005s-battle.sgt", Path.GetFileName(catalog.MusicFile(5, -1)), ignoreCase: true);
        Assert.Equal("001s-win.sgt", Path.GetFileName(catalog.MusicFile(1, -1)), ignoreCase: true);
        Assert.Equal("000s-lose.sgt", Path.GetFileName(catalog.MusicFile(0, -1)), ignoreCase: true);
        Assert.Equal(210009u, catalog.BattleActorSound(0, 1));
        Assert.Equal(159, EventEngine.MapGlobalSoundSample(catalog.BattleActorSound(0, 1)));
        Assert.Equal(0u, catalog.BattleActorSound(16, 0));
        Assert.Equal(220037u, catalog.BattleActorSound(17, 0));
        Assert.Equal(220025u, catalog.BattleActorSound(38, 0));
        foreach (int actor in Enumerable.Range(0, 11).Concat([17, 38]))
        {
            uint effect = catalog.BattleActorSound(actor, actor == 0 ? 1 : 0);
            PcmAudio pcm = PcmAudioDecoder.ReadSample(directory, EventEngine.MapGlobalSoundSample(effect));
            Assert.NotEmpty(pcm.Bytes);
            Assert.Contains(pcm.Bytes, value => value != 0);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => catalog.BattleActorSound(160, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => catalog.BattleActorSound(0, 7));
        Assert.Equal(1u, catalog.MenuSound((int)MenuSound.Move));
        Assert.Equal(1u, catalog.MenuSound((int)MenuSound.Confirm));
        Assert.Equal(9u, catalog.MenuSound((int)MenuSound.Cancel));
        foreach (MenuSound cue in Enum.GetValues<MenuSound>())
        {
            PcmAudio pcm = PcmAudioDecoder.ReadSample(directory, EventEngine.MapGlobalSoundSample(catalog.MenuSound((int)cue)));
            Assert.NotEmpty(pcm.Bytes);
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => catalog.MenuSound(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => catalog.MenuSound(48));
    }

    [Fact]
    public void InstalledResultCuesAndExperienceLoopUseTheNativeSamplesAndVoice()
    {
        string directory = InstalledGame();
        NativeMusicCatalog catalog = new(directory);
        Assert.Equal(18u, catalog.MenuSound((int)MenuSound.ItemUsed));
        Assert.Equal(41u, catalog.MenuSound((int)MenuSound.LevelUp));
        Assert.Equal(36u, catalog.MenuSound((int)MenuSound.GuardianForceAbilityLearned));
        GlobalAudioSampleDescriptor descriptor = GlobalAudioFormat.Read(directory, 35);
        Assert.NotEqual(0u, descriptor.LoopStartPcmByte);
        Assert.True(descriptor.LoopEndPcmByte > descriptor.LoopStartPcmByte);

        PcmMixer mixer = new();
        using FieldAudioPresentation presentation = new(directory, "") { OutputFactory = () => new(mixer) };
        presentation.SetBattleExperienceCountSound(true);
        Assert.Null(presentation.Error);
        Assert.Equal(1, presentation.SoundVoiceCount);
        presentation.StopBattleSoundVoice(29);
        Assert.Equal(0, presentation.SoundVoiceCount);

        presentation.SetBattleExperienceCountSound(true);
        short[] output = new short[44100];
        mixer.Render(output);
        Assert.Contains(output, sample => sample != 0);
        presentation.SetBattleExperienceCountSound(false);
        Assert.Equal(0, presentation.SoundVoiceCount);
        mixer.Render(output);
        Assert.All(output, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void SilentDeviceBridgePlaysOriginalBattleMusicAndMenuAudio()
    {
        string directory = InstalledGame();
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                string tools = new MovieClock(GameSession.CreateColdProcess(), directory).ToolsDirectory;
                using FieldAudioPresentation presentation = new(directory, tools);
                presentation.SetOutputPreferences(0, 0);
                presentation.ResumeMusic(NativeMusicPlaybackState.FromColdProcess().PlayEncoded46B530(0, 6, 127));
                Assert.Null(presentation.Error);
                presentation.PlayUiSound(MenuSound.Move);
                presentation.PlayUiSound(MenuSound.Confirm);
                presentation.PlayUiSound(MenuSound.Cancel);
                Assert.Null(presentation.Error);
                presentation.ResumeMusic(NativeMusicPlaybackState.FromColdProcess().PlayEncoded46B530(0, 2, 127));
                Assert.Null(presentation.Error);
                presentation.StopAll();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (OperatingSystem.IsWindows())
        {
            thread.SetApartmentState(ApartmentState.STA);
        }
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Silent battle audio smoke did not finish.");
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static string InstalledGame()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original audio corpus is required.");
        return directory;
    }
}
