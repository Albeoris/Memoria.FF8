using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class WorldFootSaveContactTests
{
    [Fact]
    public void ConfirmAfterLoadingFootGameplaySaveChecksAllocatedCarsAndContinues()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameplaySaveComponentDocument initial = GameplaySaveSessionLoaderTests.Document(assets, world: true, fieldArrival: new(317, 0, 0, 0, 0));
        GameplaySaveStory story = initial.Progression!.Story with { WorldEntry = NativeWorldEntryMemory.CreateCleared().WriteBytes(256, 2, 290).Bytes };
        GameplaySaveComponentDocument document = initial with
        {
            Progression = initial.Progression with { Story = story },
            Resume = initial.Resume with { World = new(-21795, -38022, -473, 2191, 0) { AnimationVariant = 0, MapDisplayMode = 0 } }
        };
        GameSession session = new(GameplaySaveSessionLoader.Restore(document, directory, sharedAssets: assets));
        using GameWorld world = new(session, directory, sharedAssets: assets);
        world.EnsureField();
        Assert.Equal(62, session.State.WorldArrival!.EntryIndex);
        Assert.Contains(session.State.World!.NativeFootRuntime!.NormalObjects!.Allocation.Objects, item => item.ShapeId == 75);
        Assert.Equal(33, world.Apply(new(PlayerActionKind.Wait, Frames: 33)).FramesAdvanced);
        Assert.True(world.Apply(new(PlayerActionKind.Move, Horizontal: 1, Vertical: -1)).Accepted);

        PlayerActionResult result = world.Apply(new(PlayerActionKind.Confirm));

        Assert.True(result.Accepted);
        Assert.Equal(PlayerTriggerKind.WorldMap, result.Trigger.Kind);
        Assert.Equal(35, session.State.World!.Frame);
        Assert.Equal(-1, session.State.World.NativeFootRuntime!.PrimaryContact);
        Assert.Equal(-1, session.State.World.NativeFootRuntime.BroadContact);
        Assert.Empty(session.State.World.EventUi!.Windows);
    }
}
