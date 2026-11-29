using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayTalkBattleHandoffTests
{
    [Fact]
    public void RestoredTalkApproachYieldsToItsOriginalRandomEncounter()
    {
        string? manifest = Environment.GetEnvironmentVariable("MEMORIA_FF8_TALK_BATTLE_RUN");
        Assert.SkipUnless(File.Exists(manifest), "Configure the original talk approach run bundle.");
        string directory = TestResources.GameDirectory;
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-talk-battle-");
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
            Assert.Equal(342, session.State.FieldId);
            Assert.Equal(6, world!.Events.Frame);
            string[] results = session.State.AppliedBattleResultIds;
            Assert.Equal(55, results.Length);
            Assert.Null(session.State.RandomEncounters!.Pending);

            for (int step = 0; step < 20 && session.State.RandomEncounters.Pending is null; step++)
            {
                controller.Advance(1);
                Assert.Null(controller.Error);
            }
            RandomEncounterRequest pending = Assert.IsType<RandomEncounterRequest>(session.State.RandomEncounters.Pending);
            Assert.Equal(2, pending.Formation);
            Assert.Equal(32, pending.Frame);
            Assert.Null(controller.State.ActiveEvent);
            Assert.Contains(controller.State.RecentActions, entry => entry.Action.StartsWith("Approach 342:talk:7:1:", StringComparison.Ordinal));

            controller.Advance(1);
            Assert.Null(controller.Error);
            Assert.Equal(2, world.Battle?.EncounterId);
            Assert.Equal(results, session.State.AppliedBattleResultIds);
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }
}
