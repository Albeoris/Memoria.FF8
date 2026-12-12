using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Audio;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeCarTransferTests
{
    [Theory]
    [InlineData(32)]
    [InlineData(33)]
    [InlineData(34)]
    [InlineData(35)]
    [InlineData(36)]
    [InlineData(37)]
    [InlineData(38)]
    [InlineData(39)]
    [InlineData(40)]
    public void CarDisembarkRetainsItsParkedBodyAcrossIndependentRestoreAndReboarding(byte entityType)
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original car/world resources are required.");
        using GameAssets assets = new(directory);
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        session.InitializeNewGameCharacterVitals(assets.ReadNewGameCharacterVitals());
        session.InitializeNewGameEconomy(assets.ReadNewGameEconomy());
        session.InitializeNewGameSalaryTable(assets.ReadNativeSalaryTable());
        session.InitializeNewGameInputConfiguration(assets.ReadNewGameInputConfiguration());
        session.SetWorldEntryMemory(session.WorldEntryMemory!.WriteBytes(256, 2, entityType == 33 ? 100 : 300).WriteBytes(264, 1, 8).WriteBytes(265, 1, 1));
        // Declare the native car tutorial as already shown, keeping ordinary control active.
        session.SetSavedWorldState(session.State.SavedWorld! with { WorldEventFlags116 = NativeWorldEventFlags.CreateNewGame().WithOperand(256) });
        WorldTransition packet = new(3, entityType, -1);
        using PreparedWorldEntry ticket = WorldEntryPreflight.Prepare(session.State, directory, packet);
        session.CommitPreparedWorldEntry(packet, ticket.InitialState, session.WorldControls!, ticket.ValidateAdoption, ticket.InitialSavedWorld);
        using WorldMapScene scene = ticket.Adopt(session);
        PcmMixer mixer = new();
        using FieldAudioPresentation audio = new(directory, "") { OutputFactory = () => new(mixer) };
        scene.PublishVehicleSound = frame => audio.PresentWorldVehicleSounds(frame);
        Assert.True(scene.Apply(new(PlayerActionKind.Wait, Frames: 24)).Accepted);
        Assert.Null(audio.Error);
        Assert.Equal(entityType is 39 or 40 ? 2785 : 2208, Assert.Single(audio.CapturePresentationSounds(0)).SampleIndex);
        short[] output = new short[8192];
        mixer.Render(output);
        Assert.Contains(output, sample => sample != 0);
        // Declared terrain component position with a permitted roadside foot placement.
        // The entry point itself is a driving spawn and need not permit disembark.
        using WorldAssets worldAssets = new(directory);
        const int x = -21894;
        const int z = -41257;
        WorldState spawn = scene.State;
        WorldGroundSelection ground = worldAssets.LookupNativeGround(x, z, WorldTerrainSelection.Replacements(spawn.ReplacementMask), [])!;
        Assert.NotNull(ground);
        uint flags = ground.Ground.Triangle.GroundType | ((uint)ground.Ground.Triangle.TextureFlags << 8) | ((uint)ground.Ground.Triangle.VertexFlags << 16);
        Assert.True(NativeWorldTerrain.CanDisembark(flags, entityType));
        int height = NativeWorldTerrain.ResolveHeight(entityType, -(int)ground.Ground.Height, ground.Ground.Triangle.GroundType, spawn.NativeHeight).Height;
        NativeWorldGroundCacheState cache = NativeWorldGroundCacheState.CreateFresh(ground.Identity) with { Alternatives = [new(0, [], ground.Identity, ground.Identity) { FailedSelections = 0 }] };
        session.SetWorldState(spawn with { X = x, Z = z, NativeHeight = height, BodyYaw = 3008, CameraYaw = 3046, CameraTargetX = x, CameraTargetZ = z, CameraTargetNativeHeight = height - 256, GroundType = ground.Ground.Triangle.GroundType, NativeCarRuntime = spawn.NativeCarRuntime! with { GroundCache = cache, GroundYaw = 0 } });
        WorldState vehicle = scene.State;
        Assert.Equal((byte)0, vehicle.EventUi!.ScriptMode);
        Assert.True(vehicle.Frame >= 24, $"Frame={vehicle.Frame}, script={vehicle.EventUi?.ScriptMode}, input={session.WorldProcess?.InputHistory}");
        WorldState historical = vehicle with { NativeCarRuntime = vehicle.NativeCarRuntime! with { Forest = null } };
        session.SetWorldState(historical);
        Assert.Throws<NotSupportedException>(() => scene.Apply(new(PlayerActionKind.WorldButtons, 0x40)));
        Assert.Same(historical, session.State.World);
        session.SetWorldState(vehicle);
        Assert.True(scene.Apply(new(PlayerActionKind.WorldButtons, 0x40)).Accepted);
        Assert.Null(scene.State.NativeCarRuntime);
        NativeWorldParkedCar parked = Assert.IsType<NativeWorldParkedCar>(scene.State.NativeFootRuntime!.ParkedCar);
        Assert.Equal(0, audio.SoundVoiceCount);
        Assert.Equal(new NativeWorldPathPosition(vehicle.X, vehicle.NativeHeight, -vehicle.Z), parked.Position);
        Assert.Equal(entityType, parked.Car.EntityType);
        Assert.NotEqual((vehicle.X, vehicle.Z), (scene.State.X, scene.State.Z));
        GameSession restored = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene replay = new(restored, directory);
        using FieldAudioPresentation replayAudio = new(directory, "") { OutputFactory = () => new(new PcmMixer()) };
        replay.PublishVehicleSound = frame => replayAudio.PresentWorldVehicleSounds(frame);
        foreach (PlayerAction action in new PlayerAction[] { new(PlayerActionKind.Wait, WorldButtons: 0x40), new(PlayerActionKind.Wait), new(PlayerActionKind.Wait, WorldButtons: 0x40) })
        {
            Assert.Equal(scene.Apply(action), replay.Apply(action));
            Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(restored.State)));
        }
        Assert.NotNull(scene.State.NativeCarRuntime);
        Assert.Null(audio.Error);
        Assert.Null(replayAudio.Error);
        Assert.Equal(1, audio.SoundVoiceCount);
        Assert.Equal(1, replayAudio.SoundVoiceCount);
        Assert.Null(scene.State.NativeFootRuntime);
        Assert.Equal((parked.Position.X, -parked.Position.Z), (scene.State.X, scene.State.Z));
        NativeWorldForestState retained = scene.State.NativeCarRuntime.Forest!;
        Assert.NotNull(retained);
        foreach (PlayerAction action in new PlayerAction[] { new(PlayerActionKind.WorldButtons, 0), new(PlayerActionKind.WorldButtons, 0x40) })
        {
            WorldState before = scene.State;
            retained = retained.AdvanceCar(before.GroundType!.Value, entityType, new(before.X, before.NativeHeight, -before.Z), 0, checked((short)before.BodyYaw), 0, session.State.VibrationProcess!.GraphicsSpeed20409F0, worldAssets.ForestTables.Random, worldAssets.ForestTables.AllEffects);
            Assert.Equal(scene.Apply(action), replay.Apply(action));
        }
        Assert.NotNull(scene.State.NativeFootRuntime);
        Assert.True(NativeWorldForestState.ContentEquals(retained, scene.State.NativeFootRuntime.Forest));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(restored.State)));
        foreach (PlayerAction action in new PlayerAction[] { new(PlayerActionKind.Wait, WorldButtons: 2), new(PlayerActionKind.Wait, Frames: 48) })
        {
            Assert.Equal(scene.Apply(action), replay.Apply(action));
        }
        Assert.Equal((byte)1, scene.State.NativeFootRuntime!.AnimationVariant);
        Assert.Equal(640, scene.State.NativeFootRuntime.CameraTransition!.ProjectionDistance);
        Assert.Equal((short)-512, scene.State.NativeFootRuntime.Forest!.CameraPitch);
        Assert.Equal(new NativeSavedWorldPose(parked.Position.X, -parked.Position.Z, checked((short)parked.Position.Y), checked((ushort)parked.BodyYaw)), session.State.SavedWorld!.Slot4.Pose);

        WorldState footWithSplash = AddFootSplash(scene.State, worldAssets.ForestTables);
        NativeWorldForestParticle splash = footWithSplash.NativeFootRuntime!.Forest!.Particles.First(particle => particle.Type == 2 && particle.Age == 0);
        session.SetWorldState(footWithSplash);
        restored.SetWorldState(AddFootSplash(replay.State, worldAssets.ForestTables));
        Assert.Equal(scene.Apply(new(PlayerActionKind.Wait, WorldButtons: 0x40)), replay.Apply(new(PlayerActionKind.Wait, WorldButtons: 0x40)));
        Assert.NotNull(scene.State.NativeCarRuntime);
        Assert.Null(scene.State.NativeFootRuntime);
        Assert.Equal(648, scene.State.NativeCarRuntime.CameraTransition!.ProjectionDistance);
        Assert.Equal((short)-496, scene.State.NativeCarRuntime.Forest!.CameraPitch);
        Assert.Equal(640, scene.State.NativeCarRuntime.ProjectionCamera!.ProjectionDistance);
        NativeWorldForestParticle boarded = Assert.Single(scene.State.NativeCarRuntime.Forest!.Particles, particle => particle.Slot == splash.Slot);
        Assert.Equal(splash.Type, boarded.Type);
        Assert.Equal(splash.Age + 1, boarded.Age);
        Assert.True(boarded.Visible);

        GameSession transientSession = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using WorldMapScene transientReplay = new(transientSession, directory);
        PlayerAction firstCarTick = new(PlayerActionKind.Wait);
        Assert.Equal(scene.Apply(firstCarTick), transientReplay.Apply(firstCarTick));
        NativeWorldForestParticle advanced = Assert.Single(scene.State.NativeCarRuntime!.Forest!.Particles, particle => particle.Slot == splash.Slot);
        Assert.Equal(boarded.Type, advanced.Type);
        Assert.Equal(boarded.Age + 1, advanced.Age);
        Assert.True(advanced.Visible);
        Assert.Equal(boarded.X + boarded.VelocityX, advanced.X);
        Assert.Equal(boarded.NativeY + boarded.VelocityY, advanced.NativeY);
        Assert.Equal(boarded.GraphicsZ + boarded.VelocityZ, advanced.GraphicsZ);

        PlayerAction settle = new(PlayerActionKind.Wait, Frames: 47);
        Assert.Equal(scene.Apply(settle), transientReplay.Apply(settle));
        Assert.Equal(1024, scene.State.NativeCarRuntime!.CameraTransition!.ProjectionDistance);
        Assert.Equal(0, scene.State.NativeCarRuntime.CameraTransition.Flags);
        Assert.Equal((short)-112, scene.State.NativeCarRuntime.Forest!.CameraPitch);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State), JsonSerializer.SerializeToElement(transientSession.State)));
    }

    private static WorldState AddFootSplash(WorldState state, NativeWorldForestTables tables)
    {
        NativeFootWorldRuntimeState foot = state.NativeFootRuntime!;
        // Seed the shared pool with a valid splash from a preceding foot callback.
        NativeWorldForestState forest = foot.Forest!.EmitWaterSplash(30, 1, 304, 8, new(state.X, state.NativeHeight, -state.Z), tables.Random, tables.AllEffects);
        return state with { NativeFootRuntime = foot with { Forest = forest } };
    }
}
