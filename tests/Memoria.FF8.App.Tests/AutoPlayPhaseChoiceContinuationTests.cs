using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayPhaseChoiceContinuationTests(ITestOutputHelper log)
{
    [Fact]
    public void OriginalChoiceRecognizesPhaseAdvanceInSynchronousActorRequest()
    {
        string directory = TestResources.GameDirectory;
        using GameResourceHost resources = new(directory, TestResources.ArtifactDirectory, watch: false,
            modLocations: new(TestResources.ArtifactDirectory, [TestResources.ArtifactDirectory], TestResources.ArtifactDirectory, TestResources.ArtifactDirectory));
        using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
        JsmProgram program = JsmProgram.Read(assets.ReadFieldProgram(544));
        EventScript talk = program.Objects[7].Scripts.Single(script => script.Id == 74);
        int prompt = talk.ReachableOperations.Where(index => program.Operations[index].Opcode == Albeoris.Games.FF8.Jsm.Jsm.Opcode.AASK).Min();

        AutoPlayPhaseChoice choice = Assert.IsType<AutoPlayPhaseChoice>(AutoPlayPhaseChoice.Read(program, talk, prompt, 12, 2, 3, ReadCurrentPhase));
        Assert.Equal(3, choice.Selection);
        Assert.Equal([2], choice.Declines);
        Assert.Null(AutoPlayPhaseChoice.Read(program, talk, prompt, 12, 2, 3, address => address == 256 ? 2115 : null));
        Assert.Null(AutoPlayPhaseChoice.Read(program, talk, prompt, 12, 2, 3, _ => null));
        Assert.Null(AutoPlayPhaseChoice.Read(program, talk, prompt, 32, 2, 3, ReadCurrentPhase));

        static int? ReadCurrentPhase(int address) => address == 256 ? 2110 : null;
    }

    [Fact]
    public void OriginalPushReopensTheDeclinedQuestionAndAdvancesWithoutASpeculativePurchase()
    {
        string manifest = TestResources.FixturePath("autoplay-declined-phase-choice");
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-phase-choice-");
        GameSession session = GameSession.CreateColdProcess();
        GameWorld? world = null;
        try
        {
            string isolated = output.FullName;
            using GameResourceHost resources = new(directory, isolated, watch: false, modLocations: new(isolated, [isolated], isolated, isolated));
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            JsmProgram program = JsmProgram.Read(assets.ReadFieldProgram(912));
            EventScript push = program.Objects[11].Scripts.Single(script => script.Id == 77);
            int[] prompts = push.ReachableOperations.Where(index => program.Operations[index].Opcode == Albeoris.Games.FF8.Jsm.Jsm.Opcode.AASK).Order().ToArray();
            Assert.Equal(3, prompts.Length);
            AutoPlayPhaseChoice first = Assert.IsType<AutoPlayPhaseChoice>(AutoPlayPhaseChoice.Read(program, push, prompts[0], 12, 2, 3, _ => 182));
            Assert.Equal(3, first.Selection);
            Assert.Contains(2, first.Declines);
            AutoPlayPhaseChoice next = Assert.IsType<AutoPlayPhaseChoice>(AutoPlayPhaseChoice.Read(program, push, prompts[1], 20, 2, 4, _ => 182));
            Assert.Equal(3, next.Selection);
            Assert.Null(AutoPlayPhaseChoice.Read(program, push, prompts[0], 12, 2, 3, _ => 184));
            Assert.Null(AutoPlayPhaseChoice.Read(program, push, prompts[0], 12, 2, 3, _ => null));

            void Restore(GameState state)
            {
                world?.Dispose();
                world = null;
                session.Restore(state);
            }

            GameWorld ReadWorld()
            {
                return world ??= new GameWorld(session, directory, resources: resources.Resources, sharedAssets: assets, modelOverrides: resources, validateWorldPresentation: false);
            }

            AutoPlayController controller = new(session, ReadWorld, Restore, Path.Combine(isolated, "run")) { PlayMovies = true };
            controller.ResumeFrom(manifest);
            ReadWorld().EnsureField();
            Assert.Equal(906, session.State.FieldId);
            Assert.Equal(127, world!.Events.Frame);
            Assert.Equal(182, world.Events.EventMemory.Read(528, 2).RequireExact());
            string key = $"912:270:11:77:{prompts[0]}:12:2:3";
            Assert.Equal(2, controller.State.DialogueSelections[key]);
            string[] resultIds = session.State.AppliedBattleResultIds;
            uint gil = session.State.Economy!.Gil;
            for (int step = 0; step < 600 && session.State.EventMemory.Read(528, 2).RequireExact() == 182; step++)
            {
                int before = session.State.FieldId;
                controller.Advance(1);
                if (before != session.State.FieldId)
                {
                    log.WriteLine($"{controller.State.Steps}, field {session.State.FieldId}, native phase {session.State.EventMemory.Read(528, 2).RequireExact()}.");
                }
                Assert.True(controller.Error is null, controller.Error);
            }

            log.WriteLine($"{controller.State.Steps}, field {session.State.FieldId}, native phase {session.State.EventMemory.Read(528, 2).RequireExact()}.");
            Assert.Equal(912, session.State.FieldId);
            Assert.Equal(184, session.State.EventMemory.Read(528, 2).RequireExact());
            Assert.Equal(3, controller.State.DialogueSelections[key]);
            Assert.Equal(3, controller.State.DialogueSelections[$"912:270:11:77:{prompts[1]}:20:2:4"]);
            Assert.Equal(gil, session.State.Economy!.Gil);
            Assert.Equal(resultIds, session.State.AppliedBattleResultIds.Take(resultIds.Length));
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }
}
