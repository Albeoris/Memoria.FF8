using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeTrainRideTests
{
    private static string GameDirectory => TestResources.GameDirectory;

    [Fact]
    public void RideFromSavedScriptedEndpointContinuesWithoutPriorWorldAndRestoresTheNextCallback()
    {
        using GameAssets initialization = new(GameDirectory);
        GameSession session = CreateComponent(initialization);
        NativeSavedWorldState initial = NativeSavedWorldState.CreateNewGame();
        GameplaySaveWorldReturn endpoint = new(GameplaySaveWorldReturnKind.Scripted, 265, 205, new(0, 0, 0, 1234), 2400, 22, 255, 255, 0, 2, 1)
        {
            ScriptedPacket = new(9, 22, 59),
            ScriptedFieldId = 265,
            ScriptedFieldPosition = new(296, -371, 21, 0)
        };
        GameplaySaveWorldData stored = GameplaySaveCodec.Detach(GameplaySaveWorldData.Capture(initial) with { Return = endpoint });
        NativeSavedWorldState saved = GameplaySaveWorldResume.RestoreSavedWorld(stored, initial, session.State.WorldEntryMemory!.StoryWord);
        session.Restore(session.State with { DepartingWorldState = null, SavedWorld = saved });
        GameState departure = session.State;
        WorldTransition packet = new(64, 16, -1);
        using PreparedWorldEntry prepared = WorldEntryPreflight.Prepare(departure, GameDirectory, packet);
        Assert.Same(departure, session.State);
        NativeTrainWorldRuntimeState train = Assert.IsType<NativeTrainWorldRuntimeState>(prepared.InitialState.NativeTrainRuntime);
        Assert.Equal(0, train.Load.SourceWorldFrame);
        Assert.Equal(1234, train.Load.RetainedBodyYaw);
        Assert.Equal(0, train.Load.RetainedCameraVelocity);
        Assert.Equal(2, train.Load.MapDisplayMode);
        Assert.Equal(saved.Slot4, train.Load.Slot4);
        Assert.Equal(saved.Slot5, train.Load.Slot5);
        Assert.Equal(new NativeWorldPathPosition(-22686, 0, 6493), train.BodyPosition);
        session.CommitPreparedWorldEntry(packet, prepared.InitialState, session.WorldControls!, prepared.ValidateAdoption, prepared.InitialSavedWorld);
        using WorldMapScene scene = prepared.Adopt(session);
        Assert.Null(session.State.DepartingWorldState);
        Assert.Equal(saved, session.State.SavedWorld);
        Assert.True(scene.IsPresentationDeferred);
        Assert.True(scene.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
        Assert.False(scene.IsPresentationDeferred);

        GameState snapshot = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!;
        GameSession reloaded = new(snapshot);
        using WorldMapScene replay = new(reloaded, GameDirectory);
        PlayerAction wait = new(PlayerActionKind.Wait, Frames: 30);
        Assert.Equal(scene.Apply(wait), replay.Apply(wait));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(reloaded.State)));
        Assert.Equal(scene.Render(320, 224), replay.Render(320, 224));

        WorldState restoredWorld = snapshot.World!;
        NativeTrainWorldRuntimeState restoredTrain = restoredWorld.NativeTrainRuntime!;
        Assert.Throws<InvalidDataException>(() => new GameSession(snapshot with { World = restoredWorld with { NativeTrainRuntime = restoredTrain with { Load = restoredTrain.Load with { RetainedCameraVelocity = 1 } } } }));

        Assert.True(scene.Apply(new PlayerAction(PlayerActionKind.Wait, Frames: 400)).Accepted);
        Assert.Equal(4, scene.CurrentDialogue!.MessageId);
        Assert.True(scene.Apply(new PlayerAction(PlayerActionKind.Choose, Value: 1)).Accepted);
        Assert.NotNull(scene.State.NativeFootRuntime!.StationTrains);
        GameSession stationReload = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene stationReplay = new(stationReload, GameDirectory);
        PlayerAction next = new(PlayerActionKind.Wait);
        Assert.Equal(scene.Apply(next), stationReplay.Apply(next));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(stationReload.State)));
    }

    [Fact]
    public void LiveTrainMapCyclesWithoutMutatingLoaderHistoryAndRestoresHeldSelect()
    {
        using GameAssets initialization = new(GameDirectory);
        GameSession session = CreateComponent(initialization);
        WorldTransition packet = new(64, 16, -1);
        using PreparedWorldEntry prepared = WorldEntryPreflight.Prepare(session.State, GameDirectory, packet);
        session.CommitPreparedWorldEntry(packet, prepared.InitialState, session.WorldControls!, prepared.ValidateAdoption, prepared.InitialSavedWorld);
        using WorldMapScene scene = prepared.Adopt(session);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
        NativeTrainWorldLoadReceipt load = scene.State.NativeTrainRuntime!.Load;
        foreach (byte mode in new byte[] { 1, 2, 0 })
        {
            Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);
            Assert.True(scene.Apply(new(PlayerActionKind.Wait, WorldButtons: 0x100)).Accepted);
            Assert.Equal(mode, scene.State.NativeTrainRuntime!.MapDisplayMode);
            Assert.Same(load, scene.State.NativeTrainRuntime.Load);
            Assert.Equal((byte)0, load.MapDisplayMode);
            Assert.Equal((byte)3, scene.State.EventUi!.ScriptMode);
        }
        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene replay = new(restored, GameDirectory);
        PlayerAction held = new(PlayerActionKind.Wait, WorldButtons: 0x100);
        Assert.True(scene.Apply(held).Accepted);
        Assert.True(replay.Apply(held).Accepted);
        Assert.Equal((byte)0, scene.State.NativeTrainRuntime!.MapDisplayMode);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(restored.State)));
    }

    [Fact]
    public void ActualModeThreeAllocatesBothBanksFootBodyAndCameraThenRestoresTheNextCallback()
    {
        Assert.SkipUnless(Directory.Exists(GameDirectory), "Installed original world resources are required.");
        using GameAssets initialization = new(GameDirectory);
        GameSession session = CreateComponent(initialization);
        var packet = new WorldTransition(64, 16, -1);
        GameState departure = session.State;
        using PreparedWorldEntry prepared = WorldEntryPreflight.Prepare(departure, GameDirectory, packet);
        Assert.Same(departure, session.State);
        NativeTrainWorldRuntimeState allocation = prepared.InitialState.NativeTrainRuntime!;
        Assert.Equal(0, allocation.Callback);
        Assert.Equal(0, allocation.Primary.TrackIndex);
        Assert.Equal(1, allocation.Alternate!.TrackIndex);
        Assert.Null(allocation.Primary.Status);
        Assert.Null(allocation.Alternate.Status);
        Assert.Equal(9, allocation.Load.Allocation.Objects.Length);
        Assert.Equal((byte)16, allocation.EntityType);
        Assert.Equal((byte)0, allocation.ControlledObjectEntityType);
        Assert.Equal(allocation.Primary.Nodes[2].Position, allocation.BodyPosition);
        Assert.Equal(1, unchecked((byte)(allocation.Forest.RandomCursor - allocation.Forest.SeedCounter)));
        session.CommitPreparedWorldEntry(packet, prepared.InitialState, session.WorldControls!, prepared.ValidateAdoption, prepared.InitialSavedWorld);
        using WorldMapScene scene = prepared.Adopt(session);
        Assert.True(scene.IsPresentationDeferred);
        Assert.Throws<NativeWorldPresentationDeferredException>(() => scene.Render(320, 224));
        PlayerActionResult first = scene.Apply(new PlayerAction(PlayerActionKind.Wait));
        Assert.Equal(1, first.FramesAdvanced);
        NativeTrainWorldRuntimeState live = scene.State.NativeTrainRuntime!;
        Assert.Equal(29, live.Primary.Pause);
        Assert.Equal(0, live.Primary.Speed);
        Assert.All(live.Primary.Presentation, pose => Assert.NotNull(pose.Projection));
        Assert.Equal(1, live.Callback);
        Assert.Equal(allocation.BodyPosition, live.BodyPosition);
        byte[] pixels = scene.Render(320, 224);
        Assert.Equal(320 * 224 * 4, pixels.Length);
        GameState snapshot = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!;
        var restoredSession = new GameSession(snapshot);
        using WorldMapScene restored = new(restoredSession, GameDirectory);
        Assert.Equal(pixels, restored.Render(320, 224));
        PlayerAction wait = new(PlayerActionKind.Wait, Frames: 30);
        Assert.Equal(scene.Apply(wait), restored.Apply(wait));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(restoredSession.State)));
        Assert.Equal(scene.Render(320, 224), restored.Render(320, 224));
        NativeTrainWorldRuntimeState after = scene.State.NativeTrainRuntime!;
        Assert.Equal(31, after.Callback);
        Assert.Equal(allocation.Forest.RandomCursor, after.Forest.RandomCursor);
        Assert.NotEqual(allocation.Primary.Nodes[2].Position, after.Primary.Nodes[2].Position);
        Assert.NotEqual(allocation.BodyPosition, after.BodyPosition);
        Assert.NotNull(after.Primary.Status);
        Assert.Equal(0u, session.SeeD!.SalaryMovementCounter);
        var altered = new GameSession(session.State with { World = scene.State with { NativeTrainRuntime = after with { Primary = after.Primary with { Pause = 30 } } } });
        GameState unchanged = altered.State;
        Assert.Throws<InvalidDataException>(() => new WorldMapScene(altered, GameDirectory));
        Assert.Same(unchanged, altered.State);
        NativeEventRandomState? eventRandom = session.EventRandom;
        uint salaryCounter = session.SeeD.SalaryMovementCounter;
        PlayerActionResult held = scene.Apply(new PlayerAction(PlayerActionKind.Move, Horizontal: 1));
        PlayerActionResult idle = restored.Apply(new PlayerAction(PlayerActionKind.Wait));
        Assert.True(held.Accepted);
        Assert.Equal(held.FramesAdvanced, idle.FramesAdvanced);
        Assert.Equal(JsonSerializer.Serialize(scene.State.NativeTrainRuntime), JsonSerializer.Serialize(restored.State.NativeTrainRuntime));
        Assert.Equal(eventRandom, session.EventRandom);
        Assert.Equal(salaryCounter, session.SeeD.SalaryMovementCounter);
    }

    [Theory]
    [InlineData(74)]
    [InlineData(85)]
    public void ParkedCarIsAppendedFromItsSavedPoseAndSurvivesTrainRestore(byte shape)
    {
        using GameAssets initialization = new(GameDirectory);
        GameSession session = CreateComponent(initialization);
        WorldTransition packet = new(64, 16, -1);
        NativeSavedWorldPose pose;
        using (PreparedWorldEntry empty = WorldEntryPreflight.Prepare(session.State, GameDirectory, packet))
        {
            NativeWorldPathPosition body = empty.InitialState.NativeTrainRuntime!.BodyPosition;
            pose = new(body.X + 256, -body.Z, checked((short)body.Y), 1024);
        }
        GameState departure = session.State;
        WorldState precedingFoot = departure.DepartingWorldState! with { NativeCarRuntime = null, NativeFootRuntime = NativeFootWorldRuntimeState.CreateFirstNormalLoad(NativeSavedWorldState.CreateNewGame()) };
        NativeSavedWorldFootReturn footReturn = NativeSavedWorldFootReturn.RecordFootDeparture(precedingFoot, 262, 290, 1);
        NativeSavedWorldState parkedSaved = (departure.SavedWorld! with { CarReturn = null, Slot4 = new(shape, pose) }).WithFootReturn(footReturn);
        session.Restore(departure with { DepartingWorldState = precedingFoot, SavedWorld = parkedSaved });
        using PreparedWorldEntry prepared = WorldEntryPreflight.Prepare(session.State, GameDirectory, packet);
        NativeTrainWorldLoadReceipt load = prepared.InitialState.NativeTrainRuntime!.Load;
        NativeTrainWorldObject parked = Assert.Single(load.SavedVehicleObjects);
        Assert.Equal(shape, parked.ShapeId);
        Assert.Equal(pose, parked.Pose);
        Assert.Equal(new NativeWorldPathPosition(pose.X, pose.Height, -pose.RawZ), parked.Position);
        Assert.Equal(pose.Yaw, parked.PackedOrientation);
        Assert.Equal(load.Allocation.Objects.Length + 1, load.AllocatedObjects.Length);
        session.CommitPreparedWorldEntry(packet, prepared.InitialState, session.WorldControls!, prepared.ValidateAdoption, prepared.InitialSavedWorld);
        using WorldMapScene scene = prepared.Adopt(session);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait)).Accepted);
        byte[] pixels = scene.Render(320, 224);
        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene replay = new(restored, GameDirectory);
        Assert.Equal(pixels, replay.Render(320, 224));
        Assert.Equal(scene.Apply(new(PlayerActionKind.Wait, Frames: 30)), replay.Apply(new(PlayerActionKind.Wait, Frames: 30)));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(restored.State)));
        Assert.Equal(shape, Assert.Single(scene.State.NativeTrainRuntime!.Load.SavedVehicleObjects).ShapeId);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void LoaderCopiesFieldByte265ToWorldHeader103ForTrackMaskAndCannotBorrowModeTwoEndpointSemantics(byte field265, byte field103)
    {
        Assert.SkipUnless(Directory.Exists(GameDirectory), "Installed original world resources are required.");
        using GameAssets initialization = new(GameDirectory);
        GameSession session = CreateComponent(initialization);
        session.SetWorldControls(session.WorldControls! with { EventFlags103 = field103 });
        session.SetWorldEntryMemory(session.WorldEntryMemory!.WriteBytes(265, 1, field265));
        using PreparedWorldEntry ticket = WorldEntryPreflight.Prepare(session.State, GameDirectory, new(64, 16, -1));
        NativeTrainWorldRuntimeState train = ticket.InitialState.NativeTrainRuntime!;
        Assert.Equal(field265, train.Load.Allocation.EventFlags103);
        Assert.Equal(0, train.Primary.TrackIndex);
        if (field265 == 0)
        {
            Assert.NotNull(train.Alternate);
            Assert.Equal(1, train.Alternate.TrackIndex);
        }
        else
        {
            Assert.Null(train.Alternate);
        }
        Assert.Null(ticket.InitialState.NativeScriptedRuntime);
        Assert.Throws<NotSupportedException>(() => WorldEntryPreflight.Prepare(session.State, GameDirectory, new(64, 16, 53)));
        Assert.Equal(SceneKind.Field, session.State.Scene);
        Assert.Null(session.State.World);
    }

    internal static GameSession CreateComponent(GameAssets assets)
    {
        //Declared world-return component boundary, not a live NewGame journey or patched historical checkpoint.
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        session.InitializeNewGameInputConfiguration(assets.ReadNewGameInputConfiguration());
        NativeSavedWorldState initial = NativeSavedWorldState.CreateNewGame();
        var car = NativeCarWorldRuntimeState.Create(initial, NativeWorldGroundCacheState.CreateFresh(new(0, 0, 0, 0)), NativeWorldProcess.FromColdProcess());
        var previous = new WorldState { Frame = 500, X = 12390, Z = -26709, NativeHeight = -301, BodyYaw = 2256, CameraYaw = 2256, NativeCarRuntime = car };
        NativeSavedWorldCarReturn receipt = NativeSavedWorldCarReturn.Create(previous, 262, 40, 1);
        GameState departure = session.State with { Scene = SceneKind.Field, FieldId = 265, FieldLoadContext = null, WorldEntryMemory = session.State.WorldEntryMemory!.WriteBytes(256, 2, 290), CharacterVitals = assets.ReadNewGameCharacterVitals(), Economy = assets.ReadNewGameEconomy(), DepartingWorldState = previous, SavedWorld = initial.WithOrdinaryCarEntry().WithCarReturn(receipt) };
        session.Restore(departure);
        return session;
    }
}
