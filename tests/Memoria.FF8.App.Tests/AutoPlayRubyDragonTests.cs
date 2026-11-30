using System.Text.Json;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayRubyDragonTests
{
    [Fact]
    public void SelectedNativeDuelReachesItsOriginalDestinationUsingLiveInput()
    {
        string manifest = TestResources.FixturePath("App.Tests.AutoPlayRubyDragonTests.1");
        string game = TestResources.GameDirectory;
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(948, original.FieldId);
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-ruby-dragon-");
        try
        {
            string mods = Path.Combine(output.FullName, "mods");
            Directory.CreateDirectory(mods);
            File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
            using GameResourceHost resources = new(game, applicationBaseDirectory: output.FullName, watch: false, resourceLanguage: "en", modLocations: new(mods, [mods], mods, mods), connectEncounterMods: true);
            GameSession session = new(original);
            GameWorld? world = null;
            try
            {
                using AutoPlayController controller = new(session, ReadWorld, _ => throw new InvalidOperationException("The duel requires live native inputs."), output.FullName);
                ReadWorld().EnsureField();
                Assert.True(world!.HasRubyDragonDuelContract());
                Assert.Equal(1210, world.Events.ReadPersistentPredicateValue(new("PSHM_W", 256, 2)));
                controller.StartFromCurrentState();
                for (int step = 0; step < 500 && session.State.FieldId == 948; step++)
                {
                    controller.Advance(1);
                    Assert.Null(controller.Error);
                }

                Assert.Equal(950, session.State.FieldId);
                Assert.Equal(1215, session.State.Variables.GetValueOrDefault(256));
                Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            }
            finally
            {
                world?.Dispose();
            }

            GameWorld ReadWorld() => world ??= new GameWorld(session, game, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        }
        finally
        {
            output.Delete(recursive: true);
        }
    }
}
