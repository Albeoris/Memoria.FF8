using System.Text.Json;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class WorldIncidentTests
{
    [Fact]
    public void DepartureFailureRecordsTheLiveFootActorAndUnconsumedRequestBeforeBattleCreation()
    {
        GameState state = new()
        {
            Scene = SceneKind.WorldMap,
            WorldArrival = new WorldTransition(61, 32, -1),
            WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame().WriteBytes(256, 2, 455),
            World = new WorldState
            {
                Frame = 714,
                X = -2100,
                Z = 700,
                GroundType = 8,
                NativeFootRuntime = NativeFootWorldRuntimeState.CreateFirstNormalLoad(NativeSavedWorldState.CreateNewGame(), 6)
            },
            RandomEncounters = new(true, NativeRandomEncounterState.FromColdProcess(), new(SceneKind.WorldMap, 642, 714, 558, new string('A', 64)))
        };

        JsonElement world = Capture(state);
        Assert.Equal(455, world.GetProperty("StoryWord").GetInt32());
        Assert.Equal(61, world.GetProperty("EntryIndex").GetInt32());
        Assert.Equal(32, world.GetProperty("EntryMode").GetInt32());
        Assert.Equal(-1, world.GetProperty("EntryExtra").GetInt32());
        Assert.Equal(6, world.GetProperty("FootEntityType").GetInt32());
        Assert.False(world.GetProperty("HasScriptedRuntime").GetBoolean());
        Assert.False(world.GetProperty("HasTrainRuntime").GetBoolean());
        Assert.Equal(558, world.GetProperty("EncounterFormation").GetInt32());
        Assert.Equal(714, world.GetProperty("EncounterFrame").GetInt64());
        Assert.Null(RecreateGame.CaptureWorldIncident(state with { Scene = SceneKind.Field }));
    }

    [Fact]
    public void DamagedStoryDataDoesNotHideTheMenuEncounterOrExposeItsIdentifiers()
    {
        GameState state = new()
        {
            Scene = SceneKind.WorldMap,
            WorldEntryMemory = NativeWorldEntryMemory.CreateNewGame() with { Bytes = [] },
            PendingBattleEncounter = new("occurrence", 811, new string('A', 64), SceneKind.WorldMap, 750, 92, new string('B', 64), null)
        };

        JsonElement world = Capture(state);
        Assert.Equal(JsonValueKind.Null, world.GetProperty("StoryWord").ValueKind);
        Assert.Equal(JsonValueKind.Null, world.GetProperty("FootEntityType").ValueKind);
        Assert.Equal(811, world.GetProperty("EncounterFormation").GetInt32());
        Assert.Equal(92, world.GetProperty("EncounterFrame").GetInt64());
    }

    private static JsonElement Capture(GameState state)
    {
        ErrorIncident incident = ErrorIncident.Capture(new InvalidDataException("World fault"), "game runtime", new { World = RecreateGame.CaptureWorldIncident(state) });
        JsonElement world = incident.Runtime.GetProperty("World");
        Assert.All(world.EnumerateObject(), property => Assert.True(property.Value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null));
        return world;
    }
}
