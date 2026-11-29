using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayTimberTrainReadinessTests
{
    [Fact]
    public void ForwardStoryChoiceRequiresTheProvedWattsPromptAndReadyPhase()
    {
        const string program = "115AA71F44E20A1DFE9310C21F04942FA2D76AFD58DB6902439411739002708A";
        DialogueState ready = new(0, 25, "Are you ready?", 150, 130, 2, 3, 2, 3, ObjectId: 4, ScriptId: 67, Operation: 1224);
        Assert.Equal(3, AutoPlayTraversalPolicy.ForwardStoryChoice("892:255", program, 112, ready));
        Assert.Null(AutoPlayTraversalPolicy.ForwardStoryChoice("892:255", program, 174, ready));
        Assert.Null(AutoPlayTraversalPolicy.ForwardStoryChoice("892:255", program, 112, ready with { Operation = 1277 }));
        Assert.Null(AutoPlayTraversalPolicy.ForwardStoryChoice("892:255", program, 112, ready with { CanConfirm = false }));
        Assert.Null(AutoPlayTraversalPolicy.ForwardStoryPassage("892:255", program, 112, _ => false));
    }

    [Fact]
    public void RestoredCrewWalksToWattsAndStartsTheOriginalTrainOperation()
    {
        string? manifest = Environment.GetEnvironmentVariable("MEMORIA_FF8_TRAIN_READY_RUN");
        Assert.SkipUnless(File.Exists(manifest), "Configure the original train readiness run bundle.");
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-train-ready-");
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

            AutoPlayController controller = new(session, ReadWorld, Restore, Path.Combine(output.FullName, "run"));
            controller.ResumeFrom(manifest!);
            ReadWorld().EnsureField();
            Assert.True(controller.State.ForwardOnlyDialogue);
            Assert.Equal(893, session.State.FieldId);
            Assert.Equal(3349, world!.Events.Frame);
            Assert.Equal(112, world.Events.EventMemory.Read(528, 2).RequireExact());
            string[] results = session.State.AppliedBattleResultIds;
            Assert.Equal(77, results.Length);
            const string key = "892:255:4:67:1224:25:2:3";
            Assert.Equal(2, controller.State.DialogueSelections[key]);

            bool entered = false;
            for (int step = 0; step < 400 && session.State.FieldId != 930; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
                entered |= session.State.FieldId == 892;
            }
            Assert.True(entered);
            Assert.Equal(930, session.State.FieldId);
            Assert.Equal(3, controller.State.DialogueSelections[key]);
            Assert.Equal(150, session.State.EventMemory.Read(528, 2).RequireExact());
            Assert.Equal(results, session.State.AppliedBattleResultIds);
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }
}
