namespace Memoria.FF8.Runtime.Tests;

public sealed class PostActionHpCostTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(9, 0)]
    [InlineData(29, 3)]
    [InlineData(1000, 150)]
    public void DivisionPrecedesMultiplication(int maximumHp, int expected)
    {
        PostActionHpCost rule = new(15, 15, 5, 3, 4);
        rule.Validate();
        Assert.Equal(expected, rule.Calculate(maximumHp));
    }

    [Fact]
    public void IndependentActionCostDebitsTheCasterOnceAfterBothTargetsAndRestores()
    {
        BattleSession charged = Create(costed: true);
        BattleSession original = Create(costed: false);
        charged.QueueAction("caster", "enemy-0", BattleAbility.Magic, 1);
        original.QueueAction("caster", "enemy-0", BattleAbility.Magic, 1);
        Assert.Equal(129, charged.Combatants[0].CurrentHp);
        BattleSession continuation = charged.ForkForContinuation();
        Complete(charged);
        Complete(original);
        Complete(continuation);
        Assert.Equal(111, charged.Combatants[0].CurrentHp);
        Assert.Equal(129, original.Combatants[0].CurrentHp);
        Assert.Equal(2, charged.Events.Count(item => item.Kind == "EffectContact" && item.TargetId?.StartsWith("enemy-", StringComparison.Ordinal) == true));
        BattleEvent cost = Assert.Single(charged.Events, item => item.Kind == "Damage" && item.Message.StartsWith("Test spell HP cost:", StringComparison.Ordinal));
        Assert.Equal(("caster", 18), (cost.TargetId, cost.Amount));
        Assert.Equal(original.Combatants.Skip(1).Select(actor => actor.CurrentHp), charged.Combatants.Skip(1).Select(actor => actor.CurrentHp));
        DetachedExpandedAiFixture.AssertSameRandom(original.Capture().Random, charged.Capture().Random);
        DetachedExpandedAiFixture.AssertSameContinuation(charged, continuation);
    }

    [Fact]
    public void InterruptedActionDoesNotDebitAndCompletedActionCanKoCaster()
    {
        BattleSession interrupted = Create(costed: true);
        interrupted.QueueAction("caster", "enemy-0", BattleAbility.Magic, 1);
        foreach (BattleCombatant target in interrupted.Combatants.Where(actor => !actor.IsPlayer))
        {
            target.Untargetable = true;
        }
        NativeBattleLogicalHostFixture.StepHosted(interrupted);
        Assert.Single(interrupted.Events, item => item.Kind == "Cancelled");
        Assert.Equal(129, interrupted.Combatants[0].CurrentHp);
        Assert.DoesNotContain(interrupted.Events, item => item.Message.Contains("HP cost", StringComparison.Ordinal));

        BattleSession defeated = Create(costed: true, currentHp: 1);
        defeated.QueueAction("caster", "enemy-0", BattleAbility.Magic, 1);
        Complete(defeated);
        Assert.Equal(0, defeated.Combatants[0].CurrentHp);
    }

    private static void Complete(BattleSession battle)
    {
        for (int step = 0; step < 64 && !battle.Events.Any(item => item.Kind == "ActionComplete"); step++)
        {
            NativeBattleLogicalHostFixture.StepHosted(battle);
        }
        Assert.Single(battle.Events, item => item.Kind == "ActionComplete");
    }

    private static BattleSession Create(bool costed, int currentHp = 129)
    {
        BattleNativeAction spell = new(2, 1, 1, 1)
        {
            Name = "Test spell", MagicId = 1, AttackType = 2, Power = 10, HitCount = 1, TargetFlags = 0x44,
            AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0,
            Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [.. new byte[60]], SupplementalRecord = []
        };
        BattleDefinition definition = new()
        {
            Combatants = [
                new() { Id = "caster", Name = "Caster", ModelId = 1, IsPlayer = true, CurrentHp = currentHp, MaximumHp = 129, Magic = 20,
                    NativeDeathCount = 0, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Magic], NativeMagicInventory = BattleCombatant.ExpandMagicStocks([new BattleStock(1, 2)]) },
                new() { Id = "enemy-0", Name = "First", ModelId = 2, CurrentHp = 500, MaximumHp = 500 },
                new() { Id = "enemy-1", Name = "Second", ModelId = 3, CurrentHp = 500, MaximumHp = 500 }],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Test spell", BattleActionEffect.Native, 10, false) { NativeAction = spell }],
            NativeActions = [spell],
            PostActionHpCosts = costed ? [new(2, 1, 5, 3, 4)] : [],
            InitialRandom = NativeBattleRandomState.ForecastPhase(8)
        };
        return NativeBattleLogicalHostFixture.CreateHosted(definition);
    }
}
