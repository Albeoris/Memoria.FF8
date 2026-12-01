namespace Memoria.FF8.Runtime.Tests;

public sealed class AngelWingWeaponPolicyTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(95, 1)]
    [InlineData(96, 2)]
    [InlineData(255, 2)]
    public void WeightedChoiceUsesUnsignedByteAndStrictCumulativeBoundary(byte roll, int expected)
    {
        AngelWingWeaponPolicy policy = new([new(5, [new(1, 96), new(2, 160)])]);
        policy.Validate();
        Assert.Equal(expected, policy.ForWeapon(5)!.Select(roll));
        Assert.Null(policy.ForWeapon(6));
    }

    [Theory]
    [InlineData(5, 1, "enemy-0", 1)]
    [InlineData(6, 2, "enemy-0", 1)]
    [InlineData(7, 3, "ally", 1)]
    public void WeaponRuleQueuesExactlyOneFreeNativeSpellAndForkContinues(int weapon, int spell, string anchor, int draws)
    {
        BattleSession battle = Create(weapon);
        NativeBattleRandomState before = battle.Capture().Random!;
        NativeBattleRandomState expected = before;
        for (int index = 0; index < draws; index++)
        {
            expected = expected.Draw(out _);
        }
        DetachedExpandedAiFixture.InvokeBattle(battle, "DispatchNativeCompelledActors");
        BattleAttackCommand command = Assert.Single(battle.QueuedActions);
        Assert.Equal((spell, anchor), ((int)command.ActionId, command.TargetId));
        Assert.True(command.FreeNativeMagic);
        Assert.Null(command.MagicReservationId);
        Assert.Empty(command.AngelWingCasts);
        DetachedExpandedAiFixture.AssertSameRandom(expected, battle.Capture().Random);

        BattleSession fork = battle.ForkForContinuation();
        for (int index = 0; index < 64 && !fork.Events.Any(item => item.Kind == "ActionComplete"); index++)
        {
            NativeBattleLogicalHostFixture.StepHosted(battle);
            NativeBattleLogicalHostFixture.StepHosted(fork);
        }
        Assert.Single(fork.Events, item => item.Kind == "ActionComplete");
        Assert.Contains(fork.Events, item => item.Kind == "EffectContact" && item.TargetId == anchor);
        Assert.Equal(1, Assert.Single(fork.Combatants[0].MagicStocks).Count);
        DetachedExpandedAiFixture.AssertSameContinuation(battle, fork);
    }

    [Fact]
    public void UnmatchedWeaponCannotActivateAndDoesNotConsumeRandom()
    {
        BattleSession battle = Create(8);
        NativeBattleRandomState before = battle.Capture().Random!;
        Assert.Equal(false, DetachedExpandedAiFixture.InvokeBattle(battle, "CanCastAngelWing", battle.Combatants[0]));
        DetachedExpandedAiFixture.AssertSameRandom(before, battle.Capture().Random);
    }

    private static BattleSession Create(int weapon)
    {
        BattleNativeAction first = Spell(1, 0x44);
        BattleNativeAction second = Spell(2, 0x44);
        BattleNativeAction support = Spell(3, 0x04) with { AttackType = 3 };
        BattleNativeAction[] actions = [first, second, support];
        BattleCombatantDefinition Combatant(string id, int model, bool player)
        {
            return new() { Id = id, Name = id, IsPlayer = player, ModelId = model, CurrentHp = 100, MaximumHp = 500 };
        }
        BattleDefinition definition = new()
        {
            Combatants = [Combatant("ally", 1, true) with { WeaponId = weapon, InitialAtb = BattleSession.AtbMaximum, NativeStatus1 = 0x2000000,
                NativeMagicInventory = BattleCombatant.ExpandMagicStocks([new BattleStock(1, 1)]) }, Combatant("enemy-0", 2, false)],
            ActionDefinitions = actions.Select(action => new BattleActionDefinition(BattleAbility.Magic, action.ActionId, action.Name!, BattleActionEffect.Native, action.Power, action.ActionId == 3) { NativeAction = action }).ToArray(),
            NativeActions = actions,
            InitialRandom = NativeBattleRandomState.ForecastPhase(8),
            AngelWingWeaponPolicy = new([new(5, [new(1, 256)]), new(6, [new(2, 256)]), new(7, [new(3, 256)])])
        };
        return NativeBattleLogicalHostFixture.CreateHosted(definition);
    }

    private static BattleNativeAction Spell(byte id, byte flags)
    {
        return new(2, id, 1, id) { Name = $"Spell {id}", MagicId = id, AttackType = 2, Power = 22, HitCount = 1, TargetFlags = flags,
            AttackFlags = 1, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0,
            Hit = null, Critical = null, PowerModifier = null, LevelModifier = null,
            RawRecord = [.. new byte[60]], SupplementalRecord = [] };
    }
}
