using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class BattleStageResidencyPresentationTests
{
    [Fact]
    public void ColdArenaReentryRendersTheSameInstalledFrameAfterRetirement()
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture fixture = new(directory);
        using GameAssets game = new(directory, resources: fixture.Host.Resources);
        using BattleAssets assets = new(directory, game.Resources, fixture.Host);
        BattleDefinition definition = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 3, 95, out NativeBattleGraphicsDefinition graphics);
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        for (int callback = 0; callback < 400 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        BattleScenePresentation scene = new(assets, definition);
        byte[] before = scene.Render(battle, 320, 224);
        using (BattleResourceLease<BattleStage> current = assets.AcquireStage(definition.StageId!.Value))
        {
            int replaced = current.Value.NativePages.Values.Count(handle => handle.Value.IsModReplacement);
            TestContext.Current.TestOutputHelper!.WriteLine($"Selected arena {current.Value.Id}: {replaced}/{current.Value.NativePages.Count} pages use active mod replacements.");
        }
        scene.ReleaseBattleContent();
        foreach (int stageId in assets.StageIds.Where(stageId => stageId != definition.StageId).Take(4))
        {
            using BattleResourceLease<BattleStage> current = assets.AcquireStage(stageId);
        }
        foreach (int modelId in new[] { 514, 87, 89, 91, 83, 27, 29, 31, 34, 36, 38, 41 }.SelectMany(id => assets.LoadEncounter(id).Enemies).Where(enemy => enemy.IsEnemyModel && enemy.ModelId != 61).Select(enemy => enemy.ModelId).Distinct().Take(6))
        {
            using BattleResourceLease<BattleModel> current = assets.AcquireEnemy(modelId);
        }
        Assert.DoesNotContain(game.Resources.CaptureTextureContextsForPreparation(), context => context.Key.Owner.Path == $"battle/a0stg{definition.StageId:000}.x");
        Assert.DoesNotContain(game.Resources.CaptureTextureContextsForPreparation(), context => context.Key.Owner.Path == "battle/c0m061.dat");
        byte[] after = scene.Render(battle, 320, 224);
        Assert.Equal(before, after);
        Assert.Contains(game.Resources.CaptureTextureContextsForPreparation(), context => context.Key.Owner.Path == $"battle/a0stg{definition.StageId:000}.x");
        scene.ReleaseBattleContent();
    }
}
