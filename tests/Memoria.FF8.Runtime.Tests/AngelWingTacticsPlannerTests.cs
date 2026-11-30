using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class AngelWingTacticsPlannerTests
{
    private const uint AngelWing = 1u << 25;
    private const uint Double = 1u << 17;
    private const uint Triple = 1u << 18;

    private static readonly AngelWingPolicy Policy = new(
        [
            new([], [AngelWingSpellSlot.Attack]),
            new([NativeStatusId.Double], [AngelWingSpellSlot.EnemyUtility, AngelWingSpellSlot.Attack]) { FillMissingUtility = true },
            new([NativeStatusId.Triple], [AngelWingSpellSlot.EnemyUtility, AngelWingSpellSlot.AllyUtility, AngelWingSpellSlot.Attack]) { FillMissingUtility = true },
            new([NativeStatusId.Double, NativeStatusId.Triple], [AngelWingSpellSlot.EnemyUtility, AngelWingSpellSlot.AllyUtility, AngelWingSpellSlot.ElementalAttack, AngelWingSpellSlot.ElementalAttack, AngelWingSpellSlot.ElementalAttack, AngelWingSpellSlot.Attack])
        ],
        [AngelWingElement.Fire, AngelWingElement.Ice, AngelWingElement.Lightning], 100, 20, true, []);

    private static readonly AngelWingPolicy RevisedPolicy = new(
        [
            new([], [AngelWingSpellSlot.Attack]),
            new([NativeStatusId.Triple], [AngelWingSpellSlot.UtilityOrAttack, AngelWingSpellSlot.Attack, AngelWingSpellSlot.AttackOrUtility]),
            new([NativeStatusId.Double], [AngelWingSpellSlot.UtilityOrAttack, AngelWingSpellSlot.AttackOrUtility])
        ],
        [], 100, 20, false, [NativeStatusId.Invincible])
    {
        ExcludedUtilityStatuses = [NativeStatusId.Reflect, NativeStatusId.Petrify, NativeStatusId.Petrifying]
    };

    [Theory]
    [InlineData(Double, 2)]
    [InlineData(Triple, 3)]
    [InlineData(Double | Triple, 3)]
    public void RevisedSequenceOpensWithHealingAndUsesTheStrongestDistinctAttacks(uint statuses, int count)
    {
        BattleNativeAction fire = Spell(1, 30, element: AngelWingElement.Fire);
        BattleNativeAction firaga = Spell(2, 40, element: AngelWingElement.Fire);
        BattleNativeAction ice = Spell(3, 20, element: AngelWingElement.Ice);
        BattleNativeAction lightning = Spell(4, 10, element: AngelWingElement.Lightning);
        BattleNativeAction cure = Spell(5, 30, flags: 0x10) with { AttackType = 3 };
        BattleSession battle = Create(statuses, [fire, firaga, ice, lightning, cure], [Enemy("enemy")], [Ally("wounded", 400)]);

        ImmutableArray<AngelWingTacticCast> plan = battle.PlanAngelWingTactics(battle.Combatants[0], RevisedPolicy);

        Assert.Equal(new byte[] { 5, 2, 1 }.Take(count), plan.Select(cast => cast.SpellId));
        Assert.Equal(AngelWingSpellSlot.AllyUtility, plan[0].Slot);
        Assert.All(plan.Skip(1), cast => Assert.Equal(AngelWingSpellSlot.Attack, cast.Slot));
    }

    [Fact]
    public void RevisedSequenceExcludesReflectAndBothFormsOfPetrificationAndUsesThreeAttacks()
    {
        BattleNativeAction flare = Spell(1, 30);
        BattleNativeAction fire = Spell(2, 20, element: AngelWingElement.Fire);
        BattleNativeAction ice = Spell(3, 15, element: AngelWingElement.Ice);
        BattleNativeAction reflect = Spell(4, 0, flags: 0x10) with { Statuses1 = 0x80, StatusAttack = 255 };
        BattleNativeAction petrify = Spell(5, 0) with { Statuses0 = 4, StatusAttack = 255 };
        BattleNativeAction petrifying = Spell(6, 0) with { Statuses1 = 0x1000, StatusAttack = 255 };
        BattleCombatantDefinition enemy = Enemy("enemy") with { NativeStatusResistances = Enumerable.Repeat((byte)100, 40).ToArray() };
        BattleSession battle = Create(Double | Triple, [flare, fire, ice, reflect, petrify, petrifying], [enemy]);

        Assert.Equal(new byte[] { 1, 2, 3 }, battle.PlanAngelWingTactics(battle.Combatants[0], RevisedPolicy).Select(cast => cast.SpellId));
    }

    [Theory]
    [InlineData(Double)]
    [InlineData(Triple)]
    public void RevisedSequenceUsesAnAdditionalUtilityWhenThereAreNoAttacks(uint statuses)
    {
        BattleNativeAction slow = Spell(1, 0) with { Statuses1 = 4, StatusAttack = 255 };
        BattleNativeAction cure = Spell(2, 30, flags: 0x10) with { AttackType = 3 };
        BattleNativeAction protect = Spell(3, 0, flags: 0x10) with { Statuses1 = 0x20, StatusAttack = 255 };
        BattleCombatantDefinition enemy = Enemy("enemy") with { NativeStatusResistances = Enumerable.Repeat((byte)100, 40).ToArray() };
        BattleSession battle = Create(statuses, [slow, cure, protect], [enemy], [Ally("wounded", 400)]);

        ImmutableArray<AngelWingTacticCast> plan = battle.PlanAngelWingTactics(battle.Combatants[0], RevisedPolicy);

        Assert.Equal(new byte[] { 2, 1 }, plan.Select(cast => cast.SpellId));
        Assert.Equal(AngelWingSpellSlot.AllyUtility, plan[0].Slot);
        Assert.Equal(AngelWingSpellSlot.EnemyUtility, plan[1].Slot);
    }

    [Fact]
    public void DamageForecastSumsAreaRecipientsAndAccountsForEveryRandomHitWithoutAdvancingRng()
    {
        BattleNativeAction single = Spell(1, 20);
        BattleNativeAction area = Spell(2, 14, flags: 0x40);
        BattleNativeAction meteor = Spell(3, 12, flags: 0x42, hits: 3);
        BattleCombatantDefinition[] enemies = [Enemy("first"), Enemy("second")];
        BattleSession withArea = Create(0, [single, area], enemies);
        Assert.IsType<BattleTargetSelection.SideGroup>(Assert.Single(Plan(withArea)).Targets.Selection);
        Assert.Equal((byte)2, Assert.Single(Plan(withArea)).SpellId);

        BattleSession withMeteor = Create(0, [single, area, meteor], enemies);
        NativeBattleRandomState before = withMeteor.Capture().Random!;
        AngelWingTacticCast cast = Assert.Single(Plan(withMeteor));
        Assert.Equal((byte)3, cast.SpellId);
        Assert.IsType<BattleTargetSelection.RandomOnSide>(cast.Targets.Selection);
        NativeBattleRandomState after = withMeteor.Capture().Random!;
        Assert.Equal(before.Lane, after.Lane);
        Assert.Equal(before.Indexes.ToArray(), after.Indexes.ToArray());
        Assert.Equal(3, withMeteor.Combatants[0].MagicStocks.Count);
    }

    [Fact]
    public void AlreadySilencedCasterHasNoTacticalSpellPlan()
    {
        BattleSession battle = Create(Double | Triple, [Spell(1, 25)], [Enemy("enemy")]);
        Assert.Single(Plan(battle));

        battle.Combatants[0].NativeStatus0 |= 0x10;

        Assert.Empty(Plan(battle));
    }

    [Fact]
    public void DamageForecastAvoidsReflectingAndAbsorbingTargets()
    {
        BattleNativeAction fire = Spell(1, 30, element: AngelWingElement.Fire) with { AttackFlags = 0x11 };
        BattleNativeAction ice = Spell(2, 15, element: AngelWingElement.Ice) with { AttackFlags = 0x11 };
        BattleCombatantDefinition reflector = Enemy("reflector") with { NativeStatus1 = 0x80 };
        BattleCombatantDefinition absorber = Enemy("absorber") with { ElementDefenses = [1_000, 800, 800, 800, 800, 800, 800, 800] };
        BattleSession battle = Create(0, [fire, ice], [reflector, absorber]);

        AngelWingTacticCast cast = Assert.Single(Plan(battle));

        Assert.Equal((byte)2, cast.SpellId);
        Assert.Equal("absorber", cast.Anchor.ActorId);
    }

    [Theory]
    [InlineData(199, 0, 4)]
    [InlineData(200, 0, 2)]
    [InlineData(199, 4, 2)]
    public void DoubleOnlyDebuffsAnEnemyBelowTheResistanceThresholdAndWithoutTheStatus(byte resistance, uint enemyStatuses, byte opening)
    {
        byte[] resistances = Enumerable.Repeat((byte)100, 40).ToArray();
        resistances[10] = resistance;
        BattleCombatantDefinition enemy = Enemy("enemy") with { NativeStatus1 = enemyStatuses, NativeStatusResistances = resistances };
        BattleNativeAction slow = Spell(4, 0) with { Statuses1 = 4, StatusAttack = 255 };
        BattleNativeAction neutral = Spell(1, 30);
        BattleNativeAction fire = Spell(2, 20, element: AngelWingElement.Fire);
        BattleSession battle = Create(Double, [slow, neutral, fire], [enemy]);

        Assert.Equal(new byte[] { opening, 1 }, Plan(battle).Select(cast => cast.SpellId).ToArray());
    }

    [Fact]
    public void DoubleChoosesTheLowestEligibleStatusResistanceOverEnemyHpAndStatusWeight()
    {
        byte[] firstResistances = Enumerable.Repeat((byte)100, 40).ToArray();
        firstResistances[10] = 110;
        firstResistances[0] = 180;
        byte[] secondResistances = Enumerable.Repeat((byte)100, 40).ToArray();
        secondResistances[10] = 140;
        secondResistances[0] = 120;
        BattleCombatantDefinition first = Enemy("first") with { CurrentHp = 200, NativeStatusResistances = firstResistances };
        BattleCombatantDefinition second = Enemy("second") with { NativeStatusResistances = secondResistances };
        BattleNativeAction slow = Spell(1, 0) with { Statuses1 = 4, StatusAttack = 255 };
        BattleNativeAction death = Spell(2, 0) with { Statuses0 = 1, StatusAttack = 255 };
        BattleNativeAction attack = Spell(3, 30);
        BattleSession battle = Create(Double, [slow, death, attack], [first, second]);

        AngelWingTacticCast opening = Plan(battle)[0];

        Assert.Equal((byte)1, opening.SpellId);
        Assert.Equal("first", opening.Anchor.ActorId);
        Assert.Equal(AngelWingSpellSlot.EnemyUtility, opening.Slot);
    }

    [Fact]
    public void DoubleSkipsLowResistanceDebuffWhenNativeApplicationChanceIsZero()
    {
        byte[] resistances = Enumerable.Repeat((byte)100, 40).ToArray();
        BattleCombatantDefinition enemy = Enemy("enemy") with { NativeStatusResistances = resistances };
        BattleNativeAction slow = Spell(1, 0) with { Statuses1 = 4, StatusAttack = 50 };
        BattleNativeAction flare = Spell(2, 30);
        BattleSession battle = Create(Double, [slow, flare], [enemy]);

        AngelWingTacticCast cast = Assert.Single(Plan(battle));

        Assert.Equal((byte)2, cast.SpellId);
        Assert.Equal(AngelWingSpellSlot.Attack, cast.Slot);
    }

    [Theory]
    [InlineData(899, true)]
    [InlineData(900, false)]
    [InlineData(901, false)]
    public void ElementalCastRequiresLessThanFullElementalResistance(int fireDefense, bool vulnerable)
    {
        BattleNativeAction fire = Spell(1, 30, element: AngelWingElement.Fire);
        BattleNativeAction flare = Spell(2, 25);
        BattleCombatantDefinition enemy = Enemy("enemy") with { ElementDefenses = [fireDefense, 800, 800, 800, 800, 800, 800, 800] };
        BattleSession battle = Create(Double | Triple, [fire, flare], [enemy]);

        byte[] expected = vulnerable ? [1, 2] : [2];
        Assert.Equal(expected, Plan(battle).Select(cast => cast.SpellId).ToArray());
    }

    [Fact]
    public void GroupElementalCastCanDamageOneTargetEvenWhenAnotherIsImmune()
    {
        BattleNativeAction areaFire = Spell(1, 30, flags: 0x40, element: AngelWingElement.Fire);
        BattleCombatantDefinition immune = Enemy("immune") with { ElementDefenses = [900, 800, 800, 800, 800, 800, 800, 800] };
        BattleCombatantDefinition vulnerable = Enemy("vulnerable");
        BattleSession allImmune = Create(Double | Triple, [areaFire], [immune, immune with { Id = "other-immune" }]);
        BattleSession mixed = Create(Double | Triple, [areaFire], [immune, vulnerable]);

        Assert.Empty(Plan(allImmune));
        AngelWingTacticCast cast = Assert.Single(Plan(mixed));
        Assert.Equal((byte)1, cast.SpellId);
        Assert.Equal(BattleTargetSide.Enemies, Assert.IsType<BattleTargetSelection.SideGroup>(cast.Targets.Selection).Side);
    }

    [Fact]
    public void DoubleDispelsAnExistingRemovableEnemyBuffWithTheActualGroupRequest()
    {
        BattleNativeAction dispel = Spell(4, 0, flags: 0x61) with { AttackType = 3, Statuses1 = 0x621F2 };
        BattleNativeAction neutral = Spell(1, 30);
        BattleNativeAction fire = Spell(2, 20, element: AngelWingElement.Fire);
        BattleCombatantDefinition enemy = Enemy("enemy") with { NativeStatus1 = 2 };
        BattleSession battle = Create(Double, [dispel, neutral, fire], [enemy]);
        BattleCombatant target = battle.Combatants.Single(actor => actor.Id == "enemy");
        target.NativeStatusTimers[1] = 60;

        Assert.Equal(new byte[] { 4, 1 }, Plan(battle).Select(cast => cast.SpellId).ToArray());
        Assert.Equal(BattleTargetSide.Both, Assert.IsType<BattleTargetSelection.SideGroup>(Plan(battle)[0].Targets.Selection).Side);

        target.NativeStatusTimers[1] = -1111;
        Assert.Equal(new byte[] { 2, 1 }, Plan(battle).Select(cast => cast.SpellId).ToArray());
    }

    [Theory]
    [InlineData(800, 3)]
    [InlineData(799, 4)]
    public void TripleHealingRequiresMoreThanTwentyPercentMissingHp(int hp, byte second)
    {
        BattleNativeAction neutral = Spell(1, 30);
        BattleNativeAction fire = Spell(2, 20, element: AngelWingElement.Fire);
        BattleNativeAction ice = Spell(3, 15, element: AngelWingElement.Ice);
        BattleNativeAction cure = Spell(4, 24, flags: 0x10) with { AttackType = 3 };
        BattleSession battle = Create(Triple, [neutral, fire, ice, cure], [Enemy("enemy")], [Ally("wounded", hp)]);

        ImmutableArray<AngelWingTacticCast> plan = Plan(battle);

        Assert.Equal(new byte[] { 2, second, 1 }, plan.Select(cast => cast.SpellId).ToArray());
        Assert.Equal(second == 4 ? "wounded" : "enemy", plan[1].Anchor.ActorId);
    }

    [Fact]
    public void TripleBuffsAnUnprotectedAllyAndSkipsProtectAfterEveryAllyHasIt()
    {
        const uint protectStatus = 0x20;
        BattleNativeAction protect = Spell(1, 0, flags: 0x10) with { Statuses1 = protectStatus, StatusAttack = 255 };
        BattleNativeAction flare = Spell(2, 30);
        BattleCombatantDefinition protectedAlly = Ally("protected", 1_000) with { NativeStatus1 = protectStatus };
        BattleCombatantDefinition unprotectedAlly = Ally("unprotected", 1_000);
        BattleSession battle = Create(Triple, [protect, flare], [Enemy("enemy")], [protectedAlly, unprotectedAlly]);
        battle.Combatants[0].NativeStatus1 |= protectStatus;

        AngelWingTacticCast support = Plan(battle)[0];
        Assert.Equal((byte)1, support.SpellId);
        Assert.Equal("unprotected", support.Anchor.ActorId);

        battle.Combatants.Single(actor => actor.Id == "unprotected").NativeStatus1 |= protectStatus;
        Assert.Equal((byte)2, Assert.Single(Plan(battle)).SpellId);
    }

    [Fact]
    public void TripleCleansesOnlyTheAllyWithARemovableAilment()
    {
        const ushort poisonStatus = 2;
        BattleNativeAction esuna = Spell(1, 0, flags: 0x10) with { AttackType = 3, Statuses0 = poisonStatus };
        BattleNativeAction flare = Spell(2, 30);
        BattleCombatantDefinition poisoned = Ally("poisoned", 1_000) with { NativeStatus0 = poisonStatus };
        BattleSession battle = Create(Triple, [esuna, flare], [Enemy("enemy")], [Ally("healthy", 1_000), poisoned]);

        AngelWingTacticCast support = Plan(battle)[0];
        Assert.Equal((byte)1, support.SpellId);
        Assert.Equal("poisoned", support.Anchor.ActorId);

        battle.Combatants.Single(actor => actor.Id == "poisoned").NativeStatus0 = 0;
        Assert.Equal((byte)2, Assert.Single(Plan(battle)).SpellId);
    }

    [Fact]
    public void TripleChoosesTheGreatestEffectiveHealAcrossTheActualRecipients()
    {
        BattleNativeAction cure = Spell(1, 35, flags: 0x10) with { AttackType = 3 };
        BattleNativeAction groupCure = Spell(2, 25, flags: 0) with { AttackType = 3 };
        BattleNativeAction flare = Spell(3, 30);
        BattleCombatantDefinition[] party = [Ally("hurt", 700), Ally("badly hurt", 400)];
        BattleCombatantDefinition[] enemies = [Enemy("enemy")];
        BattleSession single = Create(Triple, [cure, flare], enemies, party);
        BattleSession group = Create(Triple, [cure, groupCure, flare], enemies, party);

        AngelWingTacticCast bestSingle = Plan(single)[0];
        Assert.Equal((byte)1, bestSingle.SpellId);
        Assert.Equal("badly hurt", bestSingle.Anchor.ActorId);

        AngelWingTacticCast bestGroup = Plan(group)[0];
        Assert.Equal((byte)2, bestGroup.SpellId);
        Assert.Equal(BattleTargetSide.Allies, Assert.IsType<BattleTargetSelection.SideGroup>(bestGroup.Targets.Selection).Side);
    }

    [Fact]
    public void TripleRevivesBeforeChoosingHealingAndUsesTheStrongerRevival()
    {
        BattleNativeAction fire = Spell(1, 15, element: AngelWingElement.Fire);
        BattleNativeAction lightning = Spell(2, 20, element: AngelWingElement.Lightning);
        BattleNativeAction life = Spell(3, 0, flags: 0x11) with { AttackType = 5, Statuses0 = 1 };
        BattleNativeAction fullLife = Spell(4, 0, flags: 0x11) with { AttackType = 6, Statuses0 = 1 };
        BattleNativeAction cure = Spell(5, 25, flags: 0x10) with { AttackType = 3 };
        BattleSession battle = Create(Triple, [fire, lightning, life, fullLife, cure], [Enemy("enemy")], [Ally("fallen", 0), Ally("wounded", 300)]);

        ImmutableArray<AngelWingTacticCast> plan = Plan(battle);

        Assert.Equal(new byte[] { 2, 4, 1 }, plan.Select(cast => cast.SpellId).ToArray());
        Assert.Equal("fallen", plan[1].Anchor.ActorId);
        Assert.True(plan[1].Targets.AllowsKnockedOutAllies);
    }

    [Fact]
    public void TripleFallsBackToThreeDistinctAttacksWhenNoUtilityOrConfiguredElementsAreStocked()
    {
        BattleNativeAction meteor = Spell(1, 15, flags: 0x42, hits: 4);
        BattleNativeAction ultima = Spell(2, 30, flags: 0x40);
        BattleNativeAction flare = Spell(3, 18);
        BattleSession battle = Create(Triple, [meteor, ultima, flare], [Enemy("enemy")]);

        Assert.Equal(new byte[] { 1, 2, 3 }, Plan(battle).Select(cast => cast.SpellId).ToArray());
    }

    [Fact]
    public void UtilityFallbackCanBeDisabledWithoutDeclaringElementalSlots()
    {
        BattleNativeAction fire = Spell(1, 20, element: AngelWingElement.Fire);
        BattleNativeAction neutral = Spell(2, 30);
        BattleSession battle = Create(Double, [fire, neutral], [Enemy("enemy")]);
        var sequence = new AngelWingSequence([], [AngelWingSpellSlot.EnemyUtility, AngelWingSpellSlot.Attack]);
        var policy = Policy with { Sequences = [sequence] };

        Assert.Equal((byte)2, Assert.Single(battle.PlanAngelWingTactics(battle.Combatants[0], policy)).SpellId);
    }

    [Fact]
    public void UtilityFallbackCanBeEnabledAlongsideAnExplicitElementalSlot()
    {
        BattleNativeAction fire = Spell(1, 20, element: AngelWingElement.Fire);
        BattleNativeAction ice = Spell(2, 15, element: AngelWingElement.Ice);
        BattleNativeAction neutral = Spell(3, 30);
        BattleSession battle = Create(Double, [fire, ice, neutral], [Enemy("enemy")]);
        var sequence = new AngelWingSequence([], [AngelWingSpellSlot.EnemyUtility, AngelWingSpellSlot.ElementalAttack, AngelWingSpellSlot.Attack]) { FillMissingUtility = true };
        var policy = Policy with { Sequences = [sequence] };

        Assert.Equal(new byte[] { 1, 2, 3 }, battle.PlanAngelWingTactics(battle.Combatants[0], policy).Select(cast => cast.SpellId).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothStatusesSkipMissingUtilityAndUnusedElementalSlots(bool stockedFire)
    {
        BattleNativeAction meteor = Spell(1, 15, flags: 0x42, hits: 4);
        BattleNativeAction ultima = Spell(2, 30, flags: 0x40);
        BattleNativeAction flare = Spell(3, 18);
        BattleNativeAction fire = Spell(4, 12, element: AngelWingElement.Fire);
        BattleNativeAction firaga = Spell(5, 22, element: AngelWingElement.Fire);
        BattleNativeAction[] spells = stockedFire ? [meteor, ultima, flare, fire, firaga] : [meteor, ultima, flare];
        BattleSession battle = Create(Double | Triple, spells, [Enemy("enemy")]);

        byte[] expected = stockedFire ? [5, 1] : [1];
        Assert.Equal(expected, Plan(battle).Select(cast => cast.SpellId).ToArray());
    }

    [Fact]
    public void BothStatusesSpreadTheElementalAttacksAndExcludeDuplicateFamiliesFromTheFinalCast()
    {
        BattleNativeAction fire = Spell(1, 40, element: AngelWingElement.Fire);
        BattleNativeAction fira = Spell(2, 30, element: AngelWingElement.Fire);
        BattleNativeAction ice = Spell(3, 20, element: AngelWingElement.Ice);
        BattleNativeAction lightning = Spell(4, 16, element: AngelWingElement.Lightning);
        BattleNativeAction neutral = Spell(5, 10);
        BattleSession battle = Create(Double | Triple, [fire, fira, ice, lightning, neutral], [Enemy("first"), Enemy("second"), Enemy("third")]);

        ImmutableArray<AngelWingTacticCast> plan = Plan(battle);

        Assert.Equal(new byte[] { 1, 3, 4, 5 }, plan.Select(cast => cast.SpellId).ToArray());
        Assert.Equal(new[] { "first", "second", "third" }, plan.Take(3).Select(cast => cast.Anchor.ActorId).ToArray());
    }

    [Fact]
    public void TripleKeepsTheOnlyAttackForTheFinalSlotAfterAllySupport()
    {
        BattleNativeAction fire = Spell(1, 20, element: AngelWingElement.Fire);
        BattleNativeAction cure = Spell(2, 30, flags: 0x10) with { AttackType = 3 };
        BattleSession battle = Create(Triple, [fire, cure], [Enemy("enemy")], [Ally("wounded", 400)]);

        Assert.Equal(new byte[] { 2, 1 }, Plan(battle).Select(cast => cast.SpellId).ToArray());
    }

    [Fact]
    public void UnconfiguredElementCanOccurInBothUtilityAndFinalAttackSlots()
    {
        BattleNativeAction poison = Spell(1, 10, element: AngelWingElement.Poison) with { Statuses0 = 2, StatusAttack = 255 };
        BattleNativeAction strongerPoison = Spell(2, 35, element: AngelWingElement.Poison);
        BattleNativeAction ice = Spell(3, 15, element: AngelWingElement.Ice);
        BattleCombatantDefinition enemy = Enemy("enemy") with { NativeStatusResistances = Enumerable.Repeat((byte)100, 40).ToArray() };
        BattleSession battle = Create(Double | Triple, [poison, strongerPoison, ice], [enemy]);

        Assert.Equal(new byte[] { 1, 3, 2 }, Plan(battle).Select(cast => cast.SpellId).ToArray());
    }

    [Fact]
    public void SupportSkipsAStatusThePolicyBlocksOnAnAngelWingRecipient()
    {
        BattleNativeAction fire = Spell(1, 20, element: AngelWingElement.Fire);
        BattleNativeAction haste = Spell(2, 0, flags: 0x18) with { Statuses1 = 2, StatusAttack = 255 };
        BattleSession battle = Create(Triple, [fire, haste], [Enemy("enemy")]);
        Assert.Equal(new byte[] { 2, 1 }, Plan(battle).Select(cast => cast.SpellId).ToArray());

        var policy = Policy with { BlockedIncomingStatuses = [NativeStatusId.Haste] };
        var plan = battle.PlanAngelWingTactics(battle.Combatants[0], policy);
        Assert.Equal((byte)1, Assert.Single(plan).SpellId);
    }

    private static ImmutableArray<AngelWingTacticCast> Plan(BattleSession battle)
    {
        return battle.PlanAngelWingTactics(battle.Combatants[0], Policy);
    }

    private static BattleSession Create(uint bonuses, BattleNativeAction[] spells, BattleCombatantDefinition[] enemies, BattleCombatantDefinition[]? allies = null)
    {
        var caster = new BattleCombatantDefinition
        {
            Id = "caster",
            Name = "Caster",
            IsPlayer = true,
            ModelId = 1,
            CurrentHp = 1_000,
            MaximumHp = 1_000,
            NativeStatus1 = AngelWing | bonuses,
            Abilities = [BattleAbility.Attack, BattleAbility.Magic],
            MagicStocks = spells.Select(spell => new BattleStock(spell.ActionId, 2)).ToArray()
        };
        return new BattleSession(new BattleDefinition
        {
            Name = "Angel Wing planning",
            NativeFieldBattleRules = 0,
            ActionDefinitions = spells.Select(spell => new BattleActionDefinition(BattleAbility.Magic, spell.ActionId, spell.Name!, BattleActionEffect.Native, spell.Power, (spell.TargetFlags & 0x40) == 0) { NativeAction = spell }).ToArray(),
            NativeActions = spells,
            Combatants = [caster, .. (allies ?? []), .. enemies]
        }, BattleAtbMode.TurnBased);
    }

    private static BattleCombatantDefinition Enemy(string id)
    {
        return new() { Id = id, Name = id, CurrentHp = 2_000, MaximumHp = 2_000 };
    }

    private static BattleCombatantDefinition Ally(string id, int hp)
    {
        return new() { Id = id, Name = id, IsPlayer = true, ModelId = 2, CurrentHp = hp, MaximumHp = 1_000, NativeStatus0 = hp == 0 ? (ushort)1 : (ushort)0 };
    }

    private static BattleNativeAction Spell(byte id, byte power, byte flags = 0x50, byte hits = 1, AngelWingElement element = 0)
    {
        return new(2, id, 1, id)
        {
            Name = $"Spell {id}",
            MagicId = id,
            AttackType = 2,
            Power = power,
            HitCount = hits,
            TargetFlags = flags,
            AttackFlags = 1,
            DamagePresentation = 0,
            Element = (byte)element,
            ElementPercent = null,
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [.. new byte[60]],
            SupplementalRecord = []
        };
    }
}
