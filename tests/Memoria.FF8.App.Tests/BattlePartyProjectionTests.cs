using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

// Installed canonical party records exercise Memoria's projection; native combat-stat parity is not claimed.
public sealed class BattlePartyProjectionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Mug_uses_the_saved_physical_slot_for_smart_attack_and_legacy_restore(bool legacy, bool forcePhysical)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets resources = new(game.GameDirectory);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(game);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals() with { CombatParty = [0, 255, 255] };
        NativeCharacterVital initial = vitals.Records[0];
        int mug = Enumerable.Range(58, 20).First(ability =>
        {
            vitals.Records[0] = initial with { Junction = initial.Junction with { Abilities = (uint)ability } };
            return resources.ReadPlayerNativeCommandSlots(vitals, 0)[0] == 12;
        });
        vitals.Records[0] = initial with { Junction = initial.Junction with { Commands = 0, Abilities = (uint)mug } };
        GameState state = new() { CharacterVitals = vitals, CharacterAppearance = game.ReadNewGameCharacterAppearance() };
        BattleCombatantDefinition actor = Assert.Single(BattlePartyProjection.Create(state, null, catalog, resources)) with { InitialAtb = BattleSession.AtbMaximum };
        Assert.Equal((byte)12, Assert.Single(actor.NativeCommands).Command);
        Assert.Equal(BattleAbility.Attack, Assert.Single(actor.Abilities));
        BattleDefinition definition = new()
        {
            Combatants = [actor, new() { Id = "enemy", Name = "Enemy", MaximumHp = 500, CurrentHp = 500 }],
            MagicVitals = vitals,
            NativeActions = resources.NativeActions.ToArray()
        };
        BattleSession battle = new(definition, BattleAtbMode.Normal);
        if (legacy)
        {
            BattleSnapshot saved = battle.Capture();
            BattleCombatantDefinition old = actor with { NativeCommands = [resources.ReadNativeCommand(1)] };
            saved = saved with { Definition = definition with { Combatants = [old, definition.Combatants[1]] } };
            BattleSnapshot corrected = BattlePartyProjection.RestoreLegacyCommandProjection(saved, resources);
            Assert.Same(saved.Combatants, corrected.Combatants);
            Assert.Same(saved.QueuedActions, corrected.QueuedActions);
            Assert.Equal(JsonSerializer.Serialize(saved.MagicVitals), JsonSerializer.Serialize(corrected.MagicVitals));
            Assert.Same(corrected, BattlePartyProjection.RestoreLegacyCommandProjection(corrected, resources));
            battle = BattleSession.Restore(NativeBattleStorageSnapshots.Capture(corrected));
        }
        Assert.Empty(battle.GetNativePlayerActionChoices(actor.Id, false));
        BattleSmartAttackPreview preview = battle.PreviewSmartAttack(actor.Id, "enemy", forcePhysical);
        Assert.Equal(resources.ReadNativeCommand(12).Name, preview.Name);
        battle.QueueSmartAttack(preview);
        Assert.Equal((byte)12, Assert.Single(battle.QueuedActions).NativeQueuedCommand);
    }

    [Fact]
    public void Every_installed_command_ability_reaches_its_battle_menu_route()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using GameWorld world = CreateInstalledWorld(game);
        BattleAssets resources = world.BattleResources;
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(game);
        const int row = 1;
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals() with { CombatParty = [row, 255, 255] };
        GameState state = new() { CharacterVitals = vitals, CharacterAppearance = game.ReadNewGameCharacterAppearance() };
        BattleDefinition encounter = world.CreateEncounterBattle(512);
        NativeCharacterVital initial = vitals.Records[row];
        for (int index = 0; index < vitals.MenuDefinitions.CommandAbilityCommands.Length; index++)
        {
            byte command = vitals.MenuDefinitions.CommandAbilityCommands[index];
            int reservedAbility = command == 38 ? 20 : 38;
            byte reservedCommand = vitals.MenuDefinitions.CommandAbilityCommands[reservedAbility - 20];
            uint commands = (uint)(20 + index) << (8 * (index % 3)) | (uint)reservedAbility << 24;
            vitals.Records[row] = initial with { Junction = initial.Junction with { Commands = commands } };
            BattleCombatantDefinition actor = Assert.Single(BattlePartyProjection.Create(state, null, catalog, resources));
            Assert.Equal(command, actor.NativeCommandSlots[index % 3 + 1]);
            Assert.DoesNotContain(reservedCommand, actor.NativeCommandSlots);
            Assert.DoesNotContain(actor.NativeCommands, binding => binding.Command == reservedCommand);
            if (command == 0)
            {
                Assert.Equal(BattleAbility.Attack, Assert.Single(actor.Abilities));
                Assert.Equal((byte)1, Assert.Single(actor.NativeCommands).Command);
                continue;
            }
            BattleNativeCommandBinding binding = resources.ReadNativeCommand(command);
            Assert.Contains(binding, actor.NativeCommands);
            BattleAbility ability = command switch
            {
                2 => BattleAbility.Magic,
                3 => BattleAbility.GuardianForce,
                4 => BattleAbility.Item,
                6 => BattleAbility.Draw,
                _ => BattleAbility.NativeCommand
            };
            Assert.Contains(ability, actor.Abilities);
            BattleCombatantDefinition[] targets = encounter.Combatants.Where(member => !member.IsPlayer).ToArray();
            if (command == 27)
            {
                targets = [.. targets, new() { Id = "fallen-ally", Name = "Fallen ally", IsPlayer = true, CurrentHp = 0, NativeStatus0 = 1 }];
            }
            BattleDefinition definition = world.BindExpandedEnemyLevels(encounter with
            {
                Combatants = [actor with { InitialAtb = BattleSession.AtbMaximum }, .. targets]
            });
            BattleSession battle = new(definition, BattleAtbMode.Normal);
            IReadOnlyList<BattleActionDefinition> choices = battle.GetNativePlayerActionChoices(actor.Id, false);
            if (ability != BattleAbility.NativeCommand)
            {
                Assert.Empty(choices);
                continue;
            }
            BattleActionDefinition choice = Assert.Single(choices);
            Assert.Equal(binding.Name, choice.Name);
            Assert.Equal(command, choice.NativeAction!.Command);
            BattleCombatant caster = Assert.Single(battle.Combatants, member => member.Id == actor.Id);
            BattleCombatant? target = battle.Combatants.FirstOrDefault(member => (member.IsPlayer == choice.Allies) && BattleSession.IsValidSelectedActionTarget(caster, choice, member));
            Assert.True(target is not null, $"The installed {binding.Name} command has no target in this fixture.");
            battle.QueueAction(actor.Id, target!.Id, choice.Ability, choice.Id);
            Assert.Equal(command, Assert.Single(battle.QueuedActions, queued => queued.ActorId == actor.Id).NativeQueuedCommand);
        }
    }

    [Theory]
    [InlineData(20, 2, BattleAbility.Magic, 1)]
    [InlineData(30, 28, BattleAbility.NativeCommand, 28 << 16)]
    public void Legacy_fourth_command_is_removed_from_menu_and_retains_queued_and_active_actions(int savedAbility, byte command, BattleAbility ability, int actionId)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using GameWorld world = CreateInstalledWorld(game);
        BattleAssets resources = world.BattleResources;
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(game);
        const int row = 1;
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals() with { CombatParty = [row, 255, 255] };
        NativeCharacterVital initial = vitals.Records[row];
        NativeMagicStock[] inventory = initial.MagicInventory.ToArray();
        inventory[0] = new(1, 4);
        uint savedCommands = (uint)savedAbility << 24;
        vitals.Records[row] = initial with { Junction = initial.Junction with { Commands = savedCommands }, MagicInventory = inventory };
        GameState state = new() { CharacterVitals = vitals, CharacterAppearance = game.ReadNewGameCharacterAppearance() };
        BattleCombatantDefinition current = Assert.Single(BattlePartyProjection.Create(state, null, catalog, resources)) with { InitialAtb = BattleSession.AtbMaximum };
        BattleNativeCommandBinding obsolete = resources.ReadNativeCommand(command);
        BattleCombatantDefinition legacy = current with { Abilities = [.. current.Abilities, ability], NativeCommands = current.NativeCommands.Add(obsolete) };
        BattleDefinition encounter = world.CreateEncounterBattle(512);
        BattleCombatantDefinition[] enemies = encounter.Combatants.Where(member => !member.IsPlayer).ToArray();
        BattleDefinition definition = encounter with
        {
            Combatants = [legacy, .. enemies],
            MagicVitals = vitals
        };
        BattleSession old = EnterInstalledBattle(game, resources, definition, current.Id);
        BattleSession currentMenu = NormalizeAndRestore(old.CaptureForContinuation());
        Assert.True(currentMenu.CanChoosePlayerCommand(current.Id));
        Assert.Throws<InvalidOperationException>(() => currentMenu.QueueAction(current.Id, enemies[0].Id, ability, actionId));
        old.QueueAction(current.Id, enemies[0].Id, ability, actionId);
        BattleSnapshot queued = old.CaptureForContinuation();
        BattleSession restored = NormalizeAndRestore(queued);
        Assert.Equal(JsonSerializer.Serialize(Assert.Single(old.QueuedActions, action => action.ActorId == current.Id)), JsonSerializer.Serialize(Assert.Single(restored.QueuedActions, action => action.ActorId == current.Id)));
        BattleSnapshot suppressed = restored.CaptureForContinuation();
        NativeCharacterVitals rejectedEntry = ClearReservedCommand(suppressed.Definition.MagicVitals!);
        NativeCharacterVitals rejectedLive = ClearReservedCommand(suppressed.MagicVitals!);
        Assert.Throws<InvalidDataException>(() => InstalledBattlePresentation.Restore(suppressed with { Definition = suppressed.Definition with { MagicVitals = rejectedEntry }, MagicVitals = rejectedLive }, game, resources));

        for (int callback = 0; callback < 160 && old.ActiveAction?.ActorId != current.Id; callback++)
        {
            old.Tick();
        }
        Assert.Equal(current.Id, old.ActiveAction?.ActorId);
        BattleSession restoredActive = NormalizeAndRestore(old.CaptureForContinuation());
        Assert.Equal(JsonSerializer.Serialize(old.ActiveAction), JsonSerializer.Serialize(restoredActive.ActiveAction));
        Assert.DoesNotContain(restoredActive.QueuedActions, action => action.ActorId == current.Id);

        BattleCombatantDefinition unrelated = legacy with { NativeCommands = current.NativeCommands.Add(obsolete with { Name = "Unexpected command" }) };
        BattleSnapshot inconsistent = queued with { Definition = queued.Definition with { Combatants = [unrelated, .. queued.Definition.Combatants.Skip(1)] } };
        Assert.Same(inconsistent, BattlePartyProjection.RestoreLegacyCommandProjection(inconsistent, resources));

        NativeCharacterVitals ClearReservedCommand(NativeCharacterVitals source)
        {
            NativeCharacterVitals cleared = source.DeepCopy();
            NativeCharacterVital record = cleared.Records[row];
            cleared.Records[row] = record with { Junction = record.Junction with { Commands = 0 } };
            return cleared;
        }

        BattleSession NormalizeAndRestore(BattleSnapshot snapshot)
        {
            BattleSnapshot corrected = BattlePartyProjection.RestoreLegacyCommandProjection(snapshot, resources);
            BattleDefinition expected = snapshot.Definition with { Combatants = [current, .. snapshot.Definition.Combatants.Skip(1)] };
            GameWorld.ValidateBattleDefinition(expected, corrected.Definition);
            Assert.Equal(savedCommands, corrected.Definition.MagicVitals!.Records[row].Junction.Commands);
            Assert.Equal(savedCommands, corrected.MagicVitals!.Records[row].Junction.Commands);
            Assert.Same(snapshot.QueuedActions, corrected.QueuedActions);
            Assert.Same(snapshot.ActiveAction, corrected.ActiveAction);
            Assert.Same(corrected, BattlePartyProjection.RestoreLegacyCommandProjection(corrected, resources));
            BattleSession session = InstalledBattlePresentation.Restore(corrected, game, resources);
            Assert.DoesNotContain(ability, session.Combatants.Single(actor => actor.IsPlayer).Abilities);
            Assert.Empty(session.GetNativePlayerActionChoices(current.Id, false));
            return session;
        }
    }

    [Fact]
    public void Installed_Squall_Darkside_uses_manual_gunblade_contact_after_cold_restore_and_pays_one_cost()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using GameWorld world = CreateInstalledWorld(game);
        BattleAssets resources = world.BattleResources;
        BattleDefinition encounter = world.CreateEncounterBattle(512);
        BattleCombatantDefinition squall = Assert.Single(encounter.Combatants, member => member.IsPlayer);
        BattleNativeCommandBinding darkside = resources.ReadNativeCommand(28);
        const int darksideAbility = 30;
        const int actionId = 28 << 16;
        NativeCharacterVitals vitals = encounter.MagicVitals!.DeepCopy();
        NativeCharacterVital saved = vitals.Records[0];
        vitals.Records[0] = saved with { Junction = saved.Junction with { Commands = darksideAbility } };
        squall = squall with
        {
            InitialAtb = BattleSession.AtbMaximum,
            Abilities = [BattleAbility.Attack, BattleAbility.NativeCommand],
            NativeCommands = [resources.ReadNativeCommand(1), darkside],
            NativeCommandSlots = [1, 28, 0, 0]
        };
        BattleCombatantDefinition[] enemies = encounter.Combatants.Where(actor => !actor.IsPlayer).ToArray();
        enemies[0] = enemies[0] with { MaximumHp = 1000, CurrentHp = 1000 };
        string targetId = enemies[0].Id;
        BattleSession original = EnterInstalledBattle(game, resources, encounter with { Combatants = [squall, .. enemies], MagicVitals = vitals }, squall.Id);
        original.SetGunbladeMode(BattleGunbladeMode.Manual);
        BattleSession attack = InstalledBattlePresentation.Restore(original.CaptureForContinuation(), game, resources);
        BattleActionDefinition choice = Assert.Single(original.GetNativePlayerActionChoices(squall.Id, false));
        Assert.Equal((byte)10, choice.NativeAction!.AttackType);
        Assert.Equal(actionId, choice.Id);
        original.QueueAction(squall.Id, targetId, BattleAbility.NativeCommand, actionId);
        ReachTriggerWindow(original);
        BattleSnapshot window = original.CaptureForContinuation();
        BattleSession restored = InstalledBattlePresentation.Restore(window, game, resources);
        NativeBattleDamageStages damageStages = window.Definition.NativeDamageStages ?? new(null, null, null, null);
        BattleDefinition unscaled = window.Definition with { NativeDamageStages = damageStages with { DarksideMultiplier = 1 } };
        BattleSession control = InstalledBattlePresentation.Restore(window with { Definition = unscaled }, game, resources);
        Assert.True(restored.GunbladeTriggerWindowOpen);
        Assert.True(control.GunbladeTriggerWindowOpen);
        (int damage, int cost, short timing) = Finish(original);
        Assert.Equal((damage, cost, timing), Finish(restored));
        (int unscaledDamage, int unscaledCost, short unscaledTiming) = Finish(control);
        Assert.True(unscaledDamage > 0);
        Assert.Equal(timing, unscaledTiming);
        Assert.Equal(unscaledDamage * 3, damage);
        Assert.Equal(squall.MaximumHp / 10, cost);
        Assert.Equal(cost, unscaledCost);

        attack.QueueAttack(squall.Id, targetId);
        ReachTriggerWindow(attack);
        (int attackDamage, int attackCost, _) = Finish(attack);
        Assert.True(attackDamage > 0);
        Assert.Equal(0, attackCost);

        static void ReachTriggerWindow(BattleSession battle)
        {
            for (int callback = 0; callback < 600 && !battle.GunbladeTriggerWindowOpen; callback++)
            {
                battle.Tick();
            }
            Assert.True(battle.GunbladeTriggerWindowOpen);
        }

        (int Damage, int Cost, short Timing) Finish(BattleSession battle)
        {
            BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.Id == squall.Id);
            BattleCombatant target = Assert.Single(battle.Combatants, actor => actor.Id == targetId);
            int hpBefore = caster.CurrentHp;
            int targetHpBefore = target.CurrentHp;
            int eventStart = battle.Events.Count;
            Assert.True(battle.TriggerGunblade());
            for (int callback = 0; callback < 600 && battle.ActiveAction is not null; callback++)
            {
                battle.Tick();
            }
            Assert.Null(battle.ActiveAction);
            short timing = battle.Capture().NativeActionScratch?.WeaponSetupMemory?.LastGunbladeTiming ?? 0;
            Assert.True(timing >= 20);
            int damage = Assert.Single(battle.Events.Skip(eventStart), entry => entry is { Kind: "Damage" } && entry.ActorId == squall.Id && entry.TargetId == targetId).Amount;
            Assert.True(target.CurrentHp > 0);
            Assert.Equal(targetHpBefore - target.CurrentHp, damage);
            return (damage, hpBefore - caster.CurrentHp, timing);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    public void Installed_regular_gunblade_attack_publishes_the_original_samples_and_restores_midstream(byte character)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using GameWorld world = CreateInstalledWorld(game, character);
        BattleDefinition encounter = world.CreateEncounterBattle(512);
        NativeLimitProgress limits = Assert.IsType<NativeLimitProgress>(encounter.LimitProgress);
        encounter = encounter with { LimitProgress = limits with { Options978 = (ushort)(limits.Options978!.Value & ~1) } };
        BattleCombatantDefinition caster = Assert.Single(encounter.Combatants, member => member.IsPlayer);
        Assert.Equal(character, caster.ModelId);
        BattleCombatantDefinition[] enemies = encounter.Combatants.Where(actor => !actor.IsPlayer).ToArray();
        enemies[0] = enemies[0] with { MaximumHp = 1000, CurrentHp = 1000 };
        BattleSession original = EnterInstalledBattle(game, world.BattleResources, encounter with { Combatants = [caster with { InitialAtb = BattleSession.AtbMaximum }, .. enemies] }, caster.Id);
        original.SetGunbladeMode(BattleGunbladeMode.Manual);
        BattleSession resumed = original.ForkForContinuation();
        resumed.ResumeVibrationAfterPause();
        resumed.ResumeVibrationAfterPause();
        Assert.Equal(0, resumed.NativeVibrationProcess!.Ports[0].RequestedA);
        BattleSession resumedFork = resumed.ForkForContinuation();
        foreach (byte intensity in new byte[] { 224, 224, 0 })
        {
            resumed.Tick();
            resumedFork.Tick();
            Assert.Equal(intensity, resumed.NativeVibrationProcess!.Ports[0].RequestedA);
            Assert.Equal(resumed.NativeVibrationProcess.Ports[0], resumedFork.NativeVibrationProcess!.Ports[0]);
            Assert.Single(resumed.NativeVibrationProcess.Slots, slot => slot.Generation > 1);
        }

        original.QueueAttack(caster.Id, enemies[0].Id);
        for (int callback = 0; callback < 300 && !original.GunbladeTriggerWindowOpen; callback++)
        {
            original.Tick();
            Assert.Equal(0, original.NativeVibrationProcess!.Ports[0].RequestedA);
        }
        Assert.True(original.GunbladeTriggerWindowOpen);
        BattleSession untouched = original.ForkForContinuation();
        Assert.True(original.TriggerGunblade());
        original.Tick();
        untouched.Tick();
        Assert.Equal(0, untouched.NativeVibrationProcess!.Ports[0].RequestedA);

        byte[] large = [240, 240, 220, 200, 180, 160, 2, 0];
        byte[] small = [192, 214, 214, 142, 70, 0, 0, 0];
        Assert.Equal(new NativeVibrationPort(large[0], small[0], true), original.NativeVibrationProcess!.Ports[0]);
        BattleSession restored = original.ForkForContinuation();
        for (int index = 1; index < large.Length; index++)
        {
            original.Tick();
            restored.Tick();
            NativeVibrationPort sample = new(large[index], small[index], true);
            Assert.Equal(sample, original.NativeVibrationProcess!.Ports[0]);
            Assert.Equal(sample, restored.NativeVibrationProcess!.Ports[0]);
        }
    }

    private static BattleSession EnterInstalledBattle(GameAssets game, BattleAssets resources, BattleDefinition definition, string actorId)
    {
        NativeBattleMusicEntryPreparation music = NativeBattleMusicEntry.Prepare52CE30(checked((ushort)definition.EncounterId!.Value), definition.NativeFlags, new(1, null, null, null, 0, null), 5, -1, NativeGlobalSoundProcess.FromBufferlessColdProcess(), new NativeMusicCatalog(game.GameDirectory).ReadBattleEntryResources());
        definition = definition with { NativeMusicProcess = music.MusicProcess, NativeGlobalSoundProcess = music.SoundProcess };
        BattleSession battle = GameWorld.CreateLiveBattleSession(definition, new GameplayPreferences { AtbMode = BattleAtbMode.TurnBased }, game, resources);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: actorId);
        for (int callback = 0; callback < 600 && (!battle.NativeEntryReady || !battle.CanChoosePlayerCommand(actorId)); callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        Assert.True(battle.CanChoosePlayerCommand(actorId));
        return battle;
    }

    private static GameWorld CreateInstalledWorld(GameAssets game, byte? character = null)
    {
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        if (character is byte row)
        {
            NativeCharacterVital member = vitals.Records[row];
            vitals.Records[row] = member with { MemberFlags = (ushort)(member.MemberFlags | 1) };
            vitals = vitals.WithBattleParty([row], 3);
        }
        GameState state = GameSession.CreateColdProcess().State with
        {
            Scene = SceneKind.Field,
            FieldId = 999,
            CharacterVitals = vitals,
            CharacterAppearance = game.ReadNewGameCharacterAppearance(),
            InputConfiguration = game.ReadNewGameInputConfiguration(),
            Economy = game.ReadNewGameEconomy(),
            BattleVariables = NativeBattleVariableState.CreateNewGame(),
            GlobalRandom = game.ReadNewGameGlobalRandom(),
            NativeBattleMemory = game.ReadColdProcessNativeBattleMemory(),
            PocketStation = game.ReadNewGamePocketStation(),
            LimitProgress = game.ReadNewGameLimitProgress(),
            SavedBattleFlags = game.ReadNewGameSavedBattleFlags(),
            CardInventory = NativeCardInventory.CreateNewGame()
        };
        return new(new GameSession(state), game.GameDirectory, sharedAssets: game);
    }

    [Fact]
    public void Laboratory_uses_current_party_order_names_hp_costume_weapon_and_gf_owners()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        BattleAssets resources = new(directory);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        NativeCharacterAppearance appearance = assets.ReadNewGameCharacterAppearance();
        vitals.Records[0] = vitals.Records[0] with { HitPoints = new NativeHpWord(123, 123), Junction = vitals.Records[0].Junction with { GuardianForces = 3 } };
        vitals = vitals with { CombatParty = [4, 1, 0] };
        Dictionary<int, string> names = new() { [0] = "Custom Squall", [1] = "Custom Rinoa" };

        BattleCombatantDefinition[] party = BattlePartyProjection.Create(new GameState { CharacterVitals = vitals, CharacterAppearance = appearance }, names, catalog, resources);

        Assert.Equal(new[] { 4, 1, 0 }, party.Select(actor => actor.ModelId));
        Assert.Equal(new[] { "Custom Rinoa", catalog.CharacterName(1), "Custom Squall" }, party.Select(actor => actor.Name));
        Assert.Equal(123, party[2].CurrentHp);
        Assert.Equal(vitals.Definitions.CharacterMaximum(vitals.Records[0]), party[2].MaximumHp);
        Assert.Equal(appearance.Records[0].Dress, party[2].Costume);
        Assert.Equal((int)vitals.Records[0].Weapon, party[2].WeaponId);
        Assert.Equal(resources.WeaponDefinitions[vitals.Records[0].Weapon].Name, party[2].WeaponName);
        Assert.Equal(new[] { 0, 1 }, party[2].EquipmentIds);
        Assert.Equal(new byte[] { 4, 1, 0 }, vitals.CombatParty);
    }

    [Fact]
    public void Title_laboratory_uses_the_authentic_new_game_party_without_changing_a_session()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        BattleAssets resources = new(directory);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        NativeCharacterVitals initial = assets.ReadNewGameCharacterVitals();
        GameSession title = new(new GameState());
        GameState before = title.State;

        BattleCombatantDefinition[] party = BattlePartyProjection.CreateNewGame(assets, catalog, resources);

        Assert.Equal(initial.CombatParty.Where(row => row != 255).Select(row => (int)initial.Records[row].CharacterId), party.Select(actor => actor.ModelId));
        Assert.Equal(initial.CombatParty.Where(row => row != 255).Select(row => (int)initial.Records[row].HitPoints.Minimum), party.Select(actor => actor.CurrentHp));
        Assert.Equal("Squall", Assert.Single(party).Name);
        Assert.Same(before, title.State);
        Assert.Null(title.State.CharacterVitals);
    }

    [Fact]
    public void Saved_status_bit7_has_a_battle_owner_and_survives_restore_and_factual_result_capture()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        using BattleAssets resources = new(directory);
        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(assets);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        vitals.Records[0] = vitals.Records[0] with { Status = 0x80 };
        vitals = vitals with { CombatParty = [0, 255, 255] };
        NativeEconomy economy = assets.ReadNewGameEconomy();
        GameSession session = new(new GameState { Scene = SceneKind.Field, FieldId = 999, CharacterVitals = vitals, CharacterAppearance = assets.ReadNewGameCharacterAppearance(), Economy = economy });
        BattleCombatantDefinition party = Assert.Single(BattlePartyProjection.Create(session.State, null, catalog, resources));

        Assert.Equal((ushort)0x80, party.NativeRetainedStatusBits);

        BattleDefinition definition = new() { EncounterId = 512, Combatants = [party, new() { Id = "enemy", Name = "Component enemy", ModelId = 28 }], Items = economy.Items.Where(stock => stock.ItemId > 0 && stock.Count > 0).Select(stock => new BattleStock(stock.ItemId, stock.Count)).ToArray() };
        BattleSession battle = BattleHudTestPresentation.Victory(definition, BattleAtbMode.Normal);
        BattleSession restored = BattleSession.Restore(battle.Capture());
        Assert.Equal((ushort)0x80, restored.Combatants.Single(actor => actor.IsPlayer).NativeRetainedStatusBits);
        using GameWorld world = new(session, directory);
        BattleEncounterOccurrence occurrence = new("retained-status-component", 512, resources.FormationSourceHash(512), SceneKind.Field, 999, 0, new string('A', 64), null);

        BattlePartyResult result = Assert.Single(world.CaptureBattleOutcome(restored, occurrence).Party);

        Assert.Equal((ushort)0x80, result.StatusBefore);
        Assert.Equal((ushort)0x80, result.StatusAfter);
        Assert.Equal((ushort)0x80, session.State.CharacterVitals!.Records[0].Status);
    }

    [Fact]
    public void Laboratory_refreshes_party_after_a_previous_scenario_and_uses_live_battle_hp()
    {
        BattleCombatantDefinition current = new() { Id = "party-4", Name = "Rinoa", ModelId = 4, IsPlayer = true, MaximumHp = 300, CurrentHp = 200, WeaponId = 10, EquipmentIds = [2] };
        BattleDefinition scenario = new() { StageId = 7, Combatants = [new() { Id = "party-0", Name = "Old scenario member", IsPlayer = true }, new() { Id = "enemy-0", Name = "Enemy" }] };
        BattleSession battle = new(new BattleDefinition { Combatants = [current with { CurrentHp = 111 }, scenario.Combatants[1]] }, BattleAtbMode.Normal);

        BattleDefinition refreshed = BattleDebugController.InitializeParty(scenario, [current], battle);

        BattleCombatantDefinition player = Assert.Single(refreshed.Combatants, actor => actor.IsPlayer);
        Assert.Equal("Rinoa", player.Name);
        Assert.Equal(4, player.ModelId);
        Assert.Equal(111, player.CurrentHp);
        Assert.Equal(10, player.WeaponId);
        Assert.Equal(7, refreshed.StageId);
        Assert.Equal("Enemy", Assert.Single(refreshed.Combatants, actor => !actor.IsPlayer).Name);
        player.EquipmentIds[0] = 9;
        Assert.Equal(2, current.EquipmentIds[0]);
        Assert.Equal(200, current.CurrentHp);
        Assert.Equal("Old scenario member", scenario.Combatants[0].Name);
    }
}
