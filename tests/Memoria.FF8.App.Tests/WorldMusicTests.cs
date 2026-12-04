using System.Diagnostics;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldMusicTests
{
    [Theory]
    [InlineData(41, NativeWorldMusicOperation.Play, 41)]
    [InlineData(24, NativeWorldMusicOperation.Play, 24)]
    [InlineData(89, NativeWorldMusicOperation.Play, 41)]
    [InlineData(81, NativeWorldMusicOperation.Play, 41)]
    [InlineData(0, NativeWorldMusicOperation.Stop, -1)]
    [InlineData(41, NativeWorldMusicOperation.Keep, 41)]
    [InlineData(26, null, 26)]
    public void NativePreloadedSelectionStopAndKeepPreserveSavedVolumeAndRejectMalformedAuthority(int selected, NativeWorldMusicOperation? expected, int actualMusic)
    {
        string game = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(game), "Installed original game corpus is required.");
        using GameAssets assets = new(game);
        NativeFieldRuntimeProfile profile = Assert.IsType<NativeFieldRuntimeProfile>(assets.NativeRuntimeProfile);
        Assert.True(profile.IsVerified);
        var session = GameSession.CreateColdProcess();
        session.StartNewGame();
        session.InitializeNewGameCharacterVitals(assets.ReadNewGameCharacterVitals());
        session.InitializeNewGameEconomy(assets.ReadNewGameEconomy());
        session.InitializeNewGameSalaryTable(assets.ReadNativeSalaryTable());

        // The synthetic field declares only its script and messages. The installed corpus supplies the native runtime profile and music payloads.
        var engine = new EventEngine(session);
        engine.LoadField(session.State.FieldId, MusicProgram(selected, expected == NativeWorldMusicOperation.Keep ? selected : 26), [], nativeRuntimeProfile: profile);
        engine.Step();
        engine.Step();
        Assert.Null(engine.LastFault);
        Assert.Equal((byte)selected, engine.Scene.WorldMusicSelection!.Music);
        WorldMusicResources music = new(assets.Resources);
        var packet = new WorldTransition(0, 0, -1);
        if (expected is null)
        {
            JsonElement beforeAsyncRefusal = engine.Capture();
            NotSupportedException unavailable = Assert.Throws<NotSupportedException>(() => engine.PrepareWorldMusic(packet, music.ReadMusicResource));
            Assert.Contains("requires its original native file resource loader", unavailable.Message);
            Assert.True(JsonElement.DeepEquals(beforeAsyncRefusal, engine.Capture()));
            return;
        }
        Action commit = engine.PrepareWorldMusic(packet, music.ReadMusicResource);
        session.RequestWorld(packet);
        commit();
        Assert.All(new[] { 201, 202, 213, 214 }, address => Assert.False(session.State.Variables.ContainsKey(address)));
        session.SetEventMemory(session.State.EventMemory);
        NativeWorldMusicLoad loaded = Assert.IsType<NativeWorldMusicLoad>(engine.Scene.WorldMusicLoad);
        Assert.Equal(expected, loaded.Operation);
        Assert.Equal(actualMusic < 0 ? null : (byte?)actualMusic, loaded.Music);
        Assert.Equal((byte?)64, engine.Scene.SoundMusicVolume197);
        Assert.Equal(0, engine.Scene.MusicChannel108!.ChannelId);
        Assert.Equal(actualMusic < 0 ? (byte)255 : (byte)actualMusic, engine.Scene.MusicChannel108.MusicId);
        Assert.Equal(expected == NativeWorldMusicOperation.Play ? 0 : 1, loaded.Bank);
        if (selected == 41)
        {
            using var audio = new FieldAudioPresentation(game, new MovieClock(session, game).ToolsDirectory);
            audio.SetOutputPreferences(0, 0);
            audio.ResumeMusic(session.State.GlobalSoundProcess?.MusicPlayback);
            Assert.Null(audio.Error);
            Assert.Equal(41, audio.PrimaryMusicId);
            Assert.Equal(127, audio.PrimaryMusicVolume);
        }
        JsonElement before = engine.Capture();
        foreach (string property in new[] { "Bank", "RequestedMusic", "DurationMilliseconds" })
        {
            JsonNode invalid = JsonNode.Parse(before.GetRawText())!;
            invalid["Scene"]!["WorldMusicLoad"]![property] = 255;
            Assert.Throws<InvalidDataException>(() => engine.Restore(JsonSerializer.SerializeToElement(invalid)));
            Assert.True(JsonElement.DeepEquals(before, engine.Capture()));
        }
        Assert.Throws<InvalidOperationException>(commit);
    }

    [Fact]
    public void AuthenticGardenDepartureChangesNativeMusicAndDeviceOutputAndRecreates()
    {
        string game = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(game), "Installed original game corpus is required.");
        // Resume from the standalone field allocation with the native exit and music selection already available.
        string source = TestResources.FixturePath("App.Tests.WorldMusicTests.GardenDeparture");
        var session = new GameSession(PlayerStateLoader.Load(source, game));
        using var world = new GameWorld(session, game);
        world.EnsureField();
        world.SetRenderSize(320, 224);
        Assert.Equal(159, world.Events.FieldId);
        Assert.Equal(41, world.Events.Scene.WorldMusicSelection!.Music);
        byte? storedVolume = world.Events.Scene.SoundMusicVolume197;
        byte? bank = world.Events.Scene.MusicProcess!.Bank201;
        using var audio = new FieldAudioPresentation(game, new MovieClock(session, game).ToolsDirectory);
        audio.SetOutputPreferences(0, 0);
        audio.Attach(world.Events);
        NativeMusicPlaybackState playback = Assert.IsType<NativeMusicPlaybackState>(session.State.GlobalSoundProcess!.MusicPlayback);
        audio.ResumeMusic(playback);
        Assert.True(playback.CurrentMusicId0 is > 0 and not 41);
        Assert.Equal(playback.CurrentMusicId0, audio.PrimaryMusicId);
        List<NativeWorldMusicLoad> requests = [];
        world.Events.AudioCommandExecuted += command =>
        {
            if (command is NativeWorldMusicLoad request)
            {
                requests.Add(request);
            }
        };
        IfritCausalRecreationTests.WalkGateway(world, session, 0, worldExit: true);
        world.EnsureField();
        Assert.Equal(SceneKind.WorldMap, session.State.Scene);
        NativeWorldMusicLoad loaded = Assert.Single(requests);
        Assert.Equal(NativeWorldMusicOperation.Play, loaded.Operation);
        Assert.Equal((byte?)41, loaded.Music);
        Assert.Equal(42, loaded.Resource!.Section);
        Assert.Equal((0, 127, 60), (loaded.InitialVolume, loaded.TargetVolume, loaded.DurationMilliseconds));
        Assert.Equal(bank ^ 1, loaded.Bank);
        Assert.Equal(storedVolume, world.Events.Scene.SoundMusicVolume197);
        Assert.Equal(new NativeMusicChannelState(0, 41), world.Events.Scene.MusicChannel108);
        var deadline = Stopwatch.StartNew();
        while ((!audio.IsMidiPlaying || deadline.ElapsedMilliseconds < loaded.DurationMilliseconds + 10) && deadline.ElapsedMilliseconds < 3000)
        {
            audio.Update();
            Thread.Sleep(20);
        }
        audio.Update();
        Assert.Null(audio.Error);
        Assert.Equal(41, audio.PrimaryMusicId);
        Assert.Equal(127, audio.PrimaryMusicVolume);
        Assert.True(audio.IsMidiPlaying);
        session.SetEventState(world.Events.Capture());
        GameState current = session.PrepareSnapshot();
        string path = TestResources.ArtifactFile("App.Tests.WorldMusicTests.1.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        session.Save(path);
        GameState ordinaryLoaded = GameSession.Load(path);
        using (var ordinaryWorld = new GameWorld(new GameSession(ordinaryLoaded), game))
        {
            ordinaryWorld.EnsureField();
            Assert.Null(ordinaryWorld.Events.LastFault);
        }
        GameState recreated = GameSession.Load(path);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(current), JsonSerializer.SerializeToElement(recreated)));
        var restoredSession = new GameSession(recreated);
        using var restored = new GameWorld(restoredSession, game);
        restored.EnsureField();
        restored.SetRenderSize(320, 224);
        using (var resumedAudio = new FieldAudioPresentation(game, new MovieClock(new GameSession(recreated), game).ToolsDirectory))
        {
            resumedAudio.SetOutputPreferences(0, 0);
            resumedAudio.Attach(restored.Events);
            resumedAudio.ResumeMusic(restoredSession.State.GlobalSoundProcess?.MusicPlayback);
            var resumeDeadline = Stopwatch.StartNew();
            while (!resumedAudio.IsMidiPlaying && resumeDeadline.ElapsedMilliseconds < 3000)
            {
                resumedAudio.Update();
                Thread.Sleep(20);
            }
            Assert.Null(resumedAudio.Error);
            Assert.Equal(41, resumedAudio.PrimaryMusicId);
            Assert.Equal(127, resumedAudio.PrimaryMusicVolume);
            Assert.True(resumedAudio.IsMidiPlaying);
        }
        Assert.Equal(world.Render(TimeSpan.Zero), restored.Render(TimeSpan.Zero));
        PlayerAction wait = new(PlayerActionKind.Wait);
        Assert.Equal(world.Apply(wait), restored.Apply(wait));
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        Assert.Equal(world.Render(TimeSpan.Zero), restored.Render(TimeSpan.Zero));
        Console.WriteLine($"Native world music selected{loaded.RequestedMusic}, resource{loaded.Resource.Section}/track{loaded.Music}, bank{loaded.PriorBank}->{loaded.Bank}, backend0->127/60ms; cold state/pixels/nextWait and actual DirectMusic verified.");
    }

    private static byte[] MusicProgram(int selection, int initialMusic = 26)
    {
        (Jsm.Opcode Opcode, int Parameter)[] operations = [(Jsm.Opcode.LBL, 0), (Jsm.Opcode.PSHN_L, initialMusic), (Jsm.Opcode.MUSICLOAD, 0), (Jsm.Opcode.MUSICCHANGE, 0), (Jsm.Opcode.PSHN_L, selection), (Jsm.Opcode.POPM_B, 268), (Jsm.Opcode.PSHN_L, 64), (Jsm.Opcode.POPM_B, 197), (Jsm.Opcode.PSHN_L, 1), (Jsm.Opcode.WAIT, 0), (Jsm.Opcode.RET, 0)];
        byte[] bytes = new byte[16 + operations.Length * 4];
        bytes[3] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(4), 10);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(6), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), checked((ushort)operations.Length));
        for (int index = 0; index < operations.Length; index++)
        {
            (Jsm.Opcode opcode, int parameter) = operations[index];
            int encoded = parameter != 0 || opcode == Jsm.Opcode.PSHN_L ? (int)opcode << 24 | parameter & 0xFFFFFF : (int)opcode;
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16 + index * 4), encoded);
        }
        return bytes;
    }
}
