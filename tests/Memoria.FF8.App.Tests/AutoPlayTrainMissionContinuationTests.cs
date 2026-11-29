using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayTrainMissionContinuationTests(ITestOutputHelper log)
{
    [Fact]
    public void RestoredTrainMissionFinishesTheSecondWagonBeforeTheNativeTimerExpires()
    {
        string? manifest = Environment.GetEnvironmentVariable("MEMORIA_FF8_TRAIN_MISSION_RUN");
        Assert.SkipUnless(File.Exists(manifest), "Configure the original train mission run bundle.");
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-train-mission-");
        GameSession session = GameSession.CreateColdProcess();
        GameWorld? world = null;
        try
        {
            using GameResourceHost resources = new(directory, output.FullName, watch: false, modsDirectory: output.FullName);
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            void Restore(GameState state)
            {
                world?.Dispose();
                world = null;
                session.Restore(state);
            }
            GameWorld ReadWorld()
            {
                return world ??= new GameWorld(session, directory, resources: resources.Resources, sharedAssets: assets, validateWorldPresentation: false);
            }

            AutoPlayController controller = new(session, ReadWorld, Restore, Path.Combine(output.FullName, "run")) { PlayMovies = true };
            controller.ResumeFrom(manifest!);
            ReadWorld().EnsureField();
            Assert.Equal(902, session.State.FieldId);
            Assert.Equal(1466, world!.Events.Frame);
            Assert.Equal(12, controller.State.DirectCodeEntry.TrainCorrectDigitsSubmitted);
            string[] resultIds = session.State.AppliedBattleResultIds;
            bool reachedSecondWagon = false;
            for (int step = 0; step < 4500 && controller.State.DirectCodeEntry.TrainCodeSequencesCompleted != 2; step++)
            {
                int before = session.State.FieldId;
                controller.Advance(1);
                if (session.State.FieldId != before)
                {
                    log.WriteLine($"Field {before} -> {session.State.FieldId} at step {controller.State.Steps}; timer {session.ExamTimer?.Alternatives[0].Remaining}; recent {string.Join(" | ", controller.State.RecentActions.TakeLast(6).Select(action => action.Action))}.");
                }
                Assert.True(controller.Error is null, controller.Error);
                reachedSecondWagon |= session.State.FieldId == 903;
                Assert.Null(session.State.NativeGameOver);
            }
            Assert.True(reachedSecondWagon);
            Assert.Equal(2, controller.State.DirectCodeEntry.TrainCodeSequencesCompleted);
            Assert.Equal(32, controller.State.DirectCodeEntry.TrainCorrectDigitsSubmitted);
            Assert.Equal(0, world!.Events.EventMemory.Read(729, 1).RequireExact());
            Assert.Equal(resultIds, session.State.AppliedBattleResultIds);
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }
}
