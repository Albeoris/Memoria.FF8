using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Ui;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class NativeBattleMoogle96PresentationTests
{
    [Fact]
    public void InstalledRecoveryItemUsesParentPowerOnEachJunctionedGuardian()
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_GUARDIAN_RECOVERY_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure a verified installed guardian recovery profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(profile, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        for (int id = 0; id < 4; id++)
        {
            vitals = vitals.AcquireGuardianForce(id);
            if (id < 3 && (vitals.Records[0].Junction.GuardianForces & (1 << id)) == 0)
            {
                vitals = vitals.ToggleGuardianForceJunction(0, id);
            }
        }
        vitals = vitals.TeachGuardianForceAbility(0, 23).SetJunctionAbility(0, 0, 23, true).RebuildParty().Rest();
        for (int id = 0; id < 4; id++)
        {
            var guardian = vitals.GuardianForces[id];
            ushort current = id switch { 0 => 0, 1 => 100, 2 => (ushort)(vitals.Definitions.GuardianForceMaximum(id, guardian) - 1), _ => 75 };
            vitals.GuardianForces[id] = guardian with { HitPoints = current };
        }
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        session.SetCharacterVitals(vitals);
        session.SetEconomy(assets.ReadNewGameEconomy().AddItem(199, 2, out _));
        BattleSession battle = world.PrepareBattleEntry(512, 0, 0, BattleAtbMode.Normal).Battle;
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        Assert.True(battle.ReadDefinition().Tuning.UseSummonItemPowerForGuardianRecovery);
        BattleNativeAction item = Assert.Single(battle.ReadDefinition().NativeActions, action => action is { Command: 4, ActionId: 199 });
        BattleNativeAction child = Assert.Single(battle.ReadDefinition().NativeActions, action => action.Command == 244 && action.ActionId == item.MagicId);
        Assert.Equal((byte)22, item.Power);
        Assert.Equal((byte)5, child.Power);
        Assert.Equal((ushort)96, child.MagicId);
        Assert.Equal(new NativeBattleSummonRecoveryTiming(0, 127, 10, 128, 512, 512), assets.ReadNativeMoogle96Resources().RecoveryTiming);
        BattleGuardianForceVital[] initial = battle.GuardianForces.ToArray();
        NativeBattleGil? gil = battle.Capture().NativeGil;
        const string caster = "party-0";
        for (int tick = 0; tick < 1000 && !battle.CanChoosePlayerCommand(caster); tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.CanChoosePlayerCommand(caster));
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, execute: input => battle.QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId), readPresentationUi: BattleHudTestPresentation.Visible);
        hud.SelectParty(caster);
        int itemCommand = hud.ChoiceLabels.ToList().IndexOf("Item");
        Assert.True(itemCommand >= 0);
        hud.Choose(itemCommand);
        int charm = hud.ChoiceLabels.ToList().FindIndex(label => label.Contains("Moogle Charm", StringComparison.Ordinal));
        Assert.True(charm >= 0);
        hud.Choose(charm);
        Assert.Equal(caster, hud.SelectedTarget?.Id);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(199, Assert.Single(battle.QueuedActions).ActionId);
        BattleSession? restored = null;
        for (int tick = 0; tick < 4096; tick++)
        {
            battle.Tick();
            restored?.Tick();
            if (restored is null && battle.Presentation!.Graphics.OriginalEffect is { Binding.Effect: 96, ReturnedDescriptor: > 0 })
            {
                restored = battle.ForkForContinuation();
            }
            if (restored is not null && battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.Presentation!.Graphics.OriginalEffect is { ReturnedDescriptor: 0 })
            {
                break;
            }
        }
        Assert.NotNull(restored);
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        foreach (BattleGuardianForceVital gf in initial)
        {
            int expected = gf.Id < 3 ? Math.Min(gf.MaximumHitPoints, gf.HitPoints + gf.MaximumHitPoints * 22 / 100) : gf.HitPoints;
            Assert.Equal(expected, battle.GuardianForces.Single(guardian => guardian.Id == gf.Id).HitPoints);
        }
        Assert.Equal(3, battle.Events.Count(entry => entry.Kind == "GuardianForceHealing"));
        Assert.Equal(1, Assert.Single(battle.Items, stock => stock.Id == 199).Count);
        Assert.Equal(gil, battle.Capture().NativeGil);
        Assert.Equal(battle.GuardianForces, restored.GuardianForces);
        Assert.Equal(battle.Items, restored.Items);
        Assert.Equal(battle.Events, restored.Events);
        Assert.Equal((ushort)220, NativeBattleMiniMogRules.RecoverGuardianByPercentage(0, 1000, item.Power));
    }

    [Fact]
    public void EquippedMiniMogRunsMoogleDanceToCompletionAndRestoresDuringTheEffect()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition original = NativeBattleTestDefinitions.CreateGuestLimitDefinition(game, assets, 2, 96, out NativeBattleGraphicsDefinition graphicsResources);
        byte[] pocket = game.ReadNewGamePocketStation().Raw.ToArray();
        pocket[0] = 0x0D;
        pocket[1] = 20;
        BattleCombatantDefinition actor = original.Combatants[0] with { EquipmentIds = [0], NativeCommands = [assets.ReadNativeCommand(38)] };
        uint price = checked((uint)(100 * actor.Level));
        BattleDefinition definition = original with
        {
            Combatants = [actor, original.Combatants[1]],
            GuardianForces = [new(0, 500, 1000)],
            NativeCommandNames = assets.ReadNativeCommandNames(),
            NativeGlobalMessages = assets.ReadNativeGlobalBattleMessages(),
            NativePocketStation = game.ReadNewGamePocketStation() with { Raw = pocket.ToImmutableArray() },
            NativeGil = new(price, 123)
        };
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphicsResources);
        for (int callback = 0; callback < 400 && !battle.CanChoosePlayerCommand("party"); callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.CanChoosePlayerCommand("party"));
        BattleActionDefinition choice = Assert.Single(battle.GetNativePlayerActionChoices("party", false));
        battle.QueueAction("party", "party", choice.Ability, choice.Id);

        BattleSession? restored = null;
        bool completed = false;
        for (int callback = 0; callback < 1024; callback++)
        {
            battle.Tick();
            restored?.Tick();
            if (restored is null && battle.Presentation!.Graphics.OriginalEffect is { Binding.Effect: 96, ReturnedDescriptor: > 0 })
            {
                restored = battle.ForkForContinuation();
            }
            if (restored is not null && battle.ActiveAction is null && battle.Presentation!.Graphics.OriginalEffect is { ReturnedDescriptor: 0 })
            {
                completed = true;
                break;
            }
        }
        Assert.True(completed);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored!.Capture()));
        Assert.Equal(new NativeBattleGil(0, 123), battle.Capture().NativeGil);
        Assert.Equal((ushort)700, Assert.Single(battle.GuardianForces).HitPoints);
        Assert.Single(battle.Events, entry => entry.Kind == "GuardianForceHealing");
    }
}
