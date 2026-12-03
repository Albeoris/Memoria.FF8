using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativePlayerReactionTests
{
    [Fact]
    public void CounterAndAutoPotionKeepAtbAndPersistInOriginalOrderWithOneReservedItem()
    {
        using GameAssets game = new(GameDirectory());
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 0x40004, [new(1, 2), new(3, 2)], 100);
        int initialHp = battle.Combatants[0].CurrentHp;
        AdvanceUntilReaction(battle);
        BattleSnapshot saved = battle.CaptureForContinuation();
        BattleSession.ExpandedHostedInvocation[] reactions = ReadReactions(saved);
        Assert.Equal([BattleNativePlayerReaction.Counter, BattleNativePlayerReaction.AutoPotion], reactions.Select(invocation => invocation.Command.NativePlayerReaction!.Value).ToArray());
        Assert.True(battle.Combatants[0].Atb > 0);
        Assert.Equal(3, reactions[1].Command.ActionId);
        Assert.Equal(1, saved.NativeItemInventory!.Single(stock => stock.ItemId == 3).Count);
        // The native callback commits both results before their prepared invocations retire.
        Assert.Equal((byte?)1, saved.Combatants[0].NativeParticipant!.LastHealing);
        Assert.Equal((byte)1, reactions[0].Header.Command);
        Assert.Equal((byte)4, reactions[1].Header.Command);
        Assert.Equal((ushort)3, reactions[1].Header.Action);
        NativeBattleContactPacket counterContact = Assert.Single(reactions[0].Contacts).Packet;
        NativeBattleContactPacket healingContact = Assert.Single(reactions[1].Contacts).Packet;
        Assert.Equal(battle.ReadPresentationModelOwner("enemy"), counterContact.Primary.Recipient);
        Assert.Equal(battle.ReadPresentationModelOwner("party"), healingContact.Primary.Recipient);
        BattleEvent healing = Assert.Single(battle.Events, item => item.Kind == "Healing");
        Assert.Equal("party", healing.TargetId);
        Assert.True(healing.Amount > 0);
        Assert.Equal(checked((ushort)healing.Amount), healingContact.Primary.Amount6);
        Assert.Equal(1, healingContact.Primary.HitFlags & 1);
        BattleEvent received = Assert.Single(battle.Events, item => item.Kind == "Damage" && item.ActorId == "enemy");
        Assert.Equal(initialHp - received.Amount + healing.Amount, battle.Combatants[0].CurrentHp);
        string json = JsonSerializer.Serialize(saved);
        BattleSession restored = Restore(saved);
        BattleSnapshot restoredEntry = restored.CaptureForContinuation();
        Assert.Equal(json, JsonSerializer.Serialize(restoredEntry));
        Assert.Equal(saved.NativeItemInventory, restoredEntry.NativeItemInventory);
        Assert.Equal(battle.Combatants[0].Atb, restored.Combatants[0].Atb);
        int[] committedHp = battle.Combatants.Select(actor => actor.CurrentHp).ToArray();
        for (int frame = 0; frame < 2400 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            battle.Tick();
            restored.Tick();
            Assert.Equal(committedHp, battle.Combatants.Select(actor => actor.CurrentHp));
            Assert.Single(battle.Events, item => item.Kind == "Healing");
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        BattleSnapshot finished = battle.CaptureForContinuation();
        Assert.Equal(saved.NativeItemInventory, finished.NativeItemInventory);
        Assert.Equal(JsonSerializer.Serialize(finished), JsonSerializer.Serialize(restored.CaptureForContinuation()));
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(4, 4)]
    [InlineData(5, 5)]
    [InlineData(9, 9)]
    public void AutoPotionUsesTheOriginalLargeDeficitPriorityAndConsumesAtProduction(int available, int expected)
    {
        using GameAssets game = new(GameDirectory());
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 0x40000, [new(available, 1)], 100);
        AdvanceUntilReaction(battle);
        BattleSnapshot prepared = battle.CaptureForContinuation();
        BattleActionPresentation command = Assert.Single(ReadReactions(prepared)).Command;
        Assert.Equal(BattleNativePlayerReaction.AutoPotion, command.NativePlayerReaction);
        Assert.Equal(expected, command.ActionId);
        Assert.DoesNotContain(prepared.NativeItemInventory!, stock => stock.ItemId == available);
    }

    [Fact]
    public void StrategicAutoPotionReservesItsActualSpendBeforePresentationAndAcrossRestore()
    {
        using GameAssets game = new(GameDirectory());
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession original = Create(game, assets, 0x40000, [new(1, 2), new(3, 2)], 100);
        BattleSession strategic = Restore(original.CaptureForContinuation() with
        {
            StrategicActionUses = ImmutableHashSet.Create(new BattleStrategicActionUse("party", BattleAbility.Item, 3))
        });

        AdvanceUntilReaction(strategic);

        BattleSnapshot snapshot = strategic.CaptureForContinuation();
        BattleActionPresentation action = Assert.Single(ReadReactions(snapshot)).Command;
        Assert.Equal(BattleNativePlayerReaction.AutoPotion, action.NativePlayerReaction);
        Assert.Equal(1, action.ActionId);
        Assert.DoesNotContain(strategic.Events, item => item.Kind == "EffectContact" && item.ActorId == "party");
        Assert.Equal(1, snapshot.NativeItemInventory!.Single(stock => stock.ItemId == 1).Count);
        Assert.Equal(2, snapshot.NativeItemInventory!.Single(stock => stock.ItemId == 3).Count);
        Assert.Contains(new BattleStrategicActionUse("party", BattleAbility.Item, 1), snapshot.StrategicActionUses!);
        Assert.False(Restore(snapshot).CanUseStrategicResource("party", BattleAbility.Item, 1));
    }

    [Fact]
    public void AutoPotionDoesNotFallBackToAnotherItemForSmallDeficit()
    {
        using GameAssets game = new(GameDirectory());
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = Create(game, assets, 0x40000, [new(2, 1)], 10);
        for (int frame = 0; frame < 2400 && (frame == 0 || battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            battle.Tick();
        }
        Assert.Contains(battle.Events, item => item.Kind == "Damage" && item.ActorId == "enemy");
        Assert.InRange(battle.Combatants[0].MaximumHp - battle.Combatants[0].CurrentHp, 201, 1000);
        Assert.DoesNotContain(battle.Events, item => item.Kind == "Healing");
        Assert.Empty(battle.QueuedActions);
        Assert.Contains(battle.CaptureForContinuation().NativeItemInventory!, stock => stock.ItemId == 2 && stock.Count == 1);
    }

    private static BattleSession Create(GameAssets game, BattleAssets assets, uint flags, BattleStock[] items, byte level)
    {
        (BattleDefinition _, BattleDefinition selected, NativeBattleGraphicsDefinition graphics) = ExpandedBattlePresentationProcessEntryTests.CreateDefinitions(game, assets, 1, 1, 1, expanded: false);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        const int Zell = 1;
        BattleNativePlayerStatRules rules = assets.ReadPlayerNativeStatRules(vitals, Zell) with { Level = level, NativeStatusPassiveFlags = flags };
        BattleNativeCharacterGrowth growth = new(0, ImmutableArray.Create<byte>(0, 0, 0, 0, 0, 0));
        BattleNativePlayerStatistics stats = rules.Project(vitals.Records[Zell].MagicInventory, growth);
        // The original enemy attack has ordinary physical callback class and no added statuses.
        BattleNativeAction attack = assets.NativeActions.First(action => action.Command == 8 && action.AttackType == 1 && (action.AttackFlags & 3) == 0 && action.HitCount == 1 && action.Power is > 0 and <= 10 && action.Hit >= 100 && action.Statuses0 == 0 && action.Statuses1 == 0) with { MagicId = 0, DamagePresentation = 0 };
        BattleCombatantDefinition party = selected.Combatants[0] with
        {
            Id = "party",
            Name = "Zell",
            ModelId = Zell,
            WeaponId = vitals.GetBattleWeapon(Zell),
            MaximumHp = stats.MaximumHp,
            CurrentHp = stats.MaximumHp / 4,
            InitialAtb = 1234,
            NativePlayerStatRules = rules,
            NativeGrowth = growth,
            NativeAttack = assets.ReadPlayerNativeAttackData(vitals, Zell),
            Defense = stats.Vitality,
            Speed = 1,
            NativeStatusResistances = new byte[40]
        };
        BattleCombatantDefinition enemy = selected.Combatants[1] with { Id = "enemy", MaximumHp = 10000, CurrentHp = 10000, Attack = 10, Speed = 1, NativeStatusResistances = new byte[40] };
        BattleDefinition definition = selected with
        {
            NativeFieldBattleRules = 0,
            NativeActions = assets.NativeActions.Select(action => action.Command == attack.Command && action.ActionId == attack.ActionId ? attack : action).ToArray(),
            ActionDefinitions = assets.ActionDefinitions.ToArray(),
            NativeStatusRules = assets.ReadNativeStatusRules(0),
            NativeMessageSpeed = game.ReadNewGameInputConfiguration().BattleMessageSpeed,
            NativeEffectCatalog = game.ReadNativeEffectCatalogForEffects(assets.NativeActions.Where(action => action.Command == 4 && items.Any(stock => stock.Id == action.ActionId)).Select(action => action.MagicId).Distinct().ToArray()),
            NativeCommonEffectTexture = game.ReadNativeCommonEffectTexture(),
            Items = items,
            Combatants = [party, enemy]
        };
        string sourceParty = selected.Combatants[0].Id;
        graphics = graphics with
        {
            Bindings = graphics.Bindings.Select(binding => binding.ActorId == sourceParty
                ? binding with { ActorId = party.Id, ModelId = Zell, Resource = assets.ReadNativeGraphicsResource(party) }
                : binding with { ActorId = enemy.Id }).ToImmutableArray(),
            InitialLoadOrder = graphics.InitialLoadOrder.Select(id => id == sourceParty ? party.Id : enemy.Id).ToImmutableArray()
        };
        BattleSession battle = new(definition, BattleAtbMode.TurnBased);
        battle.AttachPresentation(new(definition, graphics));
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        for (int callback = 0; callback < 1200 && !process.EntryReady; callback++)
        {
            process.Advance(static () => { }, static (_, _) => { });
        }
        Assert.True(process.EntryReady);
        BattleAttackCommand command = new("enemy", "party", NativeBattleTargetRequestAdapter.Decode(1, BattleTargetEligibility.SavedStatus, BattleTargetReplacement.UseCurrentBattlePolicy, samplesOriginalSlots: true), BattleAbility.EnemyAbility, attack.ActionId) { NativeQueuedCommand = 8, NativeAction = attack };
        return Restore(battle.CaptureForContinuation() with { QueuedActions = [command] });
    }

    private static BattleSession Restore(BattleSnapshot snapshot)
    {
        BattlePresentationSnapshot presentation = Assert.IsType<BattlePresentationSnapshot>(snapshot.PresentationContinuation);
        BattleSession restored = BattleSession.Restore(snapshot);
        restored.AttachRestoredPresentation(presentation.Resources, snapshot);
        return restored;
    }

    private static BattleSession.ExpandedHostedInvocation[] ReadReactions(BattleSnapshot snapshot)
    {
        return snapshot.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>()
            .Where(invocation => invocation.Command.NativePlayerReaction is not null).ToArray();
    }

    private static void AdvanceUntilReaction(BattleSession battle)
    {
        for (int frame = 0; frame < 2400 && !battle.Events.Any(item => item.Kind == "Healing"); frame++)
        {
            battle.Tick();
        }
        Assert.Contains(battle.Events, item => item.Kind == "Healing");
        Assert.Contains(battle.Events, item => item.Kind == "Damage" && item.ActorId == "enemy");
    }

    private static string GameDirectory()
    {
        string directory = TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed battle resources are required.");
        return directory;
    }
}
