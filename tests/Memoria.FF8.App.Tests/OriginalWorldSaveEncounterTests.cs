using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class OriginalWorldSaveEncounterTests
{
    [Theory]
    [InlineData("original-world-save-foot-1", 0)]
    [InlineData("original-world-save-foot-2", 2)]
    [InlineData("original-world-save-foot-3", 0)]
    public void Original_world_load_starts_music_and_admits_the_next_random_battle(string fixture, int firstDirection)
    {
        string path = TestResources.FixturePath(fixture);
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        byte[] source = File.ReadAllBytes(path);
        GameSession session = new(OriginalPlayerSaveLoader.Load(path, directory, assets));
        using GameWorld world = new(session, directory, sharedAssets: assets, validateWorldPresentation: false);
        world.EnsureField();

        Assert.Equal(SceneKind.WorldMap, session.State.Scene);
        Assert.Equal(0, session.State.World!.Frame);
        NativeWorldMusicLoad music = Assert.IsType<NativeWorldMusicLoad>(world.Events.Scene.WorldMusicLoad);
        Assert.Equal(NativeWorldMusicOperation.Play, music.Operation);
        Assert.Equal((byte?)41, music.Music);
        Assert.Equal(41, session.State.GlobalSoundProcess!.MusicPlayback!.CurrentMusicId0);
        Assert.True(session.State.FullBattlePlaythrough);
        Assert.True(session.State.RandomEncounters!.Enabled);
        Assert.True(session.State.RandomEncounters.Native.WorldInitialized);

        if (world.WorldScene!.IsPresentationDeferred)
        {
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        }
        using MemoryStream stored = new();
        GameplaySaveCodec.Write(stored, world.CaptureGameplaySave());
        stored.Position = 0;
        GameState converted = GameplaySaveSessionLoader.Restore(GameplaySaveCodec.Read(stored), directory, sharedAssets: assets);
        Assert.Equal(41, converted.GlobalSoundProcess!.MusicPlayback!.CurrentMusicId0);
        Assert.Equal(session.State.RandomEncounters, converted.RandomEncounters);

        for (int tick = 0; tick < 1200 && !world.HasPendingBattle; tick++)
        {
            int direction = (firstDirection + tick / 8) % 4;
            float horizontal = direction == 0 ? 1 : direction == 2 ? -1 : 0;
            float vertical = direction == 1 ? 1 : direction == 3 ? -1 : 0;
            PlayerActionResult result = world.Apply(new(PlayerActionKind.Move, Horizontal: horizontal, Vertical: vertical));
            Assert.True(result.Accepted, result.Detail);
            Assert.Equal(SceneKind.WorldMap, session.State.Scene);
        }
        RandomEncounterRequest encounter = Assert.IsType<RandomEncounterRequest>(session.State.RandomEncounters!.Pending);
        Assert.Equal(SceneKind.WorldMap, encounter.Scene);
        Assert.Equal(encounter.Formation, session.State.PendingBattleEncounter!.Formation);
        ushort flags = world.CaptureBattleEntryFlags();
        world.CreateBattleEntryTransition();
        NativeBattleMusicEntryPreparation entryMusic = world.BeginBattleEntryMusic(encounter.Formation, flags);
        world.PublishPreparedBattleEntry(world.PrepareCommittedBattleEntry(encounter.Formation, flags, 0, BattleAtbMode.Normal, entryMusic));
        Assert.Equal(encounter.Formation, world.Battle!.EncounterId);
        for (int callback = 0; callback < 600 && !world.Battle.NativeEntryReady; callback++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(world.Battle.NativeEntryReady);
        Assert.Equal(source, File.ReadAllBytes(path));
        Console.WriteLine($"{fixture}: formation {encounter.Formation}, world frame {encounter.Frame}");
    }
}
