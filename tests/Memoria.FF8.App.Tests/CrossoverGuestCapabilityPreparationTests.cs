using System.Collections.Immutable;
using System.Diagnostics;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestCapabilityPreparationTests
{
    [Fact]
    public async Task Interactive_work_preempts_speculation_and_round_retirement_cancels_the_rest()
    {
        string installation = TestResources.GameDirectory;
        CancellationToken stop = TestContext.Current.CancellationToken;
        using CancellationTokenSource round = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using CrossoverGuestCapabilityPreparation work = new(installation);
        TimeSpan limit = TimeSpan.FromSeconds(15);
        TaskCompletionSource running = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource interrupted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string?> background = work.Enqueue("background", round.Token, (_, token) =>
        {
            running.TrySetResult();
            token.WaitHandle.WaitOne();
            interrupted.TrySetResult();
            token.ThrowIfCancellationRequested();
            return null;
        });

        await running.Task.WaitAsync(limit, stop);
        Task<string?> selected = work.Enqueue("selected", round.Token, (_, _) => "Exact refusal");
        work.Prioritize("selected");
        Assert.Equal("Exact refusal", await selected.WaitAsync(limit, stop));
        await interrupted.Task.WaitAsync(limit, stop);
        Assert.False(background.IsCompleted);

        round.Cancel();
        work.Retire(round.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => background.WaitAsync(limit, stop));
    }

    [Fact]
    public async Task Hover_borrows_only_the_selected_target_proof_and_reopening_the_page_resumes_other_jobs()
    {
        string installation = TestResources.GameDirectory;
        CancellationToken stop = TestContext.Current.CancellationToken;
        using CancellationTokenSource round = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using CrossoverGuestCapabilityPreparation work = new(installation);
        TimeSpan limit = TimeSpan.FromSeconds(15);
        TaskCompletionSource backgroundStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource backgroundInterrupted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int attempts = 0;
        CrossoverMenuChoice other = new(Ff7BattleCommand.Magic, 2);
        work.SetInterest(new(0, ImmutableHashSet.Create(other), null, 0));
        Task<string?> background = work.Enqueue("other-ability", round.Token, (_, token) =>
        {
            if (Interlocked.Increment(ref attempts) == 1)
            {
                backgroundStarted.TrySetResult();
                token.WaitHandle.WaitOne();
                backgroundInterrupted.TrySetResult();
                token.ThrowIfCancellationRequested();
            }
            return "retained work";
        }, menu: new(0, other, 1 << 4));
        await backgroundStarted.Task.WaitAsync(limit, stop);

        CrossoverMenuChoice fire = new(Ff7BattleCommand.Magic, 1);
        work.SetInterest(new(0, null, fire, 1 << 4));
        Task<string?> otherTarget = work.Enqueue("other-target", round.Token, (_, _) => "other target", menu: new(0, fire, 1 << 5));
        Task<string?> selection = work.Enqueue("selected", round.Token, (_, _) => "selected target", urgent: true, menu: new(0, new(Ff7BattleCommand.Magic, 3), 1 << 4, [fire]));
        Assert.Equal("selected target", await selection.WaitAsync(limit, stop));
        await backgroundInterrupted.Task.WaitAsync(limit, stop);
        Assert.False(otherTarget.IsCompleted);
        Assert.False(background.IsCompleted);

        Task<string?> exact = work.Enqueue("authoritative", round.Token, (_, _) => "authoritative result", urgent: true);
        Assert.Equal("authoritative result", await exact.WaitAsync(limit, stop));
        work.SetInterest(null);
        Assert.False(otherTarget.IsCompleted);
        Assert.False(background.IsCompleted);
        work.SetInterest(new(0, ImmutableHashSet.Create(other, fire), null, 0));
        Assert.Equal("other target", await otherTarget.WaitAsync(limit, stop));
        Assert.Equal("retained work", await background.WaitAsync(limit, stop));
        Assert.Equal(2, attempts);
    }

    [Fact]
    public void Direct_limit_finisher_matches_the_visible_limit_row_without_matching_attack()
    {
        CrossoverMenuChoice finisher = CrossoverMenuChoice.FromNative(249, 1, CrossoverGuestAbilityCatalog.Key(249, 1));
        CrossoverMenuProbe probe = new(0, finisher, 1 << 4);
        CrossoverMenuInterest limit = new(0, null, new(Ff7BattleCommand.Limit, 0), 1 << 4);
        CrossoverMenuInterest attack = new(0, null, new(Ff7BattleCommand.Attack, 0), 1 << 4);
        Assert.True(limit.Includes(probe));
        Assert.False(attack.Includes(probe));
    }

    [Fact]
    public async Task Missing_menu_and_root_without_direct_capabilities_leave_native_effects_unstarted()
    {
        string installation = TestResources.GameDirectory;
        CancellationToken stop = TestContext.Current.CancellationToken;
        using CancellationTokenSource round = CancellationTokenSource.CreateLinkedTokenSource(stop);
        using CrossoverGuestCapabilityPreparation work = new(installation);
        TimeSpan limit = TimeSpan.FromSeconds(15);
        CrossoverMenuChoice fire = new(Ff7BattleCommand.Magic, 1);
        CrossoverMenuChoice shiva = new(Ff7BattleCommand.Magic, CrossoverGuestAbilityCatalog.Key(254, 0));
        TaskCompletionSource shivaStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string?> fireProof = work.Enqueue("fire", round.Token, (_, _) => "fire", menu: new(0, fire, 1 << 4));
        Task<string?> shivaProof = work.Enqueue("shiva", round.Token, (_, _) =>
        {
            shivaStarted.TrySetResult();
            return "shiva";
        }, menu: new(0, shiva, 1 << 4));
        Task<string?> checkpoint = work.Enqueue("independent exact check", round.Token, (_, _) => "exact", urgent: true);
        Assert.Equal("exact", await checkpoint.WaitAsync(limit, stop));
        Assert.False(fireProof.IsCompleted);
        Assert.False(shivaStarted.Task.IsCompleted);

        work.SetInterest(new(0, null, null, 0));
        Assert.False(fireProof.IsCompleted);
        Assert.False(shivaStarted.Task.IsCompleted);

        work.SetInterest(new(0, null, fire, 1 << 4));
        Assert.Equal("fire", await fireProof.WaitAsync(limit, stop));
        Assert.False(shivaStarted.Task.IsCompleted);

        work.SetInterest(new(0, null, shiva, 1 << 4));
        Assert.Equal("shiva", await shivaProof.WaitAsync(limit, stop));
    }

    [Fact]
    public void Ordinary_Fire_uses_actual_contacts_without_waiting_for_a_preflight()
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guestCount: 1, additionalSpells: ["Fire"]);
        using CrossoverGuestStatusHostTests.Fixture warm = new(guestCount: 1, additionalSpells: ["Fire"]);
        fixture.Ready(0);
        warm.Ready(0);
        ushort fire = fixture.Spell("Fire");
        const int target = 4;
        const ushort mask = 1 << target;
        Ff7BattleSession host = fixture.Host;
        CrossoverGuestHostActions provider = fixture.Providers[0];
        int reads = 0;
        using CrossoverGuestCapabilityPreparation work = new(TestResources.GameDirectory, () =>
        {
            Interlocked.Increment(ref reads);
            throw new InvalidOperationException("Ordinary Fire must not open a preview archive.");
        });
        provider.EnableCapabilityPreparation(work);
        Assert.False(host.IsGuestTargetCapabilityPending(0, Ff7BattleCommand.Magic, fire, target));
        Ff7BattleGuestAbility menuFire = Assert.Single(provider.Abilities, option => option.Command == Ff7BattleCommand.Magic && option.Ability == fire);
        Assert.False(menuFire.CapabilityPending);
        Assert.Equal(menuFire, provider.ReadAbility(Ff7BattleCommand.Magic, fire));
        Assert.Null(provider.ReadAbility(Ff7BattleCommand.Item, fire));
        int stock = fixture.Stock(fire);
        Assert.True(host.TrySubmitConfirmedGuestMagic(0, fire, mask, false, out string? refusal), refusal);
        Assert.Null(refusal);
        Ff7BattleQueuedCommand queued = Assert.Single(host.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>(),
            command => command is { ActorSlot: 0, GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Magic });
        Assert.Equal(fire, queued.GuestAbility);
        Assert.Equal(mask, queued.TargetMask);
        Assert.Equal(stock, fixture.Stock(fire));
        Assert.Null(host.LastHit);

        for (int step = 0; step < 16 && host.Action is null; step++)
        {
            host.Advance(waitForCommand: true);
            provider.PrepareCommandCapabilities(prioritizedOnly: true);
            Assert.Null(host.GuestDispatchPreparationSlot);
        }
        Assert.Null(host.GuestAbilityFailure);
        Assert.NotNull(host.Action);
        Assert.False(host.IsGuestTargetCapabilityPending(0, Ff7BattleCommand.Magic, fire, target));
        Assert.Equal(0, Volatile.Read(ref reads));
        Assert.True(warm.Host.Submit(0, Ff7BattleCommand.Magic, fire, mask));
        for (int step = 0; step < 16 && warm.Host.Action is null; step++)
        {
            warm.Host.Advance(waitForCommand: true);
        }
        Assert.NotNull(warm.Host.Action);
        // Compare RNG at publication. The later visual duration can change the number of native escape rolls.
        Ff7BattleRngState expectedRandom = warm.Host.Capture().Random;
        Ff7BattleRngState actualRandom = host.Capture().Random;
        Assert.Equal(expectedRandom.Indices, actualRandom.Indices);
        Assert.Equal(expectedRandom, actualRandom with { Indices = expectedRandom.Indices });
        Assert.Equal(1, fixture.Complete(0, 1));
        Assert.Equal(1, warm.Complete(0, 1));
        Assert.Equal(stock - 1, fixture.Stock(fire));
        Assert.Equal(warm.Stock(fire), fixture.Stock(fire));
        Assert.Equal(warm.Hp(target), fixture.Hp(target));
    }

    [Fact]
    public async Task Ordinary_Potion_survives_queued_restore_and_spends_or_refunds_its_reservation_once()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root), "Select the original FFVII installation.");
        string ff8Root = TestResources.GameDirectory;
        using GameAssets game = new(ff8Root);
        NativeCharacterVitals origin = game.ReadNewGameCharacterVitals().DeepCopy();
        int row = origin.FindPhysicalRow(0);
        int itemAbility = origin.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)4) + 20;
        origin.Records[row] = origin.Records[row] with { Junction = origin.Records[row].Junction with { Commands = (uint)itemAbility } };
        origin = origin.WithSavedHitPoints(row, 100);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(game, world: false) with { Characters = GameplaySaveCharacters.Capture(origin) };
        NativeItemStock[] inventory = document.Economy.Items.Select(item => item.ItemId == 1 ? item with { Count = 1 } : item).ToArray();
        document = document with { Economy = document.Economy with { Items = inventory } };
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);

        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        initial.SetFullCombatEnabled(true);
        initial.Host.StartEncounter(new(0x70001, 0, 7, 0, new FieldBattleCommand(33)), 0);
        Ff7SessionSave beforeBattle = initial.Capture();
        Ff7BattleSnapshot opening = Assert.IsType<Ff7BattleSnapshot>(beforeBattle.Battle);
        const uint stopStatus = 0x400;
        Ff7BattleActorState[] actors = opening.Actors.Select(actor => actor.Actor.Slot == 0
            ? actor with { Gauge = ushort.MaxValue, AwaitingTurn = true }
            : WithStatus(actor with { Gauge = 0, AwaitingTurn = false }, stopStatus)).ToArray();
        using Ff7Session session = Ff7Session.Restore(installation, beforeBattle with { Battle = opening with { Intro = null, Actors = actors } });
        Ff7BattleSession battle = Assert.IsType<Ff7BattleSession>(session.Battle);
        CombinedSessionSave save = new() { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture(), Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, MixedCombat = new(0) };
        using CrossoverMixedBattle mixed = new(ff8Root, save, battle);
        mixed.EnableCapabilityPreparation(ff8Root);
        Assert.Equal(1, mixed.Actions.ItemStock(1));
        int originalHostPotion = battle.Capture().Inventory.Single(item => item.ItemId == 0).Quantity;
        uint originalHp = battle.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints;
        Stopwatch timeout = Stopwatch.StartNew();
        CancellationToken stop = TestContext.Current.CancellationToken;

        for (int tick = 0; tick < 16 && battle.ReadyPlayer is null; tick++)
        {
            battle.Advance();
        }
        Assert.Equal(0, battle.ReadyPlayer);
        Ff7BattleCommandOption potion = Assert.Single(battle.PlayerMenuCommands(0), option => option.Command == Ff7BattleCommand.Item && option.Argument == 1);
        Assert.False(potion.CapabilityPending);
        Assert.NotEqual(0, potion.ValidTargets & 1);
        Assert.True(battle.SubmitGuestItem(0, 0, 1), $"Potion admission did not settle. {DescribeBattle(battle, mixed)}");
        Assert.Equal(0, mixed.Actions.ItemStock(1));
        CombinedSessionSave pending = save with { Ff7 = session.Capture(), MixedBattlePayload = mixed.Capture() };
        Ff7BattleSnapshot pendingBattle = pending.Ff7!.Battle!;
        Ff7BattleQueuedCommand queued = Assert.Single(pendingBattle.Queue.Ready.OfType<Ff7BattleQueuedCommand>(),
            command => command is { ActorSlot: 0, GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Item });
        Assert.Equal((ushort)1, queued.GuestAbility);
        Assert.Equal((ushort)1, queued.TargetMask);
        Assert.Null(pendingBattle.PendingGuestDispatch);
        Assert.Empty(mixed.Actions.Capture().Items!.Ledger);
        int originSlot = Assert.IsType<CrossoverGuestItemDebit>(mixed.Actions.Capture().Items!.Pending).OriginSlot;

        using Ff7Session restored = Ff7Session.Restore(installation, pending.Ff7!);
        Ff7BattleSession restoredBattle = Assert.IsType<Ff7BattleSession>(restored.Battle);
        using CrossoverMixedBattle restoredMixed = new(ff8Root, pending, restoredBattle);
        restoredMixed.EnableCapabilityPreparation(ff8Root);
        Assert.False(restoredBattle.IsGuestTargetCapabilityPending(0, Ff7BattleCommand.Item, 1, 0));
        Assert.Equal(0, restoredMixed.Actions.ItemStock(1));

        await WaitForContact(battle, mixed);
        await WaitForContact(restoredBattle, restoredMixed);
        Assert.Equal(battle.LastHit!.Damage.Damage, restoredBattle.LastHit!.Damage.Damage);

        const uint sleepStatus = 4;
        Ff7BattleActorState[] sleeping = pendingBattle.Actors.Select(actor => actor.Actor.Slot == 0 ? WithStatus(actor, sleepStatus) : actor).ToArray();
        using Ff7Session cancelled = Ff7Session.Restore(installation, pending.Ff7! with { Battle = pendingBattle with { Actors = sleeping } });
        Ff7BattleSession cancelledBattle = Assert.IsType<Ff7BattleSession>(cancelled.Battle);
        using CrossoverMixedBattle cancelledMixed = new(ff8Root, pending, cancelledBattle);
        for (int step = 0; step < 16 && cancelledMixed.Actions.Capture().Items!.Pending is not null; step++)
        {
            cancelledBattle.Advance(waitForCommand: true);
        }
        Assert.Null(cancelledBattle.GuestDispatchPreparationSlot);
        Assert.Null(cancelledBattle.LastHit);
        Assert.Equal(originalHp, cancelledBattle.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints);
        Assert.Equal(1, cancelledMixed.Actions.ItemStock(1));
        CrossoverGuestItemInventory refunded = cancelledMixed.Actions.Capture().Items!;
        Assert.Null(refunded.Pending);
        Assert.True(Assert.Single(refunded.Ledger).Refunded);

        async Task WaitForContact(Ff7BattleSession activeBattle, CrossoverMixedBattle activeMixed)
        {
            timeout.Restart();
            while (timeout.Elapsed < TimeSpan.FromSeconds(15) && activeBattle.Outcome == Ff7BattleOutcome.Fighting && activeBattle.LastHit is not { Source: 0, Target: 0, AttackId: 1 } && activeBattle.GuestAbilityFailure is null)
            {
                activeBattle.Advance(waitForCommand: true);
                activeMixed.PrepareCommandCapabilities();
                Assert.Null(activeBattle.GuestDispatchPreparationSlot);
                await Task.Delay(1, stop);
            }
            Assert.Null(activeBattle.GuestAbilityFailure);
            if (activeBattle.LastHit is not { Source: 0, Target: 0, AttackId: 1 })
            {
                Assert.Fail($"Potion did not produce its original contact. {DescribeBattle(activeBattle, activeMixed)}");
            }
            Assert.Equal(-200, activeBattle.LastHit!.Damage.Damage);
            Assert.Equal(originalHp + 200U, activeBattle.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints);
            Assert.Equal(0, activeMixed.Actions.ItemStock(1));
            Assert.Equal(originalHostPotion, activeBattle.Capture().Inventory.Single(item => item.ItemId == 0).Quantity);
            for (int step = 0; step < 1024 && activeMixed.Actions.Invocation is not null; step++)
            {
                activeBattle.Advance(waitForCommand: true);
            }
            Assert.Null(activeMixed.Actions.Invocation);
            CrossoverGuestItemInventory consumed = activeMixed.Actions.Capture().Items!;
            Assert.Null(consumed.Pending);
            CrossoverGuestItemDebit debit = Assert.Single(consumed.Ledger);
            Assert.Equal(originSlot, debit.OriginSlot);
            Assert.False(debit.Refunded);
        }
    }

    private static Ff7BattleActorState WithStatus(Ff7BattleActorState actor, uint status)
    {
        return actor with
        {
            Actor = actor.Actor with { Statuses = actor.Actor.Statuses | status },
            Timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, actor.Actor.Statuses, actor.Actor.Statuses | status)
        };
    }

    private static string DescribeBattle(Ff7BattleSession battle, CrossoverMixedBattle mixed)
    {
        Ff7BattleSnapshot snapshot = battle.Capture();
        string queue = string.Join(", ", snapshot.Queue.Slots.OfType<Ff7BattleQueueEntry>().Select(entry => entry.Command).Concat(snapshot.Queue.Ready.OfType<Ff7BattleQueuedCommand>()));
        Ff7BattleGuestInvocation? invocation = mixed.Actions.Invocation;
        CrossoverGuestItemDebit? reserved = invocation is null ? mixed.Actions.Capture().Items?.Pending : null;
        return $"Tick {battle.Tick}; outcome {battle.Outcome}; ready {battle.ReadyPlayer}; dispatch {snapshot.PendingGuestDispatch}; HP {battle.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints}; action {battle.Action?.Command}; queue [{queue}]; origin reservation {reserved}; presentation {invocation}.";
    }
}
