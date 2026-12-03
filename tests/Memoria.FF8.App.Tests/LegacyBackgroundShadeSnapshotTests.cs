using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class LegacyBackgroundShadeSnapshotTests
{
    [Theory]
    [InlineData("App.Tests.NativeModelDoorContinuationTests.1", 7, 18, 80)]
    [InlineData("App.Tests.NativeModelDoorContinuationTests.2", 11, 14, 90)]
    public void Timber_preserves_the_displayed_tint_while_converting_the_next_native_sample(string fixture, int nextElapsed, int remaining, int displayedColor)
    {
        string path = TestResources.FixturePath(fixture);
        using JsonDocument original = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement oldVm = original.RootElement.GetProperty("EventState");
        JsonElement oldLoops = oldVm.GetProperty("Scene").GetProperty("BackgroundShadeLoops");
        GameState loaded = GameSession.Load(path);
        JsonElement vm = loaded.EventState!.Value;
        JsonElement loops = ReadLoops(loaded);

        Assert.Equal(1, loops.GetProperty("1").GetProperty("Elapsed").GetInt32());
        JsonElement shade = loops.GetProperty("2");
        Assert.Equal(nextElapsed, shade.GetProperty("Elapsed").GetInt32());
        Assert.Equal(remaining, shade.GetProperty("Remaining").GetInt32());
        Assert.Equal(displayedColor, shade.GetProperty("CurrentColor").GetProperty("X").GetInt32());
        foreach (JsonProperty loop in oldLoops.EnumerateObject())
        {
            foreach (JsonProperty field in loop.Value.EnumerateObject().Where(field => field.Name != "Elapsed"))
            {
                Assert.True(JsonElement.DeepEquals(field.Value, loops.GetProperty(loop.Name).GetProperty(field.Name)), $"Shade {loop.Name} lost {field.Name}.");
            }
        }
        Assert.True(JsonElement.DeepEquals(oldVm.GetProperty("BackgroundAnimations"), vm.GetProperty("BackgroundAnimations")));

        using MemoryStream payload = new();
        new GameSession(loaded).WriteSnapshotPayload(payload);
        payload.Position = 0;
        GameState roundTrip = GameSession.Load(payload);
        Assert.True(JsonElement.DeepEquals(loops, ReadLoops(roundTrip)));

        using GameWorld world = new(new GameSession(roundTrip), TestResources.GameDirectory);
        world.EnsureField();
        Assert.Equal(919, world.Events.FieldId);
        Assert.Equal(new System.Numerics.Vector3(displayedColor), world.Events.GetBackgroundModuleShades()[2]);
        Assert.Equal(nextElapsed, world.Events.Scene.BackgroundShadeLoops[2].Elapsed);
        Assert.Equal(remaining, world.Events.Scene.BackgroundShadeLoops[2].Remaining);
        Assert.NotEmpty(world.Render(TimeSpan.Zero));
        Assert.Equal(nextElapsed, world.Events.Scene.BackgroundShadeLoops[2].Elapsed);
    }

    private static JsonElement ReadLoops(GameState state)
    {
        return state.EventState!.Value.GetProperty("Scene").GetProperty("BackgroundShadeLoops");
    }
}
