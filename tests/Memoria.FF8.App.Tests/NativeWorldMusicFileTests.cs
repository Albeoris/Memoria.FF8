using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeWorldMusicFileTests
{
    [Theory]
    [InlineData(0, 41)]
    [InlineData(1, 24)]
    [InlineData(2, 81)]
    [InlineData(3, 35)]
    [InlineData(4, 59)]
    [InlineData(5, 89)]
    public void OriginalExecutableTableAndArchiveSupplyCompletedAkaoPayload(int index, byte music)
    {
        using WorldAssets assets = new(TestResources.GameDirectory);
        NativeWorldMusicResource resource = assets.ReadMusicFileResource(index);
        resource.Validate();
        Assert.Equal(music, resource.MusicId);
        Assert.Equal($"dat/music{index}.obj", resource.File!.RelativePath);
        Assert.Equal(resource.Length, resource.File.PayloadEnd - resource.File.PayloadOffset);
        Assert.True(resource.File.PayloadEnd <= resource.File.Length);
        NativeWorldMusicResource restored = JsonSerializer.Deserialize<NativeWorldMusicResource>(JsonSerializer.Serialize(resource))!;
        Assert.Equal(resource, restored);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(41, 0)]
    [InlineData(41, 41)]
    public void KeepingOrStoppingWorldMusicDoesNotOpenInstalledArchives(byte priorMusic, byte requestedMusic)
    {
        GameSession session = new(GameSession.Load(TestResources.FixturePath("App.Tests.NativeWorldMusicFileTests.1")));
        using GameWorld world = new(session, TestResources.GameDirectory);
        world.EnsureField();
        SceneEventState scene = world.Events.Scene;
        typeof(SceneEventState).GetProperty(nameof(SceneEventState.WorldMusicSelection))!.SetValue(scene, requestedMusic == 0 ? NativeWorldMusicSelection.InitialValue() : NativeWorldMusicSelection.FromRetainedPhysicalByte(requestedMusic, new string('0', 64)));
        typeof(SceneEventState).GetProperty(nameof(SceneEventState.MusicChannel108))!.SetValue(scene, new NativeMusicChannelState(0, priorMusic));
        _ = GameWorld.PrepareInstalledWorldMusic(world.Events, new WorldTransition(0, 0, 0), () => throw new InvalidOperationException("No music payload was selected."));
    }

    [Fact]
    public void Actual827RagnarokDepartureCompletesOriginalLoaderAndColdRestores()
    {
        GameSession session = new(GameSession.Load(TestResources.FixturePath("App.Tests.NativeWorldMusicFileTests.1")));
        using GameWorld world = new(session, TestResources.GameDirectory);
        world.EnsureField();
        NativeMusicProcessState before = world.Events.Scene.MusicProcess!;
        JsonElement restoredField = world.Events.Capture();
        Assert.False(restoredField.TryGetProperty("LegacyFieldConsumers", out _));
        Assert.Empty(restoredField.GetProperty("Dialogues").EnumerateArray());
        JsonElement resumedMessage = restoredField.GetProperty("Fibers").EnumerateArray().Single(fiber => fiber.GetProperty("ObjectId").GetInt32() == 0 && fiber.GetProperty("ScriptId").GetInt32() == 13 && !fiber.GetProperty("Complete").GetBoolean());
        Assert.Equal(151, resumedMessage.GetProperty("Position").GetInt32());
        Assert.Equal(new[] { 12, 100, 41, 0 }, resumedMessage.GetProperty("Stack").EnumerateArray().Select(value => value.GetInt32()));
        Assert.True(resumedMessage.GetProperty("NativeDialogueConsumer").GetProperty("Closing").GetBoolean());
        JsonNode missingConsumer = JsonNode.Parse(restoredField.GetRawText())!;
        missingConsumer["Fibers"]!.AsArray().Single(fiber => fiber!["Sequence"]!.GetValue<long>() == resumedMessage.GetProperty("Sequence").GetInt64())!.AsObject().Remove("NativeDialogueConsumer");
        Assert.Throws<InvalidDataException>(() => world.Events.Restore(JsonSerializer.SerializeToElement(missingConsumer)));
        Assert.True(JsonElement.DeepEquals(restoredField, world.Events.Capture()));
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 60)).Accepted);
        Assert.Null(world.Events.LastFault);
        Assert.Equal(SceneKind.WorldMap, session.State.Scene);
        NativeWorldMusicLoad load = Assert.IsType<NativeWorldMusicLoad>(world.Events.Scene.WorldMusicLoad);
        Assert.Equal((byte)89, load.Music);
        Assert.Equal(5, load.Resource!.File!.Index);
        Assert.Equal(13, load.StartPoint);
        Assert.False(JsonSerializer.SerializeToElement(load).TryGetProperty(nameof(NativeWorldMusicLoad.StartPoint), out _));
        Assert.Equal(NativeWorldMusicOperation.Play, load.Operation);
        Assert.Null(load.InitialVolume);
        Assert.Equal(127, load.TargetVolume);
        Assert.Equal(60, load.DurationMilliseconds);
        byte selectedBank = (byte)(before.Bank201!.Value ^ 1);
        NativeMusicProcessState expected = before.LoadBuffer(selectedBank, new NativeMusicBufferIdentity(90, NativeMusicBufferProducer.WorldFile543340)) with { Bank201 = selectedBank, SelectionAuthority = NativeMusicSelectionAuthority.World };
        Assert.Equal(expected, world.Events.Scene.MusicProcess);
        Assert.Equal("B2F34EC904E81C59AFA849C4D1FDEFB93FFBC1B55517FF8EADB24039EF373D29", load.Resource.Sha256);
        session.SetDepartingFieldState(world.Events.Capture());
        JsonElement receipt = world.Events.Capture();
        foreach (string property in new[] { "Index", "PayloadEnd", "InitialVolume" })
        {
            JsonNode malformed = JsonNode.Parse(receipt.GetRawText())!;
            if (property == "InitialVolume")
            {
                malformed["Scene"]!["WorldMusicLoad"]![property] = 0;
            }
            else
            {
                malformed["Scene"]!["WorldMusicLoad"]!["Resource"]!["File"]![property] = 0;
            }
            Assert.Throws<InvalidDataException>(() => world.Events.Restore(JsonSerializer.SerializeToElement(malformed)));
            Assert.True(JsonElement.DeepEquals(receipt, world.Events.Capture()));
        }
        GameSession restoredSession = new(JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(session.State))!);
        using GameWorld restored = new(restoredSession, TestResources.GameDirectory);
        restored.EnsureField();
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        Assert.True(restored.Apply(new(PlayerActionKind.Wait)).Accepted);
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State.World), JsonSerializer.SerializeToElement(restoredSession.State.World)));
    }

    [Fact]
    public void ActualRagnarokDepartureSamplesWorldVibrationAtThreeVblanks()
    {
        GameSession session = new(GameSession.Load(TestResources.FixturePath("App.Tests.NativeWorldMusicFileTests.1")));
        using GameWorld world = new(session, TestResources.GameDirectory, validateWorldPresentation: false);
        world.EnsureField();
        Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 60)).Accepted);
        Assert.Equal(SceneKind.WorldMap, session.State.Scene);
        Assert.NotNull(session.State.World!.NativeRagnarokRuntime);
        Assert.Null(session.State.World.NativeFootRuntime);
        Assert.NotEqual(12, session.State.World.EventUi!.ScriptMode);

        NativeVibrationProcessState vibration = NativeVibrationProcessState.FromColdProcess().Enqueue(VibrationProfileCatalog.BuiltIn.System, 1, 1).State;
        session.SetVibrationProcess(vibration);
        for (int callback = 0; callback < 4; callback++)
        {
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
            vibration = vibration.Advance(3);
            Assert.Equal(vibration.QuarterClockRemainder, session.VibrationProcess!.QuarterClockRemainder);
            Assert.Equal(vibration.Ports[0], session.VibrationProcess.Ports[0]);
        }
    }

    [Fact]
    public void CurrentOrphanageFootSaveDerivesNativeSkipWithoutSerializedMigration()
    {
        string source = TestResources.FixturePath("App.Tests.NativeWorldMusicFileTests.2");
        GameSession session = new(GameSession.Load(source));
        GameSession restoredSession = new(GameSession.Load(source));
        using GameWorld world = new(session, TestResources.GameDirectory);
        using GameWorld restored = new(restoredSession, TestResources.GameDirectory);
        world.EnsureField();
        restored.EnsureField();
        JsonElement suspendedField = world.Events.Capture();
        Assert.False(suspendedField.TryGetProperty("LegacyFieldConsumers", out _));
        JsonElement resumedWait = suspendedField.GetProperty("Fibers").EnumerateArray().Single(fiber => fiber.GetProperty("ObjectId").GetInt32() == 1 && fiber.GetProperty("ScriptId").GetInt32() == 25 && !fiber.GetProperty("Complete").GetBoolean());
        Assert.Equal(358, resumedWait.GetProperty("Position").GetInt32());
        Assert.Equal(23, Assert.Single(resumedWait.GetProperty("Stack").EnumerateArray()).GetInt32());
        JsonElement memory = suspendedField.GetProperty("Actors")[1].GetProperty("NativeOperandMemory");
        Assert.Equal(8, memory.GetProperty("LiveDepth").GetInt32());
        Assert.Equal(23, memory.GetProperty("Words")[8].GetInt32());
        NativeWorldMusicLoad load = Assert.IsType<NativeWorldMusicLoad>(world.Events.Scene.WorldMusicLoad);
        Assert.Equal(5, load.Resource!.File!.Index);
        Assert.Equal(13, load.StartPoint);
        Assert.False(JsonSerializer.SerializeToElement(load).TryGetProperty(nameof(NativeWorldMusicLoad.StartPoint), out _));
        Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);
        Assert.True(restored.Apply(new(PlayerActionKind.Wait)).Accepted);
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.State.World), JsonSerializer.SerializeToElement(restoredSession.State.World)));
    }

    private static string RootFile(string relative)
    {
        return TestResources.FixtureFile(relative);
    }
}
