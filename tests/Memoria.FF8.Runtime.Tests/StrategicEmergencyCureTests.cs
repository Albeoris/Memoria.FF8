using System.Collections.Immutable;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class StrategicEmergencyCureTests
{
    [Theory]
    [InlineData(4, 0u, BattleAbility.Magic, 27)]
    [InlineData(0, 8u, BattleAbility.Magic, 27)]
    [InlineData(0, 0x1000u, BattleAbility.Magic, 27)]
    [InlineData(4, 0u, BattleAbility.Item, 17)]
    [InlineData(0, 8u, BattleAbility.Item, 17)]
    public void ASpentRemedyCanRemoveEachReappliedEmergencyUntilNativeStockRunsOut(ushort saved, uint transient, BattleAbility ability, int id)
    {
        BattleSession battle = Create(ability, count: 2, spent: true);
        for (int remaining = 1; remaining >= 0; remaining--)
        {
            BattleCombatant caster = Actor(battle, "caster");
            BattleCombatant target = Actor(battle, "target");
            SetStatus(target, saved, transient);
            caster.Atb = BattleSession.AtbMaximum;
            target.CurrentHp = target.MaximumHp;
            BattleInput input = battle.PlanStrategicAutoPlayInput(null);
            Assert.Equal(("caster", "target", ability, id), (input.ActorId, input.TargetId, input.Ability, input.ActionId));
            Assert.True(input.StrategicEmergencyCure);
            battle.QueueAction(input);
            Assert.True(Assert.Single(battle.QueuedActions).StrategicEmergencyCure);
            Complete(battle);
            Assert.Equal(0, target.NativeStatus0 & saved);
            Assert.Equal(0u, target.NativeStatus1 & transient);
            int stock = ability == BattleAbility.Item ? battle.Items.SingleOrDefault(item => item.Id == id)?.Count ?? 0 : caster.MagicStocks.SingleOrDefault(spell => spell.Id == id)?.Count ?? 0;
            Assert.Equal(remaining, stock);
        }

        SetStatus(Actor(battle, "target"), saved, transient);
        Actor(battle, "caster").Atb = BattleSession.AtbMaximum;
        Assert.False(battle.PlanStrategicAutoPlayInput(null).StrategicEmergencyCure);
    }

    [Fact]
    public void QueuedCureSuppressesDuplicatesAndRefundsWhenTheStatusIsGoneBeforeUse()
    {
        BattleSession battle = Create(BattleAbility.Item, count: 2, otherItemUser: true);
        BattleCombatant target = Actor(battle, "target");
        SetStatus(target, 4, 0);
        BattleInput input = battle.PlanStrategicAutoPlayInput(null);
        Assert.True(input.StrategicEmergencyCure);
        battle.QueueAction(input);
        Assert.Equal(1, battle.Items.Single(item => item.Id == 17).Count);
        Assert.False(battle.PlanStrategicAutoPlayInput(null).StrategicEmergencyCure);
        target.NativeStatus0 = 0;
        Complete(battle);
        Assert.Equal(2, battle.Items.Single(item => item.Id == 17).Count);
        Assert.True(battle.CanUseStrategicResource("caster", BattleAbility.Item, 17));
    }

    [Fact]
    public void APartywideEmergencyCureOutranksHpRecoveryAndSurvivesAQueuedFork()
    {
        BattleSession battle = Create(BattleAbility.Item, count: 2, partywide: true);
        SetStatus(Actor(battle, "target"), 4, 0);
        SetStatus(Actor(battle, "other"), 0, 8);
        Actor(battle, "other").CurrentHp = 1;
        BattleInput input = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal((BattleAbility.Item, 17), (input.Ability, input.ActionId));
        Assert.True(input.StrategicEmergencyCure);
        battle.QueueAction(input);
        battle = battle.ForkForContinuation();
        Assert.True(Assert.Single(battle.QueuedActions).StrategicEmergencyCure);
        Complete(battle);

        Assert.Equal(0, Actor(battle, "target").NativeStatus0 & 4);
        Assert.Equal(0u, Actor(battle, "other").NativeStatus1 & 8u);
        Assert.Equal(1, battle.Items.Single(item => item.Id == 17).Count);
        Assert.Equal(1, battle.Items.Single(item => item.Id == 1).Count);
        Assert.True(battle.CanUseStrategicResource("caster", BattleAbility.Item, 17));
    }

    [Fact]
    public void AnInactiveGradualCounterDoesNotCreateAnEmergency()
    {
        BattleSession battle = Create(BattleAbility.Magic, count: 1, spent: true);
        Actor(battle, "target").NativeStatus1 = 0x1000;
        Assert.False(battle.PlanStrategicAutoPlayInput(null).StrategicEmergencyCure);
    }

    [Fact]
    public void DrawCastCuresWithoutChargingTheNormalSpellAllowance()
    {
        BattleSession battle = Create(BattleAbility.Magic, count: 0, draw: true);
        BattleCombatant target = Actor(battle, "target");
        SetStatus(target, 0, 0x1000);
        BattleInput input = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal((BattleAbility.Draw, true, 27, "enemy", "target"), (input.Ability, input.DrawCast, input.ActionId, input.TargetId, input.DrawCastTargetId));
        Assert.True(input.StrategicEmergencyCure);
        battle.QueueAction(input);
        Complete(battle, draw: true);
        Assert.Equal(0u, target.NativeStatus1 & 0x1000);
        Assert.DoesNotContain(Actor(battle, "caster").MagicStocks, spell => spell.Id == 27);
        Assert.True(battle.CanUseStrategicResource("caster", BattleAbility.Magic, 27));
    }

    [Theory]
    [InlineData(0, 0u, false)]
    [InlineData(0, 0x400u, false)]
    [InlineData(4, 0u, true)]
    [InlineData(0, 8u, true)]
    public void LowHpDoomOrAnIncapacitatedHealerNeverBypassesTheOrdinaryAllowance(ushort saved, uint transient, bool incapacitated)
    {
        BattleSession battle = Create(BattleAbility.Item, count: 2, spent: true);
        BattleCombatant target = Actor(battle, "target");
        target.CurrentHp = 1;
        SetStatus(target, saved, transient);
        if (incapacitated)
        {
            SetStatus(Actor(battle, "caster"), 0, 8);
        }
        BattleInput input = battle.PlanStrategicAutoPlayInput(null);
        Assert.False(input.StrategicEmergencyCure);
        Assert.False(input.Ability == BattleAbility.Item && input.ActionId == 17);
    }

    [Fact]
    public void ARemedyThatDoesNotRemoveTheActualConditionCannotBypassTheCap()
    {
        BattleSession battle = Create(BattleAbility.Item, count: 2, spent: true, petrifyOnly: true);
        SetStatus(Actor(battle, "target"), 0, 8);
        BattleInput input = battle.PlanStrategicAutoPlayInput(null);
        Assert.False(input.StrategicEmergencyCure);
        Assert.False(input.Ability == BattleAbility.Item && input.ActionId == 17);
    }

    [Theory]
    [InlineData(true, true, 0, 0x1000u, 0, true)]
    [InlineData(false, true, 0, 0x1000u, 0, false)]
    [InlineData(true, false, 0, 0x1000u, 0, false)]
    [InlineData(true, true, 1, 0x1000u, 0, false)]
    [InlineData(true, true, 0, 0u, 0, false)]
    [InlineData(true, true, 0, 0x400u, 0, false)]
    [InlineData(true, true, 0, 0x1000u, 1, false)]
    public void OnlyAnUncoveredAppliedCountdownCanTriggerOptionalSoloWithdrawal(bool optional, bool solo, int stock, uint status, ushort nativeFlags, bool withdraw)
    {
        BattleSession battle = Create(BattleAbility.Magic, count: stock, solo: solo, nativeFlags: nativeFlags);
        BattleCombatant fighter = Actor(battle, "caster");
        SetStatus(fighter, 0, status);
        BattleInput input = battle.PlanStrategicAutoPlayInput(null, allowSoloPetrifyWithdrawal: optional);

        Assert.Equal(withdraw, battle.Escape.Held);
        if (withdraw)
        {
            Assert.Equal(BattleInputKind.Tick, input.Kind);
            SetStatus(fighter, 0, 0);
            battle.PlanStrategicAutoPlayInput(null, allowSoloPetrifyWithdrawal: true);
            Assert.False(battle.Escape.Held);
        }
        else if (stock > 0)
        {
            Assert.True(input.StrategicEmergencyCure);
            Assert.Equal("caster", input.TargetId);
            battle.QueueAction(input);
            battle.PlanStrategicAutoPlayInput(null, allowSoloPetrifyWithdrawal: true);
            Assert.False(battle.Escape.Held);
        }
    }

    [Theory]
    [InlineData(true, 0, 0, false, true)]
    [InlineData(false, 0, 0, false, false)]
    [InlineData(true, 0, 1, false, false)]
    [InlineData(true, 0, 0, true, false)]
    [InlineData(true, 1, 0, false, false)]
    public void OptionalGroupWithdrawalUsesTheNativeEscapeGateAndCuresTakePriority(bool optional, int stock, ushort flags, bool allDisabled, bool escape)
    {
        BattleSession battle = Create(BattleAbility.Magic, count: stock, nativeFlags: flags);
        SetStatus(Actor(battle, "target"), 4, 0);
        SetStatus(Actor(battle, "other"), 0, 8);
        if (allDisabled)
        {
            SetStatus(Actor(battle, "caster"), 0, 8);
        }
        BattleInput input = battle.PlanStrategicAutoPlayInput(null, allowGroupEmergencyWithdrawal: optional);
        Assert.Equal(escape, battle.Escape.Held);
        if (stock > 0)
        {
            Assert.True(input.StrategicEmergencyCure);
            battle.QueueAction(input);
            battle.PlanStrategicAutoPlayInput(null, allowGroupEmergencyWithdrawal: true);
            Assert.False(battle.Escape.Held);
        }
    }

    [Fact]
    public void OptionalGroupEscapeReleasesItsHoldWhenAnEmergencyCureBecomesAvailable()
    {
        BattleSession battle = Create(BattleAbility.Magic, count: 1);
        BattleCombatant caster = Actor(battle, "caster");
        caster.Atb = 0;
        SetStatus(Actor(battle, "target"), 4, 0);
        SetStatus(Actor(battle, "other"), 0, 8);
        Assert.Equal(BattleInputKind.Tick, battle.PlanStrategicAutoPlayInput(null, allowGroupEmergencyWithdrawal: true).Kind);
        Assert.True(battle.Escape.Held);
        caster.Atb = BattleSession.AtbMaximum;
        Assert.True(battle.PlanStrategicAutoPlayInput(null, allowGroupEmergencyWithdrawal: true).StrategicEmergencyCure);
        Assert.False(battle.Escape.Held);
    }

    [Fact]
    public void CompelledActionsDoNotPreventAnOtherwiseEligibleWorldEscapeParticipant()
    {
        BattleSession battle = Create(BattleAbility.Magic, count: 1);
        BattleCombatant caster = Actor(battle, "caster");
        SetStatus(caster, 0x20, 0x1000);
        SetStatus(Actor(battle, "target"), 4, 0);
        SetStatus(Actor(battle, "other"), 0, 8);
        Assert.True(battle.CanParticipateInEscape(caster));
        BattleInput input = battle.PlanStrategicAutoPlayInput(null, allowGroupEmergencyWithdrawal: true);
        Assert.False(input.StrategicEmergencyCure);
        Assert.True(battle.Escape.Held);
    }

    [Theory]
    [InlineData(true, true, 0, true)]
    [InlineData(false, true, 0, false)]
    [InlineData(true, false, 0, false)]
    [InlineData(true, true, 1, false)]
    public void ASealedKnockoutSupportsWithdrawalOnlyFromAnEscapableOptionalBattle(bool optional, bool sealedResurrection, ushort nativeFlags, bool expected)
    {
        BattleSession battle = Create(BattleAbility.Magic, count: 0, nativeFlags: nativeFlags, nativeRules: sealedResurrection ? (byte)NativeCommandSeal.Resurrection : (byte)0);
        BattleCombatant target = Actor(battle, "target");
        SetStatus(target, 1, 0);
        Assert.True(target.CurrentHp > 0);
        battle.PlanStrategicAutoPlayInput(null, allowGroupEmergencyWithdrawal: optional);
        Assert.Equal(expected, battle.Escape.Held);
    }

    [Theory]
    [InlineData(true, 0, true)]
    [InlineData(false, 0, false)]
    [InlineData(true, 1, false)]
    public void OptionalTransitWithdrawalUsesNormalButtonsAndNativeAdmission(bool optional, ushort nativeFlags, bool expected)
    {
        BattleSession battle = Create(BattleAbility.Magic, count: 0, nativeFlags: nativeFlags);
        battle.PlanStrategicAutoPlayInput(null, preferOptionalWithdrawal: optional);
        Assert.Equal(expected, battle.Escape.Held);
    }

    [Fact]
    public void OptionalTransitWithdrawalWaitsForAnAvailableEmergencyCure()
    {
        BattleSession battle = Create(BattleAbility.Magic, count: 1);
        SetStatus(Actor(battle, "target"), 4, 0);
        Assert.True(battle.PlanStrategicAutoPlayInput(null, preferOptionalWithdrawal: true).StrategicEmergencyCure);
        Assert.False(battle.Escape.Held);
    }

    [Theory]
    [InlineData(0x20, 0x4000u, 200, true)]
    [InlineData(0x20, 0u, 200, false)]
    [InlineData(0x20, 0x4000u, 0, false)]
    [InlineData(0x08, 0x02u, 200, false)]
    public void OptionalTrainingCanRecognizeACompoundDisableInTheNativeAbilityBand(ushort saved, uint transient, int chance, bool expected)
    {
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray();
        abilities[32] = new(8, 0, 2, Statuses0: saved, Statuses1: transient, StatusAttack: chance);
        NativeBattleAiDefinition ai = new([[0], [0], [0], [0], [0]], abilities, 2, []);
        BattleSession battle = Create(BattleAbility.Magic, count: 0, nativeAi: ai);
        Assert.Equal(expected, battle.HasStrategicCompoundDisableThreat());
        battle.PlanStrategicAutoPlayInput(null, preferOptionalWithdrawal: battle.HasStrategicCompoundDisableThreat());
        Assert.Equal(expected, battle.Escape.Held);
    }

    [Fact]
    public void RequestedNativeMugStockNeverDisplacesAnEmergencyCure()
    {
        BattleSession battle = Create(BattleAbility.Magic, count: 1, nativeMugItem: 70);
        BattleCombatant target = Actor(battle, "target");
        SetStatus(target, 4, 0);
        BattleInput cure = battle.PlanStrategicAutoPlayInput(null, preferredMugItem: 70);
        Assert.True(cure.StrategicEmergencyCure);
        Assert.Equal("target", cure.TargetId);

        SetStatus(target, 0, 0);
        BattleInput mug = battle.PlanStrategicAutoPlayInput(null, preferredMugItem: 70);
        Assert.Equal(("caster", "enemy", BattleAbility.Attack), (mug.ActorId, mug.TargetId, mug.Ability));
        Assert.False(mug.StrategicEmergencyCure);
    }

    private static BattleSession Create(BattleAbility ability, int count, bool spent = false, bool draw = false, bool otherItemUser = false, bool petrifyOnly = false, bool partywide = false, bool solo = false, ushort nativeFlags = 0, byte? nativeRules = null, NativeBattleAiDefinition? nativeAi = null, int nativeMugItem = 0)
    {
        ushort id = ability == BattleAbility.Item ? (ushort)17 : (ushort)27;
        byte command = ability == BattleAbility.Item ? (byte)4 : (byte)2;
        int section = ability == BattleAbility.Item ? 7 : 1;
        BattleNativeAction remedy = new(command, id, section, id)
        {
            Name = "Remedy", MagicId = 1, AttackType = ability == BattleAbility.Item ? (byte)4 : (byte)3, Power = 0, HitCount = 1, TargetFlags = partywide ? (byte)0 : (byte)0x10,
            AttackFlags = 1, DamagePresentation = 0, Element = 0, Statuses0 = 4, Statuses1 = petrifyOnly ? 0u : ability == BattleAbility.Item ? 0x1408u : 0x100520Du,
            StatusAttack = 255, Hit = 255, ElementPercent = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        BattleNativeAction scan = remedy with { Command = 2, ActionId = 50, KernelSection = 1, MagicId = 40, AttackType = 12, TargetFlags = 0x50, Statuses0 = 0, Statuses1 = 0, StatusAttack = 0 };
        BattleNativeAction potion = remedy with { Command = 4, ActionId = 1, KernelSection = 7, MagicId = 1, AttackType = 4, Power = 40, TargetFlags = 0x10, Statuses0 = 0, Statuses1 = 0 };
        BattleCombatantDefinition caster = new()
        {
            Id = "caster", Name = "Caster", ModelId = 0, IsPlayer = true, Level = 20, Magic = 50, MaximumHp = 100, InitialAtb = BattleSession.AtbMaximum,
            Abilities = [BattleAbility.Attack, BattleAbility.Magic, BattleAbility.Item, BattleAbility.Draw],
            NativeCommands = nativeMugItem != 0 ? [new(12, "Mug", 0x50, 0)] : [],
            NativeCommandSlots = nativeMugItem != 0 ? [12, 2, 4, 6] : [],
            MagicStocks = ability == BattleAbility.Magic && count > 0 ? [new(50, 3), new(id, count)] : [new(50, 3)]
        };
        BattleDefinition definition = new()
        {
            EncounterId = 142,
            NativeFlags = nativeFlags,
            NativeFieldBattleRules = nativeRules,
            NativeScannedModels = new(NativeInputConfiguration.OriginalInitHash, [0, 0, 0, 0, 0]),
            NativeActions = [remedy, scan, potion],
            Items = ability == BattleAbility.Item ? [new(id, count), new(1, 1)] : [new(1, 1)],
            ActionDefinitions =
            [
                new(ability, id, remedy.Name!, BattleActionEffect.Native, 0, true, partywide, DrawResist: 0) { NativeAction = remedy },
                new(BattleAbility.Magic, 50, "Scan", BattleActionEffect.Scan, 0, false) { NativeAction = scan },
                new(BattleAbility.Item, 1, "Potion", BattleActionEffect.Native, 40, true) { NativeAction = potion }
            ],
            Combatants =
            [
                caster,
                new() { Id = "target", Name = "Target", ModelId = 2, IsPlayer = true, MaximumHp = 100, Abilities = [BattleAbility.Attack] },
                new() { Id = "other", Name = "Other", ModelId = 3, IsPlayer = true, MaximumHp = 100, InitialAtb = otherItemUser ? BattleSession.AtbMaximum : 0,
                    Abilities = otherItemUser ? [BattleAbility.Attack, BattleAbility.Item] : [BattleAbility.Attack] },
                new() { Id = "enemy", Name = "Enemy", ModelId = 16, Level = 7, MaximumHp = 100, NativeAi = nativeAi, NativeMug = nativeMugItem == 0 ? null : new(64, 10, 20, Enumerable.Repeat(new BattleStock(nativeMugItem, 4), 12).ToImmutableArray()), NativeDrawSlots = [new(draw ? (byte)id : (byte)0, 0), new(0, 0), new(0, 0), new(0, 0)] }
            ]
        };
        if (solo)
        {
            definition = definition with { Combatants = [caster, definition.Combatants[^1]] };
        }
        BattleSession battle = CreateHosted(definition);
        if (!spent)
        {
            return battle;
        }
        BattleSnapshot snapshot = battle.CaptureForContinuation() with { StrategicActionUses = ImmutableHashSet.Create(new BattleStrategicActionUse("caster", ability, id)) };
        return RestoreHosted(snapshot);
    }

    private static BattleCombatant Actor(BattleSession battle, string id) => battle.Combatants.Single(actor => actor.Id == id);

    private static void SetStatus(BattleCombatant target, ushort saved, uint transient)
    {
        target.NativeStatus0 = saved;
        target.NativeStatus1 = transient;
        foreach (int timer in new[] { 3, 10, 12 })
        {
            target.NativeStatusTimers[timer] = (transient & (1u << timer)) != 0 ? (short)300 : (short)-1111;
        }
    }

    private static void Complete(BattleSession battle, bool draw = false)
    {
        for (int frame = 0; frame < 24 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            StepHosted(battle, prepareDraw: draw);
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
    }
}
