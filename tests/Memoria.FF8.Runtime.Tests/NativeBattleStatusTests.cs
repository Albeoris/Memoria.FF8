using System.Collections.Immutable;
using System.Text.Json;
using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleStatusTests
{
    [Theory]
    [InlineData(0, 120, 0u)]
    [InlineData(0, -1111, 1u)]
    [InlineData(1, 120, 0x4001u)]
    [InlineData(3, 120, 0x4001u)]
    public void ContactClassClearsSleepAndConfuseBeforePhysicalMissButPreservesPermanentSleep(byte attackClass, short timer, uint expected)
    {
        BattleNativeAction native = Action(0, 0, 0) with { AttackType = 1, Power = 20, AttackFlags = attackClass, Hit = 0, Critical = 0 };
        BattleSession battle = CreateBattle(native, initialBattle: 0x4021);
        BattleCombatant enemy = battle.Combatants.Single(actor => actor.Id == "enemy");
        int initialHp = enemy.CurrentHp;
        enemy.NativeStatusTimers[0] = timer;

        Hit(battle);

        NativeBattleStatusSnapshot status = battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!;
        Assert.Equal(expected, status.Battle & 0x4001);
        Assert.Equal(0x20u, status.Battle & 0x20);
        if (attackClass == 0 && timer != -1111)
        {
            Assert.Contains(battle.Events, item => item.Kind == "Miss");
            Assert.Equal(initialHp, enemy.CurrentHp);
        }
        if ((expected & 1) == 0 || timer == -1111)
        {
            Assert.Equal(-1111, status.Timers[0]);
        }
        BattleSession restored = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!);
        Assert.Equal(status.Battle, restored.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Battle);
    }

    [Fact]
    public void TimerExpiryQueuesOriginalStatusDescriptorWithActorPointerAndSurvivesJson()
    {
        BattleSession battle = CreateBattle(Action(0, 0, 0), initialBattle: 8, hosted: false);
        BattleSnapshot snapshot = battle.Capture();
        snapshot.Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Timers[3] = 0;
        battle = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(snapshot))!);
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        DispatchNativeStatusTimers(battle);

        BattleSnapshot expired = JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!;
        Assert.Equal("enemy", Assert.Single(expired.PendingNativeStatusRefreshes!));
        battle = BattleSession.Restore(expired);
        NativeBattleHostedTestFixture.BindProcess(battle);
        BattleEnemyActorModel enemy = new(new("enemy"));
        typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeGraphics))!.SetValue(battle.Presentation!, OriginalGraphics([(3, enemy, new(3) { Flags8 = 8 })]));
        typeof(BattleSession).GetMethod("FlushNativeStatusRefreshes", flags)!.Invoke(battle, null);
        Assert.Null(battle.Capture().PendingNativeStatusRefreshes);
        NativeBattleStatusSnapshot status = battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!;
        Assert.Equal(0u, status.Battle);
        Assert.Equal(0u, status.Presentation!.Battle);
        NativeBattleDescriptorState descriptors = battle.Presentation!.Graphics.Descriptors;
        NativeBattleDescriptorPacket packet = descriptors.Packets[Assert.Single(descriptors.Queue)];
        Assert.Equal((ushort)117, packet.Command);
        Assert.Equal((short)3, packet.ScalarWord8);
        Assert.Equal(0x1D27B10u + 208u * 3, packet.Argument);
        NativeBattleDescriptorState restored = JsonSerializer.Deserialize<NativeBattleDescriptorState>(JsonSerializer.Serialize(descriptors))!;
        restored.Validate();
        Assert.Equal(packet.Bytes.ToArray(), restored.Packets[Assert.Single(restored.Queue)].Bytes.ToArray());
    }

    [Theory]
    [InlineData(249, 0, true, 2)]
    [InlineData(250, 0, true, 1)]
    [InlineData(250, 200, false, 1)]
    [InlineData(255, 255, true, 1)]
    public void NativeChanceBandsPreserveImmunityBypassAndPerStatusRandomConsumption(byte chance, byte resistance, bool applied, int expectedDraws)
    {
        BattleSession battle = CreateBattle(Action(2, 0, chance), resistance);

        Hit(battle);

        NativeBattleStatusSnapshot status = battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!;
        Assert.Equal(applied, (status.Saved & 2) != 0);
        NativeBattleRandomState expected = NativeBattleRandomState.Initialize(0);
        for (int draw = 0; draw < expectedDraws; draw++)
        {
            expected = expected.Draw(out _);
        }
        Assert.Equal(expected.Indexes.ToArray(), battle.Capture().Random!.Indexes.ToArray());
        Assert.Equal(expected.Lane, battle.Capture().Random!.Lane);
    }

    [Fact]
    public void NewSpeedStatusReplacesTheOldExclusiveGroupAndSurvivesStandaloneRestore()
    {
        BattleSession battle = CreateBattle(Action(0, 4, 255), initialBattle: 2);

        Hit(battle);

        BattleSnapshot snapshot = battle.Capture();
        NativeBattleStatusSnapshot status = snapshot.Combatants.Single(actor => actor.Id == "enemy").NativeStatus!;
        Assert.Equal(4u, status.Battle & 0xE);
        Assert.InRange(status.Timers[2], (short)1, (short)120);
        Assert.Equal(JsonSerializer.Serialize(snapshot), JsonSerializer.Serialize(BattleSession.Restore(snapshot).Capture()));
    }

    [Theory]
    [InlineData(2u, 4u, 25)]
    [InlineData(2u, 8u, 0)]
    [InlineData(4u, 2u, 75)]
    [InlineData(4u, 8u, 0)]
    [InlineData(8u, 2u, 75)]
    [InlineData(8u, 4u, 25)]
    public void AppliedTimeStatusReplacesPreviousStatusAndControlsRawAtbAfterJsonRestore(uint previous, uint applied, int gain)
    {
        BattleSession battle = CreateBattle(Action(0, applied, 255), initialBattle: previous, enemySpeed: 20);
        Hit(battle);
        Assert.Equal(0u, battle.Capture().NativeClock!.ActionPause);
        BattleSnapshot snapshot = battle.Capture();
        BattleCombatantSnapshot enemy = snapshot.Combatants.Single(actor => actor.Id == "enemy");
        Assert.Equal(applied, enemy.NativeStatus!.Battle & 0xE);
        AssertTimeStatusGain(snapshot, gain);
    }

    [Theory]
    [InlineData(2u, 1, 75, 3)]
    [InlineData(4u, 2, 25, 1)]
    [InlineData(8u, 3, 0, 2)]
    public void TimeStatusExpiryResumesNormalRawAtbWithoutResettingAccumulatedGauge(uint status, int bit, int gain, short decrement)
    {
        BattleSnapshot snapshot = CreateBattle(Action(0, 0, 255), initialBattle: status, enemySpeed: 20, hosted: false).Capture();
        AssertTimeStatusGain(snapshot, gain);
        BattleCombatantSnapshot[] actors = snapshot.Combatants.ToArray();
        int enemyIndex = Array.FindIndex(actors, actor => actor.Id == "enemy");
        NativeBattleAtbState gauge = new(4000, 137);
        actors[enemyIndex] = actors[enemyIndex] with { NativeAtb = gauge, Atb = gauge.Display };
        snapshot = snapshot with { Combatants = actors };
        actors[enemyIndex].NativeStatus!.Timers[bit] = decrement;
        BattleSession battle = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(snapshot))!);
        int before = battle.Combatants.Single(actor => actor.Id == "enemy").NativeAtb!.Current;
        AdvanceStatusClock(battle);
        Assert.Equal(before + gain, battle.Combatants.Single(actor => actor.Id == "enemy").NativeAtb!.Current);
        Assert.Equal(0, battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Timers[bit]);
        Assert.Equal(status, battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Battle & 0xE);
        battle = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!);
        AdvanceStatusClock(battle);
        Assert.Equal(before + 2 * gain, battle.Combatants.Single(actor => actor.Id == "enemy").NativeAtb!.Current);
        Assert.Equal(0u, battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Battle & 0xE);
        AssertTimeStatusGain(battle.Capture(), 50);
    }

    private static void AssertTimeStatusGain(BattleSnapshot snapshot, int gain)
    {
        BattleSession battle = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(snapshot))!);
        BattleSession restored = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(snapshot))!);
        int before = battle.Combatants.Single(actor => actor.Id == "enemy").NativeAtb!.Current;
        Assert.InRange(before, 0, 3999 - gain);
        int otherBefore = battle.Combatants.Single(actor => actor.Id == "party").NativeAtb!.Current;
        AdvanceStatusClock(battle);
        AdvanceStatusClock(restored);
        Assert.Equal(Math.Min(4000, before + gain), battle.Combatants.Single(actor => actor.Id == "enemy").NativeAtb!.Current);
        Assert.Equal(Math.Min(4000, otherBefore + 130), battle.Combatants.Single(actor => actor.Id == "party").NativeAtb!.Current);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void ZombieCannotReceiveDoomEvenWhenTheActionBypassesResistances()
    {
        BattleSession battle = CreateBattle(Action(0, 0x400, 255), initialSaved: 0x40);

        Hit(battle);

        Assert.Equal(0u, battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Battle & 0x400);
    }

    [Fact]
    public void ApplyingZombieRemovesExistingDoomAndItsTimer()
    {
        BattleSession battle = CreateBattle(Action(0x40, 0, 255), initialBattle: 0x400);

        Hit(battle);

        NativeBattleStatusSnapshot status = battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!;
        Assert.Equal((ushort)0x40, (ushort)(status.Saved & 0x40));
        Assert.Equal(0u, status.Battle & 0x400);
        Assert.Equal(-1111, status.Timers[10]);
    }

    [Fact]
    public void OriginalStatusWordFlagBitsAreNotTreatedAsInflictableStatuses()
    {
        BattleSession battle = CreateBattle(Action(0x80, 0, 255));

        Hit(battle);

        Assert.Equal((ushort)0, battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Saved);
    }

    [Fact]
    public void RawConfuseAndSavedStatusBitsAreRetainedWithoutAddingScaffoldEffects()
    {
        BattleSession battle = CreateBattle(Action(0, 0x4000, 255), initialSaved: 0x80);

        Hit(battle);

        BattleSnapshot snapshot = battle.Capture();
        BattleCombatantSnapshot enemy = snapshot.Combatants.Single(actor => actor.Id == "enemy");
        Assert.Equal((ushort)0x80, enemy.NativeStatus!.Saved);
        Assert.Equal(0x4000u, enemy.NativeStatus.Battle & 0x4000);
        Assert.Equal(JsonSerializer.Serialize(snapshot), JsonSerializer.Serialize(BattleSession.Restore(snapshot).Capture()));
    }

    [Theory]
    [InlineData(0x2000u, 13, 2)]
    [InlineData(0x20u, 5, 2)]
    [InlineData(2u, 1, 3)]
    public void Native_action_pause_freezes_the_new_timer_until_the_next_admitted_status_pass(uint mask, int bit, int decrement)
    {
        BattleSession battle = CreateBattle(Action(0, mask, 255));
        BattleCombatant enemy = battle.Combatants.Single(actor => actor.Id == "enemy");
        battle.QueueAction("party", "enemy", BattleAbility.Magic, 1);
        for (int frame = 0; frame < 100 && enemy.NativeStatusTimers[bit] == -1111; frame++)
        {
            StepHosted(battle);
        }
        BattleSnapshot paused = battle.Capture();
        Assert.Equal(1u, paused.NativeClock!.ActionPause);
        Assert.Equal(120, paused.Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Timers[bit]);
        BattleSession cold = battle.ForkForContinuation();
        DispatchNativeStatusTimers(battle);
        DispatchNativeStatusTimers(cold);
        Assert.Equal(120, enemy.NativeStatusTimers[bit]);
        Assert.Equal(120, cold.Combatants.Single(actor => actor.Id == "enemy").NativeStatusTimers[bit]);
        int ticks = 0;
        while (battle.Capture().NativeClock!.ActionPause != 0 && ticks++ < 100)
        {
            StepHosted(battle);
            StepHosted(cold);
            Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(cold.Capture()));
            if (battle.Capture().NativeClock!.ActionPause != 0)
            {
                Assert.Equal(120, battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Timers[bit]);
            }
        }
        Assert.True(ticks < 100);
        AdvanceStatusClock(battle);
        AdvanceStatusClock(cold);
        Assert.Equal(120 - decrement, battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeStatus!.Timers[bit]);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(cold.Capture()));
    }

    private static void Hit(BattleSession battle)
    {
        battle.QueueAction("party", "enemy", BattleAbility.Magic, 1);
        for (int frame = 0; frame < 100 && (battle.ActiveAction is not null || battle.QueuedActions.Count > 0); frame++)
        {
            StepHosted(battle);
        }
        Assert.Empty(battle.QueuedActions);
        Assert.Null(battle.ActiveAction);
        Assert.Contains(battle.Events, item => item.Kind == "EffectContact");
    }

    private static void AdvanceStatusClock(BattleSession battle)
    {
        battle.ActivateExpandedHostedClock();
        battle.AdvanceExpandedUiAtbService(NativeBattleUiServices.Initialize());
        Assert.Equal((byte)1, battle.Capture().NativeClock!.AtbAdmitted);
        DispatchNativeStatusTimers(battle);
    }

    private static void DispatchNativeStatusTimers(BattleSession battle)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(BattleSession).GetMethod("DispatchNativeStatusTimers", flags)!.Invoke(battle, null);
    }

    private static BattleSession CreateBattle(BattleNativeAction native, byte resistance = 0, ushort initialSaved = 0, uint initialBattle = 0, int enemySpeed = 100, bool hosted = true)
    {
        BattleDefinition definition = new()
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeClockRules = new(10),
            NativeBattleSpeed = 0,
            Name = "Native status component",
            NativeStatusRules = new(0, Enumerable.Repeat((byte)30, 14).ToImmutableArray()),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Magic = 20, MagicStocks = [new(1, 100)], Abilities = [BattleAbility.Attack, BattleAbility.Magic] },
                new() { Id = "enemy", Name = "Enemy", Speed = enemySpeed, NativeStatus0 = initialSaved, NativeStatus1 = initialBattle, NativeStatusResistances = Enumerable.Repeat(resistance, 40).ToArray() }
            ],
            ActionDefinitions = [new(BattleAbility.Magic, 1, "Native status", BattleActionEffect.Status, 0, false) { NativeAction = native }]
        };
        return hosted ? CreateHosted(definition, BattleAtbMode.Normal, atbSpeedMultiplier: 10) : new(definition, BattleAtbMode.Normal);
    }

    private static BattleNativeAction Action(ushort saved, uint battle, byte chance)
    {
        return new(2, 1, 1, 1)
        {
            MagicId = 0,
            AttackType = 2,
            Power = 0,
            HitCount = 1,
            TargetFlags = 16,
            AttackFlags = 1,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = chance,
            Statuses0 = saved,
            Statuses1 = battle,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [],
            SupplementalRecord = []
        };
    }
}
