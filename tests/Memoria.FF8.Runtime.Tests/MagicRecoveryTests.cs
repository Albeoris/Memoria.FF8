using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class MagicRecoveryTests
{
    [Theory]
    [InlineData(0x10, 0u)]
    [InlineData(0x20, 0u)]
    [InlineData(0, 0x4000u)]
    [InlineData(0, 0x2000000u)]
    public void AutomaticCallbackReadinessDoesNotBypassSilenceOrCompelledControl(ushort savedStatus, uint battleStatus)
    {
        BattleSession seed = Create([Spell(1, BattleActionEffect.Heal, 20)], [Ally("ally", 100)]);
        BattleDefinition definition = seed.ReadDefinition();
        BattleSession battle = new(definition with
        {
            Combatants = [definition.Combatants[0] with { NativeStatus0 = savedStatus, NativeStatus1 = battleStatus }, .. definition.Combatants.Skip(1)]
        }, BattleAtbMode.TurnBased);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == "caster");
        typeof(BattleSession).GetMethod("QueueExpandedAiCallback", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(battle, [caster, 2, null]);
        string before = JsonSerializer.Serialize(battle.Capture());
        Assert.Null(battle.PreviewMagicRecovery("caster"));
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Fact]
    public void RevivalPrecedesStatusAndHealingAndPrefersFullLife()
    {
        BattleSession battle = Create([Spell(1, BattleActionEffect.Heal, 20), Spell(2, BattleActionEffect.Revive, 0), Spell(3, BattleActionEffect.Revive, 1)], [Ally("fallen", 0)]);
        BattleMagicRecoveryChoice choice = Assert.IsType<BattleMagicRecoveryChoice>(battle.PreviewMagicRecovery("caster"));
        Assert.Equal(3, choice.ActionId);
        Assert.Equal("fallen", choice.TargetId);
    }

    [Fact]
    public void StatusRecoveryCountsStatusesOnOneAllyAndPrecedesHpRecovery()
    {
        BattleActionDefinition esuna = Spell(2, BattleActionEffect.RemoveStatus, 0) with { NativeAction = Native(2, 4, 0) with { Statuses0 = 0x1A } };
        BattleActionDefinition eyeDrops = Spell(3, BattleActionEffect.RemoveStatus, 0) with { NativeAction = Native(3, 4, 0) with { Statuses0 = 8 } };
        BattleSession battle = Create([Spell(1, BattleActionEffect.Heal, 20), esuna, eyeDrops], [Ally("one", 1000) with { NativeStatus0 = 8 }, Ally("two", 1000) with { NativeStatus0 = 0x12 }]);
        BattleMagicRecoveryChoice choice = Assert.IsType<BattleMagicRecoveryChoice>(battle.PreviewMagicRecovery("caster"));
        Assert.Equal(2, choice.ActionId);
        Assert.Equal("two", choice.TargetId);
    }

    [Fact]
    public void ChoosesWeakestReliableHealForLargestAbsoluteHpDeficit()
    {
        BattleSession battle = Create([Spell(1, BattleActionEffect.Heal, 20), Spell(2, BattleActionEffect.Heal, 40), Spell(3, BattleActionEffect.Heal, 80)], [Ally("small", 50) with { MaximumHp = 100 }, Ally("large", 100)], casterHp: 1000);
        BattleMagicRecoveryChoice choice = Assert.IsType<BattleMagicRecoveryChoice>(battle.PreviewMagicRecovery("caster"));
        Assert.Equal(2, choice.ActionId);
        Assert.Equal("large", choice.TargetId);
        Assert.True(choice.FullRecoveryProbability >= 0.8);
    }

    [Fact]
    public void FallsBackToStrongestHealWhenNoCastCanRestoreAllMissingHp()
    {
        BattleSession battle = Create([Spell(1, BattleActionEffect.Heal, 1), Spell(2, BattleActionEffect.Heal, 2)], [Ally("ally", 1)], casterHp: 1000);
        BattleMagicRecoveryChoice choice = Assert.IsType<BattleMagicRecoveryChoice>(battle.PreviewMagicRecovery("caster"));
        Assert.Equal(2, choice.ActionId);
        Assert.Equal(0, choice.FullRecoveryProbability);
    }

    [Fact]
    public void ReliabilityBoundaryUsesAtLeastEightyPercentRatherThanExpectedHealing()
    {
        BattleDamageForecast forecast = BattleActionForecaster.FromNativePhases(draw => NativeBattleDamage.Cure(20, 20, draw()), 1);
        int threshold = forecast.Distribution.Keys.Where(amount => forecast.Distribution.Where(sample => sample.Key >= amount).Sum(sample => sample.Value) >= 0.8).Max();
        BattleActionDefinition[] spells = [Spell(1, BattleActionEffect.Heal, 20), Spell(2, BattleActionEffect.Heal, 40)];
        BattleSession reliable = Create(spells, [Ally("ally", 1000 - threshold)], casterHp: 1000);
        BattleSession insufficient = Create(spells, [Ally("ally", 999 - threshold)], casterHp: 1000);
        Assert.Equal(1, reliable.PreviewMagicRecovery("caster")!.ActionId);
        Assert.Equal(2, insufficient.PreviewMagicRecovery("caster")!.ActionId);
    }

    [Theory]
    [InlineData(0x40, 0)]
    [InlineData(4, 0)]
    [InlineData(0, 0x80)]
    public void NativeHealingDoesNotChooseZombiePetrifiedOrReflectingAlly(int saved, uint statuses)
    {
        BattleActionDefinition cure = Spell(1, BattleActionEffect.Heal, 20) with { NativeAction = Native(1, 3, 20) with { AttackFlags = 0x10 } };
        BattleSession battle = Create([cure], [Ally("ally", 1) with { NativeStatus0 = (ushort)saved, NativeStatus1 = statuses }], casterHp: 1000);
        Assert.Null(battle.PreviewMagicRecovery("caster"));
    }

    [Theory]
    [InlineData(5, 8, 1003, 125)]
    [InlineData(5, 4, 1003, 250)]
    [InlineData(5, 4, 3, 1)]
    [InlineData(6, 4, 1003, 1003)]
    public void Selected_native_revival_amount_matches_preview_and_the_committed_contact(byte type, int divisor, int maximumHp, int expected)
    {
        BattleActionDefinition revive = Spell(1, BattleActionEffect.Revive, 0) with { NativeAction = Native(1, type, 0) with { MagicId = type == 5 ? (ushort)35 : (ushort)27, Statuses0 = 1, TargetFlags = 0x15, AttackFlags = 0xF1 } };
        BattleSession battle = Create([revive], [Ally("fallen", 0) with { MaximumHp = maximumHp }], revivalDivisor: divisor, hosted: true);
        BattleMagicRecoveryChoice choice = Assert.IsType<BattleMagicRecoveryChoice>(battle.PreviewMagicRecovery("caster"));
        Assert.Equal(expected, choice.ExpectedHealing);
        battle.QueueAction("caster", "fallen", BattleAbility.Magic, revive.Id);
        for (int tick = 0; tick < 40 && !battle.Events.Any(item => item.Kind == "Healing"); tick++)
        {
            StepHosted(battle);
        }
        BattleCombatant revived = battle.Combatants.Single(actor => actor.Id == "fallen");
        Assert.True(revived.CurrentHp == expected, string.Join(Environment.NewLine, battle.Events.Select(item => $"{item.Kind} {item.TargetId} {item.Message}")));
        Assert.True(revived.IsAlive);
        Assert.Equal(expected, Assert.Single(battle.Events, item => item.Kind == "Healing").Amount);
    }

    [Fact]
    public void NativeRevivalRespectsFieldProhibition()
    {
        BattleActionDefinition life = Spell(1, BattleActionEffect.Revive, 0) with { NativeAction = Native(1, 5, 0) };
        BattleSession battle = Create([life], [Ally("fallen", 0)], fieldRules: 0x40);
        Assert.Null(battle.PreviewMagicRecovery("caster"));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(255, true)]
    public void NativePercentageRecoveryUsesHitCheckAndIgnoresShell(int hit, bool useful)
    {
        BattleActionDefinition cure = Spell(1, BattleActionEffect.FullHeal, 16) with { NativeAction = Native(1, 32, 16) with { Hit = (byte)hit } };
        BattleSession battle = Create([cure], [Ally("ally", 1) with { NativeStatus1 = 0x40 }], casterHp: 1000);
        BattleMagicRecoveryChoice? choice = battle.PreviewMagicRecovery("caster");
        if (useful)
        {
            Assert.NotNull(choice);
            Assert.Equal(1000, choice.ExpectedHealing);
            Assert.Equal(1, choice.FullRecoveryProbability);
        }
        else
        {
            Assert.Null(choice);
        }
    }

    [Fact]
    public void ForecastUsesNativePhasesAndShellSignedRoundingWithoutMutatingSession()
    {
        BattleActionDefinition cure = Spell(1, BattleActionEffect.Heal, 20) with { NativeAction = Native(1, 3, 20) };
        BattleSession battle = Create([cure], [Ally("ally", 400) with { NativeStatus1 = 0x40 }], casterHp: 1000);
        string before = JsonSerializer.Serialize(battle.Capture());
        BattleMagicRecoveryChoice choice = Assert.IsType<BattleMagicRecoveryChoice>(battle.PreviewMagicRecovery("caster"));
        BattleDamageForecast expected = BattleActionForecaster.FromNativePhases(draw => -(-NativeBattleDamage.Cure(20, 20, draw()) >> 1), 600);
        Assert.Equal(expected.ExpectedDamage, choice.ExpectedHealing);
        Assert.Equal(expected.KillProbability, choice.FullRecoveryProbability);
        Assert.Equal(choice, battle.PreviewMagicRecovery("caster"));
        Assert.Equal(before, JsonSerializer.Serialize(battle.Capture()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void WeightedBattleCureMatchesPreviewAndPreservesRandomContinuation(byte power)
    {
        BattleActionDefinition cure = Spell(1, BattleActionEffect.Heal, power) with { NativeAction = Native(1, 3, power) };
        BattleCombatantDefinition[] allies = [Ally("ally", 100) with { MaximumHp = 2000 }];
        BattleSession stock = Create([cure], allies, casterHp: 1000, hosted: true);
        BattleSession selected = Create([cure], allies, casterHp: 1000, hosted: true, healingStat: new(48, 55, 67, 10000, 15, true));
        int baseHp = power * (48 * 20 + 55 * 80) * 67 / 10000 + 15;
        string before = JsonSerializer.Serialize(selected.Capture());
        BattleMagicRecoveryChoice choice = Assert.IsType<BattleMagicRecoveryChoice>(selected.PreviewMagicRecovery("caster"));
        BattleDamageForecast expected = BattleActionForecaster.FromNativePhases(draw => baseHp * (draw() % 33 + 240) / 256, 1900);
        Assert.Equal(expected.ExpectedDamage, choice.ExpectedHealing);
        Assert.Equal(before, JsonSerializer.Serialize(selected.Capture()));
        stock.QueueAction("caster", "ally", BattleAbility.Magic, cure.Id);
        selected.QueueAction("caster", "ally", BattleAbility.Magic, cure.Id);
        BattleSession restored = selected.ForkForContinuation();
        for (int tick = 0; tick < 40 && !selected.Events.Any(item => item.Kind == "Healing"); tick++)
        {
            StepHosted(stock);
            StepHosted(selected);
            StepHosted(restored);
        }
        int restoredHp = selected.Combatants.Single(actor => actor.Id == "ally").CurrentHp - 100;
        Assert.Contains(restoredHp, expected.Distribution.Keys);
        if (power > 0)
        {
            int stockHp = stock.Combatants.Single(actor => actor.Id == "ally").CurrentHp - 100;
            Assert.Contains(Enumerable.Range(0, 33), roll => stockHp == NativeBattleDamage.Cure(20, power, roll) && restoredHp == baseHp * (roll + 240) / 256);
        }
        DetachedExpandedAiFixture.AssertSameRandom(stock.Capture().Random, selected.Capture().Random);
        Assert.Equal(JsonSerializer.Serialize(selected.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void WeightedRevivalUsesCasterStatOnlyForOffensiveZombieContacts(byte type)
    {
        const byte power = 60;
        BattleActionDefinition revive = Spell(1, BattleActionEffect.Revive, power) with { NativeAction = Native(1, type, power) with { TargetFlags = 0x15, AttackFlags = 0xF1 } };
        NativeHealingStatRule rule = new(48, 55, 67, 10000, 15, true);
        BattleCombatantDefinition zombie = Ally("zombie", 1000) with { NativeStatus0 = 0x40, Spirit = 40, MaximumHp = 5000, CurrentHp = 5000 };
        BattleSession stock = Create([revive], [zombie], casterHp: 1000, hosted: true);
        BattleSession selected = Create([revive], [zombie], casterHp: 1000, hosted: true, healingStat: rule);
        stock.QueueAction("caster", "zombie", BattleAbility.Magic, revive.Id);
        selected.QueueAction("caster", "zombie", BattleAbility.Magic, revive.Id);
        for (int tick = 0; tick < 40 && !selected.Events.Any(item => item.Kind == "Damage"); tick++)
        {
            StepHosted(stock);
            StepHosted(selected);
        }
        int stockDamage = Assert.Single(stock.Events, item => item.Kind == "Damage").Amount;
        int selectedDamage = Assert.Single(selected.Events, item => item.Kind == "Damage").Amount;
        Assert.Contains(Enumerable.Range(0, 33), roll => stockDamage == NativeBattleDamage.Magic(20, 40, power, roll, false)
            && selectedDamage == NativeBattleDamage.Magic((48 * 20 + 55 * 80) / 103, 40, power, roll, false));
        DetachedExpandedAiFixture.AssertSameRandom(stock.Capture().Random, selected.Capture().Random);

        BattleSession fallen = Create([revive], [Ally("fallen", 0)], casterHp: 1000, hosted: true, healingStat: rule);
        fallen.QueueAction("caster", "fallen", BattleAbility.Magic, revive.Id);
        for (int tick = 0; tick < 40 && !fallen.Events.Any(item => item.Kind == "Healing"); tick++)
        {
            StepHosted(fallen);
        }
        Assert.Equal(type == 5 ? 125 : 1000, Assert.Single(fallen.Events, item => item.Kind == "Healing").Amount);
    }

    [Fact]
    public void UnavailableAndUnstockedMagicAreNotCandidates()
    {
        BattleActionDefinition[] actions = [Spell(1, BattleActionEffect.Heal, 20) with { Available = false }, Spell(2, BattleActionEffect.Heal, 40)];
        BattleSession battle = Create(actions, [Ally("ally", 1)], casterHp: 1000, stocks: [new(1, 5)]);
        Assert.Null(battle.PreviewMagicRecovery("caster"));
    }

    private static BattleActionDefinition Spell(int id, BattleActionEffect effect, int power)
    {
        return new(BattleAbility.Magic, id, $"Spell {id}", effect, power, true);
    }

    private static BattleCombatantDefinition Ally(string id, int hp)
    {
        return new() { Id = id, Name = id, IsPlayer = true, MaximumHp = 1000, CurrentHp = hp, NativeStatus0 = hp == 0 ? (ushort)1 : (ushort)0 };
    }

    private static BattleSession Create(BattleActionDefinition[] actions, BattleCombatantDefinition[] allies, int casterHp = 500, byte fieldRules = 0, BattleStock[]? stocks = null, int revivalDivisor = 8, bool hosted = false, NativeHealingStatRule? healingStat = null)
    {
        BattleCombatantDefinition caster = Ally("caster", casterHp) with { InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic], Magic = 20, Spirit = 80, MagicStocks = stocks ?? actions.Select(action => new BattleStock(action.Id, 5)).ToArray() };
        BattleDefinition definition = new()
        {
            Name = "Magic recovery",
            Tuning = new() { BattleMinorRevivalDivisor = revivalDivisor, HealingStat = healingStat },
            NativeFieldBattleRules = fieldRules,
            Combatants = [caster, .. allies, new() { Id = "enemy", Name = "Enemy", MaximumHp = 1000, CurrentHp = 1000 }],
            NativeActions = actions.Select(action => action.NativeAction).OfType<BattleNativeAction>().ToArray(),
            ActionDefinitions = actions
        };
        return hosted ? CreateHosted(definition) : new(definition, BattleAtbMode.TurnBased);
    }

    private static BattleNativeAction Native(int id, byte type, byte power)
    {
        return new(2, (ushort)id, 1, id)
        {
            MagicId = (ushort)id,
            AttackType = type,
            Power = power,
            HitCount = 1,
            TargetFlags = 0x20,
            AttackFlags = 0,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = 0,
            StatusAttack = 255,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = 255,
            Critical = 0,
            PowerModifier = 0,
            LevelModifier = 0,
            RawRecord = ImmutableArray<byte>.Empty,
            SupplementalRecord = ImmutableArray<byte>.Empty
        };
    }
}
