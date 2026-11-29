using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

public sealed class LimitOncePerTurnTests
{
    [Theory]
    [InlineData(100)]
    [InlineData(1)]
    public void Cycling_and_direct_refresh_reuse_first_result_after_json_restore(int hp)
    {
        BattleSession battle = Create(hp);
        battle.SelectPlayerCommandActor("party");
        byte crisis = battle.GetNativeLimitLevel("party");
        if (hp == 100)
        {
            Assert.Equal((byte)0, crisis);
        }
        if (hp == 1)
        {
            Assert.True(crisis > 0);
        }
        BattleSession restored = RoundTrip(battle);
        string random = JsonSerializer.Serialize(restored.Capture().Random);
        for (int attempt = 0; attempt < 10; attempt++)
        {
            restored.SelectPlayerCommandActor("ally");
            restored.SelectPlayerCommandActor("party");
            Assert.Equal(crisis, restored.RefreshNativeLimit("party"));
        }
        Assert.Equal(random, JsonSerializer.Serialize(restored.Capture().Random));
        Assert.Equal(crisis, restored.Capture().Combatants[0].LimitTurnCrisis);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Completed_attack_and_refilled_atb_allow_exactly_one_new_check(bool fastClock)
    {
        BattleSession battle = Create(100, hosted: true, fastClock: fastClock);
        battle.SelectPlayerCommandActor("party");
        battle.QueueAttack("party", "enemy");
        Assert.Null(battle.Capture().Combatants[0].LimitTurnCrisis);
        battle = battle.ForkForContinuation();
        CompleteAction(battle, "party");
        battle.AdvanceTurn();
        Assert.True(battle.CanChoosePlayerCommand("party"));
        AssertOneNewDraw(battle);
    }

    [Fact]
    public void Death_and_revival_clear_failed_check_before_next_full_gauge()
    {
        BattleSession battle = Create(100, hosted: true, enemyReady: true);
        battle.SelectPlayerCommandActor("party");
        battle.QueueAttack("enemy", "party");
        CompleteAction(battle, "enemy");
        Assert.False(battle.Combatants[0].IsAlive);
        Assert.Null(battle.Capture().Combatants[0].LimitTurnCrisis);
        battle = battle.ForkForContinuation();
        battle.QueueAction("ally", "party", BattleAbility.Magic, 24);
        CompleteAction(battle, "ally");
        Assert.True(battle.Combatants[0].IsAlive, JsonSerializer.Serialize(battle.Events));
        battle.AdvanceTurn();
        Assert.True(battle.CanChoosePlayerCommand("party"));
        AssertOneNewDraw(battle);
    }

    private static void AssertOneNewDraw(BattleSession battle)
    {
        NativeBattleRandomState expected = battle.Capture().Random!.Draw(out _);
        battle.SelectPlayerCommandActor("party");
        battle.SelectPlayerCommandActor("party");
        battle.RefreshNativeLimit("party");
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
    }

    private static BattleSession RoundTrip(BattleSession battle)
    {
        return BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!);
    }

    private static void CompleteAction(BattleSession battle, string actorId)
    {
        for (int callback = 0; callback < 120 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0 || !battle.Events.Any(entry => entry.Kind == "ActionComplete" && entry.ActorId == actorId)); callback++)
        {
            battle.Tick();
        }
        Assert.Single(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == actorId);
    }

    private static BattleSession Create(int hp, bool hosted = false, bool enemyReady = false, bool fastClock = false)
    {
        BattleNativeLimitDefinition limit = new(3, 15, 0, 250, Enumerable.Repeat((byte)0, 32).ToImmutableArray());
        BattleNativeAction attack = BattleTurnClockTestFixture.EnemyAttack with { Command = 1, ActionId = 0 };
        BattleNativeAction life = attack with { Command = 2, ActionId = 24, KernelSection = 1, KernelIndex = 24, Name = "Life", AttackType = 5, Power = 0, TargetFlags = 0x11, AttackFlags = 2, RawRecord = [.. new byte[60]] };
        BattleDefinition definition = new()
        {
            NativeClockRules = hosted ? new(fastClock ? (byte)10 : (byte)5) : null,
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values.SetItem(1, 0).SetItem(2, 0),
            NativeFieldBattleRules = 0,
            NativeActions = [life],
            NativeBattleSpeed = 2,
            LimitOncePerTurn = true,
            NativeLimitsDisabled = false,
            NativeSeed = Enumerable.Range(0, 256).Select(value => (byte)value).First(seed =>
            {
                NativeBattleRandomState.Initialize(seed).Draw(out byte roll);
                return NativeBattleLimitRules.CrisisLevel(limit, 1, 100, 0, 0, 0, roll) > 0;
            }),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, ModelId = 1, NativeAttack = attack, MaximumHp = 100, CurrentHp = hp, InitialAtb = BattleSession.AtbMaximum, Speed = 255, NativeDeathCount = 0, NativeLimit = limit },
                new() { Id = "ally", Name = "Ally", IsPlayer = true, ModelId = 2, MaximumHp = 100, CurrentHp = 100, InitialAtb = BattleSession.AtbMaximum, Speed = 1, Abilities = [BattleAbility.Magic], MagicStocks = [new(24, 1)] },
                new() { Id = "enemy", Name = "Enemy", ModelId = 1, NativeAttack = attack with { Power = 3 }, MaximumHp = 10000, CurrentHp = 10000, InitialAtb = enemyReady ? BattleSession.AtbMaximum : 0, Speed = 1, PhysicalPower = 255 }
            ],
            ActionDefinitions = [new(BattleAbility.Magic, 24, "Life", BattleActionEffect.Native, 0, true) { NativeAction = life }]
        };
        return hosted ? BattleTurnClockTestFixture.Create(definition, BattleAtbMode.TurnBased) : new(definition, BattleAtbMode.TurnBased);
    }
}
