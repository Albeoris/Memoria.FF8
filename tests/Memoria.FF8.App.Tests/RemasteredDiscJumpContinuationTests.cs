using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class RemasteredDiscJumpContinuationTests
{
    [Fact]
    public void OriginalPostBattleCheckpointReachesTheNextDiscWithMountedDemasterData()
    {
        string manifest = TestResources.FixturePath("App.Tests.RemasteredDiscJumpContinuationTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameSession session = new(AutoPlayCheckpointStore.Load(snapshot));
        GameState original = session.State;
        Assert.Equal(768, original.FieldId);
        Assert.Equal((byte)1, original.DiscProcess!.SavedDisc204);
        Assert.True(original.LastNativeBattle is { Formation: 136, Result: 4 });
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("mounted-disc-continuation");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        using Stream rejectedMarker = resources.Resources.Get(new("files/disk/wrong_disk")).OpenRead();
        Assert.Equal(0, rejectedMarker.Length);
        GameWorld? world = null;
        GameWorld OpenWorld() => world ??= new(session, directory, new MovieClock(session, directory, resolveGameFile: resources.ResolveGameFile), resources.Resources, validateWorldPresentation: false, resolveGameFile: resources.ResolveGameFile, modelOverrides: resources, readSceneMods: () => resources.SceneMods, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        void Restore(GameState state)
        {
            world?.Dispose();
            world = null;
            session.Restore(state);
        }

        try
        {
            using AutoPlayController controller = new(session, OpenWorld, Restore, output, deadlineTime: new AutoPlayFullBattleTests.PausedInspectionClock())
            {
                StrategicCombat = true,
                ForwardOnlyDialogue = true,
                PlayMovies = true,
                RequestedStrategicBattleAtbMode = saved.StrategicBattleAtbMode,
                RequestedStrategicBattleSpeedMultiplier = saved.StrategicBattleSpeedMultiplier,
                CaptureBudgetMiB = 192
            };
            controller.StartFromCurrentState();
            controller.State.StrategicScanSeeded = saved.StrategicScanSeeded;
            controller.State.StrategicCombatActions = saved.StrategicCombatActions;
            controller.State.DialogueSelections = saved.DialogueSelections;
            for (int step = 0; step < 6_000 && session.State.FieldId != 648; step++)
            {
                controller.Advance(1);
                Assert.True(controller.Error is null, controller.Error);
                Assert.Null(world?.Battle);
            }

            FieldTransition destination = Assert.IsType<FieldTransition>(session.State.FieldArrival);
            Assert.Equal((648, 257f, -248f, 42, 0), (destination.FieldId, destination.X, destination.Y, destination.Triangle, destination.Direction));
            Assert.Equal((short)0, destination.NativeExtraWord);
            Assert.True(destination.DiscJump is { SourceFieldId: 95, ObjectId: 9, ScriptId: 37, Operation: 318, Mount.Version: 2, Mount.SelectedDisc: 2, NativeMode: 6, NativeTransitionKind: 9 });
            Assert.Equal((byte)2, session.State.DiscProcess!.SavedDisc204);
            Assert.Equal((byte)1, session.State.DiscProcess.CurrentDiscIndex);
            Assert.Equal(395, session.State.Variables.GetValueOrDefault(256));
            Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
            Assert.Equal(original.LastNativeBattle, session.State.LastNativeBattle);
            OpenWorld().EnsureField();
            Assert.Equal(648, world!.Events.FieldId);
            Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Reached native disc {session.State.DiscProcess.SavedDisc204}, field {world.Events.FieldId}, frame {world.Events.Frame}.");
        }
        finally
        {
            world?.Dispose();
        }
    }
}
