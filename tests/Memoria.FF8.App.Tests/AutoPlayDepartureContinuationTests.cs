using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayDepartureContinuationTests(ITestOutputHelper log)
{
    [Fact]
    public void RestoredTerminalDeclineCanReachTheOriginalDepartureWithoutRewinding()
    {
        string manifest = TestResources.FixturePath("autoplay-declined-departure");
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-departure-");
        GameSession session = GameSession.CreateColdProcess();
        GameWorld? world = null;
        try
        {
            string isolated = output.FullName;
            using GameResourceHost resources = new(directory, isolated, watch: false, modLocations: new(isolated, [isolated], isolated, isolated), connectEncounterMods: true);
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);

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
            Assert.Equal(894, session.State.FieldId);
            Assert.Equal(2108, world!.Events.Frame);
            Assert.Equal(270, session.State.Variables.GetValueOrDefault(256));
            Assert.Equal(174, world.Events.EventMemory.Read(528, 2).RequireExact());
            string key = "892:270:4:67:1277:25:2:3";
            Assert.Equal(2, controller.State.DialogueSelections[key]);
            string[] resultIds = session.State.AppliedBattleResultIds;
            for (int step = 0; step < 180 && session.State.FieldId != 917; step++)
            {
                int fieldBefore = session.State.FieldId;
                int selectionBefore = controller.State.DialogueSelections[key];
                controller.Advance(1);
                if (fieldBefore != session.State.FieldId || selectionBefore != controller.State.DialogueSelections[key])
                {
                    log.WriteLine($"{controller.State.Steps}, field {session.State.FieldId}, selected row {controller.State.DialogueSelections[key]}.");
                }
                Assert.True(controller.Error is null, controller.Error);
            }

            Assert.Equal(917, session.State.FieldId);
            Assert.Equal(3, controller.State.DialogueSelections[key]);
            Assert.Equal(resultIds, session.State.AppliedBattleResultIds);
            Assert.Null(session.State.PendingBattleEncounter);
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }
}
