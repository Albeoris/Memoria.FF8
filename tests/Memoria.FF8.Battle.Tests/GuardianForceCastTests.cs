using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Battle.Tests;

public sealed class GuardianForceCastTests
{
    [Fact]
    public void Turn_based_pass_waits_for_the_native_charge_pause_to_release_when_no_other_turn_can_progress()
    {
        BattleDefinition original = CreateTurnBasedWithReadyAlly(350).Capture().Definition;
        BattleDefinition definition = original with { Combatants = original.Combatants.Select(actor => actor.Id == "enemy" ? actor with { InitialAtb = BattleSession.AtbMaximum } : actor.Id == "player" ? actor with { NativeCombatantFlags = actor.NativeCombatantFlags | 0x400 } : actor).ToArray() };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.TurnBased);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        session.QueueAttack("enemy", "ally");
        BattleSnapshot paused = session.CaptureForContinuation();

        Assert.Equal(0, session.AdvanceTurn());
        Assert.Equal(JsonSerializer.Serialize(paused with { PresentationContinuation = null, LogicalContinuation = null }), JsonSerializer.Serialize(session.Capture()));

        BattleCombatantSnapshot caster = paused.Combatants[0];
        session = BattleTurnClockTestFixture.Restore(paused with { Combatants = [caster with { NativeParticipant = caster.NativeParticipant! with { NativeCombatantFlags = caster.NativeParticipant.NativeCombatantFlags!.Value & ~0x400u } }, .. paused.Combatants.Skip(1)] });
        Assert.Equal(5, session.AdvanceTurn());
        Assert.Equal((ushort)0, Assert.Single(session.GuardianForceCasts).RemainingTicks);
    }

    [Theory]
    [InlineData(0u, 5, 750)]
    [InlineData(2u, 4, 525)]
    [InlineData(4u, 10, 1500)]
    public void Turn_based_charge_automatically_reaches_its_turn_when_nobody_else_is_ready(uint statuses, int expectedFrames, int expectedAtb)
    {
        BattleSession session = Create(compatibility: 350, statuses: statuses);
        session.SetMode(BattleAtbMode.TurnBased);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        BattleSession restored = session.ForkForContinuation();

        session.Tick();
        restored.Tick();

        Assert.Equal(expectedFrames, session.Frame);
        Assert.Empty(session.GuardianForceCasts);
        Assert.Equal(BattleAbility.GuardianForce, Assert.Single(session.QueuedActions).Ability);
        Assert.Null(session.ActiveAction);
        Assert.Equal(expectedAtb, session.Combatants.Single(actor => actor.Id == "enemy").Atb);
        Assert.Single(session.Events, item => item.Kind == "GuardianForceReady");
        Assert.Equal(JsonSerializer.Serialize(session.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Turn_based_pass_counts_charge_as_the_next_turn_when_every_other_unready_actor_is_busy(bool windup)
    {
        BattleDefinition original = CreateTurnBasedWithReadyAlly(350).Capture().Definition;
        BattleSession session = BattleTurnClockTestFixture.Create(original with { Combatants = original.Combatants.Select(actor => actor.Id == "enemy" ? actor with { InitialAtb = BattleSession.AtbMaximum } : actor).ToArray() }, BattleAtbMode.TurnBased);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        session.QueueAttack("enemy", "ally");
        if (windup)
        {
            session.Tick();
        }
        BattleSnapshot before = session.CaptureForContinuation();
        Assert.All(session.Combatants.Where(actor => !actor.IsReady), actor => Assert.True(actor.IsBusy));
        Assert.Equal((ushort)40, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        SaveChargeSnapshot(session, windup ? "before-pass-windup" : "before-pass-queued");
        BattleSession restored = BattleTurnClockTestFixture.Restore(before);

        Assert.Equal(5, session.AdvanceTurn());
        Assert.Equal(5, restored.AdvanceTurn());

        Assert.Equal(before.Frame + 5, session.Frame);
        Assert.Equal((ushort)0, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        Assert.True(session.Combatants.Single(actor => actor.Id == "ally").IsReady);
        Assert.Equal(before.ActiveAction, session.ActiveAction);
        Assert.Equal(JsonSerializer.Serialize(before.QueuedActions), JsonSerializer.Serialize(session.Capture().QueuedActions));
        Assert.DoesNotContain(session.Events, item => item.Kind == "GuardianForceReady");
        Assert.Equal(JsonSerializer.Serialize(session.Capture()), JsonSerializer.Serialize(restored.Capture()));
        SaveChargeSnapshot(session, windup ? "after-pass-windup" : "after-pass-queued");
    }

    [Fact]
    public void Resume_the_explicit_Gf_charge_standalone_without_recreating_the_encounter()
    {
        string? source = Environment.GetEnvironmentVariable("MEMORIA_FF8_GF_CHARGE_SNAPSHOT");
        Assert.SkipUnless(source is not null && File.Exists(source), "An optional standalone GF charge snapshot is required.");
        BattleSnapshot saved = JsonSerializer.Deserialize<BattleSnapshot>(File.ReadAllText(source!))!;
        BattleSession session = BattleSession.Restore(saved);
        Assert.Equal(JsonSerializer.Serialize(saved), JsonSerializer.Serialize(session.Capture()));
        Assert.True(Assert.Single(session.GuardianForceCasts).RemainingTicks > 0);
        BattleActionPresentation? action = session.ActiveAction;

        Assert.True(session.AdvanceTurn() > 0);

        Assert.Equal((ushort)0, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        Assert.Equal(action, session.ActiveAction);
        BattleSession restored = session.ForkForContinuation();
        session.Tick();
        restored.Tick();
        Assert.Empty(session.GuardianForceCasts);
        Assert.Single(session.Events, item => item.Kind == "GuardianForceReady");
        Assert.Equal(JsonSerializer.Serialize(session.Capture()), JsonSerializer.Serialize(restored.Capture()));
        SaveChargeSnapshot(session, "resumed-charge-complete");
    }

    private static void SaveChargeSnapshot(BattleSession session, string name)
    {
        if (Environment.GetEnvironmentVariable("MEMORIA_FF8_GF_CHARGE_OUTPUT_DIRECTORY") is not string directory)
        {
            return;
        }
        Directory.CreateDirectory(directory);
        using FileStream stream = new(Path.Combine(directory, name + ".battle.json"), FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(stream, session.Capture());
    }

    [Fact]
    public void Turn_based_ready_ally_holds_charge_until_pass_reaches_completion_and_the_script_publishes_it()
    {
        BattleSession session = CreateTurnBasedWithReadyAlly(350);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        BattleSession restored = session.ForkForContinuation();
        for (int callback = 0; callback < 20; callback++)
        {
            session.Tick();
            restored.Tick();
        }
        Assert.Equal(0, session.Frame);
        Assert.Equal((ushort)40, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        Assert.True(session.Combatants.Single(actor => actor.Id == "ally").IsReady);
        Assert.Equal(0, session.Combatants.Single(actor => actor.Id == "enemy").Atb);
        Assert.Equal(JsonSerializer.Serialize(session.Capture()), JsonSerializer.Serialize(restored.Capture()));

        Assert.Equal(5, session.AdvanceTurn());
        Assert.Equal((ushort)0, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        Assert.Empty(session.QueuedActions);
        Assert.Null(session.ActiveAction);
        Assert.Equal(750, session.Combatants.Single(actor => actor.Id == "enemy").Atb);
        BattleSession completed = session.ForkForContinuation();
        session.Tick();
        completed.Tick();

        Assert.Equal(5, session.Frame);
        Assert.Empty(session.GuardianForceCasts);
        Assert.Equal((byte)255, session.Capture().NativeScriptState.Tasks.Tail);
        Assert.Equal(BattleAbility.GuardianForce, Assert.Single(session.QueuedActions).Ability);
        Assert.Single(session.Events, item => item.Kind == "GuardianForceReady");
        Assert.True(session.Combatants.Single(actor => actor.Id == "ally").IsReady);
        Assert.Equal(JsonSerializer.Serialize(session.Capture()), JsonSerializer.Serialize(completed.Capture()));
    }

    [Fact]
    public void Turn_based_pass_stops_at_next_actor_and_its_attack_keeps_the_Gf_charge_frozen()
    {
        BattleSession session = CreateTurnBasedWithReadyAlly(3500, enemySpeed: 170);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);

        Assert.Equal(10, session.AdvanceTurn());

        Assert.Equal(10, session.Frame);
        Assert.Equal((ushort)320, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        Assert.True(session.Combatants.Single(actor => actor.Id == "enemy").IsReady);
        Assert.Null(session.ActiveAction);
        session.QueueAttack("enemy", "ally");
        session.Tick();
        Assert.Equal("enemy", session.ActiveAction!.ActorId);
        for (int callback = 0; callback < 1200 && !(session.ActiveAction is null && session.QueuedActions.Count == 0); callback++)
        {
            session.Tick();
        }

        Assert.Null(session.ActiveAction);
        Assert.Equal((ushort)320, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        Assert.True(session.Combatants.Single(actor => actor.Id == "ally").IsReady);
        Assert.Equal(0, session.Combatants.Single(actor => actor.Id == "enemy").Atb);
    }

    [Fact]
    public void Turn_based_cancelled_Gf_yields_to_its_script_before_advancing_to_another_actor()
    {
        BattleSession session = Create(compatibility: 350);
        session.SetMode(BattleAtbMode.TurnBased);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        BattleSnapshot pending = session.CaptureForContinuation();
        session = BattleTurnClockTestFixture.Restore(pending with { GuardianForces = [pending.GuardianForces[0] with { HitPoints = 0 }] });

        session.Tick();

        Assert.Equal(1, session.Frame);
        Assert.Equal(37, session.Combatants.Single(actor => actor.Id == "enemy").Atb);
        Assert.Empty(session.GuardianForceCasts);
        Assert.Empty(session.QueuedActions);
        Assert.Null(session.ActiveAction);
        Assert.False(session.Combatants[0].IsBusy);
        Assert.Equal((byte)255, session.Capture().NativeScriptState.Tasks.Tail);
        Assert.Single(session.Events, item => item.Kind == "GuardianForceCancelled");
        Assert.DoesNotContain(session.Events, item => item.Kind == "GuardianForceReady");
    }

    [Fact]
    public void Native_pause_flag_freezes_charge_across_restore_until_it_is_released()
    {
        BattleDefinition original = Create(compatibility: 350).Capture().Definition;
        BattleDefinition definition = original with { Combatants = original.Combatants.Select(actor => actor.IsPlayer ? actor with { NativeCombatantFlags = actor.NativeCombatantFlags | 0x400 } : actor).ToArray() };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.Normal);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);
        Assert.Equal((ushort)40, Assert.Single(session.GuardianForceCasts).RemainingTicks);
        BattleSnapshot pending = session.Capture();
        BattleSession restored = BattleSession.Restore(pending);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(restored);
        Assert.Equal((ushort)40, Assert.Single(restored.GuardianForceCasts).RemainingTicks);
        BattleCombatantSnapshot player = pending.Combatants[0];
        pending = pending with { Combatants = [player with { NativeParticipant = player.NativeParticipant! with { NativeCombatantFlags = player.NativeParticipant.NativeCombatantFlags!.Value & ~0x400u } }, .. pending.Combatants.Skip(1)] };
        BattleSession resumed = BattleSession.Restore(pending);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(resumed);
        Assert.Equal((ushort)38, Assert.Single(resumed.GuardianForceCasts).RemainingTicks);
    }

    [Fact]
    public void Defeated_gf_releases_a_paused_callback_instead_of_leaving_actor_busy()
    {
        BattleSession session = Create(compatibility: 350);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        BattleSnapshot pending = session.Capture();
        BattleCombatantSnapshot player = pending.Combatants[0];
        pending = pending with
        {
            GuardianForces = [pending.GuardianForces[0] with { HitPoints = 0 }],
            Combatants = [player with { NativeParticipant = player.NativeParticipant! with { NativeCombatantFlags = player.NativeParticipant.NativeCombatantFlags!.Value | 0x400u } }, .. pending.Combatants.Skip(1)]
        };
        BattleSession restored = BattleSession.Restore(pending);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(restored);
        NativeBattleLogicalTestFixture.DispatchExpandedGuardianForceCharges(restored);
        Assert.Empty(restored.GuardianForceCasts);
        Assert.Equal((byte)255, restored.Capture().NativeScriptState.Tasks.Tail);
        Assert.False(restored.Combatants[0].IsBusy);
        Assert.Single(restored.Events, item => item.Kind == "GuardianForceCancelled");
        Assert.DoesNotContain(restored.Events, item => item.Kind == "GuardianForceReady");
        Assert.Equal(0u, restored.Capture().Combatants[0].NativeParticipant!.NativeCombatantFlags!.Value & 0x400u);
        Assert.Equal(JsonSerializer.Serialize(restored.Capture()), JsonSerializer.Serialize(BattleSession.Restore(restored.Capture()).Capture()));
    }

    [Fact]
    public void Completed_charge_keeps_its_command_while_B8C400_is_set()
    {
        BattleDefinition original = Create(compatibility: 0).Capture().Definition;
        BattleDefinition definition = original with { Combatants = original.Combatants.Select(actor => actor.IsPlayer ? actor with { NativeCombatantFlags = actor.NativeCombatantFlags | 0x400 } : actor).ToArray() };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.Normal);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        session.Tick();
        BattleSnapshot pending = session.CaptureForContinuation();
        BattleGuardianForceCast charged = Assert.Single(pending.GuardianForceCasts);
        Assert.Equal((byte)254, charged.Command.NativeQueuedCommand);
        Assert.Equal((ushort)0, charged.RemainingTicks);
        Assert.Empty(session.QueuedActions);
        Assert.DoesNotContain(session.Events, item => item.Kind == "GuardianForceReady");

        BattleCombatantSnapshot player = pending.Combatants[0];
        pending = pending with { Combatants = [player with { NativeParticipant = player.NativeParticipant! with { NativeCombatantFlags = player.NativeParticipant.NativeCombatantFlags!.Value & ~0x400u } }, .. pending.Combatants.Skip(1)] };
        BattleSession restored = BattleTurnClockTestFixture.Restore(pending);
        restored.Tick();

        Assert.Empty(restored.GuardianForceCasts);
        BattleAttackCommand completed = Assert.Single(restored.QueuedActions);
        Assert.Equal(BattleTargetSide.Enemies, Assert.IsType<BattleTargetSelection.SideGroup>(completed.TargetRequest.Selection).Side);
        Assert.Equal((ushort)0x8078, NativeBattleTargetRequestAdapter.ProjectOriginalWord(completed.TargetRequest, _ => null));
        Assert.Single(restored.Events, item => item.Kind == "GuardianForceReady");
    }

    [Theory]
    [InlineData(0u, 2)]
    [InlineData(2u, 3)]
    [InlineData(4u, 1)]
    public void ChargeUsesSavedCompatibilitySpeedAndNativeStatusDecrement(uint statuses, int decrement)
    {
        BattleSession session = Create(compatibility: 350, statuses: statuses);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        Assert.Equal((ushort)40, Assert.Single(session.GuardianForceCasts).InitialTicks);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);
        Assert.Equal((ushort)(40 - decrement), Assert.Single(session.GuardianForceCasts).RemainingTicks);
        Assert.True(session.Combatants[0].IsBusy);
        BattleSession restored = session.ForkForContinuation();
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(restored);
        Assert.Equal(JsonSerializer.Serialize(session.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void ChargingGfAbsorbsDamageWithoutSpillAndZeroHpCancelsSummon()
    {
        BattleDefinition original = Create(compatibility: 3500, gfHp: 10, enemyReady: true).Capture().Definition;
        BattleCombatantDefinition enemy = original.Combatants[1] with { NativeAttack = BattleTurnClockTestFixture.EnemyAttack with { Command = 1, ActionId = 0 } };
        BattleSession session = BattleTurnClockTestFixture.Create(original with { Combatants = [original.Combatants[0], enemy] }, BattleAtbMode.TurnBased);
        session.QueueAttack("enemy", "player");
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        session.Tick();
        session = NativeBattleLogicalTestFixture.PrepareAction(session);
        NativeBattleLogicalTestFixture.DispatchGuardianForceCasts(session);
        NativeBattleLogicalTestFixture.DispatchExpandedGuardianForceCharges(session);
        Assert.Equal(100, session.Combatants[0].CurrentHp);
        Assert.Equal((ushort)0, Assert.Single(session.GuardianForces).HitPoints);
        Assert.Empty(session.GuardianForceCasts);
        Assert.Equal((ushort)0, Assert.Single(session.GuardianForces).DeathCount);
        BattleGuardianForceCounterChange counters = Assert.Single(session.GuardianForceCounterChanges);
        Assert.Equal((ushort)65535, counters.DeathsBefore);
        Assert.Equal((ushort)0, counters.DeathsAfter);
        Assert.Equal(counters, Assert.Single(BattleSession.Restore(session.Capture()).GuardianForceCounterChanges));
        Assert.Single(session.Events, item => item.Kind == "GuardianForceDamage" && item.Amount == 10);
        Assert.DoesNotContain(session.Events, item => item.Kind == "GuardianForceReady");
    }

    [Fact]
    public void MissingCompatibilityFailsWithoutConsumingReadyActor()
    {
        BattleSnapshot initial = Create().Capture();
        BattleDefinition definition = initial.Definition with { Combatants = initial.Definition.Combatants.Select(actor => actor with { GuardianForceCompatibility = null }).ToArray() };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.Normal);
        Assert.False(session.CanSelectExpandedGuardianForce("player", 0));
        Assert.Throws<InvalidOperationException>(() => session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0));
        Assert.True(session.Combatants[0].IsReady);
        Assert.Empty(session.GuardianForceCasts);
        Assert.Empty(session.QueuedActions);
    }

    [Fact]
    public void HealingResultRetainsCharacterHpOwnerDuringGfCharge()
    {
        BattleDefinition original = Create(compatibility: 3500, gfHp: 50).Capture().Definition;
        BattleNativeAction native = Native(4, 1, 4) with { TargetFlags = 0x10, AttackFlags = 1 };
        BattleDefinition definition = original with
        {
            Items = [new(1, 1)],
            ActionDefinitions = [.. original.ActionDefinitions, new(BattleAbility.Item, 1, "Potion", BattleActionEffect.Native, 1, true) { NativeAction = native with { Power = 1 } }],
            Combatants = [original.Combatants[0] with { CurrentHp = 50 }, new() { Id = "medic", Name = "Medic", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.Item] }, original.Combatants[1]]
        };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.Normal);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        session.QueueAction("medic", "player", BattleAbility.Item, 1);
        session.Tick();
        session = NativeBattleLogicalTestFixture.PrepareAction(session);
        Assert.Equal(100, session.Combatants[0].CurrentHp);
        Assert.Equal((ushort)50, Assert.Single(session.GuardianForces).HitPoints);
        Assert.Single(session.GuardianForceCasts);
    }

    [Fact]
    public void MoogleDanceHealsEveryJunctionedGfUsingOwnedPercentage()
    {
        BattleSession original = Create();
        BattleNativeAction native = Native(38, 255, 24) with { KernelSection = 9, KernelIndex = 6, MagicId = 96, TargetFlags = null, Name = "MiniMog" };
        BattleDefinition definition = original.Capture().Definition with
        {
            NativePocketStation = new(NativeInputConfiguration.OriginalInitHash, ImmutableArray.Create(new byte[64]).SetItem(0, 0x0D).SetItem(1, 50)),
            NativeGil = new(10000, 0),
            NativeSavedBattleFlags = 0,
            NativeSavedBattleFlagsKnownMask = 1,
            NativeGlobalMessages = Enumerable.Repeat<string?>("MiniMog", 119).ToArray(),
            NativeCommandNames = Enumerable.Repeat("Command", 39).ToArray(),
            NativeActions = [native, native with { Command = 240, ActionId = 6 }],
            GuardianForces = [new(0, 500, 1000), new(1, 100, 200)],
            Combatants = original.Capture().Definition.Combatants.Select(actor => actor.IsPlayer ? actor with { EquipmentIds = [0, 1], Abilities = [BattleAbility.NativeCommand], NativeCommands = [new(38, "MiniMog", 0xA0, 255)] } : actor).ToArray(),
            ActionDefinitions = []
        };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.Normal);
        session.QueueNativePlayerCommand("player", "player", 38, 255);
        session.Tick();
        session = NativeBattleLogicalTestFixture.PrepareAction(session);
        Assert.Equal(new ushort[] { 1000, 200 }, session.GuardianForces.Select(gf => gf.HitPoints));
        Assert.Equal(100, session.Combatants[0].CurrentHp);
    }

    [Fact]
    public void UnacquiredNativeRowsMayRetainTheirUnclampedInitialHp()
    {
        BattleDefinition definition = Create().Capture().Definition with { GuardianForces = [new(0, 1000, 300, false)] };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.Normal);
        Assert.Equal((ushort)1000, Assert.Single(BattleSession.Restore(session.Capture()).GuardianForces).HitPoints);
        Assert.Throws<InvalidOperationException>(() => session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0));
    }

    [Fact]
    public void MidbattleAcquisitionOnlySetsTheFlagAndRestoresItsOriginalSavedHp()
    {
        NativeBattleAiDefinition ai = new([[49, 0, 0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleDefinition original = Create().Capture().Definition;
        BattleDefinition definition = original with { GuardianForces = [new(0, 1000, 300, false)], Combatants = original.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { NativeAi = ai }).ToArray() };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.Normal);
        NativeBattleLogicalTestFixture.RunNativeAi(session, session.Combatants[1], 0);
        BattleGuardianForceVital acquired = Assert.Single(session.GuardianForces);
        Assert.True(acquired.Acquired);
        Assert.Equal((ushort)1000, acquired.HitPoints);
        Assert.Equal((ushort)300, acquired.MaximumHitPoints);
        Assert.Equal(acquired, Assert.Single(BattleSession.Restore(session.Capture()).GuardianForces));
    }

    [Theory]
    [InlineData(1000, 90, 1000)]
    [InlineData(6000, 200, 6000)]
    [InlineData(2000, 125, 2025)]
    [InlineData(0, 0, 6000)]
    public void CompletedSummonUpdatesAcquiredGfAffinityWithNativeWordWrapBeforeClamping(ushort initial, byte source, ushort expected)
    {
        BattleDefinition original = Create(compatibility: initial).Capture().Definition;
        byte[] raw = Enumerable.Repeat((byte)100, 132).ToArray();
        raw[112] = source;
        BattleActionDefinition action = original.ActionDefinitions[0];
        BattleNativeAction native = action.NativeAction! with { RawRecord = ImmutableArray.CreateRange(raw) };
        BattleDefinition definition = original with { NativeActions = [native], ActionDefinitions = [action with { NativeAction = native }] };
        BattleSession session = BattleTurnClockTestFixture.Create(definition, BattleAtbMode.Normal);
        session.QueueAction("player", "enemy", BattleAbility.GuardianForce, 0);
        for (int callback = 0; callback < 1000 && session.ActiveAction is null; callback++)
        {
            session.Tick();
        }
        session = NativeBattleLogicalTestFixture.PrepareAction(session);
        Assert.Single(NativeBattleLogicalTestFixture.ResolveGuardianContacts(session));
        BattleSnapshot snapshot = session.Capture();
        Assert.Equal(expected, snapshot.Combatants[0].GuardianForceCompatibility![0]);
        Assert.Equal(initial, snapshot.Definition.Combatants[0].GuardianForceCompatibility![0]);
        Assert.Equal(expected, BattleSession.Restore(snapshot).Capture().Combatants[0].GuardianForceCompatibility![0]);
    }

    private static BattleSession CreateTurnBasedWithReadyAlly(ushort compatibility, int enemySpeed = 1)
    {
        BattleDefinition original = Create(compatibility).Capture().Definition;
        BattleDefinition definition = original with
        {
            Combatants = [original.Combatants[0], new() { Id = "ally", Name = "Ally", IsPlayer = true, MaximumHp = 1000, CurrentHp = 1000, InitialAtb = BattleSession.AtbMaximum }, original.Combatants[1] with { Speed = enemySpeed }]
        };
        return BattleTurnClockTestFixture.Create(definition, BattleAtbMode.TurnBased);
    }

    private static BattleSession Create(ushort compatibility = 35, uint statuses = 0, ushort gfHp = 100, bool enemyReady = false)
    {
        BattleNativeAction native = Native(254, 64, 11);
        return BattleTurnClockTestFixture.Create(new BattleDefinition
        {
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values.SetItem(1, 0),
            NativeActions = [native],
            NativeBattleSpeed = 0,
            NativeBattleUiRandom = new(123),
            GuardianForces = [new(0, gfHp, 100) { KillCount = 0, DeathCount = ushort.MaxValue }],
            ActionDefinitions = [new(BattleAbility.GuardianForce, 0, "GF", BattleActionEffect.Native, 10, false) { NativeAction = native, NativeGuardianBoostAvailable = false }],
            Combatants =
            [
                new() { Id = "player", Name = "Caster", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = [BattleAbility.GuardianForce], EquipmentIds = [0], GuardianForceCompatibility = Enumerable.Repeat(compatibility, 16).ToArray(), NativeStatus1 = statuses },
                new() { Id = "enemy", Name = "Opponent", ModelId = 1, MaximumHp = 10000, CurrentHp = 10000, Attack = 100, PhysicalPower = 30, NativeAttack = BattleTurnClockTestFixture.EnemyAttack with { Command = 1, ActionId = 0 }, Speed = 1, InitialAtb = enemyReady ? BattleSession.AtbMaximum : 0 }
            ]
        }, BattleAtbMode.Normal);
    }

    private static BattleNativeAction Native(byte command, ushort id, byte type)
    {
        return new(command, id, 2, 0) { TargetFlags = 0x48, ElementPercent = null, Hit = 255, Critical = null, PowerModifier = null, LevelModifier = null, MagicId = 0, AttackType = type, Power = 10, HitCount = 1, AttackFlags = 0, DamagePresentation = 0, Element = 0, StatusAttack = 255, Statuses0 = 0, Statuses1 = 0, RawRecord = ImmutableArray<byte>.Empty, SupplementalRecord = ImmutableArray<byte>.Empty };
    }
}
