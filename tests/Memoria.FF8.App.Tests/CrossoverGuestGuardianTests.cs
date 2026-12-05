using System.Reflection;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuestGuardianTests
{
    [Fact]
    public void Assigned_guardian_charge_shields_the_guest_and_is_cancelled_at_guardian_KO()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Quezacotl", 0, 0);
        Ff7BattleSession host = fixture.ProcessHost;
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.Null(option.UnsupportedReason);
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, option.Argument, option.ValidTargets));
        CrossoverGuestGuardianCharge charge = Assert.IsType<CrossoverGuestGuardianCharge>(guest.Capture().GuardianCharge);
        Assert.True(charge.Initial > 0);
        Assert.Equal(charge.Initial, charge.Remaining);
        Assert.Empty(host.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
        var (id, hp, maximum, gauge) = guest.ReadGuardianChargeVitals()!.Value;
        Assert.Equal(maximum, hp);
        Assert.Equal(1f, gauge);
        int guestHp = (int)host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints;
        Ff7BattleAiActor source = host.Actors.Single(actor => actor.Actor.Slot == 4).Actor;
        uint injured = source.MaxHitPoints - 1;
        PublishNativeAiActor(host, source with { HitPoints = injured });
        ApplyDamage(host, hp, absorbHp: true);
        Assert.Equal((uint)guestHp, host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints);
        Assert.Equal(injured, host.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
        Assert.Equal((ushort)0, guest.ReadGuardianChargeVitals()!.Value.Hp);
        host.Advance(waitForCommand: true);
        Assert.Null(guest.Capture().GuardianCharge);
        Assert.Null(guest.Invocation);
        Assert.Empty(host.Capture().Queue.Ready.OfType<Ff7BattleQueuedCommand>());
        CrossoverGuestGuardianProgress result = Assert.IsType<CrossoverGuestGuardianProgress>(guest.Capture().GuardianProgress);
        Assert.Equal(new BattleGuardianForceChange(id, hp, 0), Assert.Single(result.HitPoints));
        NativeCharacterVitals projected = result.Apply(guest.WorkingStock, [0]);
        Assert.Equal((ushort)0, projected.GuardianForces[id].HitPoints);
        Assert.Equal(guest.WorkingStock.GuardianForces[id].DeathCount + 1, projected.GuardianForces[id].DeathCount);
    }

    [Fact]
    public void One_summon_stays_occupied_through_the_first_cinematic_while_another_guest_can_act()
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guardianName: "Quezacotl", secondGuardianName: "Shiva");
        Ff7BattleSnapshot opening = fixture.Host.Capture();
        fixture.RestoreQueuedBoundary(opening with { Actors = opening.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { HitPoints = 50000, MaxHitPoints = 50000 } } : actor).ToArray() });
        fixture.IsolateReadyPlayer(0, preserveProviders: true);
        Ff7BattleSession host = fixture.Host;
        Ff7BattleCommandOption first = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.Null(first.UnsupportedReason);
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, first.Argument, first.ValidTargets));
        fixture.IsolateReadyPlayer(1, preserveProviders: true);
        Ff7BattleCommandOption second = RefusedSecond();
        for (int tick = 0; tick < 3000 && fixture.Providers[0].ActiveAbility?.Presentation.Effect?.Invoked != true; tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.Null(host.GuestAbilityFailure);
        }
        Assert.True(fixture.Providers[0].ActiveAbility?.Presentation.Effect?.Invoked);
        Assert.Equal(second.Argument, RefusedSecond().Argument);
        ushort cure = fixture.Spell("Cure");
        Assert.True(host.Submit(1, Ff7BattleCommand.Magic, cure, 2));
        Assert.Equal(1, fixture.Complete(1, 1));
        Assert.Null(fixture.Providers[0].Invocation);
        fixture.IsolateReadyPlayer(1, preserveProviders: true);
        Assert.Null(Assert.Single(host.Commands(1), command => command.Category == "GF").UnsupportedReason);

        Ff7BattleCommandOption RefusedSecond()
        {
            Assert.Equal(1, host.ReadyPlayer);
            Ff7BattleCommandOption option = Assert.Single(host.Commands(1), command => command.Category == "GF");
            Assert.Equal("A Guardian Force is already being summoned.", option.UnsupportedReason);
            Assert.False(host.Submit(1, Ff7BattleCommand.Magic, option.Argument, first.ValidTargets));
            return option;
        }
    }

    [Fact]
    public void Live_guardian_Boost_uses_the_mapped_button_and_publishes_its_damage_and_affinity()
    {
        using CrossoverCompositeActionTests.Fixture unlearned = new("Quezacotl", 0, 0);
        int[] ordinary = [];
        unlearned.Execute(queuedRoundTrip: true, observe: (_, host, _) =>
        {
            if (host.PresentedGuestContacts.Length > 0)
            {
                ordinary = host.PresentedGuestContacts.Select(contact => contact.HitDescription.PreparedContact!.Receipt.Damage.Damage).ToArray();
            }
        });
        Assert.NotEmpty(ordinary);

        using CrossoverCompositeActionTests.Fixture learned = new("Quezacotl", 0, 0, guardianBoost: true);
        int[] boosted = [];
        ushort largest = 0;
        learned.Execute(queuedRoundTrip: true, observe: (_, host, guest) =>
        {
            if (guest.GuardianBoostWidget is { Enabled: true } widget)
            {
                largest = Math.Max(largest, widget.Percent);
                guest.SetGuardianBoostButtons(0x100, widget is { Phase: 4, Window: 1 });
            }
            if (host.PresentedGuestContacts.Length > 0)
            {
                boosted = host.PresentedGuestContacts.Select(contact => contact.HitDescription.PreparedContact!.Receipt.Damage.Damage).ToArray();
            }
        });
        Assert.True(largest > 100);
        Assert.NotEmpty(boosted);
        Assert.NotEqual(ordinary, boosted);
        CrossoverGuestGuardianProgress progress = Assert.IsType<CrossoverGuestGuardianProgress>(learned.ProcessProvider.Capture().GuardianProgress);
        BattleGuardianForceCompatibilityChange affinity = Assert.Single(progress.Affinity);
        Assert.NotEqual(affinity.Before[0], affinity.After[0]);
        Assert.Equal(affinity.After, progress.Apply(learned.ProcessProvider.WorkingStock, [0]).Records[0].GuardianForceCompatibility);
    }

    [Fact]
    public void Lethal_guardian_contacts_credit_each_enemy_to_the_guardian_and_retain_it_in_a_private_fork()
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guestCount: 1, guardianName: "Quezacotl");
        SetEnemyHpToOne(fixture);
        fixture.IsolateReadyPlayer(0, preserveProviders: true);
        Ff7BattleSession host = fixture.Host;
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.Null(option.UnsupportedReason);
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, option.Argument, option.ValidTargets));
        int id = fixture.Providers[0].ReadGuardianChargeVitals()!.Value.Id;
        ushort? initialKills = fixture.Providers[0].WorkingStock.GuardianForces[id].KillCount;
        Assert.NotNull(initialKills);
        Assert.Equal(2, fixture.Complete(0, 1));
        Ff7BattleSnapshot completed = host.Capture();
        Assert.Equal((ushort)0, Assert.Single(completed.GetGuestSlotStates()).KillsObserved);
        Assert.Equal(option.ValidTargets, completed.GuestObservedEnemyDefeats);
        fixture.RestoreQueuedBoundary(completed);
        CrossoverGuestHostActions provider = fixture.Providers[0];
        CrossoverGuestGuardianProgress progress = Assert.IsType<CrossoverGuestGuardianProgress>(provider.Capture().GuardianProgress);
        BattleGuardianForceCounterChange change = Assert.Single(progress.Counters);
        Assert.Equal(initialKills, change.KillsBefore);
        Assert.Equal((ushort)(initialKills.Value + 2), change.KillsAfter);
        Assert.Equal(change.KillsAfter, progress.Apply(provider.WorkingStock, [0]).GuardianForces[id].KillCount);
        Assert.Equal(completed.GuestObservedEnemyDefeats, fixture.Host.Capture().GuestObservedEnemyDefeats);
    }

    [Fact]
    public void Ordinary_guest_defeat_credit_excludes_a_native_resident_and_survives_a_private_fork()
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guestCount: 1, additionalSpells: ["Fire"]);
        SetEnemyHpToOne(fixture);
        fixture.IsolateReadyPlayer(0, preserveProviders: true);
        fixture.Cast(0, "Fire", 1 << 4);
        Assert.Equal((ushort)1, Assert.Single(fixture.Host.Capture().GetGuestSlotStates()).KillsObserved);
        Ff7BattleQueuedCommand resident = new(3, 1, (byte)Ff7BattleCommand.Attack, 0, 1 << 5);
        ApplyDamage(fixture.Host, 1, resident, 5);
        Ff7BattleSnapshot completed = fixture.Host.Capture();
        Assert.Equal(0u, completed.Actors.Single(actor => actor.Actor.Slot == 5).Actor.HitPoints);
        Assert.Equal((ushort)((1 << 4) | (1 << 5)), completed.GuestObservedEnemyDefeats);
        fixture.RestoreQueuedBoundary(completed);
        Assert.Equal((ushort)1, Assert.Single(fixture.Host.Capture().GetGuestSlotStates()).KillsObserved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Native_AI_and_periodic_HP_defeats_exclude_later_guest_credit_after_enemy_revival(bool periodicDamage)
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guestCount: 1, additionalSpells: ["Fire"]);
        SetEnemyHpToOne(fixture);
        Ff7BattleSession host = fixture.Host;
        Ff7BattleAiActor original = host.Actors.Single(actor => actor.Actor.Slot == 4).Actor;
        long startTick = host.Tick;
        if (periodicDamage)
        {
            PublishNativeAiActor(host, original with { Statuses = 0x08000000, MaxHitPoints = Math.Max(32u, original.MaxHitPoints) });
            for (int tick = 0; tick < 500 && host.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints != 0; tick++)
            {
                host.Advance();
            }
        }
        else
        {
            PublishNativeAiActor(host, original with { HitPoints = 0, Statuses = original.Statuses | Ff7NativeBattleActionResolver.Death });
        }
        Ff7BattleActorState defeated = host.Actors.Single(actor => actor.Actor.Slot == 4);
        Assert.True(defeated.Actor.HitPoints == 0, $"Enemy HP {defeated.Actor.HitPoints}/{defeated.Actor.MaxHitPoints}, statuses 0x{defeated.Actor.Statuses:X8}, conditions 0x{defeated.Actor.Conditions:X}, gauge {defeated.Gauge} at tick {host.Tick} (started at {startTick}, intro {host.IntroActive}).");
        Assert.Equal((ushort)(1 << 4), host.Capture().GuestObservedEnemyDefeats);
        PublishNativeAiActor(host, original);
        fixture.Cast(0, "Fire", 1 << 4);
        Ff7BattleSnapshot completed = host.Capture();
        Assert.Equal(0u, completed.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
        Assert.Equal((ushort)(1 << 4), completed.GuestObservedEnemyDefeats);
        Assert.Equal((ushort)0, Assert.Single(completed.GetGuestSlotStates()).KillsObserved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Angelo_Recover_quarter_HP_equality_uses_the_retained_origin_threshold_rule(bool inclusive)
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, sourceHP: 3000, acquiredGuardianForSupport: true, inclusiveLowHitPointThreshold: inclusive);
        Ff7BattleSession host = fixture.ProcessHost;
        LearnAngeloSupport(fixture.ProcessProvider, 2);
        Ff7BattleAiActor source = host.Actors.Single(actor => actor.Actor.Slot == 0).Actor;
        uint criticalHp = source.MaxHitPoints >> 2;
        Assert.True(source.HitPoints > criticalHp);
        ApplyDamage(host, checked((int)(source.HitPoints - criticalHp)));
        Assert.Equal(criticalHp, host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints);
        Assert.Equal(inclusive, host.Capture().Queue.Slots.Any(entry => entry?.Command.GuestReaction == Ff7BattleGuestReaction.AngeloRecover));
    }

    [Theory]
    [InlineData((byte)1, 200, Ff7BattleGuestReaction.AngeloRush, 4)]
    [InlineData((byte)2, 200, Ff7BattleGuestReaction.AngeloRecover, 0)]
    [InlineData((byte)4, 1000, Ff7BattleGuestReaction.AngeloReverse, 0)]
    public void Learned_Angelo_support_uses_the_committed_enemy_hit_and_its_own_queue_turn(byte flag, int damage, Ff7BattleGuestReaction reaction, int target)
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, sourceHP: 1000, acquiredGuardianForSupport: true, soloGuestParty: reaction == Ff7BattleGuestReaction.AngeloReverse);
        Ff7BattleSession host = fixture.ProcessHost;
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        LearnAngeloSupport(guest, flag);
        Ff7BattleSnapshot initial = host.Capture();
        typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, initial with { Actors = initial.Actors.Select(actor => actor.Actor.Slot == 0 ? actor with { AwaitingTurn = false, Gauge = 1234 } : actor).ToArray() });
        ApplyDamage(host, damage);
        Ff7BattleQueuedCommand support = Assert.Single(host.Capture().Queue.Slots, entry => entry?.Command.GuestReaction == reaction)!.Command;
        Assert.Equal(1 << target, support.TargetMask);
        Assert.Equal(reaction == Ff7BattleGuestReaction.AngeloReverse ? 0u : 800u, host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints);
        bool dispatched = false;
        bool published = false;
        for (int tick = 0; tick < 3000 && (!dispatched || host.Action?.Command.GuestReaction == reaction); tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.Null(host.GuestAbilityFailure);
            dispatched |= host.Action?.Command.GuestReaction == reaction;
            published |= host.PresentedGuestContacts.Any(contact => contact.HitDescription.PreparedContact?.Invocation.Reaction == reaction);
        }
        Assert.True(dispatched);
        Assert.True(published);
        Assert.Null(guest.Invocation);
        Assert.True(host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints > 0);
        if (reaction != Ff7BattleGuestReaction.AngeloReverse)
        {
            Assert.Equal(1234, host.Actors.Single(actor => actor.Actor.Slot == 0).Gauge);
        }
        else
        {
            Assert.Equal((ushort)1, Assert.Single(host.Capture().GetGuestSlotStates()).DeathsObserved);
        }
    }

    private static void LearnAngeloSupport(CrossoverGuestHostActions guest, byte flags)
    {
        GameplaySaveLimitProgress progress = (GameplaySaveLimitProgress)typeof(CrossoverGuestHostActions).GetField("originLimitProgress", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(guest)!;
        guest.BindLimitProgress(progress with { AngeloFlags = flags });
        NativeBattleRandomState random = Enumerable.Range(0, 256).Select(seed => NativeBattleRandomState.Initialize((byte)seed)).First(seed =>
        {
            _ = seed.Draw(out byte roll);
            return roll <= 16;
        });
        typeof(CrossoverGuestHostActions).GetField("limitSelection", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(guest, new CrossoverNativeRenzokukenSelection(random));
    }

    private static void SetEnemyHpToOne(CrossoverGuestStatusHostTests.Fixture fixture)
    {
        Ff7BattleSnapshot snapshot = fixture.Host.Capture();
        Ff7BattleActorState[] enemies = snapshot.Actors.Where(actor => actor.Actor.Slot >= 4).ToArray();
        Assert.Equal(new[] { 4, 5 }, enemies.Select(actor => actor.Actor.Slot));
        fixture.RestoreQueuedBoundary(snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { HitPoints = 1 } } : actor).ToArray() });
    }

    private static void PublishNativeAiActor(Ff7BattleSession host, Ff7BattleAiActor actor)
    {
        Ff7BattleAiResult update = new([], [], [actor]);
        typeof(Ff7BattleSession).GetMethod("PublishNativeAiResult", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(host, [host.Actors.Select(value => value.Actor).ToArray(), update, null]);
    }

    private static void ApplyDamage(Ff7BattleSession host, int damage, Ff7BattleQueuedCommand? source = null, int target = 0, bool absorbHp = false)
    {
        Ff7BattleQueuedCommand command = source ?? new(3, 4, (byte)Ff7BattleCommand.Magic, 1, 1);
        Ff7BattleDamageAction action = new(0x26, 1, 255) { FixedDamage = damage, AlwaysHits = true, LinkedMateriaEffects = absorbHp ? Ff7MateriaCommandEffect.AbsorbHp : Ff7MateriaCommandEffect.None };
        typeof(Ff7BattleSession).GetMethod("ApplyHit", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(host, [command, target, action, null, ushort.MaxValue, null]);
    }
}
