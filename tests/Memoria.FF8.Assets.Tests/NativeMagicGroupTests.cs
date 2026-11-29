using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeMagicGroupTests
{
    [Theory]
    [InlineData(0u, 2)]
    [InlineData(0x20u, 1)]
    public void PlayerSelectsOnlyTwoAffordableTripleTargetsAndSpendsTheirCost(uint passive, int stock)
    {
        BattleSession battle = Create(0x40000, passive, stock);
        Assert.Equal(new[] { 1, 2 }, battle.GetPlayerMagicCastCounts("caster", 1));
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy"]);
        Assert.Equal(3, Assert.Single(battle.QueuedActions).NativeMagicCastMode);
        BattleSession restored = battle.ForkForContinuation();
        StepHosted(battle);
        BattleSession active = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Complete(active);
        Assert.Equal(2, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Empty(battle.Combatants[0].MagicStocks);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(active.Capture()));
    }

    [Fact]
    public void TripleSingleKeepsThreeSelectableTargetsWithOneAvailableStock()
    {
        BattleSession battle = Create(0x40000, 0x40, 1);
        Assert.Equal(new[] { 1, 3 }, battle.GetPlayerMagicCastCounts("caster", 1));
    }

    [Fact]
    public void HistoricalRepeatedMagicWithoutCastModeStillLoadsAndCompletes()
    {
        BattleSession battle = Create(0x40000, 0, 3);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        BattleSnapshot historical = battle.CaptureForContinuation();
        Assert.Equal(0, Assert.Single(historical.QueuedActions).NativeMagicCastMode);
        BattleSession restored = RestoreHosted(historical);
        Complete(battle);
        Complete(restored);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(0x40000u, 2, 3, 0u)]
    [InlineData(0x40000u, 1, 3, 0u)]
    [InlineData(0x40000u, 1, 3, 0x20u)]
    [InlineData(0x20000u, 1, 2, 0u)]
    public void SelectingMoreTargetsThanTheStockCanFundLeavesTheQueueAndStockIntact(uint status, int stock, int targets, uint passive)
    {
        BattleSession battle = Create(status, passive, stock);
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: Enumerable.Repeat("enemy", targets).ToArray()));
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(stock, Assert.Single(battle.Combatants[0].MagicStocks).Count);
    }

    [Theory]
    [InlineData(0x20000, 2, 0, 2)]
    [InlineData(0x40000, 3, 0, 3)]
    [InlineData(0x20000, 2, 0x20, 1)]
    [InlineData(0x40000, 3, 0x40, 1)]
    [InlineData(0x60000, 2, 0x40, 1)]
    [InlineData(0x40000, 3, 0x20, 2)]
    public void OriginalRepeatedMagicKeepsOneSpellWithDistinctTargetMasksAndExactStockCost(uint status, int count, uint passive, int cost)
    {
        BattleSession battle = Create(status, passive, cost);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: Enumerable.Repeat("enemy", count).ToArray());
        Assert.Equal(count, Assert.Single(battle.QueuedActions).MagicCasts.Length);
        StepHosted(battle);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(count, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Empty(battle.Combatants[0].MagicStocks);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void LosingTripleBeforeDispatchExecutesOnlyTheFirstSelectedTarget()
    {
        BattleSession battle = Create(0x40000, 0, 3);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        battle.Combatants[0].NativeStatus1 = 0;
        battle = battle.ForkForContinuation();
        Complete(battle);
        Assert.Single(battle.Events, item => item.Kind == "Damage" && item.TargetId == "enemy");
        Assert.Equal(2, Assert.Single(battle.Combatants[0].MagicStocks).Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void StockLostAfterQueueingStopsTheGroupAtTheLastAvailableSpell(int remaining)
    {
        BattleSession battle = Create(0x40000, 0, 3);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        Assert.Equal(3 - remaining, battle.Combatants[0].RemoveMagicStock(1, 3 - remaining));
        battle = battle.ForkForContinuation();
        StepHosted(battle);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(remaining, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Empty(battle.Combatants[0].MagicStocks);
        Assert.Equal(new NativeMagicStock(0, 0), battle.Combatants[0].NativeMagicSlots[0]);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(0x20u)]
    [InlineData(0x40u)]
    public void RemainingCastsWithoutAnyTargetsDoNotSpendAdditionalStock(uint passive)
    {
        BattleSession battle = Create(0x40000, passive, 3, enemyHp: 1);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        Complete(battle);
        Assert.Single(battle.Events, item => item.Kind == "Damage" && item.TargetId == "enemy");
        Assert.False(battle.Combatants.Single(actor => actor.Id == "enemy").IsAlive);
        Assert.Equal(2, Assert.Single(battle.Combatants[0].MagicStocks).Count);
    }

    [Theory]
    [InlineData(3, 0, 2)]
    [InlineData(1, 0x40, 3)]
    public void ExhaustingOrdinaryStockSkipsAffinityButDeferredSingleCostKeepsEveryCast(int stock, uint passive, int affinityUpdates)
    {
        BattleSession battle = Create(0x40000, passive, stock, includeAffinity: true);
        BattleNativeAction spell = battle.Capture().Definition.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == 1).NativeAction!;
        int gf = Enumerable.Range(0, 16).First(id => spell.RawRecord[42 + id] != 100);
        int delta = spell.RawRecord[42 + gf] - 100;
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        Complete(battle);
        Assert.Equal(3, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Empty(battle.Combatants[0].MagicStocks);
        Assert.Equal(3000 + affinityUpdates * delta, battle.Capture().Combatants[0].GuardianForceCompatibility![gf]);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public void SingleCastSkipsAffinityOnlyWhenItsDebitExhaustsStock(int stock, int affinityUpdates)
    {
        BattleSession battle = Create(0, 0, stock, includeAffinity: true);
        BattleNativeAction spell = battle.Capture().Definition.ActionDefinitions.Single(action => action.Ability == BattleAbility.Magic && action.Id == 1).NativeAction!;
        int gf = Enumerable.Range(0, 16).First(id => spell.RawRecord[42 + id] != 100);
        int delta = spell.RawRecord[42 + gf] - 100;
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1);
        StepHosted(battle);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Single(battle.Events, item => item.Kind == "Damage" && item.TargetId == "enemy");
        Assert.Equal(stock - 1, battle.Combatants[0].MagicStocks.Sum(entry => entry.Count));
        Assert.Equal(3000 + affinityUpdates * delta, battle.Capture().Combatants[0].GuardianForceCompatibility![gf]);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void RepeatedCastsCoalesceAiCountersAndCommitPoisonOnlyOnce()
    {
        BattleDefinition entry = Create(0x40000, 0, 3).ReadDefinition();
        NativeBattleAiDefinition ai = new([[0], [0], [15, 96, 1, 0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleCombatantDefinition[] definitions = entry.Combatants.ToArray();
        definitions[0] = definitions[0] with { NativeStatus0 = 2 };
        definitions[1] = definitions[1] with { NativeAi = ai };
        BattleSession battle = CreateHosted(entry with { Combatants = definitions });
        Complete(battle);
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy", "enemy"]);
        StepHosted(battle);
        StepHosted(battle);
        Assert.Equal(3, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Equal(0u, battle.Capture().NativeAiVariables![0]);
        Assert.Equal(400, battle.Combatants[0].CurrentHp);
        Assert.DoesNotContain(battle.Events, item => item.Message.StartsWith("Poison:", StringComparison.Ordinal));
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(1u, battle.Capture().NativeAiVariables![0]);
        Assert.Equal(3, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Single(battle.Events, item => item.Kind == "Damage" && item.TargetId == "caster" && item.Message.StartsWith("Poison:", StringComparison.Ordinal));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        string completed = JsonSerializer.Serialize(battle.Capture());
        Complete(battle);
        Assert.Equal(completed, JsonSerializer.Serialize(battle.Capture()));
    }

    [Theory]
    [InlineData(0u, 5, 2)]
    [InlineData(0x20u, 5, 1)]
    [InlineData(0x40u, 1, 1)]
    public void TripleCanFinishAfterTwoTargetsAndPreservesItsCostAndRestore(uint passive, int stock, int cost)
    {
        BattleSession battle = Create(0x40000, passive, stock);
        Assert.Equal(new[] { 1, 3 }, battle.GetNativeMagicCastCounts("caster", 1));
        battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "enemy"]);
        Assert.Equal(3, Assert.Single(battle.QueuedActions).NativeMagicCastMode);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(2, battle.Events.Count(item => item.Kind == "Damage" && item.TargetId == "enemy"));
        Assert.Equal(stock - cost, battle.Combatants[0].MagicStocks.Sum(item => item.Count));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void AbortedMultihitRetainsItsDamageAndStopsTheGroupBeforeStockOrAffinityChanges()
    {
        BattleSnapshot entry = Create(0x20000, 0, 2, enemyHp: 1, includeAffinity: true).Capture();
        BattleActionDefinition spell = Assert.Single(entry.Definition.ActionDefinitions, action => action is { Ability: BattleAbility.Magic, Id: 1 });
        BattleNativeAction multihit = spell.NativeAction! with { HitCount = 2, StatusAttack = byte.MaxValue, Statuses0 = 1 };
        BattleCombatantDefinition other = entry.Definition.Combatants[1] with { Id = "survivor", MaximumHp = 10000, CurrentHp = 10000 };
        BattleDefinition definition = entry.Definition with
        {
            Combatants = [.. entry.Definition.Combatants, other],
            ActionDefinitions = [spell with { NativeAction = multihit }],
            NativeActions = [multihit],
            InitialRandom = NativeBattleRandomState.ForecastPhase(8)
        };
        BattleSession original = CreateHosted(definition);
        BattleSession expanded = CreateHosted(definition with
        {
            Combatants = [.. definition.Combatants, other with { Id = "donor-1" }, other with { Id = "donor-2" }]
        });

        foreach (BattleSession battle in new[] { original, expanded })
        {
            battle.QueueAction("caster", "enemy", BattleAbility.Magic, 1, magicTargets: ["enemy", "survivor"]);
            Complete(battle);
            Assert.Equal("enemy", Assert.Single(battle.Events, entry => entry.Kind == "Damage").TargetId);
            Assert.Equal(2, Assert.Single(battle.Combatants[0].MagicStocks).Count);
            Assert.All(battle.Capture().Combatants[0].GuardianForceCompatibility!, value => Assert.Equal(3000, value));
            Assert.Equal(10000, battle.Combatants.Single(actor => actor.Id == "survivor").CurrentHp);
        }
        Assert.Equal(original.Capture().Random!.Indexes.ToArray(), expanded.Capture().Random!.Indexes.ToArray());
        Assert.Equal("enemy", Assert.Single(expanded.Events, entry => entry.Kind == "EffectContact").TargetId);
    }

    private static void Complete(BattleSession battle)
    {
        //Three cast presentations, one post-command poison packet and a later callback2 are separate admissions.
        for (int frame = 0; frame < 100 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            StepHosted(battle);
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
    }

    private static BattleSession Create(uint status, uint passive, int stock, int enemyHp = 10000, bool includeAffinity = false)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        uint equipped = passive switch
        {
            0 => 0,
            0x20 => 75, // Expendx2-1
            0x40 => 76, // Expendx3-1
            _ => throw new ArgumentOutOfRangeException(nameof(passive))
        };
        NativeCharacterVital character = vitals.Records[0];
        vitals.Records[0] = character with { Junction = character.Junction with { Abilities = equipped } };
        BattleNativePlayerStatRules rules = assets.ReadPlayerNativeStatRules(vitals, 0);
        Assert.Equal(passive, rules.NativeStatusPassiveFlags & 0x60);
        BattleActionDefinition spell = Assert.Single(assets.ActionDefinitions, action => action.Ability == BattleAbility.Magic && action.Id == 1);
        return CreateHosted(new BattleDefinition
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeActions = [spell.NativeAction!],
            ActionDefinitions = [spell],
            NativeStatusRules = assets.ReadNativeStatusRules(0),
            GuardianForces = includeAffinity ? Enumerable.Range(0, 16).Select(id => new BattleGuardianForceVital(id, 1000, 1000) { Acquired = true }).ToArray() : [],
            Combatants =
            [
                new() { Id = "caster", Name = "Caster", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, MaximumHp = 486, CurrentHp = 400, Magic = assets.ReadPlayerStats(vitals, 0).Magic, NativeStatus1 = status, NativeDeathCount = 0, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, stock)], NativePlayerStatRules = rules, NativeGrowth = new(character.HitPointBonus, character.StatBonuses.ToImmutableArray()), NativeStatusResistances = new byte[40], GuardianForceCompatibility = includeAffinity ? Enumerable.Repeat((ushort)3000, 16).ToArray() : null },
                new() { Id = "enemy", Name = "Enemy", MaximumHp = enemyHp, CurrentHp = enemyHp, Speed = 1, NativeStatusResistances = new byte[40] }
            ]
        });
    }
}
