using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AutoPlayContactBattleHandoffTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContactAndRandomEncounterInOneCallbackYieldsBeforeItsFieldWait(bool resumePendingFailure)
    {
        string source = Environment.GetEnvironmentVariable("MEMORIA_FF8_CONTACT_BATTLE_RUN") ?? TestResources.FixturePath("App.Tests.AutoPlayContactBattleHandoffTests.1");
        string failure = TestResources.FixturePath("App.Tests.AutoPlayContactBattleHandoffTests.2");
        if (resumePendingFailure)
        {
            source = failure;
        }
        string directory = TestResources.GameDirectory;
        byte[] sourceHash = SHA256.HashData(File.ReadAllBytes(source));
        AutoPlayRunState failed = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(failure).Json, AutoPlayController.JsonOptions)!;
        GameState failedNative = AutoPlayCheckpointStore.Load(Path.Combine(Path.GetDirectoryName(failure)!, failed.Snapshot!), _ => { });
        BattleEncounterOccurrence expected = Assert.IsType<BattleEncounterOccurrence>(failedNative.PendingBattleEncounter);
        Assert.Equal(140, expected.Formation);
        DirectoryInfo output = Directory.CreateTempSubdirectory("memoria-contact-battle-");
        GameWorld? world = null;
        try
        {
            using GameResourceHost resources = new(directory, output.FullName, watch: false, modsDirectory: output.FullName);
            using GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
            GameSession session = new(GameWorld.CreateColdProcess(directory).State);
            void Restore(GameState state)
            {
                world?.Dispose();
                world = null;
                session.Restore(state);
            }
            GameWorld ReadWorld() => world ??= new(session, directory, resources: resources.Resources, sharedAssets: assets, validateWorldPresentation: false);
            using AutoPlayController controller = new(session, ReadWorld, Restore, Path.Combine(output.FullName, "run")) { StrategicCombat = true, ForwardOnlyDialogue = true };
            controller.ResumeFrom(source);
            ReadWorld().EnsureField();
            Assert.Equal(764, session.State.FieldId);
            string[] results = session.State.AppliedBattleResultIds;
            Assert.Equal(failedNative.AppliedBattleResultIds, results);
            if (resumePendingFailure)
            {
                Assert.Equal(expected, session.State.PendingBattleEncounter);
            }
            else
            {
                Assert.Null(session.State.PendingBattleEncounter);
            }
            for (int step = 0; step < 96 && world!.Battle is null; step++)
            {
                controller.Advance(1);
                Assert.Null(controller.Error);
            }
            BattleSession battle = Assert.IsType<BattleSession>(world!.Battle);
            Assert.Equal(140, battle.EncounterId);
            BattleEncounterOccurrence actual = Assert.IsType<BattleEncounterOccurrence>(session.State.PendingBattleEncounter);
            if (resumePendingFailure)
            {
                Assert.Equal(expected, actual);
            }
            else
            {
                Assert.Equal(expected with { OccurrenceId = actual.OccurrenceId }, actual);
            }
            Assert.Equal(results, session.State.AppliedBattleResultIds);
            Assert.Null(battle.DebugOutcome);
            Assert.Contains(controller.State.RecentActions, entry => entry.Action.StartsWith("Approach 764:line:10:0:0:", StringComparison.Ordinal) && entry.Action.Contains("ContactTriggered = True", StringComparison.Ordinal));
            Assert.Equal("764:line:10", controller.State.ActiveEvent);
            Assert.Equal("764:line:10:0:0", controller.State.ActiveTargetId);
            Assert.NotNull(battle.Presentation?.Graphics);
            BattleSession fork = battle.ForkForContinuation();
            Assert.Equal(AutoPlayController.PlanBattleInput(battle), AutoPlayController.PlanBattleInput(fork));
            Assert.Equal(sourceHash, SHA256.HashData(File.ReadAllBytes(source)));
            Console.WriteLine(JsonSerializer.Serialize(new { ResumePendingFailure = resumePendingFailure, NativeOccurrence = actual, PreservedResults = results.Length, FieldFrame = world.Events.Frame }));
        }
        finally
        {
            world?.Dispose();
            output.Delete(recursive: true);
        }
    }
}
