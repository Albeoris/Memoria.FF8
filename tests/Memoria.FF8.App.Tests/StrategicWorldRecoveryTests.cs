using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicWorldRecoveryTests
{
    [Fact]
    public void WorldPreparationSpendsExistingStockAndJunctionsLearnedStatusDefense()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicWorldRecoveryTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(SceneKind.WorldMap, original.Scene);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);
        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-world-recovery");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        using GameAssets selected = new(directory, resources: resources.Resources);
        NativeCharacterVitals before = original.CharacterVitals!;
        Assert.Equal(before.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        Assert.True(world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions));
        NativeCharacterVitals prepared = session.State.CharacterVitals!;
        int defender = Assert.Single(prepared.GetBattlePartyRows(3), row => prepared.JunctionMagicSlotAvailable(row, 15));
        Assert.True(prepared.Records[defender].Junction.MagicJunctions[15] > 0);
        BattleNativePlayerStatRules rules = world.BattleResources.ReadPlayerNativeStatRules(prepared, defender);
        Assert.True(rules.ProjectStatusResistances(prepared.GetMagicInventory(defender))[(int)NativeStatusId.Petrify] > 100);
        int Stock(NativeCharacterVitals vitals) => vitals.Records.SelectMany(record => record.MagicInventory).Where(stock => stock.SpellId is 21 or 22 or 23).Sum(stock => stock.Count);
        Assert.True(world.TryApplyStrategicFieldRecovery());
        NativeCharacterVitals healed = session.State.CharacterVitals!;
        Assert.True(healed.Records[2].HitPoints.Minimum > prepared.Records[2].HitPoints.Minimum);
        Assert.Equal(Stock(prepared) - 1, Stock(healed));
        Assert.Equal(original.Economy, session.State.Economy);
        Assert.Equal(original.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        Assert.Equal(original.World!.Frame, session.State.World!.Frame);
        Assert.Equal(original.CrtRandom, session.State.CrtRandom);
    }
}
