using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeModelDoorContinuationTests
{
    [Fact]
    public void HistoricalFieldInputKeepsTheRecordedSampleAndNextPulseAcrossResourceFreeSave()
    {
        JsonObject source = JsonNode.Parse(File.ReadAllBytes(Evidence("App.Tests.NativeModelDoorContinuationTests.1")))!.AsObject();
        JsonObject buttons = source["EventState"]!["Scene"]!["ButtonInput"]!.AsObject();
        buttons["Held"] = 0x1010;
        buttons["Pressed"] = 0x10;
        buttons["PhysicalHeld"] = 0x1000;
        buttons["PendingPulse"] = 0x40;
        buttons["PendingPressed"] = 0x40;
        using MemoryStream payload = new();
        JsonSerializer.Serialize(payload, source);
        payload.Position = 0;
        var unresolved = new GameSession(GameSession.Load(payload));
        using MemoryStream saved = new();
        unresolved.WriteSnapshotPayload(saved);
        saved.Position = 0;
        var session = new GameSession(GameSession.Load(saved));
        using var world = new GameWorld(session, GameDirectory());
        world.EnsureField();
        NativeFieldButtonInput sample = Assert.IsType<NativeFieldButtonInput>(session.FieldButtonInput);
        NativeInputConfiguration configuration = Assert.IsType<NativeInputConfiguration>(session.InputConfiguration);
        Assert.Equal((ushort)0x1010, sample.Held);
        Assert.Equal((ushort)0x10, sample.Pressed);
        Assert.Equal(0x1000, configuration.Map(sample.PhysicalHeld));
        Assert.Equal(0x40, configuration.Map(sample.PendingPulse));
    }

    [Fact]
    public void AuthenticMidDoorRenderingIsPureAndItsExecutedSamplesRestoreAcrossTheNextCallback()
    {
        string directory = GameDirectory();
        string source = Evidence("App.Tests.NativeModelDoorContinuationTests.1");
        GameState recreated = GameSession.Load(source);
        var session = new GameSession(recreated);
        using var world = new GameWorld(session, directory);
        world.EnsureField();
        Assert.Equal(919, world.Events.FieldId);
        Assert.Equal(244, world.Events.Frame);
        AssertStandingArrival(source, session.State, world.Events.Capture(), 1591, 28);
        NativeModelPartResourceState resource = world.Events.Scene.ModelParts!.Resources[13];
        for (int callback = 0; (!resource.Translations.TryGetValue(1, out var translation) || translation.Mode != 1); callback++)
        {
            Assert.True(callback < 30, "Actual door animation did not start within its bounded ordinary callback budget.");
            Assert.True(world.Apply(new PlayerAction(PlayerActionKind.Wait)).Accepted);
            Assert.Null(world.Events.LastFault);
            resource = world.Events.Scene.ModelParts!.Resources[13];
        }
        short counter = resource.Translations[1].Counter;
        NativeModelPartDraw sample = world.Events.Scene.ModelParts!.Draws[13];
        Assert.Equal(world.Events.Frame, sample.Frame);
        Assert.NotEmpty(sample.SampleState.Translations);
        JsonElement before = world.Events.Capture();
        byte[] pixels = world.Render(TimeSpan.Zero).ToArray();
        for (int render = 0; render < 5; render++)
        {
            Assert.Equal(pixels, world.Render(TimeSpan.Zero));
        }
        world.SetRenderSize(640, 448);
        Assert.NotEmpty(world.Render(TimeSpan.Zero));
        world.SetRenderSize(320, 240);
        Assert.Equal(pixels, world.Render(TimeSpan.Zero));
        Assert.True(JsonElement.DeepEquals(before, world.Events.Capture()));
        Assert.Equal(counter, world.Events.Scene.ModelParts.Resources[13].Translations[1].Counter);

        WithRestored(world, session, directory, restored =>
        {
            Assert.Equal(pixels, restored.Render(TimeSpan.Zero));
            PlayerAction next = new(PlayerActionKind.Wait);
            Assert.Equal(world.Apply(next), restored.Apply(next));
            Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
            Assert.NotEqual(counter, world.Events.Scene.ModelParts!.Resources[13].Translations[1].Counter);
            Assert.Equal(world.Events.Frame, world.Events.Scene.ModelParts.Draws[13].Frame);
            Assert.Equal(world.Render(TimeSpan.Zero), restored.Render(TimeSpan.Zero));
            Assert.Null(world.Events.LastFault);
        });
    }

    [Fact]
    public void AuthenticPlayableDoorEndpointColdRecreatesAndContinuesAfterNormalSaveLoad()
    {
        string directory = GameDirectory();
        string source = Evidence("App.Tests.NativeModelDoorContinuationTests.2");
        GameState recreated = GameSession.Load(source);
        var session = new GameSession(recreated);
        using var world = new GameWorld(session, directory);
        world.EnsureField();
        Assert.Equal(919, world.Events.FieldId);
        Assert.Equal(820, world.Events.Frame);
        AssertStandingArrival(source, session.State, world.Events.Capture(), 1588, 22);
        Assert.True(world.Events.IsUserControlEnabled);
        Assert.Equal(4, world.Events.Scene.ModelParts!.Resources[13].Translations[1].Mode);
        WithRestored(world, session, directory, restored =>
        {
            PlayerAction wait = new(PlayerActionKind.Wait);
            Assert.Equal(world.Apply(wait), restored.Apply(wait));
            Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
            Assert.Equal(world.Render(TimeSpan.Zero), restored.Render(TimeSpan.Zero));
            ActorState leader = NativeFieldPartyBinding.ResolveActor(world.Events.Scene, world.Events.Actors, 0)!;
            Vector3 before = new(leader.X, leader.Y, leader.Z);
            PlayerAction move = new(PlayerActionKind.Move, Horizontal: 1);
            PlayerActionResult result = world.Apply(move);
            Assert.Equal(result, restored.Apply(move));
            Assert.True(result.Accepted, result.Detail);
            Assert.NotEqual(before, new Vector3(leader.X, leader.Y, leader.Z));
            Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
            Assert.Equal(world.Render(TimeSpan.Zero), restored.Render(TimeSpan.Zero));
            Assert.Null(world.Events.LastFault);
        });
    }

    private static void AssertStandingArrival(string source, GameState state, JsonElement snapshot, int waitInstruction, int remaining)
    {
        using JsonDocument original = JsonDocument.Parse(File.ReadAllBytes(source));
        JsonElement saved = original.RootElement;
        Assert.Equal(saved.GetProperty("Variables").GetProperty("256").GetUInt16(), state.WorldEntryMemory!.StoryWord);
        Assert.Equal(saved.GetProperty("EventState").GetProperty("RandomState").GetUInt32(), state.EventRandom!.State);
        Assert.Equal(saved.GetProperty("ExamTimer").GetProperty("ClockCalls").GetInt64(), state.Playtime!.ClockCalls);
        Assert.Equal(new NativeWorldPathPosition(-21872, -757, 6492), state.DepartingWorldState!.NativeScriptedRuntime!.Path.EndpointPriorEntityPosition);
        Assert.Equal(new NativeSavedWorldPose(-21872, -6492, -757, 3480), state.SavedWorld!.ScriptedReturn!.Pose0);
        JsonElement waiting = Assert.Single(snapshot.GetProperty("Fibers").EnumerateArray(), fiber => fiber.GetProperty("ObjectId").GetInt32() == 12 && fiber.GetProperty("ScriptId").GetInt32() == 101 && !fiber.GetProperty("Complete").GetBoolean());
        Assert.Equal(waitInstruction, waiting.GetProperty("Position").GetInt32());
        Assert.Equal(remaining, waiting.GetProperty("Stack")[0].GetInt32());
    }

    private static void WithRestored(GameWorld world, GameSession session, string directory, Action<GameWorld> check)
    {
        string saved = Path.Combine(Path.GetTempPath(), "ff8-authentic-modelparts-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            session.SetEventState(world.Events.Capture());
            session.Save(saved);
            using var restored = new GameWorld(new GameSession(GameSession.Load(saved)), directory);
            restored.EnsureField();
            Assert.True(JsonElement.DeepEquals(world.Events.Capture(), restored.Events.Capture()));
            Assert.Equal(world.Render(TimeSpan.Zero), restored.Render(TimeSpan.Zero));
            check(restored);
        }
        finally
        {
            File.Delete(saved);
        }
    }

    private static string GameDirectory()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original model/field corpus is required.");
        return directory;
    }

    private static string Evidence(string name)
    {
        return TestResources.FixturePath(name);
    }
}
