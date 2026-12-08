using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class NativeCommandVariantInstalledTests
{
    [Theory]
    [InlineData(33, 6, "Steal")]
    [InlineData(38, 255, "Deathblow")]
    public void InstalledEquippedCommandRetainsItsActionOnHudAndReopen(int command, int action, string name)
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_COMMAND_VARIANT_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure a verified installed command variant profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(profile!, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0);
        if ((vitals.Records[0].Junction.GuardianForces & 1) == 0)
        {
            vitals = vitals.ToggleGuardianForceJunction(0, 0);
        }
        NativeGuardianForceAbilityExtension extension = Assert.Single(vitals.Definitions.AbilityExtensions, ability => ability.Kind == NativeGuardianForceAbilityKind.Command && ability.Parameter == command);
        vitals = vitals.TeachGuardianForceAbility(0, extension.Ability).SetJunctionAbility(0, 0, extension.Ability, true);

        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        session.SetCharacterVitals(vitals);
        ushort formation = new ushort[] { 512, 515, 516, 89 }.First(id => world.BattleResources.LoadEncounter(id).Slots.Count(slot => slot.Enabled) > 1);
        BattleSession battle = world.PrepareBattleEntry(formation, 0, 0, BattleAtbMode.Normal).Battle;
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        battle.SetGunbladeMode(BattleGunbladeMode.Automatic);
        Assert.Contains(battle.ReadDefinition().NativeCommandVariants!, row => row.Command == command && row.ActionId == action);

        const string caster = "party-0";
        for (int tick = 0; tick < 1000 && !battle.CanChoosePlayerCommand(caster); tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.CanChoosePlayerCommand(caster), $"EntryReady={battle.NativeEntryReady}, party={string.Join(", ", battle.Combatants.Where(actor => actor.IsPlayer).Select(actor => $"{actor.Id}:{actor.CurrentHp}:{actor.Atb}"))}.");
        IReadOnlyList<BattleActionDefinition> choices = battle.GetNativePlayerActionChoices(caster, false, command);
        Assert.True(choices.Count == 1, $"Equipped: {string.Join(", ", battle.Combatants.Single(actor => actor.Id == caster).NativeCommands)}; action: {System.Text.Json.JsonSerializer.Serialize(battle.ReadDefinition().NativeActions.SingleOrDefault(item => item.Command == command && item.ActionId == action))}; theft tables: {string.Join(",", battle.Combatants.Where(actor => !actor.IsPlayer).Select(actor => $"{actor.Id}:{actor.NativeMug?.Rate}"))}.");
        BattleActionDefinition choice = choices[0];
        Assert.Equal(name, choice.Name);
        Assert.Equal((command << 16) | action, choice.Id);
        BattleInput? submitted = null;
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, execute: input =>
        {
            submitted = input;
            battle.QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId);
        }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.SelectParty(caster);
        Assert.Equal(caster, hud.SelectedActor?.Id);
        int index = hud.ChoiceLabels.ToList().IndexOf(name);
        Assert.True(index >= 0);
        hud.Choose(index);
        if (hud.SelectingAction)
        {
            hud.Choose(0);
        }
        Assert.True(hud.SelectingTarget);
        BattleCombatant target = Assert.IsType<BattleCombatant>(hud.SelectedTarget);
        int before = target.CurrentHp;
        hud.Navigate(MenuInput.Confirm);
        Assert.NotNull(submitted);
        Assert.Equal(choice.Id, submitted.ActionId);
        BattleAttackCommand queued = Assert.Single(battle.QueuedActions);
        Assert.Equal((byte)command, queued.NativeQueuedCommand);
        Assert.Equal((ushort)action, queued.NativeAction?.ActionId);
        BattleSession restored = battle.ForkForContinuation();
        BattleSession lostTarget = battle.ForkForContinuation();
        for (int tick = 0; tick < 120 && lostTarget.ActiveAction?.ActorId != caster; tick++)
        {
            lostTarget.Tick();
        }
        Assert.Equal(BattleActionPhase.Windup, lostTarget.ActiveAction?.Phase);
        BattleCombatant expired = lostTarget.Combatants.Single(actor => actor.Id == target.Id);
        expired.CurrentHp = 0;
        expired.NativeStatus0 |= 1;
        for (int tick = 0; tick < 1000; tick++)
        {
            battle.Tick();
            restored.Tick();
            if (battle.QueuedActions.Count == 0 && battle.ActiveAction is null && battle.Events.Any(entry => entry.ActorId == caster && entry.Kind == "EffectContact"))
            {
                break;
            }
        }
        Assert.Contains(battle.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == caster && entry.TargetId == target.Id);
        Assert.Equal(battle.Combatants.Select(actor => actor.CurrentHp), restored.Combatants.Select(actor => actor.CurrentHp));
        Assert.Equal(battle.Events, restored.Events);
        BattleCombatant liveTarget = battle.Combatants.Single(actor => actor.Id == target.Id);
        if (command == 33)
        {
            Assert.Equal(before, liveTarget.CurrentHp);
            Assert.Contains(battle.Events, entry => entry.Kind == "NativeText" && entry.ActorId == caster && entry.TargetId == target.Id);
        }
        Assert.Equal((byte)command, liveTarget.LastNativeAction?.Command);
        Assert.Equal((byte)action, liveTarget.LastNativeAction?.ActionId);

        bool IsCasterContact(BattleEvent entry) => entry.ActorId == caster && entry.Kind == "EffectContact";
        for (int tick = 0; tick < 1000 && !lostTarget.Events.Any(IsCasterContact); tick++)
        {
            lostTarget.Tick();
        }
        BattleEvent replacement = Assert.Single(lostTarget.Events, IsCasterContact);
        Assert.NotEqual(target.Id, replacement.TargetId);
        Assert.Equal(BattleAbility.NativeCommand, replacement.Ability);
        BattleCombatant replacementActor = lostTarget.Combatants.Single(actor => actor.Id == replacement.TargetId);
        Assert.Equal((byte)command, replacementActor.LastNativeAction?.Command);
        Assert.Equal((byte)action, replacementActor.LastNativeAction?.ActionId);
        if (command == 33)
        {
            Assert.Equal(0, replacement.Amount);
        }
    }

    [Fact]
    public void StockBattleCommandRowsRetainTheirOwnOperation()
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        Assert.Null(assets.NativeCommandVariants);
        Assert.Equal((byte)6, assets.ReadNativeCommand(33).ActionId);
        BattleNativeAction action = Assert.Single(assets.NativeActions, item => item.Command == 33 && item.ActionId == 6);
        Assert.Equal((byte)13, action.AttackType);
        Assert.Equal(byte.MaxValue, assets.ReadNativeCommand(38).ActionId);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 3)]
    public void InstalledRepeatedAttackUsesTheEquippedPassiveAndIndependentGunbladeInputs(bool equipped, int casterRow)
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_REPEAT_WEAPON_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure a verified installed repeated-weapon profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(profile!, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0);
        if ((vitals.Records[casterRow].Junction.GuardianForces & 1) == 0)
        {
            vitals = vitals.ToggleGuardianForceJunction(casterRow, 0);
        }
        NativeGuardianForceAbilityExtension extension = Assert.Single(vitals.Definitions.AbilityExtensions, ability => ability.Kind == NativeGuardianForceAbilityKind.Character && ability.Flags == 0x100000);
        vitals = vitals.TeachGuardianForceAbility(0, extension.Ability);
        if (equipped)
        {
            vitals = vitals.SetJunctionAbility(casterRow, 0, extension.Ability, false);
        }
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        session.SetCharacterVitals(vitals with { CombatParty = [0, 3, 255] });
        BattleSession battle = world.PrepareBattleEntry(89, 0, 0, BattleAtbMode.Normal).Battle;
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        battle.SetGunbladeMode(BattleGunbladeMode.Manual);
        Assert.Contains(battle.ReadDefinition().NativeCommandVariants!, row => row.Kind == NativeBattleCommandVariantKind.RepeatedWeaponAttack && row.RequiredAbility == extension.Id);

        string caster = $"party-{casterRow}";
        for (int tick = 0; tick < 1000 && !battle.CanChoosePlayerCommand(caster); tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.CanChoosePlayerCommand(caster));
        if (equipped)
        {
            BattleCombatant actor = battle.Combatants.Single(item => item.Id == caster);
            BattleModel body = world.BattleResources.LoadPlayerForWeapon(actor.ModelId, actor.Costume, actor.WeaponId);
            Assert.True(world.BattleResources.LoadPlayerSequences(actor.ModelId, actor.WeaponId, body).Contains(31), $"Equipped weapon {actor.WeaponId} is missing the selected repeated attack sequence.");
        }
        Assert.Equal(equipped ? extension.Name : null, battle.NativeRepeatedAttackName(caster));
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.SelectParty(caster);
        Assert.Equal(equipped ? extension.Name : "Attack", hud.ChoiceLabels[0]);
        hud.Choose(0);
        BattleCombatant target = Assert.IsType<BattleCombatant>(hud.SelectedTarget);
        hud.Navigate(MenuInput.Confirm);

        int triggers = 0;
        BattleSession? restored = null;
        for (int tick = 0; tick < 1200; tick++)
        {
            if (battle.GunbladeTriggerWindowOpen)
            {
                Assert.True(battle.TriggerGunblade());
                if (restored is not null)
                {
                    Assert.True(restored.GunbladeTriggerWindowOpen);
                    Assert.True(restored.TriggerGunblade());
                }
                triggers++;
            }
            battle.Tick();
            restored?.Tick();
            int contacts = battle.Events.Count(entry => entry.ActorId == caster && entry.Kind == "EffectContact" && entry.TargetId == target.Id);
            if (equipped && contacts == 1 && restored is null)
            {
                restored = battle.ForkForContinuation();
            }
            if (contacts > 0 && battle.ActiveAction is null && battle.QueuedActions.Count == 0)
            {
                break;
            }
        }
        Assert.Equal(casterRow == 0 ? equipped ? 2 : 1 : 0, triggers);
        Assert.Equal(equipped ? 2 : 1, battle.Events.Count(entry => entry.ActorId == caster && entry.Kind == "EffectContact" && entry.TargetId == target.Id));
        if (equipped)
        {
            Assert.NotNull(restored);
            Assert.Equal(battle.Combatants.Select(actor => actor.CurrentHp), restored.Combatants.Select(actor => actor.CurrentHp));
            Assert.Equal(battle.Events, restored.Events);
        }
    }
}
