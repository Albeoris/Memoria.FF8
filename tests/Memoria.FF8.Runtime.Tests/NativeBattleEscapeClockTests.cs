using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleEscapeClockTests
{
    [Fact]
    public void Holding_escape_with_a_ready_player_runs_at_normal_pace_without_changing_mode()
    {
        BattleSession battle = Create();
        BattleSession normal = Create(mode: BattleAtbMode.Normal);
        battle.PublishNativeEscapeButtons(3);
        normal.PublishNativeEscapeButtons(3);

        Tick(battle, 12);
        Tick(normal, 12);

        Assert.Equal(BattleAtbMode.TurnBased, battle.Mode);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.Equal(normal.Frame, battle.Frame);
        AssertGaugesEqual(normal, battle);
        Assert.True(battle.Combatants.Single(actor => actor.Id == "waiting").Atb > 0);
        Assert.True(battle.Combatants.Single(actor => actor.Id == "enemy").Atb > 0);
    }

    [Fact]
    public void Holding_escape_without_a_ready_actor_suppresses_turn_based_fast_forward()
    {
        BattleSession battle = Create(readyPlayer: false);
        BattleSession normal = Create(readyPlayer: false, mode: BattleAtbMode.Normal);
        battle.PublishNativeEscapeButtons(3);

        battle.Tick();
        normal.Tick();

        Assert.Equal(1, battle.Frame);
        Assert.Equal(BattleAtbMode.TurnBased, battle.Mode);
        AssertGaugesEqual(normal, battle);
        Assert.All(battle.Combatants, actor => Assert.False(actor.IsReady));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Releasing_either_button_restores_the_ready_player_decision_hold(ushort buttons)
    {
        BattleSession battle = Create();
        battle.PublishNativeEscapeButtons(3);
        Tick(battle, 5);
        int[] gauges = battle.Combatants.Select(actor => actor.Atb).ToArray();

        battle.PublishNativeEscapeButtons(buttons);
        Tick(battle, 10);

        Assert.Equal(gauges, battle.Combatants.Select(actor => actor.Atb).ToArray());
        Assert.Equal(BattleAtbMode.TurnBased, battle.Mode);
        Assert.False(battle.Escape.Held);
        Assert.Equal(0, battle.Escape.HeldFrames);
    }

    [Fact]
    public void Json_restoration_preserves_held_clock_and_release_restores_the_decision_hold()
    {
        BattleSession battle = Create();
        battle.PublishNativeEscapeButtons(3);
        Tick(battle, 5);
        BattleSession restored = RoundTrip(battle);

        Tick(battle, 7);
        Tick(restored, 7);

        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(battle.Capture())), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(restored.Capture())));
        Assert.Equal(BattleAtbMode.TurnBased, restored.Mode);
        restored.PublishNativeEscapeButtons(1);
        restored = RoundTrip(restored);
        int[] gauges = restored.Combatants.Select(actor => actor.Atb).ToArray();
        Tick(restored, 7);

        Assert.Equal(gauges, restored.Combatants.Select(actor => actor.Atb).ToArray());
        Assert.False(restored.Escape.Held);
        Assert.Equal(BattleAtbMode.TurnBased, restored.Mode);
    }

    [Fact]
    public void Completed_escape_stops_the_held_clock()
    {
        BattleSession battle = Create(flags: 0);
        battle.PublishNativeEscapeButtons(3);
        for (int callback = 0; callback < 1200 && battle.Outcome == BattleOutcome.Active; callback++)
        {
            battle.Tick();
        }
        Assert.Equal(BattleOutcome.Escaped, battle.Outcome);
        long frame = battle.Frame;
        int[] gauges = battle.Combatants.Select(actor => actor.Atb).ToArray();

        Tick(battle, 10);

        Assert.Equal(frame, battle.Frame);
        Assert.Equal(gauges, battle.Combatants.Select(actor => actor.Atb).ToArray());
        Assert.Equal(BattleAtbMode.TurnBased, battle.Mode);
    }

    [Fact]
    public void Holding_escape_cancels_a_pending_explicit_turn_advance()
    {
        BattleSnapshot snapshot = Create().CaptureForContinuation();
        BattleSession battle = NativeBattleLogicalHostFixture.RestoreHosted(snapshot with { TurnAdvance = new(["enemy"], ["ready"], 100) });
        Assert.NotNull(battle.Capture().TurnAdvance);
        battle.PublishNativeEscapeButtons(3);

        battle.Tick();

        Assert.Null(battle.Capture().TurnAdvance);
        Assert.Equal(1, battle.Frame);
        battle.PublishNativeEscapeButtons(0);
        int[] gauges = battle.Combatants.Select(actor => actor.Atb).ToArray();
        Tick(battle, 5);
        Assert.Equal(gauges, battle.Combatants.Select(actor => actor.Atb).ToArray());
    }

    [Fact]
    public void ForcedWaitHoldsTheEscapeClockAtTheRollBoundaryUntilTargetSelectionEnds()
    {
        BattleWaitTimingRule wait = new(true, true, true, false, true) { ForceWait = true, PauseEscapeClock = true };
        BattleSession battle = Create(mode: BattleAtbMode.Normal, wait: wait);
        battle.PublishNativeEscapeButtons(3);
        Tick(battle, 59);
        battle.PublishWaitInteraction(BattleWaitInteraction.Target);
        Tick(battle, 65);
        Assert.Equal(59, battle.Escape.HeldFrames);
        battle.PublishWaitInteraction(BattleWaitInteraction.Commands);
        battle.Tick();
        Assert.Equal(0, battle.Escape.HeldFrames);
        battle.PublishWaitInteraction(BattleWaitInteraction.ActionList);
        Tick(battle, 61);
        Assert.Equal(0, battle.Escape.HeldFrames);
        battle.PublishWaitInteraction(BattleWaitInteraction.SlotSearch);
        battle.Tick();
        Assert.Equal(1, battle.Escape.HeldFrames);
    }

    private static BattleSession Create(bool readyPlayer = true, BattleAtbMode mode = BattleAtbMode.TurnBased, ushort flags = 1, BattleWaitTimingRule? wait = null)
    {
        NativeBattleEnemyLevel level = new(100, 20, 5, 20, 5, 1, Enumerable.Repeat(800, 8).ToArray(), [], [], 0);
        return NativeBattleLogicalHostFixture.CreateHosted(new BattleDefinition
        {
            NativeFlags = flags,
            NativeGlobalMessages = ["Defeat", "Escaped"],
            NativeInputButtonMap = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12],
            NativeSavedOptions = 0,
            StatusTimingPolicy = wait is null ? null : new(Wait: wait),
            InitialRandom = NativeBattleRandomState.ForecastPhase(1),
            Combatants =
            [
                new() { Id = "ready", Name = "Ready", IsPlayer = true, Speed = 1, InitialAtb = readyPlayer ? BattleSession.AtbMaximum : 0 },
                new() { Id = "waiting", Name = "Waiting", IsPlayer = true, Speed = 1 },
                new() { Id = "enemy", Name = "Enemy", SceneSlot = 0, Speed = 1, NativeTemplate = new(1, Enumerable.Repeat(level, 101).ToArray()) { Information254 = 0 } }
            ]
        }, mode);
    }

    private static BattleSession RoundTrip(BattleSession battle)
    {
        return battle.ForkForContinuation();
    }

    private static void AssertGaugesEqual(BattleSession expected, BattleSession actual)
    {
        Assert.Equal(expected.Combatants.Select(actor => actor.Atb).ToArray(), actual.Combatants.Select(actor => actor.Atb).ToArray());
    }

    private static void Tick(BattleSession battle, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            battle.Tick();
        }
    }
}
