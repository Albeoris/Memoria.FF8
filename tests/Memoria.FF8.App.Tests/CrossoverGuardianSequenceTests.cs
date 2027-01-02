using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuardianSequenceTests
{
    [Fact]
    public void TargetPickerPreparesBothSidesBeforeChargingWithoutUsingBattleRandom()
    {
        GuardianDefinition extra = new()
        {
            Id = "tests/echo",
            Name = "Echo",
            Character = 4,
            Mode = GuardianEffectMode.Random,
            Effects = [new(GuardianEffectKind.Angelo, 1), new(GuardianEffectKind.Angelo, 2)]
        };
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 4, 0, guardianDefinition: extra);
        Ff7BattleSession host = fixture.ProcessHost;
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        using CrossoverGuestCapabilityPreparation work = new(TestResources.GameDirectory);
        guest.EnableCapabilityPreparation(work);
        Ff7BattleRngState before = host.Capture().Random;
        const ushort key = 0xFE40 + 16;
        work.SetInterest(new(0, null, new(Ff7BattleCommand.Magic, key), 1 << 4));
        Assert.True(guest.ReadAbility(Ff7BattleCommand.Magic, key)!.CapabilityPending);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            guest.PrepareCommandCapabilities();
            return !guest.ReadAbility(Ff7BattleCommand.Magic, key)!.CapabilityPending;
        }, TimeSpan.FromSeconds(30)));
        Assert.Null(guest.ReadAbility(Ff7BattleCommand.Magic, key)!.UnsupportedReason);
        Ff7BattleRngState after = host.Capture().Random;
        Assert.Equal(before.Indices, after.Indices);
        Assert.Equal(before, after with { Indices = before.Indices });
        Assert.Null(guest.Capture().GuardianCharge);
    }

    [Fact]
    public void OneChargeRunsEachStepOnItsOwnSideAndSettlesAffinityOnce()
    {
        GuardianDefinition extra = new()
        {
            Id = "tests/echo",
            Name = "Echo",
            Character = 4,
            Effects = [new(GuardianEffectKind.Angelo, 1), new(GuardianEffectKind.MiniMog), new(GuardianEffectKind.Angelo, 2)]
        };
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 4, 0, guardianDefinition: extra, guardianHp: 1, guardianOncePerBattle: true);
        Assert.Equal(extra.Effects.ToArray(), Execute(fixture));
        CrossoverGuestHostActionsSnapshot snapshot = fixture.ProcessProvider.Capture();
        Assert.Equal(1u << 16, snapshot.GuardianProgress!.Summoned);
        Assert.True(Assert.Single(snapshot.GuardianProgress.HitPoints).HitPointsAfter > 1);
        Assert.Equal("This Guardian Force has already been summoned in this battle.", fixture.ProcessProvider.ReadAbility(Ff7BattleCommand.Magic, 0xFE40 + 16)!.UnsupportedReason);
        Assert.Contains(fixture.ProcessHost.Actors, actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints < 60000);
        Assert.All(fixture.ProcessHost.Actors.Where(actor => actor.Actor.Slot < 3), actor => Assert.NotEqual(0u, actor.Actor.Statuses & Ff7NativeBattleStatuses.Peerless));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RandomSummonRunsOneConfiguredEffectAfterRestoringCharge(bool angelo)
    {
        GuardianDefinition extra = new()
        {
            Id = "tests/echo",
            Name = "Echo",
            Character = 4,
            Mode = GuardianEffectMode.Random,
            DamagePower = 90,
            Effects = Enumerable.Range(angelo ? 0 : 7, 4).Select(variant => new GuardianEffect(angelo ? GuardianEffectKind.Angelo : GuardianEffectKind.Gilgamesh, variant)).ToImmutableArray()
        };
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 4, 0, guardianDefinition: extra);
        Assert.Contains(Assert.Single(Execute(fixture)), extra.Effects);
    }

    [Fact]
    public void GilgameshUsesEachSwordWithItsOwnPresentationAndDamage()
    {
        GuardianDefinition extra = new()
        {
            Id = "tests/echo",
            Name = "Echo",
            DamagePower = 90,
            Effects = Enumerable.Range(7, 4).Select(variant => new GuardianEffect(GuardianEffectKind.Gilgamesh, variant)).ToImmutableArray()
        };
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 0, 0, guardianDefinition: extra);
        Assert.Equal(extra.Effects.ToArray(), Execute(fixture));
        Assert.Contains(fixture.ProcessHost.Actors, actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints < 60000);
    }

    [Fact]
    public void PhoenixRevivesThePartyBeforeTheFollowingAttack()
    {
        GuardianDefinition extra = new()
        {
            Id = "tests/echo",
            Name = "Echo",
            Effects = [new(GuardianEffectKind.Boko), new(GuardianEffectKind.Phoenix), new(GuardianEffectKind.Moomba)]
        };
        using CrossoverCompositeActionTests.Fixture fixture = new("Echo", 0, 0, deadTarget: 1, guardianDefinition: extra);
        Assert.Equal(extra.Effects.ToArray(), Execute(fixture));
        Assert.True(fixture.ProcessHost.Actors.Single(actor => actor.Actor.Slot == 1).Actor.HitPoints > 0);
    }

    private static GuardianEffect[] Execute(CrossoverCompositeActionTests.Fixture fixture)
    {
        Ff7BattleSession host = fixture.ProcessHost;
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.True(option.UnsupportedReason is null, option.UnsupportedReason);
        ushort targets = option.ValidTargets;
        if (option.SelectSingle && option.GroupUses == 0)
        {
            targets = (ushort)(targets & -targets);
        }
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, option.Argument, targets));
        fixture.RestoreCapturedGuest(guest.Capture());
        host = fixture.ProcessHost;
        guest = fixture.ProcessProvider;
        Dictionary<long, GuardianEffect> attacks = [];
        for (int tick = 0; tick < 20000; tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            Assert.Null(guest.LastPresentationOmission);
            if (guest.ActiveAbility is { Presentation.Action.SummonEffect: { } effect } active && attacks.TryAdd(active.Invocation.StartedAt, effect))
            {
                Assert.Equal(option.Argument, active.Invocation.GuestAbility);
                CrossoverGuestGuardianCharge charge = Assert.IsType<CrossoverGuestGuardianCharge>(guest.Capture().GuardianCharge);
                Assert.True(charge.Queued);
                Assert.Equal(0, charge.Remaining);
                if (charge.AttackIndex > 0)
                {
                    fixture.RestoreCapturedGuest(guest.Capture());
                    host = fixture.ProcessHost;
                    guest = fixture.ProcessProvider;
                    Assert.Equal(effect, guest.ActiveAbility?.Presentation.Action?.SummonEffect);
                }
            }
            if (!guest.ProcessActive && guest.Invocation is null && host.Action is null)
            {
                break;
            }
        }
        Assert.False(guest.ProcessActive);
        Assert.Null(guest.Invocation);
        Assert.Null(host.Action);
        CrossoverGuestHostActionsSnapshot snapshot = guest.Capture();
        Assert.Null(snapshot.GuardianCharge);
        BattleGuardianForceCompatibilityChange change = Assert.Single(snapshot.GuardianProgress!.Affinity);
        Assert.Equal(change.Before[16] - 100, change.After[16]);
        return attacks.Values.ToArray();
    }
}
