using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class RailSaveTransitionTests
{
    [Theory]
    [InlineData(22, 1234, false, 74)]
    [InlineData(22, 1234, true, 74)]
    [InlineData(66, 0, false, 74)]
    [InlineData(66, 0, true, 74)]
    [InlineData(22, 1234, false, 95)]
    public void Original_field_slot_and_its_gameplay_conversion_prepare_the_Timber_ride(byte previousEntity, ushort expectedYaw, bool convert, byte savedShape)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameState fixture = GameplaySaveSessionLoader.Restore(GameplaySaveFieldPartyResumeTests.ThreePartyDocument(assets), directory, sharedAssets: assets);
        NativePcSaveData slot = NativePcSaveCodec.Decode(NativePcSaveConverter.Export(fixture, assets.ReadNewGameCharacterVitals(), originalPlaceId: 0));
        BinaryPrimitives.WriteUInt16LittleEndian(slot.Block.AsSpan(NativePcSaveData.EventBankOffset + 256), 290);
        var parked = new NativeSavedWorldVehicleSlot(savedShape, new(-22542, -6494, -757, 1024));
        WriteWorldSlot(slot, previousEntity, parked);

        using MemoryStream original = new(NativePcSaveCodec.Encode(slot));
        GameState imported = OriginalPlayerSaveLoader.Load(original, directory, assets);
        Assert.Equal(fixture.FieldId, imported.FieldId);
        Assert.Equal(fixture.Economy!.Gil, imported.Economy!.Gil);
        Assert.Equal((ushort)290, imported.WorldEntryMemory!.StoryWord);
        Assert.Equal(parked, imported.SavedWorld!.Slot4);
        Assert.Equal(previousEntity, imported.SavedWorld.UnsupportedEntry!.EntityType105);
        Assert.Equal((ushort)0xF4D2, imported.SavedWorld.UnsupportedEntry.Poses[0].Yaw);

        GameState loaded = imported;
        if (convert)
        {
            GameSession importSession = new(imported);
            using GameWorld source = new(importSession, directory, sharedAssets: assets);
            source.EnsureField();
            GameplaySaveComponentDocument captured = source.CaptureGameplaySave();
            using MemoryStream gameplay = new();
            GameplaySaveCodec.Write(gameplay, captured);
            gameplay.Position = 0;
            loaded = GameplaySaveSessionLoader.Restore(GameplaySaveCodec.Read(gameplay), directory, sharedAssets: assets);
        }

        Assert.Equal(imported.FieldId, loaded.FieldId);
        Assert.Equal(imported.Economy.Gil, loaded.Economy!.Gil);
        Assert.Equal(imported.WorldEntryMemory.StoryWord, loaded.WorldEntryMemory!.StoryWord);
        Assert.Equal(imported.CharacterVitals!.CombatParty, loaded.CharacterVitals!.CombatParty);
        Assert.Null(loaded.DepartingWorldState);

        // Declare the original departure packet at the preflight boundary, independently of field input.
        GameSession session = new(loaded with { EventState = null });
        WorldTransition packet = new(64, 16, -1);
        using PreparedWorldEntry prepared = WorldEntryPreflight.Prepare(session.State, directory, packet);
        NativeTrainWorldLoadReceipt load = prepared.InitialState.NativeTrainRuntime!.Load;
        Assert.Equal(0, load.SourceWorldFrame);
        Assert.Equal(expectedYaw, load.RetainedBodyYaw);
        Assert.Equal(0, load.RetainedCameraVelocity);
        Assert.Equal((byte)2, load.MapDisplayMode);
        Assert.Equal(parked, load.Slot4);
        Assert.Equal(imported.SavedWorld.Slot5, load.Slot5);
        if (savedShape == 74)
        {
            Assert.Equal(parked.Pose, Assert.Single(load.SavedVehicleObjects).Pose);
        }
        else
        {
            Assert.Empty(load.SavedVehicleObjects);
        }

        session.CommitPreparedWorldEntry(packet, prepared.InitialState, session.WorldControls!, prepared.ValidateAdoption, prepared.InitialSavedWorld);
        using WorldMapScene live = prepared.Adopt(session);
        Assert.Equal(1, live.Apply(new(PlayerActionKind.Wait)).FramesAdvanced);
        using MemoryStream snapshot = new();
        session.SaveCompactSnapshot(snapshot);
        snapshot.Position = 0;
        GameSession reopened = new(PlayerStateLoader.Load(snapshot, "ride.ff8save", directory, sharedAssets: assets));
        using WorldMapScene restored = new(reopened, directory);
        PlayerAction next = new(PlayerActionKind.Wait, Frames: 30);
        Assert.Equal(live.Apply(next), restored.Apply(next));
        Assert.Equal(31, restored.State.Frame);
        Assert.NotEqual(prepared.InitialState.NativeTrainRuntime.BodyPosition, restored.State.NativeTrainRuntime!.BodyPosition);
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(live.State), JsonSerializer.SerializeToElement(restored.State)));
    }

    private static void WriteWorldSlot(NativePcSaveData slot, byte previousEntity, NativeSavedWorldVehicleSlot parked)
    {
        Span<byte> world = slot.Block.AsSpan(NativePcSaveData.MainOffset + 4624);
        BinaryPrimitives.WriteUInt16LittleEndian(world[10..], 0xF4D2);
        BinaryPrimitives.WriteInt32LittleEndian(world[48..], parked.Pose.X);
        BinaryPrimitives.WriteInt32LittleEndian(world[52..], parked.Pose.RawZ);
        BinaryPrimitives.WriteInt16LittleEndian(world[56..], parked.Pose.Height);
        BinaryPrimitives.WriteUInt16LittleEndian(world[58..], parked.Pose.Yaw);
        world[98] = parked.ShapeId;
        world[105] = previousEntity;
        world[110] = 2;
    }
}
