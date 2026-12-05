using System.Reflection;
using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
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

    [Theory]
    [InlineData(0, 0xF507)]
    [InlineData(64, 0xF508)]
    [InlineData(128, 0xF509)]
    [InlineData(192, 0xF50A)]
    public void Automatic_Gilgamesh_uses_the_installed_four_way_selector_once_per_encounter(byte variant, ushort ability)
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, acquiredGuardianForSupport: true);
        fixture.BindAutomaticSupport(8, 0);
        byte[] rolls = [8, variant];
        int draws = 0;
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        Ff7BattleGuestSupportSelection entry = Assert.IsType<Ff7BattleGuestSupportSelection>(guest.SelectAutomaticSupport(fixture.ProcessHost, Ff7BattleGuestSupportStage.Entry, false, false, () => rolls[draws++]));
        Assert.Equal(ability, entry.Ability);
        Assert.Equal(2, draws);
        rolls[0] = 12;
        draws = 0;
        Ff7BattleGuestSupportSelection periodic = Assert.IsType<Ff7BattleGuestSupportSelection>(guest.SelectAutomaticSupport(fixture.ProcessHost, Ff7BattleGuestSupportStage.Periodic, false, false, () => rolls[draws++]));
        Assert.Equal(entry, periodic);
        Assert.Equal(2, draws);
        Assert.Null(guest.SelectAutomaticSupport(fixture.ProcessHost, Ff7BattleGuestSupportStage.Periodic, true, false, () => throw new InvalidOperationException("Repeated Gilgamesh drew RNG.")));
        Assert.Null(guest.SelectAutomaticSupport(fixture.ProcessHost, Ff7BattleGuestSupportStage.Periodic, false, true, () => throw new InvalidOperationException("Occupied Gilgamesh drew RNG.")));
        fixture.SetSupportClock(entry: false);
        fixture.SelectBattleRandom(random => random.NextByte() <= 8 && random.NextByte() / 64 == variant / 64);
        Ff7BattleSession host = fixture.ProcessHost;
        Ff7BattleSnapshot opening = host.Capture();
        int[] enemies = opening.Actors.Where(actor => actor.Actor.Slot >= 4).Select(actor => actor.Actor.Slot).ToArray();
        if (ability == 0xF50A)
        {
            int row = Array.FindIndex(opening.Actors, actor => actor.Actor.Slot == enemies[^1]);
            Ff7BattleActorState previous = opening.Actors[row];
            uint statuses = previous.Actor.Statuses | Ff7NativeBattleStatuses.DeathForce;
            opening.Actors[row] = previous with { Actor = previous.Actor with { Statuses = statuses }, Timers = Ff7NativeBattleStatusClock.Apply(previous.Timers, previous.Actor.Statuses, statuses) };
            typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, opening);
        }
        bool dispatched = false;
        bool rendered = false;
        List<int> contacts = [];
        for (int tick = 0; tick < 6000 && (!dispatched || host.IsGuestAutomaticSummonOccupied); tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            dispatched |= host.Action?.Command.GuestAbility == ability;
            contacts.AddRange(host.PresentedGuestContacts.Select(contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot));
            if (ability == 0xF50A && !rendered)
            {
                rendered = DrawHostSwordSlice(guest, host);
            }
        }
        Assert.True(dispatched);
        Assert.False(host.IsGuestAutomaticSummonOccupied);
        Assert.True(host.Capture().GuestAutomaticSupport!.GilgameshUsed);
        Assert.Equal(ability == 0xF50A, rendered);
        Assert.Equal(enemies, contacts.Order());
        foreach (int slot in enemies)
        {
            uint hp = host.Actors.Single(actor => actor.Actor.Slot == slot).Actor.HitPoints;
            if (ability == 0xF50A)
            {
                Assert.Equal(slot == enemies[^1] ? 60000u : 0u, hp);
            }
            else if (ability == 0xF508)
            {
                Assert.Equal(59999u, hp);
            }
            else
            {
                Assert.InRange(hp, 1u, 59999u);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Entry_Odin_respects_live_ejection_admission_and_defeats_eligible_opponents(bool protectedTarget)
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, acquiredGuardianForSupport: true);
        fixture.BindAutomaticSupport(2, 0);
        fixture.SetSupportClock(entry: false);
        fixture.SelectBattleRandom(random => random.NextByte() <= 32);
        Ff7BattleSession host = fixture.ProcessHost;
        Assert.All(host.Actors.Where(actor => actor.Actor.Slot >= 4), actor => Assert.True(host.CanForceRemoveGuestMonster(actor.Actor.Slot)));
        if (protectedTarget)
        {
            Ff7BattleSnapshot state = host.Capture();
            int row = Array.FindIndex(state.Actors, actor => actor.Actor.Slot >= 4);
            Ff7BattleActorState previous = state.Actors[row];
            uint statuses = previous.Actor.Statuses | Ff7NativeBattleStatuses.DeathForce;
            state.Actors[row] = previous with { Actor = previous.Actor with { Statuses = statuses }, Timers = Ff7NativeBattleStatusClock.Apply(previous.Timers, previous.Actor.Statuses, statuses) };
            typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, state);
        }
        bool dispatched = false;
        bool rendered = false;
        for (int tick = 0; tick < 6000 && host.Outcome == Ff7BattleOutcome.Fighting; tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            dispatched |= host.Action?.Command.GuestAbility == 0xF500;
            if (!rendered)
            {
                rendered = DrawHostSwordSlice(fixture.ProcessProvider, host);
            }
            if (protectedTarget && host.Capture().GuestAutomaticSupport?.EntryInitialized == true)
            {
                break;
            }
        }
        Assert.Equal(!protectedTarget, dispatched);
        Assert.Equal(!protectedTarget, rendered);
        Assert.Equal(protectedTarget ? Ff7BattleOutcome.Fighting : Ff7BattleOutcome.Victory, host.Outcome);
        Assert.All(host.Actors.Where(actor => actor.Actor.Slot >= 4), actor => Assert.Equal(protectedTarget, actor.Actor.HitPoints != 0));
    }

    private static bool DrawHostSwordSlice(CrossoverGuestHostActions guest, Ff7BattleSession host)
    {
        if (guest.EffectVisual is not { Ordering: { } ordering } visual)
        {
            return false;
        }
        NativeBattlePilotVisualGeometry[] slices = ordering.Packets.Select(packet => packet.PilotGeometry)
            .OfType<NativeBattlePilotVisualGeometry>().Where(shape => shape.Identity.ModelOwner?.Side == BattleSide.Enemies && shape.ForeignSurface is not null).ToArray();
        if (slices.Length == 0)
        {
            return false;
        }
        Assert.All(slices, slice =>
        {
            NativeBattleForeignSurface surface = Assert.IsType<NativeBattleForeignSurface>(slice.ForeignSurface);
            Assert.IsType<NativeBattleForeignRenderMaterial>(surface.Material);
            Assert.Equal(slice.CornerCount, surface.Uv.Length);
            Assert.Equal(slice.CornerCount, surface.Colors.Length);
        });
        Assert.True(visual.Draw(new CrossoverEffectViewportCapture(), host.RenderCameraOutput, 320, 240) > 0);
        return true;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Periodic_Angelo_uses_its_origin_clock_and_restores_a_resident_recovery(bool revive)
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, acquiredGuardianForSupport: true, deadTarget: revive ? 1 : null);
        fixture.BindAutomaticSupport(0, revive ? (byte)4 : (byte)2);
        fixture.SetSupportClock(entry: true);
        Ff7BattleSession host = fixture.ProcessHost;
        if (!revive)
        {
            Ff7BattleSnapshot state = host.Capture();
            int row = Array.FindIndex(state.Actors, actor => actor.Actor.Slot == 1);
            Ff7BattleActorState previous = state.Actors[row];
            state.Actors[row] = previous with { Actor = previous.Actor with { HitPoints = 1000 } };
            typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, state);
        }
        uint initial = host.Actors.Single(actor => actor.Actor.Slot == 1).Actor.HitPoints;
        fixture.SelectBattleRandom(random => RollAfterHostEscapeSample(host, random, revive ? 2 : 8) && random.NextByte() % 2 == 1);
        ushort gauge = host.Actors.Single(actor => actor.Actor.Slot == 0).Gauge;
        host.Advance();
        Ff7BattleQueuedCommand command = Assert.Single(host.Capture().Queue.Slots, slot => slot?.Command.GuestReaction == Ff7BattleGuestReaction.AngeloPeriodic)!.Command;
        Assert.Equal((ushort)2, command.TargetMask);
        fixture.RestoreCapturedGuest(fixture.ProcessProvider.Capture());
        host = fixture.ProcessHost;
        for (int tick = 0; tick < 3000 && host.Actors.Single(actor => actor.Actor.Slot == 1).Actor.HitPoints == initial; tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
        }
        Assert.True(host.Actors.Single(actor => actor.Actor.Slot == 1).Actor.HitPoints > initial);
        Assert.Equal(gauge, host.Actors.Single(actor => actor.Actor.Slot == 0).Gauge);
    }

    [Fact]
    public void Automatic_support_uses_saved_FFVIII_clock_phase_and_pauses_in_wait_mode()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, acquiredGuardianForSupport: true);
        fixture.BindAutomaticSupport(0, 0);
        ushort cooldown = fixture.ProcessProvider.AutomaticSupportCooldown;
        Assert.True(cooldown >= 2);
        fixture.SetSupportClock(entry: true, cooldown: cooldown, remainder: 0);
        Ff7BattleSession host = fixture.ProcessHost;
        for (int tick = 0; tick < 3; tick++)
        {
            host.Advance();
        }
        Assert.Equal(cooldown, host.Capture().GuestAutomaticSupport!.Cooldown);
        Assert.Equal(93, host.Capture().OriginStatusClockRemainder);
        fixture.RestoreCapturedGuest(fixture.ProcessProvider.Capture());
        host = fixture.ProcessHost;
        for (int tick = 0; tick < 10; tick++)
        {
            host.Advance(waitForCommand: true);
        }
        Assert.Equal(cooldown, host.Capture().GuestAutomaticSupport!.Cooldown);
        Assert.Equal(93, host.Capture().OriginStatusClockRemainder);
        host.Advance();
        Assert.Equal(cooldown - 1, host.Capture().GuestAutomaticSupport!.Cooldown);
        Assert.Equal(4, host.Capture().OriginStatusClockRemainder);
    }

    [Fact]
    public void Explicit_turn_advance_stops_at_the_source_support_callback()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, acquiredGuardianForSupport: true);
        fixture.BindAutomaticSupport(0, 8);
        fixture.SetSupportClock(entry: true, remainder: 0);
        fixture.SelectBattleRandom(random => random.NextByte() <= 8);
        Ff7BattleSession host = fixture.ProcessHost;
        long tick = host.Tick;
        Ff7BattleTurnAdvanceResult advance = host.AdvanceTurn();
        Assert.Equal(Ff7BattleTurnAdvanceBoundary.QueuedExecution, advance.Boundary);
        Assert.Equal(4, advance.AdvancedSteps);
        Assert.Equal(tick, host.Tick);
        Assert.Contains(host.Capture().Queue.Slots, slot => slot?.Command.GuestAbility == 0xF00E);
        Assert.Equal(4, host.Capture().OriginStatusClockRemainder);
    }

    [Fact]
    public void Periodic_Angelo_Search_grants_the_original_items_once_after_a_queued_private_fork()
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, acquiredGuardianForSupport: true);
        fixture.BindAutomaticSupport(0, 8);
        fixture.SetSupportClock(entry: true);
        Ff7BattleSession host = fixture.ProcessHost;
        fixture.SelectBattleRandom(random => RollAfterHostEscapeSample(host, random, 8));
        host.Advance();
        Assert.Contains(host.Capture().Queue.Slots, slot => slot?.Command.GuestAbility == 0xF00E);
        fixture.RestoreCapturedGuest(fixture.ProcessProvider.Capture());
        host = fixture.ProcessHost;
        bool dispatched = false;
        for (int tick = 0; tick < 3000 && (!dispatched || host.Action is not null); tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            dispatched |= host.Action?.Command.GuestAbility == 0xF00E;
        }
        Assert.True(dispatched);
        CrossoverGuestSearchAward award = Assert.Single(fixture.ProcessProvider.Capture().Items!.SearchAwards);
        Assert.Equal(1, award.Granted);
        fixture.RestoreCapturedGuest(fixture.ProcessProvider.Capture());
        Assert.Equal(award, Assert.Single(fixture.ProcessProvider.Capture().Items!.SearchAwards));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Automatic_Phoenix_owns_the_last_guest_wipe_before_host_defeat(bool unlock)
    {
        using CrossoverCompositeActionTests.Fixture fixture = new("Combine", 4, 4, nativeProcess: true, acquiredGuardianForSupport: true, soloGuestParty: true);
        fixture.BindAutomaticSupport(unlock ? (byte)4 : (byte)0, 0);
        fixture.SetSupportClock(entry: true);
        fixture.SelectBattleRandom(random =>
        {
            random.NextWord();
            return random.NextByte() <= 64;
        });
        Ff7BattleSession host = fixture.ProcessHost;
        Ff7BattleSnapshot state = host.Capture();
        Ff7BattleActorState guest = state.Actors.Single(actor => actor.Actor.Slot == 0);
        int row = Array.IndexOf(state.Actors, guest);
        state.Actors[row] = guest with
        {
            Actor = guest.Actor with { HitPoints = 0, Statuses = Ff7NativeBattleActionResolver.Death },
            AwaitingTurn = false,
            Timers = Ff7NativeBattleStatusClock.Apply(guest.Timers, guest.Actor.Statuses, Ff7NativeBattleActionResolver.Death)
        };
        typeof(Ff7BattleSession).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(host, state);
        for (int tick = 0; tick < 40 && host.Outcome == Ff7BattleOutcome.Fighting && !host.Capture().Queue.Slots.Any(slot => slot?.Command.GuestAbility == 0xF501); tick++)
        {
            host.Advance(waitForCommand: true);
        }
        if (!unlock)
        {
            Assert.Equal(Ff7BattleOutcome.Defeat, host.Outcome);
            Assert.False(host.IsGuestAutomaticSummonOccupied);
            return;
        }
        Assert.Equal(Ff7BattleOutcome.Fighting, host.Outcome);
        Assert.Contains(host.Capture().Queue.Slots, slot => slot?.Command.GuestAbility == 0xF501);
        fixture.RestoreCapturedGuest(fixture.ProcessProvider.Capture());
        host = fixture.ProcessHost;
        for (int tick = 0; tick < 6000 && (host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints == 0 || host.IsGuestAutomaticSummonOccupied); tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
        }
        Assert.Equal(Ff7BattleOutcome.Fighting, host.Outcome);
        Assert.Equal(guest.Actor.MaxHitPoints / 8, host.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints);
        Assert.False(host.IsGuestAutomaticSummonOccupied);
    }

    private static bool RollAfterHostEscapeSample(Ff7BattleSession host, Ff7BattleRng random, int threshold)
    {
        if (host.Tick % 4 == 0)
        {
            random.NextWord();
        }
        return random.NextByte() <= threshold;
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
