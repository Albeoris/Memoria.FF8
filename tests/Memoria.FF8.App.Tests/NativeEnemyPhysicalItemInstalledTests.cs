using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class NativeEnemyPhysicalItemInstalledTests
{
    [Fact]
    public void InstalledScriptedGrenadeUsesNativeTargetDamageAndContinuation()
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_ENEMY_PHYSICAL_ITEM_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure an authenticated installed enemy physical item profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(profile!, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        int[] formations = [0, 1, 6, 14, 16, 32, 33, 759];
        BattleNativeAction item = Assert.Single(world.BattleResources.NativeActions, row => row.Command == 4 && row.ActionId == 18);
        Assert.Equal("Grenade", item.Name);
        Assert.Equal((byte)1, item.AttackType);
        Assert.Equal((ushort)151, item.MagicId);
        Assert.True(NativeBattleExpandedAi.SupportsAction(item));
        using BattleAssets stock = new(directory);
        BattleNativeAction stockItem = Assert.Single(stock.NativeActions, row => row.Command == 4 && row.ActionId == 18);
        Assert.Equal("Hero-trial", stockItem.Name);
        Assert.Equal((byte)2, stockItem.AttackType);
        Assert.Equal((ushort)309, stockItem.MagicId);
        Assert.Equal(0x800u, stockItem.Statuses1);
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { Statuses1 = 0x800 }));
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { TargetFlags = 0x56 }));
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { AttackFlags = 0xA2 }));
        foreach (int formation in formations)
        {
            BattleDefinition definition = world.CreateEncounterBattle(formation, nativeSeed: 0);
            BattleCombatantDefinition[] owners = definition.Combatants.Where(actor => actor.ModelId == 145).ToArray();
            Assert.NotEmpty(owners);
            foreach (BattleCombatantDefinition loaded in owners)
            {
                NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(loaded.NativeAi);
                for (int band = 0; band < 3; band++)
                {
                    Assert.Equal((byte)4, ai.Abilities[16 * band + 1].Command);
                    Assert.Equal((ushort)18, ai.Abilities[16 * band + 1].Id);
                    Assert.Equal((byte)11, ai.Abilities[16 * band + 1].Sequence);
                    Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(ai with { LevelBand = band }, world.BattleResources.NativeActions, formation, originalEnemySlots: true));
                }
            }
        }

        BattleSession battle = world.PrepareBattleEntry(759, 0x33, 0, BattleAtbMode.Normal).Battle;
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.ModelId == 145);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        BattleDiagnosticEnemyAbility selection = new(caster.ModelId, caster.SceneSlot!.Value, caster.NativeAi!.LevelBand, 1, 4, 18, 11, null)
        {
            UseTurnScript = true,
            TurnScriptSha256 = "0a981c8aa133b3a8393a7dcd60492c1b9927b57b5746e7fe7e75889a311cabab"
        };
        TickUntil(battle, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null, "installed entry");
        NativeItemStock[] stockBefore = battle.Capture().NativeItemInventory!;
        BattleDiagnosticEffectDispatch? grenade = null;
        battle.DiagnosticEffectDispatched += receipt =>
        {
            if (receipt.NativeCommand == 4 && receipt.ActionId == 18 && receipt.ActorId == caster.Id)
            {
                grenade = receipt;
            }
        };
        for (int turn = 0; turn < 8 && grenade is null; turn++)
        {
            caster.NativeAtb = caster.NativeAtb! with { Current = caster.NativeAtb!.Maximum };
            int previous = caster.AiTurnCount;
            Assert.True(battle.CanSubmitDiagnosticEnemyAbility(caster.Id, selection));
            battle.SubmitDiagnosticEnemyAbility(caster.Id, selection, 151);
            TickUntil(battle, () => grenade is not null || caster.AiTurnCount > previous && battle.ActiveAction is null && battle.QueuedActions.Count == 0, "original turn or Grenade dispatch");
        }
        BattleDiagnosticEffectDispatch invocation = Assert.IsType<BattleDiagnosticEffectDispatch>(grenade);
        Assert.Equal((byte)1, invocation.NativeAiCallbackStage);
        Assert.Equal((ushort)151, invocation.ExecutedEffect);
        string recipient = Assert.Single(invocation.ContactActorIds);
        Assert.Contains(battle.Combatants, actor => actor.IsPlayer && actor.Id == recipient);
        BattleSession restored = battle.ForkForContinuation();
        bool IsGrenadeDamage(BattleEvent item) => item.Kind == "EffectContact" && item.ActorId == caster.Id && item.TargetId == recipient && item.Message == "Grenade";
        TickUntil(battle, () => battle.Events.Any(IsGrenadeDamage), "installed Grenade contact");
        TickUntil(restored, () => restored.Events.Any(IsGrenadeDamage), "restored installed Grenade contact");
        Assert.True(Assert.Single(battle.Events, IsGrenadeDamage).Amount > 0);
        TickUntil(battle, () => battle.ActiveAction is null && battle.QueuedActions.Count == 0, "installed AI turn retirement");
        TickUntil(restored, () => restored.ActiveAction is null && restored.QueuedActions.Count == 0, "restored installed AI turn retirement");
        BattleCombatant hit = Assert.Single(battle.Combatants, actor => actor.Id == recipient);
        BattleCombatant restoredHit = Assert.Single(restored.Combatants, actor => actor.Id == recipient);
        Assert.Equal((byte)4, hit.LastNativeAction?.Command);
        Assert.Equal((byte)18, hit.LastNativeAction?.ActionId);
        Assert.Equal(hit.LastNativeAction, restoredHit.LastNativeAction);
        Assert.Equal(hit.CurrentHp, restoredHit.CurrentHp);
        Assert.Equal(battle.Events, restored.Events);
        Assert.Equal(stockBefore, battle.Capture().NativeItemInventory!);
        Assert.Equal(stockBefore, restored.Capture().NativeItemInventory!);
    }

    private static void TickUntil(BattleSession battle, Func<bool> complete, string boundary)
    {
        for (int tick = 0; tick < 1600 && !complete(); tick++)
        {
            battle.Tick();
        }
        Assert.True(complete(), $"Battle did not reach {boundary} at frame {battle.Frame} ({battle.Outcome}).");
    }
}
