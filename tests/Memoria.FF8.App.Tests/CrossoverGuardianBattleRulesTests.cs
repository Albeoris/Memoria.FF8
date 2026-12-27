using System.Reflection;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuardianBattleRulesTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChargedFinisherRespectsTheHostRemovalPolicy(bool protectedTarget)
    {
        GuardianDefinition blade = new() { Id = "tests/blade", Name = "Blade", Effects = [new(GuardianEffectKind.Odin)], DamagePower = 80, FinishBelowOrEqualPercent = 10 };
        using CrossoverCompositeActionTests.Fixture fixture = new("Blade", 0, 0, guardianDefinition: blade, fragileEnemySlot: 4, fragileEnemyHp: 6000);
        Ff7BattleSession host = fixture.ProcessHost;
        if (protectedTarget)
        {
            Ff7BattleActorState monster = host.Actors.Single(actor => actor.Actor.Slot == 4);
            Replace(host, monster with { Actor = monster.Actor with { Statuses = monster.Actor.Statuses | Ff7NativeBattleStatuses.DeathForce } });
        }
        Assert.Equal(!protectedTarget, host.CanForceRemoveGuestMonster(4));
        CrossoverCompositeActionTests.Result result = fixture.Execute();
        Ff7BattleGuestPreparedContact hit = Assert.Single(result.Contacts, contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot == 4).HitDescription.PreparedContact!;
        Assert.InRange(hit.Receipt.Damage.Damage, 1, 5999);
        Assert.Equal(protectedTarget ? 6000u - (uint)hit.Receipt.Damage.Damage : 0u, host.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
    }

    [Fact]
    public void PhoenixRevivesThePartyAndConsumesTheSharedAllowance()
    {
        GuardianDefinition phoenix = new() { Id = "tests/rebirth", Name = "Rebirth", Effects = [new(GuardianEffectKind.Phoenix)], AutoSummon = GuardianAutoSummon.Phoenix, OncePerBattle = true };
        using CrossoverCompositeActionTests.Fixture fixture = new("Rebirth", 0, 0, deadTarget: 1, guardianDefinition: phoenix);
        fixture.BindAutomaticSupport(4, 0);
        Ff7BattleSession host = fixture.ProcessHost;
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, option.Argument, option.ValidTargets));
        for (int tick = 0; tick < 6000; tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            if (!fixture.ProcessProvider.ProcessActive && fixture.ProcessProvider.Invocation is null && host.Action is null && !host.IsGuestAutomaticSummonOccupied)
            {
                break;
            }
        }
        Assert.True(host.Actors.Single(actor => actor.Actor.Slot == 1).Actor.HitPoints > 0);
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        Assert.Equal(1u << 16, guest.Capture().GuardianProgress!.Summoned);
        Assert.False(guest.StartGuardianForceCharge(option.Argument, option.ValidTargets, true));
        Assert.Null(guest.SelectAutomaticSupport(host, Ff7BattleGuestSupportStage.Defeat, false, false, () => throw new InvalidOperationException("Spent Phoenix must not roll.")));
    }

    [Fact]
    public void PhoenixPinionsCanBeUsedRepeatedlyBeforeAndAfterTheGuardianSummon()
    {
        const ushort pinion = CrossoverGuestHostActions.PhoenixPinion;
        GuardianDefinition phoenix = new() { Id = "tests/rebirth", Name = "Rebirth", Effects = [new(GuardianEffectKind.Phoenix)], AutoSummon = GuardianAutoSummon.Phoenix, OncePerBattle = true };
        using CrossoverCompositeActionTests.Fixture fixture = new("Rebirth", 0, 0, soloGuestParty: true, guardianDefinition: phoenix, phoenixPinions: 3);
        fixture.BindAutomaticSupport(0, 0);
        Ff7BattleSession host = fixture.ProcessHost;
        CrossoverGuestHostActions guest = fixture.ProcessProvider;
        void WaitForNextTurn()
        {
            for (int tick = 0; tick < 10000; tick++)
            {
                host.Advance();
                Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
                if (host.ReadyPlayer == 0 && !guest.ProcessActive && guest.Invocation is null && host.Action is null && !host.IsGuestAutomaticSummonOccupied)
                {
                    return;
                }
            }
            Assert.Fail("Phoenix did not return control to the summoner.");
        }
        void UsePinion(int remaining, bool guardianSpent)
        {
            Assert.Null(guest.ItemUnsupportedReason(pinion));
            Assert.True(host.SubmitGuestItem(0, 4, pinion));
            WaitForNextTurn();
            Assert.Equal(remaining, guest.ItemStock(pinion));
            CrossoverGuestHostActionsSnapshot snapshot = guest.Capture();
            Assert.True(snapshot.Items!.PhoenixUnlockedByPinion);
            Assert.Equal(3 - remaining, snapshot.Items.Ledger.Count(debit => debit.Selection.ItemId == pinion && !debit.Refunded));
            CrossoverGuestGuardianProgress guardians = snapshot.GuardianProgress ?? CrossoverGuestGuardianProgress.Empty;
            Assert.Equal(guardianSpent ? 1u << 16 : 0u, guardians.Summoned);
            Assert.Equal(!guardianSpent, guardians.AllowsAutomaticSummon(guest.WorkingStock, GuardianAutoSummon.Phoenix));
        }
        UsePinion(2, false);
        UsePinion(1, false);
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, option.Argument, option.ValidTargets));
        WaitForNextTurn();
        UsePinion(0, true);
        Assert.False(host.SubmitGuestItem(0, 4, pinion));
        Assert.False(guest.StartGuardianForceCharge(option.Argument, option.ValidTargets, true));
    }

    [Fact]
    public void GuestGuardPassivesCoverBothSidesAndRecoveryBelongsToTheWearer()
    {
        GuardianDefinition phoenix = new() { Id = "tests/rebirth", Name = "Rebirth", Effects = [new(GuardianEffectKind.Phoenix)] };
        using CrossoverCompositeActionTests.Fixture fixture = new("Rebirth", 0, 0, guardianDefinition: phoenix, configureGuest: binding => binding with
        {
            ChronoGuard = true, DeathGuard = true, AutoRegen = true, AutoRevive = true, OriginBattleStatuses = 0x402
        });
        Ff7BattleSession host = fixture.ProcessHost;
        foreach (int slot in new[] { 0, 1, 4 })
        {
            Ff7BattleActorState target = host.Actors.Single(actor => actor.Actor.Slot == slot);
            Ff7BattleActionVitals vitals = Assert.IsType<Ff7BattleActionVitals>(typeof(Ff7BattleSession).GetMethod("BattleContactVitals", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(host, [target]));
            Assert.Equal(0x200701u, vitals.AbsoluteAddStatusImmunities & 0x200701u);
            Assert.NotEqual(0ul, vitals.AbsoluteOriginAddStatusImmunities & 0x40);
        }
        Ff7BattleActorState Wearer() => host.Actors.Single(actor => actor.Actor.Slot == 0);
        Assert.Equal(Ff7NativeBattleStatuses.Regen, Wearer().Actor.Statuses);
        for (int death = 1; death <= 2; death++)
        {
            Ff7BattleActorState wearer = Wearer();
            Replace(host, wearer with { Actor = wearer.Actor with { HitPoints = 0, Statuses = 1 } });
            host.Advance(waitForCommand: true);
            Assert.Equal(death == 1 ? wearer.Actor.MaxHitPoints / 8 : 0u, Wearer().Actor.HitPoints);
            Assert.Equal(death == 1, (Wearer().Actor.Statuses & Ff7NativeBattleStatuses.Regen) != 0);
        }
    }

    private static void Replace(Ff7BattleSession host, Ff7BattleActorState actor)
    {
        typeof(Ff7BattleSession).GetMethod("Replace", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(host, [actor, null, false]);
    }
}
