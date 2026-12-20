using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class AuthoredRosterBattleHostTests
{
    private const string Caster = "party-3";
    private const byte Seed = 4;

    [Theory]
    [InlineData(87, 1)]
    [InlineData(89, 2)]
    [InlineData(91, 3)]
    [InlineData(92, 3)]
    public void Attached_host_runs_the_original_party_and_authored_formation(ushort formation, int partySize)
    {
        BattleTrace observed = Run(formation, partySize);
        Assert.Equal((byte)1, observed.AttackPacket.Command);
        Assert.Equal((byte)6, observed.DrawPacket.Command);
        Assert.True(observed.AttackDamage > 0, string.Join(" | ", observed.Trace));
        Assert.True(observed.DrawAmount > 0);
    }

    [Fact]
    public void Gunblade_routing_keeps_the_zero_contact_in_the_header_and_routes_damage_through_pending_graphics()
    {
        var hosted = RunRoutedGunblade();
        Assert.InRange(hosted.Applied, 1, hosted.Presented);
    }

    [Fact]
    public void Guardian_routing_keeps_the_initial_targets_and_publishes_the_routed_impact()
    {
        var hosted = RunRoutedGuardian();
        Assert.InRange(hosted.Applied, 1, hosted.Presented);
    }

    [Theory]
    [InlineData(329, 52, 326, true)]
    [InlineData(330, 53, 218, false)]
    public void Seifer_original_command_236_uses_the_authored_self_target(ushort action, byte sequence, ushort effect, bool firstTurn)
    {
        var hosted = RunSeiferAction(action, sequence, effect, firstTurn);
        NativeBattleContactHalf contact = Assert.Single(hosted.Contacts);
        if (!firstTurn)
        {
            Assert.Equal(0, contact.PresentedAmount);
            Assert.Equal(0, contact.SavedStatuses4 & 1);
            Assert.Equal(0, hosted.Hp);
            Assert.Equal(1, hosted.Status & 1);
        }
    }

    [Theory]
    [InlineData(2, 0x20000u)]
    [InlineData(3, 0x40000u)]
    public void AbsoluteImmunityReachesTheHudAtEachRepeatedMagicContactAndDoesNotReplayAfterFork(int casts, uint nativeStatus)
    {
        const int spell = 2;
        const string casterId = "party-0";
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        GameplayTuning tuning = session.State.GameplayPreferences.Tuning with { ShowStatusImmunityFeedback = true };
        session.ConfigureGameplayTuning(tuning, tuning);
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) =>
        {
            string?[] messages = definition.NativeGlobalMessages.ToArray();
            messages[122] = "Protected from";
            messages[58] = "Poison";
            return definition with
            {
                Combatants = definition.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { MaximumHpMultiplier = 32, MaximumHp = actor.MaximumHp * 32, CurrentHp = actor.MaximumHp * 32 }).ToArray(),
                NativeActions = definition.NativeActions.Select(Patch).ToArray(),
                ActionDefinitions = definition.ActionDefinitions.Select(action => action.NativeAction is { } native ? action with { NativeAction = Patch(native) } : action).ToArray(),
                NativeGlobalMessages = messages
            };
        });
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            PrepareParty(current, 2);
            NativeCharacterVitals vitals = current.State.CharacterVitals!;
            NativeCharacterVital[] records = vitals.Records.ToArray();
            NativeMagicStock[] inventory = records[0].MagicInventory.ToArray();
            inventory[0] = new(spell, 10);
            int magic = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2);
            records[0] = records[0] with { MagicInventory = inventory, Junction = records[0].Junction with { Commands = checked((uint)(20 + magic)) } };
            current.SetCharacterVitals(vitals with { Records = records });
        }, 89, allies: 3, additionalEnemies: 0);

        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null, "immunity scenario entry");
        Assert.True(battle.ReadDefinition().Tuning.ShowStatusImmunityFeedback);
        Assert.Equal((ushort)2, battle.GetActionDefinition(BattleAbility.Magic, spell)?.NativeAction?.Statuses0);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == casterId);
        BattleCombatant target = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsActive);
        target.MutableNativeStatusResistances[1] = 200;
        caster.NativeStatus1 |= nativeStatus;
        Ready(world, caster);
        ImmutableArray<string> targets = Enumerable.Repeat(target.Id, casts).ToImmutableArray();
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        hud.AdvancePresentation(TimeSpan.Zero);
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: casterId, TargetId: target.Id, Ability: BattleAbility.Magic, ActionId: spell) { MagicTargets = targets });

        TickUntil(world, () => battle.Events.Any(IsFeedback), "first immunity contact");
        BattleEvent first = Assert.Single(battle.Events, IsFeedback);
        Assert.Contains(battle.Events, item => item is { Kind: "EffectDamage", Amount: > 0 } && item.TargetId == target.Id && item.Frame == first.Frame);
        hud.AdvancePresentation(TimeSpan.Zero);
        Assert.Equal("Protected from Poison", hud.BattleMessage);

        BattleSession resumed = battle.ForkForContinuation();
        int resumedStart = resumed.Events.Count;
        BattleHudController resumedHud = new(resumed, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        resumedHud.AdvancePresentation(TimeSpan.Zero);
        Assert.NotEqual(first.Message, resumedHud.BattleMessage);
        for (int tick = 0; tick < 1600 && battle.Events.Count(IsFeedback) < casts; tick++)
        {
            battle.Tick();
            resumed.Tick();
        }

        BattleEvent[] feedback = battle.Events.Where(IsFeedback).ToArray();
        Assert.Equal(casts, feedback.Length);
        Assert.Equal(feedback.Skip(1), resumed.Events.Skip(resumedStart).Where(IsFeedback));
        Assert.All(feedback, message => Assert.Contains(battle.Events, impact => impact is { Kind: "EffectDamage", Amount: > 0 } && impact.TargetId == message.TargetId && impact.Frame == message.Frame));

        static BattleNativeAction Patch(BattleNativeAction action) => action is { Command: 2, ActionId: spell } ? action with { Statuses0 = 2, StatusAttack = 20 } : action;

        static bool IsFeedback(BattleEvent item) => item.Kind == "StatusImmunityFeedback";
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DevourStatusMissUsesOnlyTheEatersSeparatePrimaryContact(bool consumesEnemy)
    {
        const string eaterId = "party-0";
        const int encounter = 528;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        GameplayTuning tuning = session.State.GameplayPreferences.Tuning with { ShowStatusImmunityFeedback = true };
        session.ConfigureGameplayTuning(tuning, tuning);
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) =>
        {
            string?[] messages = definition.NativeGlobalMessages.ToArray();
            messages[122] = "Protected from";
            messages[59] = "Petrify";
            return definition with { NativeGlobalMessages = messages };
        });
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            PrepareParty(current, 2);
            NativeCharacterVitals vitals = current.State.CharacterVitals!;
            NativeCharacterVital[] records = vitals.Records.ToArray();
            int devour = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)7);
            Assert.True(devour >= 0);
            records[0] = records[0] with { Junction = records[0].Junction with { Commands = checked((uint)(20 + devour)) } };
            current.SetCharacterVitals(vitals with { Records = records });
        }, encounter, allies: 3, additionalEnemies: 0);

        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null, "Devour scenario entry");
        BattleNativeAction action = Assert.Single(battle.ReadDefinition().NativeActions, action => action is { Command: 7, AttackType: 19 });
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == eaterId);
        BattleCombatant target = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor is { ModelId: 16, IsActive: true });
        NativeBattleAiDefinition ai = Assert.IsType<NativeBattleAiDefinition>(target.NativeAi);
        Assert.Equal((byte)4, target.NativeSpecial!.DevourEffects[ai.LevelBand]);
        Assert.True(battle.ReadDefinition().NativeDevourEffects[4] is { Effect: 31, Quantity: 0, SavedStatuses: 4 });
        caster.MutableNativeStatusResistances[2] = 200;
        caster.CurrentHp = consumesEnemy ? caster.MaximumHp : 1;
        target.CurrentHp = consumesEnemy ? 1 : target.MaximumHp;
        Ready(world, caster);
        int start = battle.Events.Count;
        NativeBattleContactPacket? child = null;
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: eaterId, TargetId: target.Id, Ability: BattleAbility.NativeCommand, ActionId: (action.Command << 16) | action.ActionId));

        TickUntil(world, () =>
        {
            NativeBattleActionPacketsState packets = battle.Presentation!.ActionPackets;
            foreach (var header in packets.PublishedHeaders().Where(header => header.Slot is { Command: 0, Action: 10 }))
            {
                child = Assert.Single(packets.ReadHeaderContacts(header.Reference));
            }
            return Completed(battle, start, eaterId);
        }, "Devour scenario completion");

        BattleEvent[] feedback = battle.Events.Skip(start).Where(item => item.Kind == "StatusImmunityFeedback").ToArray();
        if (consumesEnemy)
        {
            BattleEvent message = Assert.Single(feedback);
            Assert.Equal("Protected from Petrify", message.Message);
            Assert.Equal(eaterId, message.TargetId);
            Assert.NotNull(child);
            Assert.Equal(battle.ReadPresentationModelOwner(eaterId), child.Primary.Recipient);
            Assert.Equal(4, child.Primary.HitFlags & 4);
            Assert.Equal((byte)2, child.Primary.ImmuneStatusIndex);
            Assert.Contains(battle.Events.Skip(start), item => item.Kind == "EffectContact" && item.TargetId == eaterId && item.Frame == message.Frame);
            Assert.DoesNotContain(battle.Events.Skip(start), item => item.Kind == "EffectContact" && item.TargetId == target.Id && item.Frame == message.Frame);
        }
        else
        {
            Assert.Null(child);
            Assert.Empty(feedback);
            Assert.Contains(battle.Events.Skip(start), item => item.Kind == "Miss" && item.TargetId == target.Id);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void MultiItemMenuUsesOrdinaryItemReservationsAndRestoresPendingSelections(int picks)
    {
        const string casterId = "party-0";
        const int potion = 1;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        GameplayTuning tuning = session.State.GameplayPreferences.Tuning with { MultiItemCommand = 13 };
        session.ConfigureGameplayTuning(tuning, tuning);
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) =>
        {
            NativeItemStock[] inventory = Enumerable.Repeat(new NativeItemStock(0, 0), definition.NativeItemInventory!.Length).ToArray();
            inventory[0] = new(potion, 2);
            inventory[1] = new(2, 1);
            return definition with
            {
                Combatants = definition.Combatants.Select(actor => actor.Id == casterId
                    ? actor with { NativeCommands = actor.NativeCommands.Add(new(13, "W-Item", 0x82, 0)) }
                    : actor).ToArray(),
                NativeItemInventory = inventory
            };
        });
        ExpandedBattleInstalledEntry.Prepare(world, session, current => PrepareParty(current, 2), 89, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null, "multi-item scenario entry");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == casterId);
        BattleCombatant ally = battle.Combatants.Single(actor => actor.IsPlayer && actor.IsActive && actor.Id != casterId);
        caster.CurrentHp = 10;
        ally.CurrentHp = 11;
        Ready(world, caster);
        Assert.True(battle.HasNativeMultiItemCommand(caster.Id, 13));
        Assert.False(battle.HasNativeMultiItemCommand(ally.Id, 13));
        BattleInput insufficient = new(BattleInputKind.Action, ActorId: casterId, TargetId: caster.Id, Ability: BattleAbility.Item, ActionId: 2)
        {
            MultiItem = new(13, [new(2, caster.Id), new(2, ally.Id)])
        };
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction(insufficient));
        Assert.Equal(1, battle.Items.Single(stock => stock.Id == 2).Count);
        Assert.Empty(battle.QueuedActions);

        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, execute: input => world.ApplyBattleInput(input), readPresentationUi: BattleHudTestPresentation.Visible);
        hud.SelectParty(casterId);
        int multiItem = hud.ChoiceLabels.ToList().IndexOf("W-Item");
        Assert.True(multiItem >= 0);
        hud.Choose(multiItem);
        Assert.Equal(new[] { "Single", "Double" }, hud.ChoiceLabels);
        hud.Choose(picks - 1);
        hud.Choose(hud.ActionChoices.ToList().FindIndex(action => action.Id == potion));
        Assert.True(hud.SelectingTarget);
        hud.SelectTarget(casterId, confirm: true);
        if (picks == 2)
        {
            Assert.Equal(2, battle.Items.Single(stock => stock.Id == potion).Count);
            Assert.Empty(battle.QueuedActions);
            Assert.False(hud.SelectingTarget);
            Assert.Equal("1", hud.ChoiceValue(Assert.Single(hud.ActionChoices, action => action.Id == potion)));
            hud.Navigate(MenuInput.Cancel);
            Assert.Equal(2, battle.Items.Single(stock => stock.Id == potion).Count);
            Assert.Empty(battle.QueuedActions);
            hud.Choose(hud.ActionChoices.ToList().FindIndex(action => action.Id == potion));
            hud.SelectTarget(casterId, confirm: true);
            hud.Choose(hud.ActionChoices.ToList().FindIndex(action => action.Id == potion));
            hud.SelectTarget(ally.Id, confirm: true);
        }

        BattleAttackCommand first = Assert.Single(battle.QueuedActions);
        Assert.Equal(BattleAbility.Item, first.Ability);
        Assert.Equal((byte)4, first.NativeQueuedCommand);
        Assert.Equal(picks == 2 ? ally.Id : null, first.NativeItemFollowup?.TargetId);
        Assert.Equal(2 - picks, battle.Items.Where(stock => stock.Id == potion).Sum(stock => stock.Count));
        BattleSession restored = battle.ForkForContinuation();
        int start = battle.Events.Count;
        for (int callback = 0; callback < 1600 && (!Completed(battle, start, casterId) || battle.QueuedActions.Any(action => action.ActorId == casterId) || battle.ActiveAction is { ActorId: casterId }); callback++)
        {
            battle.Tick();
            restored.Tick();
        }

        BattleEvent[] healing = battle.Events.Skip(start).Where(item => item is { Kind: "EffectHealing", ActorId: casterId }).ToArray();
        Assert.Equal(picks == 2 ? new[] { casterId, ally.Id } : [casterId], healing.Select(item => item.TargetId));
        Assert.Equal(healing, restored.Events.Skip(start).Where(item => item is { Kind: "EffectHealing", ActorId: casterId }));
        if (picks == 2)
        {
            Assert.Contains(battle.Events.Skip(start), item => item is { Kind: "ActionComplete", ActorId: casterId } &&
                item.Frame >= healing[0].Frame && item.Frame < healing[1].Frame);
        }
        Assert.Equal(2 - picks, battle.Items.Where(stock => stock.Id == potion).Sum(stock => stock.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SplitMultiItemLetsTheNativeCounterActBeforeTheSecondPick(bool defeatsCaster)
    {
        const string casterId = "party-0";
        const int potion = 1;
        const int flareStone = 27;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        GameplayTuning tuning = session.State.GameplayPreferences.Tuning with { MultiItemCommand = 13 };
        session.ConfigureGameplayTuning(tuning, tuning);
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) =>
        {
            NativeItemStock[] inventory = Enumerable.Repeat(new NativeItemStock(0, 0), definition.NativeItemInventory!.Length).ToArray();
            inventory[0] = new(flareStone, 1);
            inventory[1] = new(potion, 1);
            return definition with
            {
                Combatants = definition.Combatants.Select(actor => actor.Id == casterId
                    ? actor with { NativeCommands = actor.NativeCommands.Add(new(13, "W-Item", 0x82, 0)) }
                    : actor.Id == "enemy-0" ? WithCounter(actor) : actor).ToArray(),
                NativeItemInventory = inventory
            };
        });
        ExpandedBattleInstalledEntry.Prepare(world, session, current => PrepareParty(current, 2), 89, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null, "split multi-item scenario entry");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == casterId);
        BattleCombatant target = battle.Combatants.Single(actor => actor.Id == "enemy-0");
        Assert.Equal(new byte[] { 4, 203, 12, 0, 0 }, target.NativeAi!.Scripts[2]);
        Assert.True(target.MaximumHp > 1000, $"Target {target.Id} has {target.MaximumHp} maximum HP.");
        caster.CurrentHp = defeatsCaster ? 1 : caster.MaximumHp;
        Ready(world, caster);
        int start = battle.Events.Count;
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: casterId, TargetId: target.Id, Ability: BattleAbility.Item, ActionId: flareStone)
        {
            MultiItem = new(13, [new(flareStone, target.Id), new(potion, caster.Id)])
        });

        TickUntil(world, () => battle.Events.Skip(start).Any(item => item is { Kind: "EffectDamage", ActorId: casterId }), "first item impact");
        Assert.True(target.IsAlive, $"Target {target.Id} fell to the first item.");
        BattleSession resumed = battle.ForkForContinuation();
        for (int callback = 0; callback < 1600 && (!battle.Events.Skip(start).Any(item => item is { Kind: "EffectDamage", ActorId: "enemy-0", TargetId: casterId }) ||
            battle.ActiveAction is not null || battle.QueuedActions.Count != 0); callback++)
        {
            battle.Tick();
            resumed.Tick();
        }

        BattleEvent first = Assert.Single(battle.Events.Skip(start), item => item is { Kind: "EffectDamage", ActorId: casterId });
        BattleEvent[] counters = battle.Events.Skip(start).Where(item => item is { Kind: "EffectDamage", ActorId: "enemy-0", TargetId: casterId }).ToArray();
        Assert.True(counters.Length == 1, string.Join(" | ", battle.Events.Skip(start).Where(item => !item.Kind.Contains("Sound", StringComparison.Ordinal)).TakeLast(26)
            .Select(item => $"{item.Frame} {item.Kind} {item.ActorId} -> {item.TargetId} {item.Message}")));
        BattleEvent counter = counters[0];
        Assert.True(counter.Frame > first.Frame);
        Assert.DoesNotContain(battle.Items, stock => stock.Id == flareStone);
        BattleEvent[] healing = battle.Events.Skip(start).Where(item => item is { Kind: "EffectHealing", ActorId: casterId }).ToArray();
        if (defeatsCaster)
        {
            Assert.False(caster.IsAlive);
            Assert.Empty(healing);
            Assert.Equal(1, battle.Items.Single(stock => stock.Id == potion).Count);
        }
        else
        {
            Assert.True(Assert.Single(healing).Frame > counter.Frame);
            Assert.DoesNotContain(battle.Items, stock => stock.Id == potion);
        }
        Assert.Equal(battle.Items, resumed.Items);
        Assert.Equal(caster.CurrentHp, resumed.Combatants.Single(actor => actor.Id == casterId).CurrentHp);

        static BattleCombatantDefinition WithCounter(BattleCombatantDefinition actor)
        {
            NativeBattleAiDefinition native = actor.NativeAi ?? throw new InvalidDataException("The selected enemy requires native AI.");
            byte[][] scripts = native.Scripts.ToArray();
            scripts[2] = [4, 203, 12, 0, 0];
            return actor with
            {
                MaximumHpMultiplier = 32,
                MaximumHp = actor.MaximumHp * 32,
                CurrentHp = actor.MaximumHp * 32,
                NativeAi = native with { Scripts = scripts }
            };
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void TargetlessFirstMultiItemPickPreservesOnlyTheRemainingReservation(bool enabled, bool invalidSecond)
    {
        const string casterId = "party-0";
        const int protectiveItem = 18;
        const int potion = 1;
        int secondItem = invalidSecond ? protectiveItem : potion;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        GameplayTuning tuning = session.State.GameplayPreferences.Tuning with { MultiItemCommand = 13, PresentTargetlessActionFailure = enabled };
        session.ConfigureGameplayTuning(tuning, tuning);
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) =>
        {
            NativeItemStock[] inventory = Enumerable.Repeat(new NativeItemStock(0, 0), definition.NativeItemInventory!.Length).ToArray();
            inventory[0] = new(protectiveItem, invalidSecond ? (byte)2 : (byte)1);
            if (!invalidSecond)
            {
                inventory[1] = new(potion, 1);
            }
            return definition with
            {
                Combatants = definition.Combatants.Select(actor => actor.Id == casterId
                    ? actor with { NativeCommands = actor.NativeCommands.Add(new(13, "W-Item", 0x82, 0)) }
                    : actor).ToArray(),
                NativeItemInventory = inventory
            };
        });
        ExpandedBattleInstalledEntry.Prepare(world, session, current => PrepareParty(current, 2), 89, allies: 3, additionalEnemies: 0);
        world.ConfigureGameplayPreferences(session.State.GameplayPreferences with { InvincibilityOncePerBattle = true });
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null, "targetless multi-item scenario entry");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == casterId);
        BattleCombatant firstTarget = battle.Combatants.Single(actor => actor.IsPlayer && actor.IsActive && actor.Id != casterId);
        caster.CurrentHp = 11;
        Ready(world, caster);
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: casterId, TargetId: firstTarget.Id, Ability: BattleAbility.Item, ActionId: protectiveItem)
        {
            MultiItem = new(13, [new(protectiveItem, firstTarget.Id), new(secondItem, casterId)])
        });
        BattleAttackCommand queued = Assert.Single(battle.QueuedActions);
        Assert.Equal(secondItem, queued.NativeItemFollowup?.ItemId);
        Assert.Empty(battle.Items);

        firstTarget.ReceivedInvincibility = true;
        BattleActionDefinition protective = Assert.IsType<BattleActionDefinition>(battle.GetActionDefinition(BattleAbility.Item, protectiveItem));
        Assert.True(battle.TreatsAsInvincibilityItem(protective));
        Assert.False(battle.CanReceiveInvincibility(firstTarget, protective.NativeAction!));
        if (invalidSecond)
        {
            caster.ReceivedInvincibility = true;
            Assert.False(battle.CanReceiveInvincibility(caster, protective.NativeAction!));
            Assert.Equal(queued.ReservedNativeItemSlot, queued.NativeItemFollowup?.InventorySlot);
        }
        int start = battle.Events.Count;
        BattleSession beforeDispatch = battle.ForkForContinuation();
        Assert.False(beforeDispatch.CanReceiveInvincibility(beforeDispatch.Combatants.Single(actor => actor.Id == firstTarget.Id), protective.NativeAction!));
        BattleModelOwner owner = battle.ReadPresentationModelOwner(casterId);
        NativeBattleActionHeaderSlot? failure = null;
        NativeBattleActionHeaderSlot? restoredFailure = null;
        TickUntil(world, () =>
        {
            failure ??= FindFailure(battle, owner);
            if (!AtReservationBoundary(battle))
            {
                beforeDispatch.Tick();
                restoredFailure ??= FindFailure(beforeDispatch, owner);
            }
            return AtReservationBoundary(battle);
        }, "first item reservation release");
        Assert.True(AtReservationBoundary(beforeDispatch));
        Assert.Equal(battle.Items, beforeDispatch.Items);
        Assert.Equal(failure, restoredFailure);
        Assert.DoesNotContain(battle.Events.Skip(start), entry => entry is { Kind: "EffectContact" or "NativeText", ActorId: casterId });

        if (!enabled)
        {
            Assert.Null(failure);
            Assert.Equal(1, Stock(battle, protectiveItem));
            Assert.Equal(1, Stock(battle, potion));
            Assert.Equal(11, caster.CurrentHp);
            return;
        }

        NativeBattleActionHeaderSlot failed = Assert.IsType<NativeBattleActionHeaderSlot>(failure);
        Assert.Equal((byte)10, failed.Sequence);
        Assert.Equal((ushort)9, failed.Action);
        Assert.Equal((ushort)0, failed.Effect);
        Assert.Equal(0, failed.ReadContactCount());
        Assert.Null(failed.Data);
        Assert.Null(failed.PresentationData);
        BattleAttackCommand remaining = Assert.Single(battle.QueuedActions);
        Assert.Equal(casterId, remaining.TargetId);
        Assert.Equal(queued.NativeItemFollowup?.InventorySlot, remaining.ReservedNativeItemSlot);
        Assert.Equal(1, Stock(battle, protectiveItem));
        Assert.Equal(0, Stock(battle, potion));
        BattleSession betweenItems = battle.ForkForContinuation();
        TickUntil(world, () =>
        {
            if (battle.QueuedActions.Count == 0 && battle.ActiveAction is null)
            {
                return true;
            }
            beforeDispatch.Tick();
            betweenItems.Tick();
            return false;
        }, "remaining item settlement");

        Assert.Equal(invalidSecond ? 2 : 1, Stock(battle, protectiveItem));
        Assert.Equal(0, Stock(battle, potion));
        BattleEvent[] healing = battle.Events.Skip(start).Where(entry => entry is { Kind: "EffectHealing", ActorId: casterId }).ToArray();
        if (invalidSecond)
        {
            Assert.Empty(healing);
            Assert.Equal(11, caster.CurrentHp);
        }
        else
        {
            Assert.Equal(casterId, Assert.Single(healing).TargetId);
            Assert.True(caster.CurrentHp > 11);
        }
        foreach (BattleSession resumed in new[] { beforeDispatch, betweenItems })
        {
            Assert.Empty(resumed.QueuedActions);
            Assert.Null(resumed.ActiveAction);
            Assert.Equal(battle.Items, resumed.Items);
            Assert.Equal(caster.CurrentHp, resumed.Combatants.Single(actor => actor.Id == casterId).CurrentHp);
            Assert.Equal(battle.Events.Skip(start), resumed.Events.Skip(start));
        }

        bool AtReservationBoundary(BattleSession current) => current.ActiveAction is null &&
            (enabled ? current.QueuedActions is [var next] && next.NativeItemFollowup is null && next.ReservedNativeItemSlot is not null : current.QueuedActions.Count == 0);

        static int Stock(BattleSession current, int item) => current.Items.Where(stock => stock.Id == item).Sum(stock => stock.Count);

        static NativeBattleActionHeaderSlot? FindFailure(BattleSession current, BattleModelOwner owner) =>
            current.Presentation!.ActionPackets.PublishedHeaders().Select(entry => entry.Slot).FirstOrDefault(slot => slot.Source == owner && slot.Command == 0);
    }

    [Fact]
    public void MultiItemBehaviorChangesOnlyTheAbilityFingerprintsWithAnActualCommandBinding()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeCharacterVitals stock = game.ReadNewGameCharacterVitals();
        NativeRefinementDefinitions refinement = game.ReadNativeRefinementDefinitions();
        NativeMenuRules rules = NativeMenuRules.Original;
        GameplayTuning multiItem = new() { MultiItemCommand = 13 };
        NativeCharacterVitals baseline = GameplaySaveGuardianForceDefinitions.BindAbilityBehavior(stock, refinement, rules, new());
        NativeCharacterVitals unbound = GameplaySaveGuardianForceDefinitions.BindAbilityBehavior(stock, refinement, rules, multiItem);
        Assert.Equal(baseline.MenuDefinitions.AbilityBehaviorFingerprints.OrderBy(pair => pair.Key), unbound.MenuDefinitions.AbilityBehaviorFingerprints.OrderBy(pair => pair.Key));

        NativeGuardianForceMenuDefinitions menu = stock.MenuDefinitions with
        {
            CommandAbilityCommands = stock.MenuDefinitions.CommandAbilityCommands.SetItem(4, 13),
            Extensions = [new("fixture/w-item", 128, NativeGuardianForceAbilityKind.Command, 250, 13, 0, 0, "W-Item", null)]
        };
        NativeCharacterVitals bound = GameplaySaveGuardianForceDefinitions.BindAbilityBehavior(stock with { MenuDefinitions = menu }, refinement, rules, multiItem);
        var fingerprints = bound.MenuDefinitions.AbilityBehaviorFingerprints;
        Assert.Equal(new[] { 24, 128 }, fingerprints.Keys.Except(baseline.MenuDefinitions.AbilityBehaviorFingerprints.Keys).Order());
        Assert.Equal(fingerprints[24], fingerprints[128]);
        Assert.Equal(baseline.MenuDefinitions.AbilityBehaviorFingerprints.OrderBy(pair => pair.Key), fingerprints.Where(pair => pair.Key is not (24 or 128)).OrderBy(pair => pair.Key));
    }

    private static (NativeBattleContactHalf[] Contacts, byte[] Random, int Hp, ushort Status) RunSeiferAction(ushort action, byte sequence, ushort effect, bool firstTurn)
    {
        const ushort formation = 795;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game);
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            if (firstTurn)
            {
                PrepareParty(current, 1);
                current.SetNativeOdin();
            }
            else
            {
                DiagnosticBattlePreparation preparation = new([new(0, true)], [new(0, 0, [], [0]) { MagicCommand = new(0, 20), HitPoints = 486, Level = 7 }], true);
                current.SetCharacterVitals(GameWorld.PrepareDiagnosticCharacters(current.State.CharacterVitals!, preparation, game.ReadNativeBattleExperienceDefinition()).Vitals);
            }
        }, formation, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.Normal, NativeSeed: firstTurn ? Seed : (byte)0));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant seifer = Assert.Single(battle.Combatants, actor => actor is { IsPlayer: false, ModelId: 128 });
        BattleCombatant companion = Assert.Single(battle.Combatants, actor => actor is { IsPlayer: false, ModelId: 82 });
        Assert.True(companion.Suspended);
        Assert.Equal(3, seifer.NativeActorIndex);
        Assert.Equal(4, companion.NativeActorIndex);
        BattleModelOwner caster = battle.ReadPresentationModelOwner(seifer.Id);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        Assert.Equal(firstTurn ? 2 : 0, battle.ReadDefinition().NativeSavedBattleFlags.GetValueOrDefault() & 2);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: seifer.Id);
        TickUntil(world, () => battle.NativeEntryReady && !seifer.IsBusy, "Seifer entry");
        NativeBattleAiDefinition ai = battle.GetCombatantDefinition(seifer.Id).NativeAi!;
        int slot = firstTurn ? 1 : 2;
        int pc = firstTurn ? 31 : 66;
        Assert.Equal(new byte[] { 4, 200, 12, checked((byte)slot) }, ai.Scripts[1].AsSpan(pc, 4).ToArray());
        BattleDiagnosticEnemyAbility selection = new(128, 0, ai.LevelBand, firstTurn ? -1 : slot, 236, action, sequence, firstTurn ? null : (byte)200)
        {
            UseTurnScript = firstTurn,
            TurnScriptSha256 = firstTurn ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ai.Scripts[1])) : null
        };
        seifer.Atb = BattleSession.AtbMaximum;
        TickUntil(world, () => battle.CanSubmitDiagnosticEnemyAbility(seifer.Id, selection), "original Seifer turn readiness");
        Assert.Equal(0, seifer.AiTurnCount);
        int eventStart = battle.Events.Count;
        battle.SubmitDiagnosticEnemyAbility(seifer.Id, selection, effect);
        NativeBattleContactHalf[]? contacts = null;
        BattleActionHeaderReference? actionHeader = null;
        HashSet<string> trace = [];
        bool entered = false;
        bool retired = false;
        HashSet<BattleActionHeaderReference> deathCallbacks = [];
        int textureOffset = game.Resources.Source.Edition == GameDataEdition.Remastered ? 0x60000 : 0x14800;
        bool checkedOpening = false;
        for (int frame = 0; frame < 1500 && !retired && world.Battle is not null; frame++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            NativeBattleActionPacketsState packets = process.ActionPackets;
            foreach (var (reference, header) in packets.PublishedHeaders())
            {
                trace.Add($"header {header.Command}/{header.Action}/{header.Sequence}/{header.Effect}");
                if (header.Command == 236 && header.Action == action)
                {
                    Assert.Equal(firstTurn ? 1 : 0, seifer.AiTurnCount);
                    Assert.Equal(sequence, header.Sequence);
                    Assert.Equal(caster, header.Source);
                    contacts = packets.ReadHeaderContacts(reference).Select(packet => packet.Primary).ToArray();
                    Assert.Equal(caster, Assert.Single(contacts).Recipient);
                    actionHeader = reference;
                }
                if (!firstTurn && header is { Command: 8, Action: 341 } && header.Source == caster)
                {
                    deathCallbacks.Add(reference);
                }
            }
            NativeBattleGraphicsState graphics = process.Graphics;
            if (graphics.OriginalEffect is { Parameters: { } parameters } native)
            {
                trace.Add($"effect {native.RequestedEffect}/{packets.ReadHeader(parameters.Header).Action}");
                entered |= actionHeader == parameters.Header && native.RequestedEffect == effect;
                if (firstTurn && !checkedOpening && native.RequestedEffect == effect && native.Pools.SelectMany(pool => pool.Slots).Any(task => task.Callback == NativeBattleEffect326Profile.MainCallback && (task.Flags & 1) != 0 && task.ReadWord(12) == 13))
                {
                    CheckSeiferOpeningUpload(battle, game.ReadNativeEffect326Resources(), textureOffset);
                    checkedOpening = true;
                }
            }
            retired = entered && (firstTurn || deathCallbacks.Count != 0) && Completed(battle, eventStart, seifer.Id) &&
                battle.ActiveAction is null && !process.HasActiveAction;
        }
        Assert.True(retired, $"Seifer turn {seifer.AiTurnCount}: {string.Join(", ", trace)}");
        if (firstTurn)
        {
            Assert.True(checkedOpening);
            ImmutableArray<byte> sharedTexture = game.ReadNativeCommonEffectTexture().Data;
            AssertUploadedTim(process.Memory, textureOffset, sharedTexture);
            Assert.True(seifer.IsAlive);
        }
        else
        {
            Assert.Single(deathCallbacks);
            Assert.Single(battle.EnemyDefeats, defeat => defeat.AllocationId == seifer.Id);
        }
        return (contacts!, battle.Capture().Random!.Indexes.ToArray(), seifer.CurrentHp, seifer.NativeStatus0);
    }

    private static void CheckSeiferOpeningUpload(BattleSession battle, NativeBattleEffect326Resources resources, int textureOffset)
    {
        BattleSession continuation = battle.ForkForContinuation();
        BattlePresentationProcess process = continuation.Presentation!;
        ImmutableArray<byte> tim = resources.File(737).Data;
        Assert.Equal(tim.AsSpan(), process.Memory.Arena!.Read(textureOffset, tim.Length));
        continuation.Tick();
        NativeBattleEffectMemory memory = process.Memory;
        Assert.Equal(resources.MainModel.Bytes.AsSpan(), memory.Arena!.Read(0, resources.MainModel.Bytes.Length));
        AssertUploadedTim(memory, textureOffset, tim);
    }

    private static void AssertUploadedTim(NativeBattleEffectMemory memory, int offset, ImmutableArray<byte> tim)
    {
        Assert.Equal(tim.AsSpan(), memory.Arena!.Read(offset, tim.Length));
        NativeBattleEffectTextureDrain expected = NativeBattleEffectTextureState.FromColdProcess().EnqueueTim505E30(new("expected", tim)).State.Drain505D20();
        Assert.Equal(2, expected.Uploads.Length);
        foreach (NativeBattleEffectVramUpload upload in expected.Uploads)
        {
            byte[] row = new byte[upload.Width * 2];
            for (int y = 0; y < upload.Height; y++)
            {
                memory.Textures!.ReadVramInto(2 * ((upload.Y + y) * 1024 + upload.X), row);
                Assert.Equal(upload.Bytes.AsSpan(y * row.Length, row.Length), row);
            }
        }
    }

    [Theory]
    [InlineData(2, 0x20000u)]
    [InlineData(3, 0x40000u)]
    public void Player_repeat_Fire_owns_one_native_graphics_group_and_spends_only_casts(int casts, uint nativeStatus)
    {
        var hosted = RunPlayerRepeatMagic(casts, nativeStatus);
        Assert.Equal(casts, hosted.Damage.Length);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Player_repeat_Fire_publishes_reflectors_in_one_stock_free_secondary_group(int reflectionMask)
    {
        var hosted = RunPlayerRepeatMagic(2, 0x20000, reflectionMask);
        (string? Target, int Amount)[] reflectedDamage = reflectionMask == 3 ? [("party-3", 108), ("party-0", 102)] : [("party-0", 108)];
        Assert.Equal(reflectedDamage, hosted.Damage.Where(hit => hit.Target?.StartsWith("party-", StringComparison.Ordinal) == true));
    }

    [Theory]
    [InlineData(2, 0x20000u, 0)]
    [InlineData(3, 0x40000u, 0)]
    [InlineData(2, 0x20000u, 1)]
    [InlineData(2, 0x20000u, 3)]
    public void Player_repeat_Fira_consumes_each_contiguous_direct_and_reflected_occurrence(int casts, uint nativeStatus, int reflectionMask)
    {
        const int fira = 2;
        var hosted = RunPlayerRepeatMagic(casts, nativeStatus, reflectionMask, fira);
        Assert.NotEmpty(hosted.Contacts);
    }

    [Fact]
    public void Player_repeat_Fira_rechecks_Triple_before_dispatch_and_retires_the_first_header()
    {
        const int fira = 2;
        var hosted = RunPlayerRepeatMagic(3, 0x40000, spell: fira, loseRepeatStatus: true);
        Assert.Single(hosted.Damage);
    }

    [Fact]
    public void Player_repeat_Esuna_publishes_its_reflected_cure_contacts()
    {
        const int esuna = 27;
        var hosted = RunPlayerRepeatMagic(2, 0x20000, reflectionMask: 3, spell: esuna);
        Assert.Equal(2, hosted.Reflections.Length);
    }

    [Fact]
    public void Player_repeat_Full_cure_heals_both_targets_and_presents_the_first_header()
    {
        const int fullCure = 51;
        var hosted = RunPlayerRepeatMagic(2, 0x20000, spell: fullCure, firstHeaderHealing: true);
        Assert.Equal(2, hosted.Contacts.Length);
    }

    private static (NativeBattleContactHalf[] Contacts, NativeBattleContactHalf[] Reflections, (string? Target, int Amount)[] Damage, byte[] Random) RunPlayerRepeatMagic(int casts, uint nativeStatus, int reflectionMask = 0, int spell = 1, bool firstHeaderHealing = false, bool loseRepeatStatus = false)
    {
        const string casterId = "party-0";
        const int firstInjuredHp = 23;
        const int secondInjuredHp = 31;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) => definition with
        {
            Combatants = definition.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { MaximumHpMultiplier = 32, MaximumHp = actor.MaximumHp * 32, CurrentHp = actor.MaximumHp * 32 }).ToArray()
        });
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            PrepareParty(current, 2);
            NativeCharacterVitals vitals = current.State.CharacterVitals!;
            NativeCharacterVital[] records = vitals.Records.ToArray();
            NativeMagicStock[] inventory = records[0].MagicInventory.ToArray();
            inventory[0] = new(checked((byte)spell), 10);
            int magic = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2);
            Assert.True(magic >= 0);
            records[0] = records[0] with { MagicInventory = inventory, Junction = records[0].Junction with { Commands = checked((uint)(20 + magic)) } };
            if (firstHeaderHealing)
            {
                records[0] = records[0] with { HitPoints = new(firstInjuredHp, firstInjuredHp) };
                records[3] = records[3] with { HitPoints = new(secondInjuredHp, secondInjuredHp) };
            }
            current.SetCharacterVitals(vitals with { Records = records });
        }, 89, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        TickUntil(world, () => battle.NativeEntryReady && battle.QueuedActions.Count == 0 && battle.ActiveAction is null, "repeat magic entry");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == casterId);
        BattleCombatant[] targets = battle.Combatants.Where(actor => actor.IsPlayer == firstHeaderHealing && actor.IsActive).ToArray();
        Assert.Equal(2, targets.Length);
        int contactsPerCast = firstHeaderHealing ? targets.Length : 1;
        if (firstHeaderHealing)
        {
            Assert.Equal(new[] { firstInjuredHp, secondInjuredHp }, targets.Select(target => target.CurrentHp));
            Assert.Equal(targets.Select(target => target.CurrentHp), targets.Select(target => battle.ReadPresentedVital(target.Id).HitPoints));
        }
        for (int index = 0; index < targets.Length; index++)
        {
            if ((reflectionMask & (1 << index)) != 0)
            {
                targets[index].NativeStatus1 |= 0x80;
            }
        }
        caster.NativeStatus1 |= nativeStatus;
        Ready(world, caster);
        Assert.Contains(casts, battle.GetNativeMagicCastCounts(casterId, spell));
        Assert.Equal(10, battle.GetAvailableMagicCasts(casterId, spell));
        ImmutableArray<string> targetIds = Enumerable.Range(0, casts).Select(index => targets[index % targets.Length].Id).ToImmutableArray();
        BattleModelOwner owner = battle.ReadPresentationModelOwner(casterId);
        ushort effect = battle.ReadDefinition().NativeActions.Single(action => action.Command == 2 && action.ActionId == spell).MagicId;
        NativeBattleContactHalf[] contacts = [];
        NativeBattleContactHalf[] reflections = [];
        BattleModelOwner[] reflectors = targets.Where((_, index) => (reflectionMask & (1 << index)) != 0).Select(target => battle.ReadPresentationModelOwner(target.Id)).ToArray();
        HashSet<BattleActionHeaderReference> entered = [];
        BattleEvent[] committedPrefix = battle.Events.ToArray();
        List<BattleEvent> observed = [];
        List<BattleDiagnosticResolution> resolutions = [];
        battle.DiagnosticEventPublished += observed.Add;
        battle.DiagnosticResolution += resolutions.Add;
        int eventStart = committedPrefix.Length;
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: casterId, TargetId: targetIds[0], Ability: BattleAbility.Magic, ActionId: spell) { MagicTargets = targetIds });
        int performedCasts = loseRepeatStatus ? 1 : casts;
        if (loseRepeatStatus)
        {
            caster.NativeStatus1 &= ~nativeStatus;
        }
        TickUntil(world, () =>
        {
            BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
            NativeBattleActionPacketsState packets = process.ActionPackets;
            var headers = packets.PublishedHeaders().Where(entry => entry.Slot.Command == 2 && entry.Slot.Action == spell && entry.Slot.Source == owner).ToArray();
            if (headers.Length == performedCasts)
            {
                Assert.Equal(performedCasts - 1, headers[0].Slot.ReadRepeatModeMinusOne());
                Assert.All(headers, entry => Assert.Equal(contactsPerCast, entry.Slot.ReadContactCount()));
                Assert.Equal(headers.Select((_, index) => headers[0].Reference.Advance(index)), headers.Select(entry => entry.Reference));
                NativeBattleContactPacket[] produced = headers.SelectMany(entry => packets.ReadHeaderContacts(entry.Reference)).ToArray();
                Assert.Equal(produced.Select((_, index) => headers[0].Slot.FirstContact.Advance(index)), produced.Select(packet => packet.Occurrence!.Value.AsCursor()));
                contacts = produced.Select(packet => packet.Primary).ToArray();
            }
            if (reflectionMask != 0)
            {
                var reflectedHeaders = packets.PublishedHeaders().Where(entry => entry.Slot.Command == 247 && entry.Slot.Action == spell).ToArray();
                if (reflectedHeaders.Length == reflectors.Length)
                {
                    Assert.Equal(reflectors, reflectedHeaders.Select(entry => entry.Slot.Source));
                    Assert.Equal(reflectors.Length - 1, reflectedHeaders[0].Slot.ReadRepeatModeMinusOne());
                    Assert.Equal(reflectedHeaders.Select((_, index) => reflectedHeaders[0].Reference.Advance(index)), reflectedHeaders.Select(entry => entry.Reference));
                    Assert.Equal(reflectedHeaders.Select((_, index) => reflectedHeaders[0].Slot.FirstContact.Advance(index)), reflectedHeaders.Select(entry => packets.ReadContact(entry.Slot.FirstContact).Occurrence!.Value.AsCursor()));
                    Assert.All(reflectedHeaders, entry =>
                    {
                        Assert.Equal(owner, entry.Slot.Caster);
                        Assert.Equal(0, entry.Slot.Sequence);
                        Assert.Equal(1, entry.Slot.ReadContactCount());
                    });
                    if (headers.Length == performedCasts)
                    {
                        Assert.Equal(headers[^1].Reference.Advance(1), reflectedHeaders[0].Reference);
                    }
                    reflections = reflectedHeaders.Select(entry => packets.ReadContact(entry.Slot.FirstContact).Primary).ToArray();
                }
            }
            NativeBattleGraphicsState graphics = process.Graphics;
            if (graphics.OriginalEffect is { Parameters: { } parameters } original && original.RequestedEffect == effect &&
                (parameters.Source == owner || reflectors.Contains(parameters.Source)))
            {
                entered.Add(parameters.Header);
            }
            return Completed(battle, eventStart, casterId) && battle.ActiveAction is null && !process.HasActiveAction;
        }, "native repeat magic completion");
        IEnumerable<string> expectedRecipients = firstHeaderHealing ? Enumerable.Range(0, performedCasts).SelectMany(_ => targets.Select(target => target.Id)) : targetIds.Take(performedCasts);
        Assert.Equal(expectedRecipients.Select(battle.ReadPresentationModelOwner), contacts.Select(contact => contact.Recipient));
        Assert.Equal(reflectors.Length != 0 ? 2 : 1, entered.Count);
        Assert.Equal(reflectors.Length, reflections.Length);
        Assert.Equal(10 - performedCasts, battle.GetAvailableMagicCasts(casterId, spell));
        var damage = battle.Events.Skip(eventStart).Where(entry => entry is { Kind: "Damage", ActorId: casterId }).Select(entry => (entry.TargetId, entry.Amount)).ToArray();
        if (firstHeaderHealing)
        {
            Assert.All(targets, target =>
            {
                Assert.Equal(target.MaximumHp, target.CurrentHp);
                Assert.Equal(target.MaximumHp, battle.ReadPresentedVital(target.Id).HitPoints);
            });
        }
        else if (reflectionMask == 0)
        {
            Assert.Equal(targetIds.Take(performedCasts), damage.Select(entry => entry.TargetId));
        }
        BattleEvent[] presented = battle.Events.Skip(eventStart).Where(entry => entry is { Kind: "EffectContact", ActorId: casterId }).ToArray();
        if (firstHeaderHealing)
        {
            Assert.Equal(targets.Select(target => target.Id), presented.Select(entry => entry.TargetId));
        }
        else
        {
            Assert.Equal(performedCasts + reflectors.Length, presented.Length);
        }
        BattleSnapshot snapshot = battle.Capture();
        Assert.All(snapshot.Combatants.Where(actor => targetIds.Take(performedCasts).Contains(actor.Id)), actor => Assert.Equal(0, actor.NativeParticipant!.RemainingHits));
        for (int index = 0; index < committedPrefix.Length; index++)
        {
            Assert.Same(committedPrefix[index], battle.Events[index]);
        }
        Assert.Equal(battle.Events.Skip(eventStart), observed);
        Assert.Single(observed, entry => entry is { Kind: "ActionComplete", ActorId: casterId });
        if (spell == 1 && reflectionMask != 0)
        {
            Assert.Contains(resolutions, value => value is { Kind: "damage", ActualAmount: > 0 } && value.ActualTargetId.StartsWith("party-", StringComparison.Ordinal));
        }
        return (contacts, reflections, damage, snapshot.Random!.Indexes.ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Renzokuken_routes_damage_without_changing_its_original_contact(bool withFinisher)
    {
        var hosted = RunRoutedRenzokuken(withFinisher);
        Assert.NotEmpty(hosted.Applied);
    }

    private static (int[] Applied, byte[] Random) RunRoutedRenzokuken(bool withFinisher)
    {
        const string casterId = "party-0";
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) => BindRoute(definition, recipientHpMultiplier: 64));
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            PrepareParty(current, 3);
            current.SetCharacterVitals(current.State.CharacterVitals!.WithBattleParty([0], 3));
        }, 89, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        battle.SetGunbladeMode(BattleGunbladeMode.Automatic);
        TickUntil(world, () => battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0, "routed Renzokuken entry");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == casterId);
        EncounterCompiledDamageRoute route = Assert.Single(battle.ReadDefinition().EncounterMod!.DamageRoutes).Value;
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == route.SourceActor);
        BattleCombatant recipient = battle.Combatants.Single(actor => actor.Id == Assert.Single(route.Recipients));
        BattleModelOwner originalTarget = battle.ReadPresentationModelOwner(source.Id);
        int originalHp = source.CurrentHp;
        caster.CurrentHp = 1;
        Ready(world, caster);
        byte crisis = 0;
        for (int attempt = 0; attempt < 64; attempt++)
        {
            crisis = battle.RefreshNativeLimit(casterId);
            NativeBattleRandomState forecast = battle.Capture().Random!.Draw(out _).Draw(out byte gate);
            byte? finisher = null;
            if (crisis > 0 && NativeBattleRenzokukenRules.HasFinisher(crisis, gate))
            {
                _ = forecast.Draw(out byte roll);
                finisher = NativeBattleRenzokukenRules.Finisher(caster.NativePlayerStatRules!.WeaponRecord[2], roll);
            }
            if (crisis > 0 && (withFinisher ? finisher == 0 : finisher is null))
            {
                break;
            }
            crisis = 0;
        }
        Assert.InRange(crisis, 1, 4);
        caster.CurrentHp = caster.MaximumHp;
        int eventsBefore = battle.Events.Count;
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: casterId, TargetId: source.Id, Ability: BattleAbility.LimitBreak, ActionId: 5 << 16));
        NativeBattleActionPacketsState ReadPackets() => battle.Presentation!.ActionPackets;
        int[] RoutedDamage() => battle.Events.Skip(eventsBefore).Where(entry => entry is { Kind: "Damage", ActorId: casterId } && entry.TargetId == recipient.Id).Select(entry => entry.Amount).ToArray();
        TickUntil(world, () => RoutedDamage().Length > 0, "first routed Renzokuken trigger");
        NativeBattleActionPacketsState packets = ReadPackets();
        NativeBattleActionHeaderSlot header = packets.ReadHeader(new BattleActionHeaderReference(0));
        Assert.Equal((byte)5, header.Command);
        Assert.Equal(1, header.ReadContactCount());
        NativeBattleContactHalf selected = packets.ReadContact(header.FirstContact).Primary;
        Assert.Equal(originalTarget, selected.Recipient);
        Assert.Equal((0, (byte)0), (selected.PresentedAmount, selected.Sequence));
        Assert.Equal(originalHp, source.CurrentHp);
        BattleNativeRenzokukenState state = Assert.IsType<BattleNativeRenzokukenState>(battle.GetNativeRenzokuken(casterId));
        Assert.Equal(withFinisher ? (byte?)0 : null, state.FinisherActionId);
        int initialHits = Assert.Single(battle.ReadDefinition().NativeRenzokukenResources, resource => resource.MagicId == state.MagicId).Timeline.InputThresholds.Length;
        if (withFinisher)
        {
            TickUntil(world, () => RoutedDamage().Length == initialHits + 1, "routed Rough Divide formula");
            packets = ReadPackets();
            NativeBattleActionHeaderSlot finisher = Assert.Single(packets.PublishedHeaders(), entry => entry.Slot.Command == 250).Slot;
            Assert.Equal(ushort.MaxValue, finisher.Action);
            Assert.Equal(1, finisher.ReadContactCount());
            selected = packets.ReadContact(finisher.FirstContact).Primary;
            Assert.Equal(originalTarget, selected.Recipient);
            Assert.Equal((0, (byte)0), (selected.PresentedAmount, selected.Sequence));
        }
        TickUntil(world, () => battle.GetNativeRenzokuken(casterId) is null && battle.ActiveAction is null && battle.Presentation?.HasActiveAction != true, "routed Renzokuken completion");
        IEnumerable<BattleEvent> titles = battle.Events.Skip(eventsBefore).Where(entry => entry is { Kind: "NativeText", ActorId: casterId, NativeMessageMode: 1, IsAutomaticActionTitle: true });
        if (withFinisher)
        {
            BattleEvent title = Assert.Single(titles);
            Assert.Equal(new BattleTextIdentity("kernel_squalllimits_name", 0), title.NativeTextIdentity);
            Assert.Equal(battle.ReadDefinition().NativeActions.Single(action => action.Command == 249 && action.ActionId == 0).Name, title.Message);
        }
        else
        {
            Assert.Empty(titles);
        }
        int[] applied = RoutedDamage();
        Assert.Equal(initialHits + (withFinisher ? 1 : 0), applied.Length);
        Assert.Equal(originalHp, source.CurrentHp);
        int[] presented = battle.Events.Skip(eventsBefore).Where(entry => entry is { Kind: "EffectContact", ActorId: casterId } && entry.TargetId == recipient.Id).Select(entry => entry.Amount).ToArray();
        Assert.Equal(applied.Length, presented.Length);
        Assert.Equal(applied[..^1], presented[..^1]);
        Assert.True(presented[^1] >= applied[^1]);
        return (applied, battle.Capture().Random!.Indexes.ToArray());
    }

    private static (NativeBattleContactHalf[] Contacts, int Presented, int Applied, byte[] Random, string Trace) RunRoutedGuardian()
    {
        const ushort formation = 89;
        const int guardian = 1;
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) => BindRoute(definition));
        ExpandedBattleInstalledEntry.Prepare(world, session, current =>
        {
            ExpandedBattleGuardianTests.PrepareParty(current, learnedBoost: false, guardianId: guardian);
            current.SetCharacterVitals(current.State.CharacterVitals!.WithBattleParty([3], 3));
        }, formation, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        TickUntil(world, () => battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0, "routed GF entry");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == Caster);
        var route = Assert.Single(battle.ReadDefinition().EncounterMod!.DamageRoutes).Value;
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == route.SourceActor);
        BattleCombatant recipient = battle.Combatants.Single(actor => actor.Id == Assert.Single(route.Recipients));
        BattleModelOwner sourceModel = battle.ReadPresentationModelOwner(source.Id);
        BattleModelOwner recipientModel = battle.ReadPresentationModelOwner(recipient.Id);
        int originalHp = source.CurrentHp;
        int recipientHp = recipient.CurrentHp;
        Ready(world, caster);
        NativeBattleRandomState readyRandom = battle.Capture().Random!;
        int eventsBefore = battle.Events.Count;
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: Caster, TargetId: source.Id, Ability: BattleAbility.GuardianForce, ActionId: guardian));
        TickUntil(world, () => battle.GuardianForceCasts.Any(cast => cast.ActorId == Caster), "routed GF charge");
        for (int callback = 0; callback < 1200 && battle.GuardianForceCasts.Any(cast => cast.ActorId == Caster); callback++)
        {
            if (battle.ActiveAction is null && battle.QueuedActions.Count == 0)
            {
                world.ApplyBattleInput(new(BattleInputKind.AdvanceTurn));
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.Empty(battle.GuardianForceCasts);
        NativeBattleRandomState chargedRandom = battle.Capture().Random!;
        NativeBattleRandomState beforeFormula = chargedRandom;
        for (int callback = 0; callback < 1200 && !Routed(); callback++)
        {
            if (battle.NativeGuardianBoost is { Phase: >= 4, Remaining: <= 2 } || battle.Presentation?.PendingGuardianBoost is not null)
            {
                beforeFormula = battle.Capture().Random!;
            }
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(Routed(), "The final GF formula did not route damage.");
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        NativeBattleActionPacketsState packets = process.ActionPackets;
        NativeBattleActionHeaderSlot header = packets.ReadHeader(new BattleActionHeaderReference(0));
        Assert.Equal((byte)254, header.Command);
        Assert.Equal((ushort)(64 + guardian), header.Action);
        NativeBattleContactHalf[] contacts = packets.ReadHeaderContacts(new BattleActionHeaderReference(0)).Select(packet => packet.Primary).ToArray();
        Assert.Equal(2, contacts.Length);
        NativeBattleContactHalf selected = Assert.Single(contacts, contact => contact.Recipient == sourceModel);
        Assert.Equal(0, selected.PresentedAmount);
        Assert.Equal((byte)0, selected.Sequence);
        Assert.Contains(contacts, contact => contact.Recipient == recipientModel);
        Assert.Equal(originalHp, source.CurrentHp);
        Assert.Equal((byte)100, battle.Capture().NativeActionScratch!.GuardianBoostPercent);
        IEnumerable<NativeBattleContactPacket> routedContacts = process.LastFrameServices!.ReadOrderedReceipts().OfType<NativeBattlePresentationContactReceived>().Select(receipt => receipt.Packet);
        NativeBattleContactPacket routed = Assert.Single(routedContacts, packet => packet.Occurrence is null && packet.Primary.Recipient == recipientModel);
        Assert.Null(routed.Occurrence);
        Assert.True(routed.Primary.PresentedAmount > 0);
        int loss = recipientHp - recipient.CurrentHp;
        Assert.True(loss > 0);
        NativeBattleRandomState random = battle.Capture().Random!;
        string trace = $"ready {FormatRandom(readyRandom)}, charged {FormatRandom(chargedRandom)}, before formula {FormatRandom(beforeFormula)}, resolved {FormatRandom(random)}, source spirit {source.Spirit}";
        TickUntil(world, () => (process.Graphics).Effects.Slots.Any(task => task.Kind == NativeBattleEffectKind.DamageText5069B0 && task.ModelOwner == recipientModel), "routed GF presentation");
        TickUntil(world, () => battle.ActiveAction is null && battle.QueuedActions.Count == 0 && !process.HasActiveAction, "routed GF completion");
        return (contacts, routed.Primary.PresentedAmount, loss, random.Indexes.ToArray(), trace);

        bool Routed() => battle.Events.Skip(eventsBefore).Any(entry => entry.Kind == "Damage" && entry.ActorId == Caster && entry.TargetId == recipient.Id);
        static string FormatRandom(NativeBattleRandomState random) => $"{random.Lane}/{string.Join(",", random.Indexes)}";
    }

    private static (int Presented, int Applied, byte[] Random) RunRoutedGunblade()
    {
        const ushort formation = 89;
        const string casterId = "party-0";
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game, applyEncounterMods: (definition, _) => BindRoute(definition));
        ExpandedBattleInstalledEntry.Prepare(world, session, current => PrepareParty(current, 2), formation, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        battle.SetGunbladeMode(BattleGunbladeMode.Automatic);
        TickUntil(world, () => battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0, "routed Gunblade entry");
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == casterId);
        var route = Assert.Single(battle.ReadDefinition().EncounterMod!.DamageRoutes).Value;
        BattleCombatant source = battle.Combatants.Single(actor => actor.Id == route.SourceActor);
        BattleCombatant recipient = battle.Combatants.Single(actor => actor.Id == Assert.Single(route.Recipients));
        BattleModelOwner sourceModel = battle.ReadPresentationModelOwner(source.Id);
        BattleModelOwner recipientModel = battle.ReadPresentationModelOwner(recipient.Id);
        int originalHp = source.CurrentHp;
        int recipientHp = recipient.CurrentHp;
        Ready(world, caster);
        int eventsBefore = battle.Events.Count;
        world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: casterId, TargetId: source.Id) { ForcePhysical = true });
        TickUntil(world, () => battle.Events.Skip(eventsBefore).Any(entry => entry.Kind == "Damage" && entry.ActorId == casterId && entry.TargetId == recipient.Id), "final routed Gunblade damage");

        NativeBattleActionPacketsState packets = battle.Presentation!.ActionPackets;
        NativeBattleActionHeaderSlot header = packets.ReadHeader(new BattleActionHeaderReference(0));
        Assert.Equal(1, header.ReadContactCount());
        NativeBattleContactHalf selected = packets.ReadContact(header.FirstContact).Primary;
        Assert.Equal(sourceModel, selected.Recipient);
        Assert.Equal(0, selected.PresentedAmount);
        Assert.Equal((byte)0, selected.Sequence);
        int loss = recipientHp - recipient.CurrentHp;
        Assert.True(loss > 0);
        NativeBattleGraphicsState graphics = battle.Presentation!.Graphics;
        NativeBattleEffectTask damage = Assert.Single(graphics.Effects.Slots, task => task.Kind == NativeBattleEffectKind.DamageText5069B0 && task.ModelOwner == recipientModel);
        string digits = string.Concat(damage.Glyphs.TakeWhile(glyph => glyph != 0).Select(glyph => (char)('0' + glyph - 56)));
        int presented = int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(Math.Min(recipientHp, presented), loss);
        Assert.Equal(originalHp, source.CurrentHp);
        byte[] random = battle.Capture().Random!.Indexes.ToArray();
        TickUntil(world, () => battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.Presentation?.HasActiveAction != true, "routed Gunblade completion");
        BattleEvent contact = Assert.Single(battle.Events.Skip(eventsBefore), entry => entry is { Kind: "EffectContact", ActorId: casterId } && entry.TargetId == recipient.Id);
        Assert.Equal(presented, contact.Amount);
        return (presented, loss, random);
    }

    private static BattleDefinition BindRoute(BattleDefinition definition, int recipientHpMultiplier = 1)
    {
        const string encounter = "fixture.routed-contact";
        BattleCombatantDefinition[] enemies = definition.Combatants.Where(actor => !actor.IsPlayer && actor.InitialActive).Take(2).ToArray();
        Assert.Equal(2, enemies.Length);
        EncounterPatchComposition composition = EncounterPatchComposer.Compose(new(encounter, "Classic", ["original"]), []);
        EncounterCompiledDefinition compiled = EncounterPolicyRuntime.Compile(composition, definition, new(encounter, enemies[0].Id, 0, 0, [], true));
        EncounterCompiledDamageRoute route = new("contact-route", enemies[0].Id, [enemies[1].Id]);
        definition = definition with { EncounterMod = compiled with { DamageRoutes = compiled.DamageRoutes.Add(route.Id, route) } };
        if (recipientHpMultiplier == 1)
        {
            return definition;
        }
        int recipientHp = EncounterActorProperties.ScaleMaximumHp(enemies[1].MaximumHp, recipientHpMultiplier);
        return definition with { Combatants = definition.Combatants.Select(actor => actor.Id == enemies[1].Id ? actor with { MaximumHpMultiplier = recipientHpMultiplier, MaximumHp = recipientHp, CurrentHp = recipientHp } : actor).ToArray() };
    }

    private sealed record ActionPacket(byte Command, ushort Action, byte Sequence, ushort Effect, int Contacts);

    private sealed record BattleTrace(string[] Party, string[] Enemies, byte[] EntryRandom, byte[] SettledEntryRandom,
        (string? Source, string? Target, int Amount)[] OpeningDamage, ActionPacket AttackPacket, int AttackDamage, byte[] AttackRandom,
        ActionPacket DrawPacket, int DrawAmount, byte[] DrawRandom, ActionPacket EnemyPacket, (string? Target, int Amount)[] EnemyDamage, byte[] EnemyRandom, string[] Trace);

    private static BattleTrace Run(ushort formation, int partySize)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, game.ReadColdProcessNativeBattleMemory()));
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, sharedAssets: game);
        ExpandedBattleInstalledEntry.Prepare(world, session, current => PrepareParty(current, partySize), formation, allies: 3, additionalEnemies: 0);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: BattleAtbMode.TurnBased, NativeSeed: Seed));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        Assert.NotNull(battle.Presentation);
        Assert.NotNull(battle.Presentation);
        BattleCombatant[] participants = battle.Combatants.Where(actor => actor.IsActive).ToArray();
        BattleCombatant[] party = participants.Where(actor => actor.IsPlayer).ToArray();
        BattleCombatant[] enemies = participants.Where(actor => !actor.IsPlayer).ToArray();
        Assert.Equal(partySize, party.Length);
        Assert.Equal(world.BattleResources.LoadEncounter(formation).Enemies.Count, enemies.Length);
        Assert.All(participants, actor => Assert.NotNull(actor.NativeActorIndex));
        byte[] entryRandom = battle.Capture().Random!.Indexes.ToArray();
        List<string> trace = [];
        int capturedEventCount = 0;

        void Trace(string boundary)
        {
            NativeBattleRandomState random = battle.Capture().Random!;
            string events = string.Join(",", battle.Events.Skip(capturedEventCount).Where(entry => entry.Kind is "Draw" or "Damage" or "ActionComplete").Select(entry => $"{entry.Kind}/{entry.ActorId}/{entry.TargetId}/{entry.Amount}"));
            string gauges = string.Join(",", participants.Select(actor => $"{actor.Id}/{actor.Atb}/{actor.AiTurnCount}/{actor.NativeCombatantFlags:X}/{actor.IsBusy}"));
            trace.Add($"{boundary}={random.Indexes[random.Lane]}:{events}[{gauges}]");
            capturedEventCount = battle.Events.Count;
        }

        TickUntil(world, () => battle.NativeEntryReady && battle.ActiveAction is null && battle.QueuedActions.Count == 0, $"formation {formation} entry");
        byte[] settledEntryRandom = battle.Capture().Random!.Indexes.ToArray();
        var openingDamage = battle.Events.Where(entry => entry.Kind == "Damage").Select(entry => (entry.ActorId, entry.TargetId, entry.Amount)).ToArray();
        Trace("entry");
        BattleCombatant caster = Assert.Single(party, member => member.Id == Caster);
        BattleCombatant target = enemies.First(enemy => enemy.NativeDrawSlots.Any(slot => slot.Id is > 0 and < 64));
        int spell = target.NativeDrawSlots.First(slot => slot.Id is > 0 and < 64).Id;
        Ready(world, caster);
        Trace("draw ready");
        int beforeDraw = battle.Events.Count;
        int stock = battle.GetAvailableMagicCasts(Caster, spell);
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: Caster, TargetId: target.Id, Ability: BattleAbility.Draw, ActionId: spell));
        ActionPacket drawPacket = AdvanceAction(world, beforeDraw, Caster, 6, $"formation {formation} Draw");
        int drawAmount = battle.Events.Skip(beforeDraw).Where(entry => entry.Kind == "Draw" && entry.ActorId == Caster).Sum(entry => entry.Amount);
        Assert.Equal(stock + drawAmount, battle.GetAvailableMagicCasts(Caster, spell));
        byte[] drawRandom = battle.Capture().Random!.Indexes.ToArray();
        Trace("draw complete");

        BattleCombatant attackTarget = enemies.OrderByDescending(enemy => enemy.CurrentHp).First(enemy => enemy.IsAlive);
        Ready(world, caster);
        Trace("attack ready");
        int beforeAttack = battle.Events.Count;
        world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: Caster, TargetId: attackTarget.Id) { ForcePhysical = true });
        ActionPacket attackPacket = AdvanceAction(world, beforeAttack, Caster, 1, $"formation {formation} Attack");
        int attackDamage = battle.Events.Skip(beforeAttack).Where(entry => entry.Kind == "Damage" && entry.ActorId == Caster && entry.TargetId == attackTarget.Id).Sum(entry => entry.Amount);
        Assert.True(attackDamage > 0);
        byte[] attackRandom = battle.Capture().Random!.Indexes.ToArray();
        Trace("attack complete");

        target = enemies.First(enemy => enemy.IsAlive && enemy.IsActive && !enemy.Untargetable);
        Trace("enemy ready");
        int beforeEnemy = battle.Events.Count;
        byte turns = target.AiTurnCount;
        target.Atb = BattleSession.AtbMaximum;
        ActionPacket enemyPacket = AdvanceAction(world, beforeEnemy, target.Id, null, $"formation {formation} enemy turn");
        Assert.True(target.AiTurnCount > turns);
        var enemyDamage = battle.Events.Skip(beforeEnemy).Where(entry => entry.Kind == "Damage" && entry.ActorId == target.Id).Select(entry => (entry.TargetId, entry.Amount)).ToArray();
        byte[] enemyRandom = battle.Capture().Random!.Indexes.ToArray();
        Trace("enemy complete");

        TickUntil(world, () => battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.Presentation?.HasActiveAction != true, $"formation {formation} ready for final attack");
        BattleCombatant finalTarget = enemies.First(enemy => enemy.IsAlive && enemy.IsActive && !enemy.Untargetable);
        foreach (BattleCombatant enemy in enemies.Where(enemy => enemy != finalTarget))
        {
            enemy.CurrentHp = 0;
            enemy.NativeStatus0 |= 1;
            enemy.Atb = 0;
        }
        finalTarget.CurrentHp = 1;
        Ready(world, caster);
        world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: Caster, TargetId: finalTarget.Id) { ForcePhysical = true });
        TickUntil(world, () => battle.CanReturnToField && (battle.Presentation?.TerminalFinished ?? true), $"formation {formation} victory");
        world.ApplyBattleInput(new(BattleInputKind.Return));
        Assert.Null(world.Battle);
        Assert.Null(session.State.PendingBattleEncounter);
        Assert.Equal(SceneKind.Field, session.State.Scene);

        return new(party.Select(actor => actor.Id).ToArray(), enemies.Select(actor => actor.Id).ToArray(), entryRandom, settledEntryRandom, openingDamage,
            attackPacket, attackDamage, attackRandom, drawPacket, drawAmount, drawRandom, enemyPacket, enemyDamage, enemyRandom, trace.ToArray());
    }

    private static ActionPacket AdvanceAction(GameWorld world, int start, string actorId, byte? command, string action)
    {
        BattleSession battle = world.Battle!;
        BattleModelOwner owner = battle.ReadPresentationModelOwner(actorId);
        NativeBattleActionHeaderSlot? header = null;
        TickUntil(world, () =>
        {
            NativeBattleActionPacketsState packets = battle.Presentation!.ActionPackets;
            header ??= packets.PublishedHeaders().Select(entry => entry.Slot).FirstOrDefault(slot => slot.Source == owner && (command is null || slot.Command == command));
            return header is not null && Completed(battle, start, actorId);
        }, action);
        NativeBattleActionHeaderSlot admitted = Assert.IsType<NativeBattleActionHeaderSlot>(header);
        return new(admitted.Command, admitted.Action, admitted.Sequence, admitted.Effect, admitted.ReadContactCount());
    }

    private static void PrepareParty(GameSession session, int size)
    {
        NativeCharacterVitals vitals = session.State.CharacterVitals!.Rest();
        byte[] party = size switch
        {
            1 => [3, 255, 255],
            2 => [0, 3, 255],
            _ => [0, 1, 3]
        };
        NativeCharacterVital[] records = vitals.Records.ToArray();
        int draw = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)6);
        Assert.True(draw >= 0);
        foreach (byte row in party.Where(row => row != byte.MaxValue))
        {
            records[row] = records[row] with { MemberFlags = (ushort)(records[row].MemberFlags | 1), Status = 0 };
        }
        records[3] = records[3] with { Junction = records[3].Junction with { Commands = checked((uint)(20 + draw)) } };
        session.SetCharacterVitals((vitals with { CombatParty = party, Records = records }).RebuildParty().Rest());
    }

    private static bool Completed(BattleSession battle, int start, string actorId)
    {
        return battle.Events.Skip(start).Any(entry => entry.Kind == "ActionComplete" && entry.ActorId == actorId);
    }

    private static void Ready(GameWorld world, BattleCombatant caster)
    {
        caster.Atb = BattleSession.AtbMaximum;
        BattleSession battle = world.Battle!;
        TickUntil(world, () => battle.CanChoosePlayerCommand(caster.Id), $"readiness for {caster.Id}");
        if (battle.SupportsPlayerLimitSelection(caster.Id) && !battle.HasNativeLimitSelection(caster.Id))
        {
            battle.SelectPlayerCommandActor(caster.Id);
        }
    }

    private static void TickUntil(GameWorld world, Func<bool> complete, string action)
    {
        for (int frame = 0; frame < 1200 && !complete(); frame++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.True(complete(), $"Timed out at {action}. {string.Join(", ", world.Battle!.Events.TakeLast(12).Select(entry => entry.Kind + "/" + entry.ActorId))}");
    }
}
