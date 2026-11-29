using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayCutsceneTrialContinuationTests
{
    [Fact]
    public void RestoredTrainBriefingCreditsItsRecordedNewChoiceThroughNativeControlReturn()
    {
        string? manifest = Environment.GetEnvironmentVariable("MEMORIA_FF8_CUTSCENE_TRIAL_RUN");
        Assert.SkipUnless(File.Exists(manifest), "Configure the original train briefing trial run bundle.");
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-cutscene-trial-");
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

            StepClock clock = new();
            AutoPlayController controller = new(session, ReadWorld, Restore, Path.Combine(output.FullName, "run"), deadlineTime: clock) { ForwardOnlyDialogue = true };
            controller.ResumeFrom(manifest!);
            ReadWorld().EnsureField();
            Assert.Equal(264, session.State.FieldId);
            Assert.Equal(2297, world!.Events.Frame);
            Assert.Equal(30, world.CurrentDialogue?.MessageId);
            string[] results = session.State.AppliedBattleResultIds;
            Assert.Equal(73, results.Length);
            AutoPlayInputSearch search = Assert.IsType<AutoPlayInputSearch>(controller.State.InputSearch);
            AutoPlayInputSearchFrame owner = Assert.Single(search.Frames, frame => frame.Id == search.ActiveFrameId);
            AutoPlayInputSearchTrial trial = Assert.Single(owner.Trials);
            Assert.Equal(3, trial.Selection);
            Assert.Equal(AutoPlayInputTrialOutcome.Pending, trial.Outcome);
            Assert.Equal(2, controller.State.ConfirmedCutsceneMessages["264:205:0:15:195:30"]);

            for (int step = 0; step < 2400 && !search.Closed; step++)
            {
                clock.Step();
                controller.Advance(1);
                Assert.Null(controller.Error);
            }
            Assert.True(search.Closed);
            Assert.Equal(AutoPlayInputTrialOutcome.ControlReturn, trial.Outcome);
            Assert.Equal(1, controller.State.ConfirmedCutsceneMessages[$"264:205:0:15:195:30:trial:{owner.Id}:3"]);
            Assert.True(controller.State.ForwardOnlyDialogue);
            Assert.Null(controller.State.PrimaryContinuation);
            Assert.Equal(results, session.State.AppliedBattleResultIds);
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }

    private sealed class StepClock : TimeProvider
    {
        private long timestamp;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => timestamp;

        public void Step()
        {
            timestamp += TimeSpan.TicksPerSecond / 60;
        }
    }
}
