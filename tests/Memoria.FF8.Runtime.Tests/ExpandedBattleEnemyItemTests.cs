using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class ExpandedBattleEnemyItemTests
{
    [Fact]
    public void EnemyItemUsesItsSelectedActorAndLeavesPartyStockIntactAfterRestore()
    {
        BattleNativeAction item = new(4, 3, 7, 3)
        {
            Name = "Hi-Potion", MagicId = 51, AttackType = 4, HitCount = 1, Power = 20, Hit = 255, TargetFlags = 0x14, AttackFlags = 0xE2,
            DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        NativeBattleAiDefinition ai = new([[0], [4, 200, 12, 0, 0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(4, 0, 3), 48).ToArray(), 0, []);
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(ai, [item], 0));
        BattleSession battle = CreateHosted(new()
        {
            Items = [new(3, 2)],
            NativeActions = [item],
            NativeSeed = 0,
            Combatants =
            [
                new() { Id = "ally", Name = "Ally", IsPlayer = true, ModelId = 0, CurrentHp = 900, MaximumHp = 2000, Speed = 1 },
                new() { Id = "enemy", Name = "Enemy", ModelId = 28, CurrentHp = 700, MaximumHp = 2000, Speed = 1, InitialAtb = BattleSession.AtbMaximum, NativeAi = ai }
            ]
        }, BattleAtbMode.Normal);
        BattleActionPresentation action = AdvanceToItemAction(battle);
        Assert.Equal("enemy", action.TargetId);
        BattleSession restored = battle.ForkForContinuation();

        for (int tick = 0; tick < 1200 && !(battle.ActiveAction is null && battle.QueuedActions.Count == 0); tick++)
        {
            StepHosted(battle);
            StepHosted(restored);
        }

        Assert.Equal(900, battle.Combatants.Single(actor => actor.Id == "ally").CurrentHp);
        Assert.Equal(1700, battle.Combatants.Single(actor => actor.Id == "enemy").CurrentHp);
        Assert.Equal(2, Assert.Single(battle.Items, stock => stock.Id == 3).Count);
        Assert.Single(battle.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == "enemy" && entry.TargetId == "enemy");
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void PhysicalEnemyItemUsesOrdinaryDamageAndKeepsPartyInventoryAcrossContinuation()
    {
        const ushort itemId = 19;
        BattleNativeAction item = new(4, itemId, 7, itemId)
        {
            Name = "Physical item", MagicId = 0, AttackType = 1, Power = 52, HitCount = 1, TargetFlags = 0x54, AttackFlags = 0xA0, Hit = 255,
            DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0,
            Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        NativeBattleAiDefinition ai = new([[0], [4, 201, 12, 0, 0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(4, 0, itemId), 48).ToArray(), 0, []);
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(ai, [item], 0));
        Assert.Equal(ExpandedAiAdmission.RequiresUnsupportedService, NativeBattleExpandedAi.Evaluate(ai, [item with { AttackFlags = 0xA2 }], 0));
        Assert.Equal(ExpandedAiAdmission.RequiresUnsupportedService, NativeBattleExpandedAi.Evaluate(ai, [item with { HitCount = 2 }], 0));
        Assert.Equal(ExpandedAiAdmission.RequiresUnsupportedService, NativeBattleExpandedAi.Evaluate(ai, [item with { Statuses1 = 0x100 }], 0));

        BattleSession battle = CreateHosted(new()
        {
            Items = [new(itemId, 2)],
            NativeActions = [item],
            NativeSeed = 0,
            Combatants =
            [
                new() { Id = "ally", Name = "Ally", IsPlayer = true, ModelId = 0, CurrentHp = 900, MaximumHp = 2000, Speed = 1 },
                new() { Id = "enemy", Name = "Enemy", ModelId = 28, CurrentHp = 700, MaximumHp = 2000, Speed = 1, Attack = 30, InitialAtb = BattleSession.AtbMaximum, NativeAi = ai }
            ]
        }, BattleAtbMode.Normal);
        Assert.Equal("ally", AdvanceToItemAction(battle).TargetId);
        BattleSession restored = battle.ForkForContinuation();
        for (int tick = 0; tick < 24 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); tick++)
        {
            StepHosted(battle);
            StepHosted(restored);
        }
        BattleCombatant ally = Assert.Single(battle.Combatants, actor => actor.IsPlayer);
        Assert.InRange(ally.CurrentHp, 1, 899);
        Assert.Equal(2, Assert.Single(battle.Items).Count);
        Assert.Single(battle.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == "enemy" && entry.TargetId == "ally");
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(3, false, true, 2)]
    [InlineData(3, false, true, 0)]
    [InlineData(0, false, false, 2)]
    [InlineData(3, true, false, 2)]
    public void AuraItemHonorsNativeRandomAndStatusConditionsWithoutSpendingPartyStock(byte randomPhase, bool alreadyAura, bool applies, int stock)
    {
        BattleNativeAction item = new(4, 20, 7, 20)
        {
            Name = "Aura Stone", MagicId = 111, AttackType = 2, HitCount = 1, Power = 0, Hit = 255, TargetFlags = 0x14, AttackFlags = 0xA2,
            DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 254, Statuses0 = 0, Statuses1 = 0x100,
            Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        NativeBattleAiAbility[] bank = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        bank[23] = new(4, 11, 20);
        byte[] turn = [2, 2, 3, 3, 0, 0, 22, 0, 2, 5, 201, 3, 24, 0, 11, 0, 38, 0, 17, 3, 24, 12, 7, 35, 0, 0, 0, 35, 0, 0, 0];
        NativeBattleAiDefinition ai = new([[0], turn, [0], [0], [0]], bank, 1, []);
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(ai, [item], 0));
        // Magic items may deal damage and apply a status in the same contact.
        Assert.True(NativeBattleExpandedAi.SupportsAction(item with { Power = 1 }));
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { Power = 1, HitCount = 2 }));
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { Statuses1 = 0 }));
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { TargetFlags = 0x16 }));
        Assert.False(NativeBattleExpandedAi.SupportsAction(item with { Statuses1 = 0x10000 }));

        BattleStock[] items = stock == 0 ? [] : [new(20, stock)];
        BattleSession battle = CreateHosted(new()
        {
            Items = items, NativeActions = [item], NativeSeed = 0,
            InitialRandom = NativeBattleRandomState.ForecastPhase(randomPhase),
            NativeStatusRules = new(0, [.. Enumerable.Repeat((byte)30, 14)]),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, ModelId = 0, MaximumHp = 1000, Speed = 1 },
                new() { Id = "recipient", Name = "Recipient", ModelId = 1, MaximumHp = 1000, Speed = 1, NativeStatusResistances = new byte[40] },
                new() { Id = "caster", Name = "Caster", ModelId = 72, MaximumHp = 1000, Speed = 1, Magic = 30, InitialAtb = BattleSession.AtbMaximum, NativeAi = ai }
            ]
        }, BattleAtbMode.Normal);
        for (int frame = 0; frame < 20 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            StepHosted(battle);
        }
        BattleCombatant recipient = battle.Combatants.Single(actor => actor.Id == "recipient");
        int originalHp = recipient.CurrentHp;
        if (alreadyAura)
        {
            recipient.NativeStatus1 |= 0x100;
            recipient.NativeStatusTimers[8] = 100;
        }
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "caster");
        Assert.True(caster.IsReady);
        DetachedExpandedAiFixture.InvokeBattle(battle, "QueueExpandedAiCallback", caster, 1, null);
        StepHosted(battle);
        BattleSnapshot beforeContact = battle.CaptureForContinuation();
        var uses = beforeContact.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>().ToArray();
        if (applies)
        {
            BattleActionPresentation action = Assert.Single(uses).Command;
            Assert.Equal((byte)4, action.NativeQueuedCommand);
            Assert.Equal(20, action.ActionId);
            Assert.Equal("recipient", action.TargetId);
        }
        else
        {
            Assert.Empty(uses);
        }

        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 24 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            StepHosted(battle);
            StepHosted(restored);
        }
        Assert.Equal(applies || alreadyAura, (recipient.NativeStatus1 & 0x100) != 0);
        Assert.Equal(originalHp, recipient.CurrentHp);
        Assert.Equal(0u, caster.NativeStatus1 & 0x100);
        Assert.Equal(items, battle.Items);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    internal static BattleActionPresentation AdvanceToItemAction(BattleSession battle)
    {
        for (int frame = 0; frame < 8 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            StepHosted(battle);
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        BattleCombatant enemy = Assert.Single(battle.Combatants, actor => !actor.IsPlayer);
        Assert.True(enemy.IsReady);
        DetachedExpandedAiFixture.InvokeBattle(battle, "QueueExpandedAiCallback", enemy, 1, null);
        StepHosted(battle);
        Assert.Equal((byte)1, battle.ActiveAction?.ExpandedAiCallback?.Stage);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        BattleSession.ExpandedHostedInvocation item = Assert.Single(snapshot.LogicalContinuation!.Operations.Operations.OfType<BattleSession.ExpandedHostedInvocation>());
        Assert.Equal((byte)4, item.Command.NativeQueuedCommand);
        return item.Command;
    }
}
