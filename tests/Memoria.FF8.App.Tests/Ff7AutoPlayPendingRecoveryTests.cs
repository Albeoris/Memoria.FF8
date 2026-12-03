using Memoria.FF7.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7AutoPlayPendingRecoveryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Automatic_turn_queues_and_finishes_ordinary_recovery_without_presentation_preflight(bool revive)
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guestCount: 1, additionalItems: revive ? ["Phoenix Down"] : null);
        Ff7BattleSession battle = ReadyWithAlly(fixture, revive ? 0u : 1u);
        CrossoverGuestHostActions guest = fixture.Providers[0];
        int preflights = 0;
        using CrossoverGuestCapabilityPreparation work = new(TestResources.GameDirectory, () =>
        {
            Interlocked.Increment(ref preflights);
            throw new InvalidOperationException("Ordinary recovery must start without a presentation preflight.");
        });
        guest.EnableCapabilityPreparation(work);
        Ff7BattleCommand command = revive ? Ff7BattleCommand.Item : Ff7BattleCommand.Magic;
        ushort argument = revive ? fixture.Item("Phoenix Down") : fixture.Spell("Cure");
        int stock = ReadStock();
        Assert.True(stock > 0);
        const int ally = 1;
        long firstTick = battle.Tick;

        var turn = Ff7Scene.ReadAutoPlayBattleTurn(battle, 0);

        Assert.Equal(firstTick, battle.Tick);
        Assert.Null(turn.PendingRecovery);
        Assert.False(battle.IsGuestTargetCapabilityPending(0, command, argument, ally));
        Assert.NotNull(turn.Choice);
        var selected = turn.Choice.Value;
        Assert.Equal(command, selected.Command.Command);
        Assert.Equal(argument, selected.Command.Argument);
        Assert.Equal(ally, selected.TargetSlot);
        Assert.False(Ff7Scene.ShouldAutoPlayBattleRetreat(battle, turn.Choice));
        Assert.True(battle.Submit(0, command, argument, Ff7Scene.AutoPlayBattleTargetMask(selected.Command, selected.TargetSlot)));
        Assert.Contains(battle.Capture().Queue.Ready, queued => queued is { GuestAttack: true, ActorSlot: 0, TargetMask: 1 << ally } && queued.GuestAbility == argument);
        Assert.Equal(1, fixture.Complete(0, 1));
        Assert.Equal(stock - 1, ReadStock());
        Assert.True(fixture.Hp(ally) > (revive ? 0u : 1u));
        Assert.Equal(0, Volatile.Read(ref preflights));

        int ReadStock() => revive ? guest.ItemStock(argument) : fixture.Stock(argument);
    }

    [Theory]
    [InlineData(8, null, 0u)]
    [InlineData(0, 1u, 0u)]
    [InlineData(8, 1u, Ff7NativeBattleStatuses.Reflect)]
    public void Automatic_fallback_has_no_worker_demand_without_an_applicable_recovery(int cureStock, uint? hp, uint status)
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(guestCount: 1, cureStock: cureStock);
        Ff7BattleSession battle = ReadyWithAlly(fixture, hp, status);
        using CrossoverGuestCapabilityPreparation work = new(TestResources.GameDirectory);
        fixture.Providers[0].EnableCapabilityPreparation(work);

        var turn = Ff7Scene.ReadAutoPlayBattleTurn(battle, 0);

        Assert.Null(turn.PendingRecovery);
        Assert.Equal(Ff7BattleCommand.Attack, turn.Choice?.Command.Command);
    }

    private static Ff7BattleSession ReadyWithAlly(CrossoverGuestStatusHostTests.Fixture fixture, uint? hp, uint statuses = 0)
    {
        fixture.Ready(0);
        Ff7BattleSnapshot snapshot = fixture.Host.Capture();
        fixture.RestoreQueuedBoundary(snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot < 3 ? WithPartyHealth(actor) : actor).ToArray() });
        return fixture.Host;

        Ff7BattleActorState WithPartyHealth(Ff7BattleActorState actor)
        {
            bool ally = actor.Actor.Slot == 1;
            uint current = ally ? hp ?? actor.Actor.MaxHitPoints : actor.Actor.MaxHitPoints;
            uint flags = (ally ? statuses : 0) | (current == 0 ? Ff7NativeBattleActionResolver.Death : 0);
            return actor with
            {
                Actor = actor.Actor with { HitPoints = current, Statuses = flags },
                Timers = Ff7NativeBattleStatusClock.Apply(actor.Timers, actor.Actor.Statuses, flags)
            };
        }
    }
}
