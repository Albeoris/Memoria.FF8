using System.Text.Json;
using Memoria.FF8.Events;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicSealedElementalBattleTests
{
    [Fact]
    public void OwnedMenuPreparationWinsTheNativeElementalBattle()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicSealedElementalBattleTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(AutoPlayCampaignStore.ReadManifest(manifest).Json, AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        Assert.Equal(560, original.FieldId);
        Assert.Null(original.PendingBattleEncounter);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("strategic-armory-guardian");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameAssets assets = new(directory, resources: resources.Resources, modelOverrides: resources);
        var items = Memoria.FF8.GameUi.LiveMenuCatalog.ReadInstalled(assets);
        NativeRefinementDefinitions recipes = assets.ReadNativeRefinementDefinitions();
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods)
        {
            AutoPlayFastMovement = true,
            ReadStrategicAutoPlayPartyEnabled = () => true
        };
        world.EnsureField();
        world.PrepareStrategicAutoPlayParty(seedScan: false, saved.StrategicCombatActions);
        foreach ((int donor, int target, int spell, int amount) in new[] { (4, 0, 3, 95), (4, 0, 9, 80), (4, 1, 9, 20), (3, 1, 9, 60), (3, 0, 23, 1), (2, 1, 18, 29) })
        {
            Assert.True(world.Apply(new(PlayerActionKind.TransferMagic, amount, Text: FormattableString.Invariant($"{donor}:{spell}:{target}"))).Accepted);
        }

        // Detached projection of the native exterior menu operations; field seals and source files stay unchanged.
        NativeCharacterVitals loadout = session.State.CharacterVitals!;
        NativeEconomy economy = session.State.Economy!;
        foreach ((int row, int batches) in new[] { (0, 1), (1, 1), (2, 5) })
        {
            NativeRefinementResult refined = recipes.Refine(loadout, economy, original.CardInventory, 97, 1, row, batches);
            loadout = refined.Vitals;
            economy = refined.Economy;
        }
        foreach ((int item, int gf) in new[] { (78, 8), (75, 2), (77, 10) })
        {
            (loadout, economy, bool changed) = items.FieldItem(item)!.Use(loadout, economy, item, 16 + gf);
            Assert.True(changed);
        }
        NativeRefinementResult wind = recipes.Refine(loadout, economy, original.CardInventory, 97, 6, 1, 2);
        loadout = wind.Vitals;
        economy = wind.Economy;
        loadout = GameWorld.StrategicCellarLoadout(loadout, resources.Resources.Read(new ResourceKey("main/kernel.bin")));
        Assert.Equal(byte.MaxValue, session.InputConfiguration!.CommandRestrictions);
        Assert.Equal(0, session.EventMemory.Read(372, 1).RequireExact() & 8);
        foreach (int row in loadout.GetBattlePartyRows(3))
        {
            for (int repeat = 0; repeat < 20 && loadout.Records[row].HitPoints.Minimum < loadout.GetMagicMaximumHitPoints(row); repeat++)
            {
                int caster = loadout.GetBattlePartyRows(3).First(candidate => loadout.GetMagicCount(candidate, 22) > 0);
                loadout = loadout.CastFieldMagic(caster, 22, row, world.BattleResources.ReadPlayerNativeStatRules(loadout, caster), out _);
            }
        }
        session.SetEconomy(economy);
        session.SetCharacterVitals(loadout);
        BattleSession battle = world.PrepareBattleEntry(377, 0, checked((byte)saved.Seed), saved.StrategicBattleAtbMode!.Value).Battle;
        BattleCombatant[] party = battle.Combatants.Where(actor => actor.IsPlayer).ToArray();
        BattleCombatant enemy = battle.Combatants.Single(actor => actor.ModelId == 30);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine("Prepared " + string.Join("; ", party.Select(actor => $"{actor.Id} HP{actor.CurrentHp}/{actor.MaximumHp} str{actor.Attack} vit{actor.Defense} spd{actor.Speed} hit{actor.Hit} elem{actor.ElementAttack}/{actor.ElementAttackPercent} thunderDef {actor.ElementDefenses[2]}")));
        HashSet<int> usedActions = saved.StrategicCombatActions!;
        TimeSpan elapsed = PresentationTiming.SimulationStep * 6;
        for (int step = 0; step < 20_000 && battle.NativeHostCallbacks.GetValueOrDefault() < 12_000 && battle.Outcome == BattleOutcome.Active; step++)
        {
            BattleInput input = battle.PlanStrategicAutoPlayInput(usedActions, preferElementalSequence: true);
            if (input.Kind is not (BattleInputKind.Tick or BattleInputKind.Return))
            {
                GameWorld.ExecuteBattleCommand(battle, input);
            }
            battle.AdvanceNativeGraphicsPresentation(elapsed);
        }

        string receipt = $"Native outcome {battle.Outcome}/{battle.NativeResult} f{battle.Frame}, model30 HP {enemy.CurrentHp}, active {string.Join("/", party.Select(a => a.CurrentHp))}, knockout causes {string.Join(",", party.Where(a => !a.IsAlive).Select(a => $"{a.Id}:{a.LastNativeAction?.Command}/{a.LastNativeAction?.ActionId}"))}.";
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine(receipt);
        Assert.True(battle.Outcome == BattleOutcome.Victory && battle.NativeResult == 4, receipt);
    }
}