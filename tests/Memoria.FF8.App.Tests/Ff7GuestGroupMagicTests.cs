using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7GuestGroupMagicTests
{
    [Fact]
    public void Reflected_disjoint_group_keeps_contact_order_and_the_original_selected_primary_target()
    {
        using Fixture fixture = new(reflectedTargets: 0x10);
        Ff7BattleSession battle = fixture.Battle;
        Assert.True(battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        for (int tick = 0; tick < 1000 && fixture.Guest.BeginCalls == 0; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.Equal(new[] { 5, 0 }, fixture.Guest.Prepared.Select(hit => hit.PreparedContact!.Invocation.TargetSlot));
        Assert.Equal(4, fixture.Guest.Invocation!.TargetSlot);
        Ff7BattleSnapshot captured = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!;
        Assert.Null(captured.Action!.Command.GuestPrimaryTarget);
        Assert.False(captured.Action.Command.Reflected);
        Assert.Equal(new[] { false, true }, captured.Action.GuestComposite!.Contacts.Select(contact => contact.Reflected));
        List<int> contacts = [];
        for (int tick = 0; tick < 1000 && !fixture.Guest.Completed; tick++)
        {
            battle.Advance(waitForCommand: true);
            if (battle.LastHit is { Source: 0 } hit && hit.Tick == battle.Tick)
            {
                contacts.Add(hit.Target);
            }
        }
        Assert.Equal(new[] { 5, 0 }, contacts);
        Assert.Equal(1, fixture.Guest.BeginCalls);
        Assert.Equal(1, fixture.Guest.PrepareCalls);
        Assert.Equal(3, fixture.Guest.Stock);
        Assert.Null(battle.Action);
    }

    [Fact]
    public void Converging_reflected_group_delivers_distinct_contact_occurrences_to_one_target()
    {
        using Fixture fixture = new(reflectedTargets: 0x30);
        Assert.True(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        List<int> contacts = [];
        for (int tick = 0; tick < 1000 && !fixture.Guest.Completed; tick++)
        {
            fixture.Battle.Advance(waitForCommand: true);
            if (fixture.Battle.LastHit is { Source: 0 } hit && hit.Tick == fixture.Battle.Tick)
            {
                contacts.Add(hit.Target);
            }
        }
        Assert.True(fixture.Guest.Completed);
        Assert.Equal(new[] { 0, 0 }, contacts);
        Assert.Null(fixture.Battle.GuestAbilityFailure);
        Assert.Equal(1, fixture.Guest.BeginCalls);
        Assert.Equal(1, fixture.Guest.PrepareCalls);
        Assert.Equal(3, fixture.Guest.Stock);
        Assert.Null(fixture.Battle.Action);
        Assert.All(fixture.Battle.Actors.Where(actor => actor.Actor.Slot >= 4), actor =>
        {
            Assert.Equal((byte)2, actor.ReflectionCount);
            Assert.NotEqual(0u, actor.Actor.Statuses & Ff7NativeBattleStatuses.Reflect);
        });
    }

    [Fact]
    public void GroupQueuesOnceConsumesOneStockAndPublishesEachTargetOnce()
    {
        using Fixture fixture = new();
        Ff7BattleSession battle = fixture.Battle;
        GroupProbe guest = fixture.Guest;
        Dictionary<int, uint> before = battle.Actors.Where(actor => actor.Actor.Slot >= 4).ToDictionary(actor => actor.Actor.Slot, actor => actor.Actor.HitPoints);
        Assert.True(battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        Ff7BattleQueuedCommand queued = Assert.Single(battle.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
        Assert.Equal((ushort)0x30, queued.TargetMask);
        Assert.True(queued.GroupTarget);
        Assert.Equal(4, guest.Stock);
        List<int> publications = [];
        for (int tick = 0; tick < 1000 && !guest.Completed; tick++)
        {
            battle.Advance(waitForCommand: true);
            if (battle.LastHit is { Source: 0 } hit && hit.Tick == battle.Tick)
            {
                publications.Add(hit.Target);
            }
        }
        Assert.True(guest.Completed);
        Assert.Equal(new[] { 4, 5 }, publications);
        Assert.Equal(1, guest.PrepareCalls);
        Assert.Equal(1, guest.BeginCalls);
        Assert.Equal(3, guest.Stock);
        Assert.Null(battle.Action);
        Assert.Null(guest.Invocation);
        Assert.All(battle.Actors.Where(actor => actor.Actor.Slot >= 4), actor => Assert.True(actor.Actor.HitPoints < before[actor.Actor.Slot]));
        Assert.Equal(0x30, guest.Prepared.Aggregate(0, (mask, hit) => mask | 1 << hit.PreparedContact!.Invocation.TargetSlot));
    }

    [Fact]
    public void Simultaneous_guest_contacts_keep_each_targets_popup_and_apply_damage_once()
    {
        using Fixture fixture = new();
        Ff7BattleSession battle = fixture.Battle;
        fixture.Guest.PublishTogether = true;
        Dictionary<int, uint> before = battle.Actors.Where(actor => actor.Actor.Slot >= 4).ToDictionary(actor => actor.Actor.Slot, actor => actor.Actor.HitPoints);
        Assert.True(battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        for (int tick = 0; tick < 1000 && battle.PresentedGuestContacts.IsEmpty; tick++)
        {
            battle.Advance(waitForCommand: true);
        }

        Assert.Equal(2, battle.PresentedGuestContacts.Length);
        Ff7BattleDamagePopup[] popups = battle.DamagePopups().ToArray();
        Assert.Equal(new[] { 4, 5 }, popups.Select(popup => popup.Hit.Target).Order());
        Assert.NotEqual(battle.GuestEffectTargetAnchor(4), battle.GuestEffectTargetAnchor(5));
        Dictionary<int, uint> settled = before.ToDictionary(pair => pair.Key, pair => pair.Value);
        foreach (Ff7BattleDamagePopup popup in popups)
        {
            Ff7BattleHit hit = popup.Hit;
            Ff7BattleGuestPreparedContact receipt = Assert.Single(fixture.Guest.Prepared, contact => contact.PreparedContact!.Invocation.TargetSlot == hit.Target).PreparedContact!;
            Assert.Equal(receipt.Receipt.Damage, hit.Damage);
            Assert.True(hit.Damage.Damage > 0);
            Assert.Equal(0, popup.AgeAt(battle.Tick));
            settled[hit.Target] = (uint)Math.Max(0, (long)before[hit.Target] - hit.Damage.Damage);
        }
        Assert.Equal(settled, HitPoints());
        Assert.Equal(popups, battle.DamagePopups());
        Assert.Equal(settled, HitPoints());

        for (int tick = 0; tick < Ff7BattleSession.LogicUpdatesPerSecond - 1; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.Equal(popups, battle.DamagePopups());
        Assert.Equal(settled, HitPoints());
        battle.Advance(waitForCommand: true);
        Assert.Empty(battle.DamagePopups());
        Assert.Equal(settled, HitPoints());
        Assert.True(fixture.Guest.Completed);
        Assert.Equal(1, fixture.Guest.BeginCalls);
        Assert.Equal(3, fixture.Guest.Stock);

        Dictionary<int, uint> HitPoints() => battle.Actors.Where(actor => actor.Actor.Slot >= 4).ToDictionary(actor => actor.Actor.Slot, actor => actor.Actor.HitPoints);
    }

    [Fact]
    public void AllTargetGroupUsesTheWholeBattlefieldAndPublishesAlliesAndEnemies()
    {
        using Fixture fixture = new(allTargets: true);
        Ff7BattleCommandOption option = Assert.Single(fixture.Battle.Commands(0), choice => choice.Command == Ff7BattleCommand.Magic);
        Assert.True(option.AllTargets);
        Assert.Equal((ushort)0x33, option.CandidateTargets);
        Assert.False(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        Assert.True(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x33));
        Ff7BattleQueuedCommand queued = Assert.Single(fixture.Battle.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
        Assert.True(queued.GroupTarget);
        Assert.Equal((ushort)0x33, queued.TargetMask);
        List<int> publications = [];
        for (int tick = 0; tick < 1000 && !fixture.Guest.Completed; tick++)
        {
            fixture.Battle.Advance(waitForCommand: true);
            if (fixture.Battle.LastHit is { Source: 0 } hit && hit.Tick == fixture.Battle.Tick)
            {
                publications.Add(hit.Target);
            }
        }
        Assert.True(fixture.Guest.Completed);
        Assert.Equal(new[] { 0, 1, 4, 5 }, publications);
        Assert.Equal(1, fixture.Guest.PrepareCalls);
        Assert.Equal(3, fixture.Guest.Stock);
        Assert.Null(fixture.Battle.Action);
    }

    [Fact]
    public void UnavailableGroupMemberRejectsSubmissionWithoutSpendingOrLosingTurn()
    {
        using Fixture fixture = new();
        fixture.Guest.BlockedTarget = 5;
        Ff7BattleCommandOption option = Assert.Single(fixture.Battle.Commands(0), choice => choice.Command == Ff7BattleCommand.Magic);
        Assert.Equal((ushort)0x30, option.CandidateTargets);
        Assert.Equal((ushort)0x10, option.ValidTargets);
        string before = JsonSerializer.Serialize(fixture.Battle.Capture());

        Assert.False(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        Assert.False(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x10));

        Assert.Equal(before, JsonSerializer.Serialize(fixture.Battle.Capture()));
        Assert.Equal(4, fixture.Guest.Stock);
        Assert.Equal(0, fixture.Guest.PrepareCalls);
        Assert.Equal(0, fixture.Guest.BeginCalls);
        Assert.Equal(0, fixture.Battle.ReadyPlayer);
    }

    [Fact]
    public void ExactGroupPreflightRejectsEveryContactAtomicallyAndPreservesRandomTurnAndStock()
    {
        using Fixture fixture = new();
        using Fixture control = new();
        Ff7BattleSession battle = fixture.Battle;
        fixture.Guest.RejectPrepared = true;
        Ff7BattleSnapshot before = battle.Capture();
        Assert.Equal(JsonSerializer.Serialize(before.Random), JsonSerializer.Serialize(control.Battle.Capture().Random));
        Assert.True(battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        for (int tick = 0; tick < 1000 && battle.GuestAbilityFailure is null; tick++)
        {
            battle.Advance(waitForCommand: true);
            control.Battle.Advance(waitForCommand: true);
        }

        Assert.Equal(GroupProbe.Reason, Assert.IsType<Ff7BattleGuestAbilityFailure>(battle.GuestAbilityFailure).Reason);
        Assert.Equal(2, fixture.Guest.Prepared.Count);
        Assert.All(fixture.Guest.Prepared, hit => Assert.NotNull(hit.PreparedContact));
        Assert.Equal(0, fixture.Guest.PrepareCalls);
        Assert.Equal(0, fixture.Guest.BeginCalls);
        Assert.Equal(4, fixture.Guest.Stock);
        Assert.Equal(0, battle.ReadyPlayer);
        Ff7BattleSnapshot after = battle.Capture();
        // The ordinary presentation tick rolls escape RNG even while its battle clock waits.
        // Only the rejected group's speculative contact rolls must remain uncommitted.
        Assert.Equal(control.Battle.Tick, after.Tick);
        Assert.NotEqual(JsonSerializer.Serialize(before.Random), JsonSerializer.Serialize(after.Random));
        Assert.Equal(JsonSerializer.Serialize(control.Battle.Capture().Random), JsonSerializer.Serialize(after.Random));
        Assert.Equal(JsonSerializer.Serialize(before.Inventory), JsonSerializer.Serialize(after.Inventory));
        Assert.Equal(before.Actors.Select(actor => actor.Actor), after.Actors.Select(actor => actor.Actor));
        Assert.Equal(before.Actors.Single(actor => actor.Actor.Slot == 0).Gauge, after.Actors.Single(actor => actor.Actor.Slot == 0).Gauge);
        Assert.Null(battle.Action);
        Assert.Null(battle.LastHit);
        Assert.All(after.Queue.Ready, command => Assert.Null(command));
        Assert.All(after.Queue.Slots, command => Assert.Null(command));
    }

    [Fact]
    public void RepeatingAGroupTargetIsRejectedBeforeItCanPublishTwice()
    {
        using Fixture fixture = new();
        fixture.Guest.RepeatFirstTarget = true;
        Assert.True(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        for (int tick = 0; tick < 1000 && fixture.Battle.LastHit is null; tick++)
        {
            fixture.Battle.Advance(waitForCommand: true);
        }
        Assert.NotNull(fixture.Battle.LastHit);
        uint hp = fixture.Battle.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints;

        InvalidDataException error = Assert.Throws<InvalidDataException>(() => fixture.Battle.Advance(waitForCommand: true));

        Assert.Contains("already settled contact occurrence", error.Message);
        Assert.Equal(hp, fixture.Battle.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
        Assert.Equal(3, fixture.Guest.Stock);
    }

    [Fact]
    public void ReviveGroupCandidatesIncludeOnlyKnockedOutAlliesAndKeepTheNativeGroupMask()
    {
        using Fixture fixture = new(revive: true);
        Ff7BattleCommandOption option = Assert.Single(fixture.Battle.Commands(0), choice => choice.Command == Ff7BattleCommand.Magic);
        Assert.False(option.SelectSingle);
        Assert.Equal((ushort)2, option.CandidateTargets);
        Assert.Equal((ushort)2, option.ValidTargets);
        Assert.Null(fixture.Battle.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 1));
        Assert.NotNull(fixture.Battle.GuestAbilityTargetUnsupportedReason(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0));
        Assert.False(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 1));
        Assert.True(fixture.Battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 2));
        Ff7BattleQueuedCommand queued = Assert.Single(fixture.Battle.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
        Assert.True(queued.GroupTarget);
        Assert.Equal((ushort)2, queued.TargetMask);
        Assert.Equal(4, fixture.Guest.Stock);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GroupMagicPointRecoverySettlesTheCasterAndAllyInEitherContactOrder(bool reverseOrder)
    {
        using Fixture fixture = new(restoreMagicPoints: true);
        Ff7BattleSession battle = fixture.Battle;
        fixture.Guest.ReverseOrder = reverseOrder;
        Dictionary<int, Ff7BattleAiActor> before = battle.Actors.Where(actor => actor.Actor.Slot < 3).ToDictionary(actor => actor.Actor.Slot, actor => actor.Actor);
        Assert.True(battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 3));
        Assert.Equal(4, fixture.Guest.Stock);
        List<int> publications = [];
        for (int tick = 0; tick < 1000 && !fixture.Guest.Completed; tick++)
        {
            battle.Advance(waitForCommand: true);
            if (battle.LastHit is { Source: 0 } hit && hit.Tick == battle.Tick)
            {
                publications.Add(hit.Target);
            }
        }
        Assert.True(fixture.Guest.Completed);
        Assert.Equal(reverseOrder ? new[] { 1, 0 } : new[] { 0, 1 }, publications);
        Assert.Equal(1, fixture.Guest.PrepareCalls);
        Assert.Equal(1, fixture.Guest.BeginCalls);
        Assert.Equal(3, fixture.Guest.Stock);
        Assert.All(battle.Actors.Where(actor => actor.Actor.Slot < 3), actor =>
        {
            Assert.Equal((ushort)(before[actor.Actor.Slot].MagicPoints + 20), actor.Actor.MagicPoints);
            Assert.Equal(before[actor.Actor.Slot].HitPoints, actor.Actor.HitPoints);
        });
        Assert.Null(battle.Action);
        Assert.Null(fixture.Guest.Invocation);
    }

    [Fact]
    public void GroupRecoveryKeepsItsPreparedAmountWhenSharedStockReprojectsAnotherGuestBeforeContact()
    {
        using Fixture fixture = new(reprojectTarget: true);
        Ff7BattleSession battle = fixture.Battle;
        fixture.Guest.BeginAction = () => battle.ReprojectGuestVitals(1, battle.GetGuestProjection(1)! with { MaximumHp = 300 });
        Assert.True(battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 3));
        for (int tick = 0; tick < 1000 && fixture.Guest.BeginCalls == 0; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.Equal(1, fixture.Guest.BeginCalls);
        Ff7BattleGuestPreparedContact prepared = Assert.Single(fixture.Guest.Prepared, hit => hit.PreparedContact!.Invocation.TargetSlot == 1).PreparedContact!;
        Assert.Equal(486u, prepared.TargetBefore.MaxHp);
        Assert.Equal(-486, prepared.Receipt.Damage.Damage);
        Ff7BattleAiActor reprojected = battle.Actors.Single(actor => actor.Actor.Slot == 1).Actor;
        Assert.Equal(300u, reprojected.MaxHitPoints);
        Assert.Equal(100u, reprojected.HitPoints);
        Assert.Null(battle.LastHit);
        List<int> publications = [];
        for (int tick = 0; tick < 1000 && !fixture.Guest.Completed; tick++)
        {
            battle.Advance(waitForCommand: true);
            if (battle.LastHit is { Source: 0 } hit && hit.Tick == battle.Tick)
            {
                publications.Add(hit.Target);
            }
        }
        Assert.True(fixture.Guest.Completed);
        Assert.Equal(new[] { 0, 1 }, publications);
        Ff7BattleAiActor settled = battle.Actors.Single(actor => actor.Actor.Slot == 1).Actor;
        Assert.Equal(300u, settled.MaxHitPoints);
        Assert.Equal(300u, settled.HitPoints);
        Assert.Equal(1, fixture.Guest.PrepareCalls);
        Assert.Equal(3, fixture.Guest.Stock);
        Assert.Null(battle.Action);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deferred_composite_keeps_presenting_and_settles_only_after_exact_admission(bool supported)
    {
        using Fixture fixture = new(deferred: true);
        DeferredCompositeProbe guest = Assert.IsType<DeferredCompositeProbe>(fixture.Guest);
        Ff7BattleSession battle = fixture.Battle;
        Assert.True(battle.Submit(0, Ff7BattleCommand.Magic, GroupProbe.Ability, 0x30));
        for (int step = 0; step < 16 && !guest.Transaction.Suspended; step++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.True(guest.Transaction.Suspended);
        long reservedAt = battle.Tick;
        long firstPoseFrame = battle.PresentationTick;
        Ff7BattleRngState originalRandom = battle.Capture().Random;
        var originalHitPoints = battle.Actors.Select(actor => actor.Actor.HitPoints).ToArray();
        for (int step = 0; step < 24; step++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.Equal(reservedAt + 24, battle.Tick);
        Assert.True(battle.PresentationTick > firstPoseFrame);
        Assert.Equal(battle.Tick, guest.HostTick);
        Assert.Null(battle.Action);
        Assert.Null(battle.LastHit);
        Assert.Equal(4, guest.Stock);
        Assert.Equal(originalHitPoints, battle.Actors.Select(actor => actor.Actor.HitPoints));
        Ff7BattleRngState pendingRandom = battle.Capture().Random;
        Assert.Equal(originalRandom.Indices, pendingRandom.Indices);
        Assert.Equal(originalRandom.Stream, pendingRandom.Stream);
        Assert.Equal(originalRandom.WordCounter, pendingRandom.WordCounter);
        Assert.Equal(originalRandom.CrtSeed, pendingRandom.CrtSeed);
        Assert.Equal(new Ff7BattleTurnAdvanceResult(Ff7BattleTurnAdvanceBoundary.ActiveAction), battle.AdvanceTurn());

        guest.Proof.SetResult(supported ? null : GroupProbe.Reason);
        for (int step = 0; step < 48 && !guest.Completed && battle.GuestAbilityFailure is null; step++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.True(guest.Transaction.Disposed);
        Assert.Equal(supported, guest.Transaction.Committed);
        Assert.Equal(supported ? 3 : 4, guest.Stock);
        Assert.Equal(supported ? 1 : 0, guest.BeginCalls);
        if (supported)
        {
            Assert.True(guest.Completed);
            Assert.Null(battle.GuestAbilityFailure);
            Assert.False(originalHitPoints.SequenceEqual(battle.Actors.Select(actor => actor.Actor.HitPoints)));
            Assert.NotNull(battle.LastHit);
        }
        else
        {
            Assert.Equal(GroupProbe.Reason, battle.GuestAbilityFailure?.Reason);
            Assert.Equal(originalHitPoints, battle.Actors.Select(actor => actor.Actor.HitPoints));
            Assert.Equal(originalRandom.Indices, battle.Capture().Random.Indices);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Capture_during_guest_preparation_preserves_the_native_prefix_and_sequence_owner(bool pendingTarget)
    {
        using Fixture fixture = new(deferred: true, doubleCast: true, nativeDispatchCallback: true);
        DeferredCompositeProbe guest = Assert.IsType<DeferredCompositeProbe>(fixture.Guest);
        Ff7BattleSession battle = fixture.Battle;
        Ff7BattleSnapshot before = battle.Capture();
        byte beforePersistent = before.AiSaveBank1![0x26C];
        string beforeJson = JsonSerializer.Serialize(before);
        Assert.DoesNotContain(nameof(Ff7BattleSnapshot.PendingGuestDispatch), beforeJson, StringComparison.Ordinal);
        Assert.Equal(0, fixture.Restore(JsonSerializer.Deserialize<Ff7BattleSnapshot>(beforeJson)!).ReadyPlayer);
        Assert.True(battle.SubmitGuestMagicSequence(0, GroupProbe.Ability, [0x30, 0x30], group: true));
        guest.BlockNominal = pendingTarget;
        for (int step = 0; step < 16 && battle.GuestDispatchPreparationSlot is null; step++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.Equal(0, battle.GuestDispatchPreparationSlot);
        Assert.Equal(!pendingTarget, guest.Transaction.Suspended);
        Ff7BattleSnapshot saved = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!;
        Assert.Null(saved.Action);
        Ff7BattleGuestMagicSequence sequence = Assert.Single(saved.GuestMagicSequences);
        Ff7BattleQueueEntry reserved = Assert.IsType<Ff7BattleQueueEntry>(saved.PendingGuestDispatch);
        Assert.Equal(sequence.InvocationId, reserved.Command.MagicSequenceId);
        Assert.DoesNotContain(saved.Queue.Slots.OfType<Ff7BattleQueueEntry>(), entry => entry.Command.MagicSequenceId == sequence.InvocationId);
        Assert.Equal(unchecked((byte)(reserved.Sequence + 1)), saved.Queue.ReadSequences[reserved.Command.Priority]);
        Ff7BattleQueueEntry[] messages = saved.Queue.Slots.OfType<Ff7BattleQueueEntry>().Where(entry => entry.Command is { Callback: 7, CommandId: 0x21 }).ToArray();
        Assert.NotEmpty(messages);
        Assert.Equal(before.Random.WordCounter + 1U + (uint)messages.Length, saved.Random.WordCounter); // One presentation escape roll precedes the callbacks.
        Assert.Equal(unchecked((byte)(beforePersistent + messages.Length)), saved.AiSaveBank1![0x26C]);
        Assert.Contains(messages, entry => entry.PhysicalSlot == reserved.PhysicalSlot);
        Assert.Throws<InvalidDataException>(() => fixture.Restore(saved with { PendingGuestDispatch = null }));
        Assert.Throws<InvalidDataException>(() => fixture.Restore(saved with { PendingGuestDispatch = reserved with { Sequence = unchecked((byte)(reserved.Sequence + 1)) } }));
        Assert.Throws<InvalidDataException>(() => fixture.Restore(saved with { Queue = Ff7BattleCommandQueue.Enqueue(saved.Queue, reserved.Command) }));

        Ff7BattleSession restored = fixture.Restore(saved);
        Assert.Null(restored.ReadyPlayer);
        Assert.Equal(0, restored.GuestDispatchPreparationSlot);
        DeferredCompositeProbe restoredGuest = new(guest.EncounterId);
        restored.BindGuestAttack(restoredGuest);
        guest.BlockNominal = false;
        guest.Proof.SetResult(null);
        restoredGuest.Proof.SetResult(null);
        CompleteFirstCast(battle, guest);
        CompleteFirstCast(restored, restoredGuest);
        Ff7BattleSnapshot uninterrupted = battle.Capture();
        Ff7BattleSnapshot cold = restored.Capture();
        Assert.Equal(uninterrupted.AiGlobalMemory, cold.AiGlobalMemory);
        Assert.Equal(uninterrupted.AiSaveBank1, cold.AiSaveBank1);
        Assert.Equal(uninterrupted.AiSaveBankExtendedDirty, cold.AiSaveBankExtendedDirty);
        Assert.Equal(uninterrupted.CounterProcessedMask, cold.CounterProcessedMask);
        Assert.Equal(JsonSerializer.Serialize(uninterrupted.Random), JsonSerializer.Serialize(cold.Random));
        Assert.Equal(JsonSerializer.Serialize(uninterrupted.Queue), JsonSerializer.Serialize(cold.Queue));
        Assert.Equal(JsonSerializer.Serialize(uninterrupted.GuestMagicSequences), JsonSerializer.Serialize(cold.GuestMagicSequences));
        Assert.Null(cold.PendingGuestDispatch);
        CompleteSequence(battle, guest);
        CompleteSequence(restored, restoredGuest);
        uninterrupted = battle.Capture();
        cold = restored.Capture();
        Assert.Equal(unchecked((byte)(beforePersistent + 2 * messages.Length)), cold.AiSaveBank1![0x26C]);
        Assert.Equal(uninterrupted.AiSaveBank1, cold.AiSaveBank1);
        Assert.Equal(JsonSerializer.Serialize(uninterrupted.Queue), JsonSerializer.Serialize(cold.Queue));
        Assert.Equal(JsonSerializer.Serialize(uninterrupted.Random), JsonSerializer.Serialize(cold.Random));
    }

    private static void CompleteSequence(Ff7BattleSession battle, DeferredCompositeProbe guest)
    {
        for (int step = 0; step < 96 && (guest.BeginCalls < 2 || battle.Action is not null); step++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.Equal(2, guest.BeginCalls);
        Assert.Equal(2, guest.Stock);
        Assert.Empty(battle.Capture().GuestMagicSequences);
        Assert.Null(battle.Action);
    }

    private static void CompleteFirstCast(Ff7BattleSession battle, DeferredCompositeProbe guest)
    {
        for (int step = 0; step < 96 && !guest.Completed; step++)
        {
            battle.Advance(waitForCommand: true);
        }
        Assert.True(guest.Completed);
        Assert.Equal(1, guest.BeginCalls);
        Assert.Equal(3, guest.Stock);
        Assert.Null(battle.GuestAbilityFailure);
        Assert.NotNull(battle.LastHit);
    }

    private static SceneFormation WithNativeDispatchCallback(SceneFormation formation)
    {
        int enemyId = formation.Enemies.First(enemy => enemy.EnemyId != -1).EnemyId;
        int prototype = formation.EnemyRewards.ToList().FindIndex(enemy => enemy.EnemyId == enemyId);
        Assert.InRange(prototype, 0, 2);
        byte[] raw = formation.RawScene.ToArray();
        Span<byte> enemyAi = raw.AsSpan(0xE80);
        enemyAi.Fill(0xFF);
        const ushort directorySize = 6;
        const ushort callbackTableSize = 32;
        BinaryPrimitives.WriteUInt16LittleEndian(enemyAi[(prototype * 2)..], directorySize);
        BinaryPrimitives.WriteUInt16LittleEndian(enemyAi[(directorySize + 7 * 2)..], callbackTableSize);
        ReadOnlySpan<byte> callback =
        [
            0x60, 0, 0x61, 0x6C, 0x02, 0x95, // Read persistent byte 0x26C into native scratch byte 0x2010.
            0x11, 0x10, 0x20, 0x01, 0x10, 0x20, 0x60, 1, 0x30, 0x90,
            0x60, 1, 0x61, 0x6C, 0x02, 0x95, // Write the incremented byte.
            0x81, 0x91, // Draw and discard one native random word.
            0x93, 0x21, 0xFF, 0x73 // Enqueue one message.
        ];
        callback.CopyTo(enemyAi[(directorySize + callbackTableSize)..]);
        return formation with { RawScene = raw };
    }

    private sealed class Fixture : IDisposable
    {
        private readonly Ff7Session original;
        private readonly LgpArchive archive;
        private readonly LgpArchive magic;
        private readonly Func<Ff7BattleSnapshot?, Ff7BattleSession> create;
        public Ff7BattleSession Battle { get; }
        public GroupProbe Guest { get; }

        public Fixture(bool revive = false, bool allTargets = false, bool restoreMagicPoints = false, bool reprojectTarget = false, ushort reflectedTargets = 0, bool deferred = false, bool doubleCast = false, bool nativeDispatchCallback = false)
        {
            string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(directory), "Select the installed original FFVII resources.");
            Ff7Installation installation = Ff7Installation.Discover(directory!);
            original = Ff7Session.NewGame(installation);
            Ff7Progress progress = original.Progress with { Party = [0, 1, 255] };
            IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
            Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
            SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(item => item.FormationId == 300);
            if (nativeDispatchCallback)
            {
                formation = WithNativeDispatchCallback(formation);
            }
            archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
            magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
            Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
            create = Create;
            Ff7BattleSession initial = Create();
            Guid encounter = Guid.NewGuid();
            if (!restoreMagicPoints)
            {
                initial.BindGuestVitals(new(encounter, new('A', 64), 0, 0, 0, 0, 486, 486, 6, 14, 24, 17) { OriginBattleStatuses = doubleCast ? 0x20000u : 0 });
            }
            if (reprojectTarget)
            {
                initial.BindGuestVitals(new(encounter, new('A', 64), 1, 1, 1, 1, 100, 486, 6, 14, 24, 17));
            }
            Ff7BattleSnapshot snapshot = initial.Capture();
            snapshot = snapshot with
            {
                Intro = null,
                Actors = snapshot.Actors.Select(actor => actor.Actor.Slot == 0
                    ? actor with { Gauge = ushort.MaxValue, AwaitingTurn = true }
                    : actor with
                    {
                        Gauge = 0,
                        AwaitingTurn = false,
                        Actor = actor.Actor with { Statuses = (revive && actor.Actor.Slot == 1 ? 1u : 0x400u) | ((reflectedTargets & (1 << actor.Actor.Slot)) != 0 ? Ff7NativeBattleStatuses.Reflect : 0), HitPoints = revive && actor.Actor.Slot == 1 ? 0 : actor.Actor.HitPoints },
                        Timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, actor.Actor.Statuses, revive && actor.Actor.Slot == 1 ? 1u : 0x400u)
                    }).Select(actor => restoreMagicPoints && actor.Actor.Slot < 3 ? actor with { Actor = actor.Actor with { MagicPoints = 10, MaxMagicPoints = 100 } } : actor).ToArray()
            };
            Battle = Create(snapshot);
            Guest = deferred ? new DeferredCompositeProbe(encounter) : new GroupProbe(encounter, revive, allTargets, restoreMagicPoints, reprojectTarget);
            Guest.Reflectable = reflectedTargets != 0;
            Battle.BindGuestAttack(Guest);
            Assert.Equal(0, Battle.ReadyPlayer);

            Ff7BattleSession Create(Ff7BattleSnapshot? saved = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, requestFlags: 4, snapshot: saved, animations: animations);
        }

        public Ff7BattleSession Restore(Ff7BattleSnapshot snapshot) => create(snapshot);

        public void Dispose()
        {
            magic.Dispose();
            archive.Dispose();
            original.Dispose();
        }
    }

    private class GroupProbe(Guid encounter, bool revive, bool allTargets, bool restoreMagicPoints, bool reprojectTarget) : IFf7BattleGuestAttack, IFf7BattleGuestMagic, IFf7BattleGuestAbilities, IFf7BattleGuestGroupMagic
    {
        public const ushort Ability = 57;
        public const string Reason = "The host cannot present one selected target contact.";
        public int ActorSlot => 0;
        public Guid EncounterId => encounter;
        public Ff7BattleGuestInvocation? Invocation { get; private set; }
        public long HostTick { get; private set; }
        public bool ContactPublished => published != 0;
        public int Stock { get; private set; } = 4;
        public int PrepareCalls { get; private set; }
        public int BeginCalls { get; private set; }
        public int? BlockedTarget { get; set; }
        public bool RejectPrepared { get; set; }
        public bool RepeatFirstTarget { get; set; }
        public bool PublishTogether { get; set; }
        public bool ReverseOrder { get; set; }
        public Action? BeginAction { get; set; }
        public bool Completed { get; private set; }
        public bool Reflectable { get; set; }
        public IReadOnlyList<Ff7BattleGuestPhysicalHit> Prepared { get; private set; } = [];
        private int published;
        public IReadOnlyList<Ff7BattleGuestAbility> Abilities => [new(Ff7BattleCommand.Magic, Ability, "Native group", revive || restoreMagicPoints || reprojectTarget ? (byte)0x14 : allTargets ? (byte)0x04 : (byte)0x16, Stock) { CanTargetDead = revive, AllTargets = allTargets }];
        public bool Supports(Ff7BattleGuestAttackTarget target) => true;
        public bool SupportsAbility(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target) => TargetUnsupportedReason(command, ability, target) is null;
        public string? TargetUnsupportedReason(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target) => target.Slot == BlockedTarget ? Reason : null;
        public bool SupportsMagic(ushort ability, Ff7BattleGuestAttackTarget target) => SupportsAbility(Ff7BattleCommand.Magic, ability, target);
        public int MagicStock(ushort ability) => Stock;
        public Ff7BattleGuestPhysicalHit DescribeMagic(ushort ability) => new(new(6, 24, 0, 0, 14, 0, 0, 24, 17), restoreMagicPoints ? new(0x26, 1, 255, LongRange: true, Healing: true, TargetsMagicPoints: true) : reprojectTarget ? new(0x24, 32, 255, LongRange: true, Healing: true) : new(0x22, 1, 100, LongRange: true) { SuppressCritical = true, AlwaysHits = true, Reflectable = Reflectable }, 0);
        public void PrepareMagic(Ff7BattleGuestPhysicalHit prepared) => throw new InvalidOperationException("Group stock belongs to the shared group transaction.");

        public string? PrepareGroupUnsupportedReason(IReadOnlyList<Ff7BattleGuestPhysicalHit> prepared)
        {
            Prepared = prepared.ToArray();
            return RejectPrepared ? Reason : null;
        }

        public void PrepareGroup(IReadOnlyList<Ff7BattleGuestPhysicalHit> prepared)
        {
            Prepared = prepared.ToArray();
            PrepareCalls++;
            Stock--;
        }

        public void Begin(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target)
        {
            if (invocation.Reflected)
            {
                Assert.Equal(Prepared[0].PreparedContact!.Invocation, invocation);
            }
            BeginCalls++;
            Invocation = invocation;
            HostTick = invocation.StartedAt;
            published = 0;
            BeginAction?.Invoke();
        }

        public virtual Ff7BattleGuestAttackUpdate Advance(long hostTick)
        {
            HostTick = hostTick;
            if (PublishTogether && published == 0)
            {
                published = Prepared.Count;
                return new(null, false) { GroupHits = Prepared };
            }
            if (published < Prepared.Count)
            {
                Ff7BattleGuestPhysicalHit hit = Prepared[RepeatFirstTarget ? 0 : ReverseOrder ? Prepared.Count - 1 - published : published];
                published++;
                return new(null, false) { GroupHits = [hit] };
            }
            Invocation = null;
            Completed = true;
            return new(null, true);
        }

        public void AdvanceIdle(long hostTick, uint statuses, long? reactionTick)
        {
            HostTick = hostTick;
        }
    }

    private sealed class DeferredCompositeProbe(Guid encounter) : GroupProbe(encounter, false, false, false, false), IFf7BattleGuestCompositeActions, IFf7BattleGuestMagic, IFf7BattleGuestAbilities
    {
        public TestPreparation Transaction { get; } = new();
        public TaskCompletionSource<string?> Proof { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool BlockNominal { get; set; }
        public bool SupportsMagicSequence(ushort ability) => true;
        public bool IsTargetCapabilityPending(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target) => BlockNominal;
        public IFf7BattleGuestPreparationTransaction BeginCompositePreparation(ushort ability) => Transaction;
        public Ff7BattleGuestCompositeAction DescribeCompositeAction(ushort ability) => new([new(DescribeMagic(ability))]);
        public string? PrepareCompositeUnsupportedReason(Ff7BattleGuestCompositeAction action, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts) => throw new InvalidOperationException("The test requires the deferred path.");
        public Task<string?> PrepareCompositeUnsupportedReasonAsync(Ff7BattleGuestCompositeAction action, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts) => Proof.Task;

        public void PrepareComposite(Ff7BattleGuestCompositeAction action, IReadOnlyList<Ff7BattleGuestCompositeContact> contacts)
        {
            PrepareGroup(contacts.Select(contact => contact.HitDescription).ToArray());
        }

        public override Ff7BattleGuestAttackUpdate Advance(long hostTick)
        {
            Ff7BattleGuestAttackUpdate update = base.Advance(hostTick);
            return update with { GroupHits = [], CompositeContacts = update.GroupHits.Select(hit => Prepared.ToList().IndexOf(hit)).ToArray() };
        }
    }

    private sealed class TestPreparation : IFf7BattleGuestDeferredPreparationTransaction
    {
        public bool Suspended { get; private set; }
        public bool Committed { get; private set; }
        public bool Disposed { get; private set; }
        public bool CanResume => Suspended;

        public void Suspend() => Suspended = true;
        public void Resume() => Suspended = false;
        public void Commit() => Committed = true;
        public void Dispose() => Disposed = true;
    }
}
