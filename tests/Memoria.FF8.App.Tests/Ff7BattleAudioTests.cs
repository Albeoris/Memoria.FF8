using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Audio;
using Memoria.FF8.Media;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff7BattleAudioTests
{
    [Fact]
    public void OpeningEnemyActionPublishesItsOriginalSoundThroughTheLiveSceneOnce()
    {
        Ff7Installation installation = InstalledGame();
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), MovieSource);
        scene.StartNewGame();
        Ff7Session session = Assert.IsType<Ff7Session>(scene.Session);
        session.SetFullCombatEnabled(true);
        for (int tick = 0; tick < 4500 && session.Battle is null; tick++)
        {
            if (session.Host.Process.Movie is { Playing: true } movie)
            {
                session.Host.PublishMovieFrame(Math.Min(movie.Frame + tick % 2, 1799), movie.Frame >= 1799);
            }
            if (tick % 30 == 0)
            {
                foreach (Ff7Dialogue dialogue in session.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed))
                {
                    session.Host.CompleteDialogue(dialogue.RequestId, dialogue.FirstChoice ?? 0);
                }
            }
            if (tick >= 4110 && !session.Host.Process.PlayerLocked)
            {
                session.MovePlayer(0, -1, true);
            }
            session.AdvanceTick();
        }
        Ff7BattleSession battle = Assert.IsType<Ff7BattleSession>(session.Battle);
        PcmMixer mixer = new();
        SetOutput(scene, mixer);
        int track = battle.MusicTrack ?? session.Host.Process.NativeMusicTrack ?? session.Host.ResolveNativeMusicTrack(session.Host.Process.Music?.Track ?? 0);
        typeof(Ff7Scene).GetField("audioTrack", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, Ff7FieldHost.NormalizeNativeMusicTrack(track));
        scene.Update(new GameTime(), default);
        Assert.True(scene.IsBattleEntryTransitionActive);
        TimeSpan entryStep = TimeSpan.FromMilliseconds(250);
        for (int tick = 1; tick <= 16 && scene.IsBattleEntryTransitionActive; tick++)
        {
            scene.Update(new GameTime(entryStep * tick, entryStep), default);
            Assert.Null(scene.Error);
        }
        Assert.False(scene.IsBattleEntryTransitionActive);
        Assert.True(session.Host.Process.SoundChannelStoppedByFade[0]);
        for (int tick = 0; tick < 2000 && battle.Capture().SoundRequests.Length == 0; tick++)
        {
            session.AdvanceTick();
        }
        Ff7BattleSoundReceipt request = Assert.Single(battle.Capture().SoundRequests);
        scene.Update(new GameTime(TimeSpan.Zero, TimeSpan.Zero), new KeyboardState());
        Assert.Null(scene.Error);
        Assert.Empty(battle.Capture().SoundRequests);
        Ff7SoundVoicePosition voice = Assert.Single(Channels(scene).Capture(0), voice => !voice.Cached);
        Assert.Equal(request.Sound, voice.SoundId);
        Assert.Equal(127, voice.NativeVolume);
        scene.Update(new GameTime(TimeSpan.Zero, TimeSpan.Zero), new KeyboardState());
        Assert.Equal(voice, Assert.Single(Channels(scene).Capture(0), voice => !voice.Cached));
        Ff7SessionSave saved = scene.Capture().Ff7!;
        Assert.Empty(saved.Battle!.SoundRequests);
        Assert.Equal(voice, Assert.Single(saved.AudioPresentation!.Sounds, voice => !voice.Cached));

        TimeSpan step = TimeSpan.FromMilliseconds(34);
        for (int tick = 0; tick < 2000 && battle.ReadyPlayer is null; tick++)
        {
            scene.Update(new GameTime(step * tick, step), default);
            Assert.Null(scene.Error);
            if (battle.ReadyPlayer is null)
            {
                Assert.DoesNotContain(Channels(scene).Capture(0), voice => voice.Cached && voice.SoundId == 2);
            }
        }
        Assert.NotNull(battle.ReadyPlayer);
        Ff7SoundVoicePosition ready = Assert.Single(Channels(scene).Capture(0), voice => voice.Cached && voice.SoundId == 2);
        Assert.False(ready.Loop);
        mixer.Render(new short[64]);
        Ff7SoundVoicePosition advanced = Assert.Single(Channels(scene).Capture(0), voice => voice.Cached && voice.SoundId == 2);
        Assert.True(advanced.PositionFrames > ready.PositionFrames);
        scene.Update(new GameTime(TimeSpan.Zero, TimeSpan.Zero), new KeyboardState());
        Assert.Equal(advanced, Assert.Single(Channels(scene).Capture(0), voice => voice.Cached && voice.SoundId == 2));
        Assert.DoesNotContain(Channels(scene).Capture(0), voice => voice.Cached && voice.SoundId == 1);

        scene.Update(new GameTime(), new KeyboardState(Keys.Down));
        Assert.Null(scene.Error);
        Ff7SoundVoicePosition move = Assert.Single(Channels(scene).Capture(0), voice => voice.Cached && voice.SoundId == 1);
        Assert.False(move.Loop);
        mixer.Render(new short[64]);
        Ff7SoundVoicePosition advancedMove = Assert.Single(Channels(scene).Capture(0), voice => voice.Cached && voice.SoundId == 1);
        Assert.True(advancedMove.PositionFrames > move.PositionFrames);
        scene.Update(new GameTime(), default);
        Assert.Equal(advancedMove, Assert.Single(Channels(scene).Capture(0), voice => voice.Cached && voice.SoundId == 1));

        Ff7MovieSource MovieSource(int id)
        {
            Ff7MovieResources resource = Ff7MovieResources.Load(installation, id);
            Ff7MovieCameraTrack? cameras = resource.Cameras is { } records ? new(records) : null;
            return new(resource.Path, new MovieInformation(320, 240, 15, 120, 1800), 1800, 15)
            {
                CameraRecordCount = resource.Cameras?.Count ?? 0,
                SnapshotCameraFrame = cameras is null ? null : (frame, words) => cameras.SnapshotAt(frame, words)
            };
        }
    }

    [Fact]
    public void NativeBattleSoundUsesOriginalPcmAndResumesAtCapturedMixerPosition()
    {
        Ff7Installation installation = InstalledGame();
        using GpuTestDevice device = new();
        using Ff7Scene first = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        using Ff7Scene cold = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        PcmMixer liveMixer = new();
        PcmMixer coldMixer = new();
        SetOutput(first, liveMixer);
        SetOutput(cold, coldMixer);
        Invoke(first, "PlayBattleSound", new Ff7BattleSoundReceipt(1, 26, 20));
        Ff7SoundChannels live = Channels(first);
        short[] prefix = new short[256];
        liveMixer.Render(prefix);
        Ff7SoundVoicePosition voice = Assert.Single(live.Capture(0));
        Assert.Equal(26, voice.SoundId);
        Assert.Equal(1, voice.Channel);
        Assert.Equal(127, voice.NativeVolume);
        Assert.True(voice.PositionFrames > 0);
        Ff7AudioPresentationState saved = new() { Sounds = [voice] };
        saved = JsonSerializer.Deserialize<Ff7AudioPresentationState>(JsonSerializer.Serialize(saved))!;
        Invoke(cold, "RestoreAudioPresentation", saved, true);
        Invoke(cold, "RestorePendingSounds");
        Assert.Equal(voice, Assert.Single(Channels(cold).Capture(0)));
        short[] expected = new short[512];
        short[] actual = new short[512];
        liveMixer.Render(expected);
        coldMixer.Render(actual);
        Assert.Contains(expected, sample => sample != 0);
        Assert.Equal(expected, actual);
        Invoke(cold, "PlayBattleSound", new Ff7BattleSoundReceipt(2, 0, 64));
        Assert.Empty(Channels(cold).Capture(0));
        Invoke(first, "SetAudioPaused", true);
        long paused = Assert.Single(live.Capture(0)).PositionFrames;
        liveMixer.Render(actual);
        Assert.All(actual, sample => Assert.Equal(0, sample));
        Assert.Equal(paused, Assert.Single(live.Capture(0)).PositionFrames);
    }

    [Fact]
    public void BattleGainReceiptFadesTheResidentVoiceThroughTheSharedAudioClock()
    {
        Ff7Installation installation = InstalledGame();
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        scene.StartNewGame();
        Ff7Session session = Assert.IsType<Ff7Session>(scene.Session);
        SetOutput(scene, new PcmMixer());
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(1, 26, 64));
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(1, 0, 64) { ChannelGain = 0, ChannelGainDuration = 120 });
        Assert.Equal(127, Assert.Single(Channels(scene).Capture(0)).NativeVolume);
        session.AdvanceAudioClock(TimeSpan.Zero);
        session.AdvanceAudioClock(TimeSpan.FromSeconds(1));
        Invoke(scene, "RefreshNativeGains");
        Assert.Equal(64, Assert.Single(Channels(scene).Capture(0)).NativeVolume);
        session.AdvanceAudioClock(TimeSpan.FromSeconds(2));
        Invoke(scene, "ApplyNativeResidentStops");
        Assert.Empty(Channels(scene).Capture(0));
    }

    [Fact]
    public void BattleSoundsSurviveAudioUpdatesAfterTheModuleStopsResidentVoices()
    {
        Ff7Installation installation = InstalledGame();
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        scene.StartNewGame();
        Ff7Session session = Assert.IsType<Ff7Session>(scene.Session);
        PcmMixer mixer = new();
        SetOutput(scene, mixer);
        session.Host.ApplyBattleSoundGain(new(1, 0, 64) { ChannelGain = 32 });
        session.Host.SubmitNativeAudio(new FieldAudioCommand(0x20, 64, 0));
        session.Host.SubmitNativeAudio(new FieldAudioCommand(0xF1, 0));
        Assert.True(session.Host.Process.SoundChannelStoppedByFade[0]);
        Assert.Equal(127, session.Host.Process.SoundChannelVolumes[0]);
        Assert.Equal(32, session.Host.Process.SoundChannelGainPublications[0]);

        foreach (ushort sound in new ushort[] { 16, 26, 18 })
        {
            Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(sound, sound, 64));
            Assert.False(session.Host.Process.SoundChannelStoppedByFade[0]);
            short[] firstUpdate = new short[1470 * 2];
            mixer.Render(firstUpdate);
            Invoke(scene, "ApplyNativeResidentStops");
            Invoke(scene, "RefreshNativeGains");
            Ff7SoundVoicePosition voice = Assert.Single(Channels(scene).Capture(0));
            Assert.Equal(sound, voice.SoundId);
            Assert.Equal(127, voice.NativeVolume);
            short[] nextUpdate = new short[1470 * 2];
            mixer.Render(nextUpdate);
            Assert.Contains(nextUpdate, sample => sample != 0);
            Assert.True(Assert.Single(Channels(scene).Capture(0)).PositionFrames > voice.PositionFrames);
        }
    }

    [Fact]
    public void BattleChannelsKeepTheirOwnPitchGainAndStopStateAlongsideCachedAndStreamedSound()
    {
        Ff7Installation installation = InstalledGame();
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        scene.StartNewGame();
        Ff7FieldHost host = Assert.IsType<Ff7Session>(scene.Session).Host;
        PcmMixer mixer = new();
        SetOutput(scene, mixer);
        Ff7SoundChannels channels = Channels(scene);
        host.SubmitNativeAudio(new FieldAudioCommand(0xB1, 0xC0));
        host.ApplyBattleSoundGain(new(1, 0, 64, 2) { ChannelGain = 60 });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(2, 296, 64) { Routing = Ff7BattleSoundRouting.DirectChannel });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(3, 426, 40, 2) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Ff7SoundVoicePosition resident = Assert.Single(channels.Capture(0), voice => voice.Channel == 2);
        Assert.Equal(Ff7NativeSoundFrequency.Frequency(resident.NativeSampleRate, -64), resident.PrimaryFrequency);
        Assert.Equal(host.Process.SoundChannelFrequencyVersions[1], resident.NativeFrequencyVersion);
        Assert.Equal(host.Process.SoundChannelPanVersions[1], resident.NativePanVersion);
        Assert.Equal(60, resident.NativeVolume);
        Assert.Contains(channels.Capture(0), voice => voice.Channel == 0 && voice.SoundId == 296);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(4, 478, 40) { PlayCached = true });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(5, 506, 40) { PlayCached = true });
        mixer.Render(new short[128]);
        Ff7SoundVoicePosition[] voices = channels.Capture(0);
        Assert.Equal(4, voices.Length);
        Assert.Equal(48, voices.Single(voice => voice.Channel == 2).PositionFrames);
        Assert.All(voices.Where(voice => voice.Cached), voice => Assert.Equal(64, voice.PositionFrames));
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(6, 426, 64) { ReleaseQueueBank = 15 });
        Assert.Equal(voices, channels.Capture(0));
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(7, 0, 64, 2));
        Assert.Equal(127, host.Process.SoundChannelVolumes[1]);
        Assert.Equal(new[] { 478, 506 }, channels.Capture(0).Select(voice => voice.SoundId));
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(8, 478, 64) { ReleaseQueueBank = 15 });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(9, 506, 64) { ReleaseQueueBank = 15 });
        Assert.Empty(channels.Capture(0));
        short[] silence = new short[64];
        mixer.Render(silence);
        Assert.All(silence, value => Assert.Equal(0, value));
    }

    [Fact]
    public void PreloadedLongSamplesKeepTheStreamAndPhysicalDuplicatesThroughReleaseAndRestore()
    {
        Ff7Installation installation = InstalledGame();
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        using Ff7Scene cold = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        scene.StartNewGame();
        Ff7FieldHost host = Assert.IsType<Ff7Session>(scene.Session).Host;
        PcmMixer mixer = new();
        PcmMixer coldMixer = new();
        SetOutput(scene, mixer);
        SetOutput(cold, coldMixer);
        Ff7SoundChannels channels = Channels(scene);
        host.ApplyBattleSoundGain(new(1, 0, 64, 3) { ChannelGain = 60 });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(2, 19, 64, 3) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Ff7SoundVoicePosition[] voices = channels.Capture(0);
        Assert.Equal(new[] { (0, 127), (3, 60) }, voices.Select(voice => (voice.Channel, voice.NativeVolume)));
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(3, 14, 64) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(4, 17, 64, 2) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        mixer.Render(new short[512]);
        voices = channels.Capture(0);
        Assert.Equal(new[] { (0, 17), (1, 14), (2, 17), (3, 19) }, voices.Select(voice => (voice.Channel, voice.SoundId)));
        foreach (ushort sound in new ushort[] { 14, 17, 19 })
        {
            Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(sound, sound, 64) { ReleaseQueueBank = 15 });
        }
        Assert.Equal(voices, channels.Capture(0));
        Ff7AudioPresentationState saved = new() { Sounds = voices };
        saved.Validate();
        Invoke(cold, "RestoreAudioPresentation", JsonSerializer.Deserialize<Ff7AudioPresentationState>(JsonSerializer.Serialize(saved))!, true);
        Invoke(cold, "RestorePendingSounds");
        Assert.Equal(voices, Channels(cold).Capture(0));
        short[] expected = new short[4096];
        short[] observed = new short[4096];
        mixer.Render(expected);
        coldMixer.Render(observed);
        Assert.Contains(expected, sample => sample != 0);
        Assert.Equal(expected, observed);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(20, 577, 32) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(21, 466, 44, 2) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(22, 466, 44, 3) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Assert.Equal(new[] { (0, 577), (1, 577), (2, 466), (3, 466) }, channels.Capture(0).Select(voice => (voice.Channel, voice.SoundId)));
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(23, 26, 64));
        Assert.Equal(new[] { (1, 26), (2, 466), (3, 466) }, channels.Capture(0).Select(voice => (voice.Channel, voice.SoundId)));
    }

    [Fact]
    public void DragonKeepsItsTargetDuplicateWhileTheSurvivingStreamFollowsChannelOne()
    {
        Ff7Installation installation = InstalledGame();
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        scene.StartNewGame();
        PcmMixer mixer = new();
        SetOutput(scene, mixer);
        Ff7SoundChannels channels = Channels(scene);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(34, 105, 24) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(41, 577, 92, 2) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        short[] buffer = new short[8192];
        mixer.Render(buffer);
        Ff7SoundVoicePosition[] voices = channels.Capture(0);
        Assert.Equal(new[] { (0, 577), (1, 105), (2, 577) }, voices.Select(voice => (voice.Channel, voice.SoundId)));
        Assert.Equal(voices[2].Pan, voices[0].Pan);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(81, 31, 24) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Ff7SoundVoicePosition[] redirected = channels.Capture(0);
        Assert.Equal(voices[0].PositionFrames, redirected[0].PositionFrames);
        Assert.Equal(redirected[1].Pan, redirected[0].Pan);
        Assert.NotEqual(redirected[2].Pan, redirected[0].Pan);
        Assert.Equal(voices[2], redirected[2]);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(101, 8, 24) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(130, 577, 64) { ReleaseQueueBank = 15 });
        Assert.Equal(new[] { (0, 577), (1, 8), (2, 577) }, channels.Capture(0).Select(voice => (voice.Channel, voice.SoundId)));
        for (int block = 0; block < 128; block++)
        {
            mixer.Render(buffer);
        }
        channels.RetireFinished(false);
        Assert.Empty(channels.Capture(0));
    }

    [Fact]
    public void SuperNovaKeepsItsStreamWhileDirectChannelsUseOnlyAvailableBuffers()
    {
        Ff7Installation installation = InstalledGame();
        using GpuTestDevice device = new();
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), _ => throw new InvalidOperationException());
        scene.StartNewGame();
        Ff7FieldHost host = Assert.IsType<Ff7Session>(scene.Session).Host;
        PcmMixer mixer = new();
        SetOutput(scene, mixer);
        Ff7SoundChannels channels = Channels(scene);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(1, 41, 64) { Routing = Ff7BattleSoundRouting.DirectChannel });
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(2, 740, 64));
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(3, 503, 64) { Routing = Ff7BattleSoundRouting.DirectChannel });
        Assert.Null(host.Process.SoundChannelBufferPans[0]);
        Assert.Equal(740, Assert.Single(channels.Capture(0)).SoundId);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(4, 676, 64, 2) { Routing = Ff7BattleSoundRouting.DirectChannel });
        Assert.Equal(676, Assert.Single(channels.Capture(0)).SoundId);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(5, 741, 64));
        mixer.Render(new short[256]);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(6, 437, 64) { Routing = Ff7BattleSoundRouting.PreloadedChannel });
        Assert.Equal(new[] { (0, 741, 128L), (1, 437, 0L) }, channels.Capture(0).Select(voice => (voice.Channel, voice.SoundId, voice.PositionFrames)));
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(7, 657, 64) { Routing = Ff7BattleSoundRouting.DirectChannel });
        Assert.Equal(741, Assert.Single(channels.Capture(0)).SoundId);
        Invoke(scene, "PlayBattleSound", new Ff7BattleSoundReceipt(8, 0, 64, 2));
        Assert.Empty(channels.Capture(0));
    }

    private static Ff7Installation InstalledGame()
    {
        string? directory = LaunchOptions.ConfiguredFf7GameDirectory;
        Assert.SkipUnless(directory is not null, "Set MEMORIA_FF7_GAME_DIR to an installed original FINAL FANTASY VII directory.");
        return Ff7Installation.Discover(directory!);
    }

    private static Ff7SoundChannels Channels(Ff7Scene scene) => (Ff7SoundChannels)typeof(Ff7Scene).GetField("soundChannels", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(scene)!;

    private static void SetOutput(Ff7Scene scene, PcmMixer mixer)
    {
        typeof(Ff7Scene).GetField("audioOutput", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(scene, new PcmAudioOutput(mixer));
    }

    private static void Invoke(Ff7Scene scene, string method, params object[] arguments)
    {
        typeof(Ff7Scene).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(scene, arguments);
    }
}
