using System.Buffers.Binary;
using System.Diagnostics;
using System.Text.Json;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class BalambMusicRouteTests(SharedInstalledBattleResourceFixture shared) : IClassFixture<SharedInstalledBattleResourceFixture>
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Original_square_hotel_exterior_and_lobby_commands_keep_primary_audible_on_return(bool enterLobby)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "Installed Remastered field scripts and audio are required.");
        string tools = MediaToolsInstallation.ResolveDirectory();
        Assert.SkipUnless(File.Exists(MediaToolsInstallation.ResolveExecutable(tools, "ffmpeg")), "The configured media decoder is required.");
        InstalledBattleResourceFixture fixture = shared.Value;
        var packages = fixture.Host.Mods.Catalog.Packages.Where(package => package.Format == ModFormat.Demaster && package.Status == ModEffectiveStatus.Active).ToArray();
        TestContext.Current.TestOutputHelper!.WriteLine("Selected Demaster packages: " + string.Join(", ", packages.Select(package => package.Id)));
        using GameAssets assets = new(directory, resources: fixture.Host.Resources);
        Func<string, ResourceContent?> findMusic = fixture.Host.FindVorbisMusic;
        Assert.Contains(assets.ReadFieldInformation(102).Gateways, gate => gate.Defined && gate.DestinationField == 125);
        Assert.Contains(assets.ReadFieldInformation(125).Gateways, gate => gate.Defined && gate.DestinationField == 102);
        Assert.Contains(assets.ReadFieldInformation(125).Gateways, gate => gate.Defined && gate.DestinationField == 108);
        Assert.Contains(assets.ReadFieldInformation(108).Gateways, gate => gate.Defined && gate.DestinationField == 125);
        Assert.Contains(assets.ReadFieldInformation(108).Gateways, gate => gate.Defined && gate.DestinationField == 110);
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        session.InitializeNewGameCharacterVitals(assets.ReadNewGameCharacterVitals());
        session.InitializeNewGameEconomy(assets.ReadNewGameEconomy());
        EventEngine engine = new(session);
        engine.InitializeNewGameMusicOwners(NativeFieldRuntimeProfile.FF8En);
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(directory, tools, () => fixture.Host.Mods.Catalog) { FindVorbisMusic = findMusic, OutputFactory = () => new(mixer) };
        audio.Attach(engine);
        List<object> commands = [];
        engine.AudioCommandExecuted += commands.Add;
        Run(106, 102, 39, 45);
        await Ready(audio, 42);
        Assert.Equal(42, Assert.Single(audio.CapturePlaybackPositions()!.Music).MusicId);
        AssertAudible(mixer);
        Run(102, 106, 5, 13);
        double positionBeforeSameSong = audio.CapturePlaybackPositions()!.Music[0].Positions[0].Position;
        Run(106, 102, 39, 45);
        Assert.IsType<NativeMusicPlaybackDecision>(engine.Scene.MusicPlayRequest!.Playback);
        Assert.False(engine.Scene.MusicPlayRequest.Playback!.PlayRequested);
        Assert.False(engine.Scene.MusicPlayRequest.Playback.StopRequested);
        Assert.Equal(positionBeforeSameSong, audio.CapturePlaybackPositions()!.Music[0].Positions[0].Position);
        Run(102, 106, 5, 13);
        Run(125, 102, 58, 90);
        Assert.Contains(commands.OfType<NativeMusicPlayRequest>(), request => request is { FieldId: 125, Opcode: "DUALMUSIC", Music: 44, Channel: 1 });
        await Ready(audio, 44);
        Assert.Equal(new[] { 42, 44 }, audio.CapturePlaybackPositions()!.Music.Select(track => track.MusicId));
        if (enterLobby)
        {
            Run(108, 125, 71, 79);
            Run(125, 108, 58, 90);
        }
        Run(102, 125, 5, 13);
        Assert.Contains(commands.OfType<NativeMusicVolume>(), request => request is { FieldId: 102, RawSlot: 1, RequestedVolume: 0, TransitionDurationOperand: 90 });
        await Task.Delay(250, TestContext.Current.CancellationToken);
        audio.Update();
        AssertAudible(mixer);
        Assert.Equal(127, audio.PrimaryMusicVolume);
        audio.SetFocusPaused(true);
        GameplaySaveAudioPresentation captured = JsonSerializer.Deserialize<GameplaySaveAudioPresentation>(JsonSerializer.Serialize(audio.CapturePlaybackPositions()))!;
        short[] silence = new short[8192];
        mixer.Render(silence);
        Assert.All(silence, sample => Assert.Equal(0, sample));
        Assert.Equal(captured.Music.Select(track => track.Positions[0].Position), audio.CapturePlaybackPositions()!.Music.Select(track => track.Positions[0].Position));
        PcmMixer restoredMixer = new();
        using FieldAudioPresentation restored = new(directory, tools, () => fixture.Host.Mods.Catalog) { FindVorbisMusic = findMusic, OutputFactory = () => new(restoredMixer) };
        restored.SetFocusPaused(true);
        restored.SetPlaybackResumePositions(captured);
        restored.ResumeMusic(session.GlobalSoundProcess!.MusicPlayback);
        await Ready(restored, 44);
        Assert.Equal(captured.Music.Select(track => track.Positions[0].Position), restored.CapturePlaybackPositions()!.Music.Select(track => track.Positions[0].Position));
        audio.SetFocusPaused(false);
        restored.SetFocusPaused(false);
        short[] expected = new short[8192];
        short[] actual = new short[8192];
        mixer.Render(expected);
        restoredMixer.Render(actual);
        Assert.Contains(expected, sample => sample != 0);
        Assert.Equal(expected, actual);
        restored.Execute(new NativeMusicStop(1, 102, 0, 0, 0, 0, 1, 1, 1, true, GlobalSoundBackendStatus.Muted));
        Assert.Equal(42, Assert.Single(restored.CapturePlaybackPositions()!.Music).MusicId);
        AssertAudible(restoredMixer);

        void Run(int field, int previous, int start, int end)
        {
            byte[] source = assets.ReadFieldProgram(field);
            JsmProgram original = JsmProgram.Read(source);
            Assert.All(original.Operations.Skip(start).Take(end - start), operation => Assert.True(operation.Opcode is Jsm.Opcode.PSHN_L or Jsm.Opcode.PSHM_W or Jsm.Opcode.PSHM_B or Jsm.Opcode.CAL or Jsm.Opcode.JPF or Jsm.Opcode.JMP or Jsm.Opcode.MUSICLOAD or Jsm.Opcode.MUSICCHANGE or Jsm.Opcode.MUSICSTOP or Jsm.Opcode.DUALMUSIC or Jsm.Opcode.MUSICVOL or Jsm.Opcode.MUSICVOLTRANS));
            engine.LoadField(field, Slice(source, start, end), [], previousFieldId: previous, nativeRuntimeProfile: NativeFieldRuntimeProfile.FF8En);
            for (int step = 0; step < 5; step++)
            {
                engine.Step();
                Assert.Null(engine.LastFault);
            }
        }
    }

    private static byte[] Slice(byte[] source, int start, int end)
    {
        int count = end - start;
        byte[] bytes = new byte[16 + (count + 2) * 4];
        bytes[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), checked((ushort)(count + 2)));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), (int)Jsm.Opcode.LBL);
        int operations = BinaryPrimitives.ReadUInt16LittleEndian(source.AsSpan(6));
        source.AsSpan(operations + start * 4, count * 4).CopyTo(bytes.AsSpan(20));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20 + count * 4), (int)Jsm.Opcode.RET);
        return bytes;
    }

    private static async Task Ready(FieldAudioPresentation audio, int music)
    {
        Stopwatch clock = Stopwatch.StartNew();
        while (audio.CapturePlaybackPositions()?.Music.Any(track => track.MusicId == music) != true && clock.Elapsed < TimeSpan.FromSeconds(30))
        {
            audio.Update();
            Assert.Null(audio.Error);
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        Assert.Contains(audio.CapturePlaybackPositions()!.Music, track => track.MusicId == music);
    }

    private static void AssertAudible(PcmMixer mixer)
    {
        short[] pcm = new short[44100];
        mixer.Render(pcm);
        Assert.Contains(pcm, sample => sample != 0);
    }
}
