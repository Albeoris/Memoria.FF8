using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverGuardianBoostTests
{
    [Theory]
    [InlineData(GuardianEffectKind.Odin, 0)]
    [InlineData(GuardianEffectKind.Gilgamesh, 10)]
    public void ZantetsukenKeepsTheEnemyWholeWhenBoostLowersALethalHit(GuardianEffectKind kind, int variant)
    {
        GuardianDefinition blade = new() { Id = "tests/blade", Name = "Blade", Effects = [new(kind, variant)], DamagePower = 80 };
        uint threshold;
        using (CrossoverCompositeActionTests.Fixture ordinary = new("Blade", 0, 0, guardianDefinition: blade with { Learned = [20, 21, 22, 23] }))
        {
            CrossoverCompositeActionTests.Result result = ordinary.Execute(observe: (_, _, guest) =>
            {
                Assert.False(guest.GuardianBoostWidget?.Enabled == true);
            });
            Ff7BattleGuestPreparedContact receipt = Assert.Single(result.Contacts, contact => contact.HitDescription.PreparedContact!.Invocation.TargetSlot == 4).HitDescription.PreparedContact!;
            threshold = receipt.TargetBefore.Hp - receipt.Receipt.Target.Hp;
            Assert.InRange(threshold, 2u, 59999u);
        }

        using CrossoverCompositeActionTests.Fixture learned = new("Blade", 0, 0, guardianDefinition: blade, fragileEnemySlot: 4, fragileEnemyHp: threshold);
        Ff7BattleSession host = learned.ProcessHost;
        CrossoverGuestHostActions guest = learned.ProcessProvider;
        Ff7BattleCommandOption option = Assert.Single(host.Commands(0), command => command.Category == "GF");
        Assert.Null(option.UnsupportedReason);
        Assert.True(host.Submit(0, Ff7BattleCommand.Magic, option.Argument, option.ValidTargets));
        bool pressed = false;
        bool? initialSplit = null;
        NativeBattleContactHalf? adjusted = null;
        Ff7BattleGuestPreparedContact? settled = null;
        HashSet<BattleModelOwner> renderedSplits = [];
        for (int tick = 0; tick < 10000; tick++)
        {
            host.Advance(waitForCommand: true);
            Assert.True(host.GuestAbilityFailure is null, host.GuestAbilityFailure?.Reason);
            if (guest.ActiveAbility?.Presentation is { } presentation)
            {
                NativeBattleContactHalf hit = Assert.Single(presentation.BoundContacts, contact => contact.HostSlot == 4).Contact;
                initialSplit ??= hit.SplitOnImpact;
                if (presentation.GuardianBoost?.CommittedPercent is > 0 and < 100)
                {
                    adjusted = hit;
                }
            }
            if (guest.GuardianBoostWidget is { Enabled: true } widget)
            {
                bool press = !pressed && widget is { Phase: 4, Window: 1 };
                guest.SetGuardianBoostButtons(0x100, press);
                pressed |= press;
            }
            if (guest.EffectVisual is { Ordering: { } ordering })
            {
                foreach (var packet in ordering.Packets)
                {
                    if (packet.PilotGeometry is { ForeignSurface: not null, Identity.ModelOwner: { Side: BattleSide.Enemies } owner })
                    {
                        renderedSplits.Add(owner);
                    }
                }
            }
            foreach (Ff7BattleGuestCompositeContact contact in host.PresentedGuestContacts)
            {
                if (contact.HitDescription.PreparedContact is { Invocation.TargetSlot: 4 } target)
                {
                    Assert.Null(settled);
                    settled = target;
                }
            }
            if (initialSplit.HasValue && guest.Invocation is null && host.Action is null)
            {
                break;
            }
        }
        Assert.True(initialSplit);
        Assert.True(pressed);
        Assert.NotNull(settled);
        Assert.InRange(settled.Receipt.Target.Hp, 1u, threshold - 1);
        Assert.Equal(settled.Receipt.Target.Hp, host.Actors.Single(actor => actor.Actor.Slot == 4).Actor.HitPoints);
        Assert.NotNull(adjusted);
        Assert.False(adjusted.SplitOnImpact);
        Assert.Equal(settled.Receipt.Damage.Damage, adjusted.PresentedAmount);
        Assert.Empty(renderedSplits);
        Assert.Null(guest.Invocation);
        Assert.Null(host.Action);
    }
}
