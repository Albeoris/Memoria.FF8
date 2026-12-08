using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ClassroomCameraTransitionTests
{
    [Fact]
    public void NaturalClassroomCameraCutsHideThePreviousDoorBeforePresentingEitherView()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original field corpus is required.");
        GameSession session = GameSession.CreateColdProcess();
        session.StartNewGame();
        using GameWorld world = new(session, directory);
        StorySafeMovieSkipTests.ReachCorridorMovie(session, world);
        Assert.True(world.Apply(new PlayerAction(PlayerActionKind.SkipMovie)).Accepted);
        for (int callback = 0; callback < 500 && session.State.FieldId == 229; callback++)
        {
            world.AdvanceAutoPlayInputFrame();
        }
        world.EnsureField();
        Assert.Equal(232, world.Field!.Id);
        JsonElement allocated = world.Events.Capture();
        Assert.True(FieldPresentationReadiness.HasPendingInitialization(world.Events.Scene.NativeFieldInitialization));
        Assert.True(JsonElement.DeepEquals(allocated, world.Events.Capture()));
        bool frontSeen = false;
        bool returnSeen = false;
        for (int callback = 0; callback < 1000 && !returnSeen; callback++)
        {
            int previousCamera = world.Events.Scene.CameraIndex;
            PlayerAction next = OpeningInputHarness.SelectAction(session.IsMoviePlaying, world.Events.CurrentDialogue);
            PlayerActionResult result = world.Apply(next);
            Assert.True(result.Accepted);
            OpeningInputHarness.AdvanceUnchangedInput(world, result);
            int camera = world.Events.Scene.CameraIndex;
            if (previousCamera == 1 && camera == 0)
            {
                Assert.Equal(-1, world.Events.BackgroundStates[4]);
                frontSeen = true;
            }
            if (frontSeen && previousCamera == 0 && camera == 1)
            {
                Assert.Equal(-1, world.Events.BackgroundStates[5]);
                Assert.Equal(0, world.Events.BackgroundStates[4]);
                returnSeen = true;
            }
            if (frontSeen)
            {
                Assert.False(FieldPresentationReadiness.HasPendingInitialization(world.Events.Scene.NativeFieldInitialization));
                JsonElement before = world.Events.Capture();
                byte[] pixels = world.Render(TimeSpan.Zero);
                using GameWorld restored = new(new GameSession(session.PrepareSnapshot()), directory);
                restored.EnsureField();
                Assert.Equal(pixels, restored.Render(TimeSpan.Zero));
                Assert.True(JsonElement.DeepEquals(before, world.Events.Capture()));
            }
        }
        Assert.True(frontSeen);
        Assert.True(returnSeen);
        Assert.Null(world.Events.LastFault);
        GameState source = session.PrepareSnapshot();
        session.SetEventState(source.EventState!.Value);
        string savePath = Path.Combine(Path.GetTempPath(), "Memoria.FF8-compact-classroom-" + Guid.NewGuid().ToString("N") + ".json");
        GameState portable;
        try
        {
            session.Save(savePath);
            portable = GameSession.Load(savePath);
        }
        finally
        {
            File.Delete(savePath);
        }
        GameState recreated = JsonSerializer.Deserialize<GameState>(JsonSerializer.Serialize(portable))!;
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(source), JsonSerializer.SerializeToElement(recreated)), "Completed-visit compaction must reproduce the complete current GameState.");
        var replaySession = new GameSession(recreated);
        using GameWorld replay = new(replaySession, directory);
        replay.EnsureField();
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), replay.Events.Capture()));
        Assert.Equal(world.Render(TimeSpan.Zero), replay.Render(TimeSpan.Zero));
        Assert.Equal(world.Apply(new PlayerAction(PlayerActionKind.Wait)), replay.Apply(new PlayerAction(PlayerActionKind.Wait)));
        Assert.True(JsonElement.DeepEquals(world.Events.Capture(), replay.Events.Capture()));
        Assert.Equal(world.Render(TimeSpan.Zero), replay.Render(TimeSpan.Zero));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(session.PrepareSnapshot()), JsonSerializer.SerializeToElement(replaySession.PrepareSnapshot())), "The next ordinary input must retain the complete reconstructed GameState.");
    }
}
