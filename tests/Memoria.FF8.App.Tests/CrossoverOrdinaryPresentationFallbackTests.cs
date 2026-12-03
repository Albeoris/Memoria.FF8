using System.Reflection;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverOrdinaryPresentationFallbackTests
{
    [Theory]
    [InlineData("Fire", Ff7BattleCommand.Magic)]
    [InlineData("Ifrit", Ff7BattleCommand.Magic)]
    [InlineData("Potion", Ff7BattleCommand.Item)]
    public void Unavailable_initial_presentation_keeps_prepared_contacts_and_committed_cost_after_restore(string name, Ff7BattleCommand command)
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(additionalSpells: ["Fire"], additionalItems: ["Potion"], guardianName: "Ifrit");
        bool item = command == Ff7BattleCommand.Item;
        if (item)
        {
            Ff7BattleSnapshot snapshot = fixture.Host.Capture();
            fixture.RestoreQueuedBoundary(snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot == 0 ? actor with { Actor = actor.Actor with { HitPoints = actor.Actor.HitPoints / 2 } } : actor).ToArray() });
        }
        fixture.Ready(0);
        CrossoverGuestHostActions provider = fixture.Providers[0];
        ushort ability = item ? fixture.Item(name) : name == "Ifrit" ? fixture.Guardian(name) : fixture.Spell(name);
        int stock = item ? provider.ItemStock(ability) : provider.MagicStock(ability);
        Presentation(provider).ResolveActionResource = (_, _) => throw new NotSupportedException("The selected effect has no compatible resource presentation.");
        Ff7BattleCommandOption option = Assert.Single(fixture.Host.Commands(0), choice => choice.Command == command && choice.Argument == ability);
        Assert.Null(option.UnsupportedReason);
        if (item)
        {
            Assert.True(fixture.Host.SubmitGuestItem(0, 0, ability));
        }
        else
        {
            ushort targets = (ushort)(option.ValidTargets & (option.DefaultsToEnemies ? 0x3F0 : 7));
            if (option.SelectSingle)
            {
                targets = (ushort)(targets & -targets);
            }
            Assert.True(fixture.Host.Submit(0, command, ability, targets));
        }
        for (int tick = 0; tick < 600 && provider.Invocation is null; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
            Assert.Null(fixture.Host.GuestAbilityFailure);
        }
        CrossoverGuestFallbackState started = Assert.IsType<CrossoverGuestFallbackState>(provider.CaptureActor().Fallback);
        Assert.Equal(started.Invocation, provider.LastPresentationOmission?.Invocation);
        Assert.Equal(started.Action.MagicId, provider.LastPresentationOmission?.Effect);
        Ff7BattleActionState active = Assert.IsType<Ff7BattleActionState>(fixture.Host.Action);
        Ff7BattleGuestPreparedContact[] expected = active.GuestComposite is { } composite
            ? composite.Contacts.Select(contact => contact.HitDescription.PreparedContact!).ToArray()
            : [Assert.IsType<Ff7BattleGuestPreparedContact>(started.Prepared.PreparedContact)];
        if (name == "Ifrit")
        {
            Assert.True(expected.Select(receipt => receipt.Invocation.TargetSlot).Distinct().Count() > 1);
        }
        else
        {
            Assert.Single(expected);
        }

        fixture.RestoreQueuedBoundary();
        provider = fixture.Providers[0];
        Assert.Equal(started.Invocation, provider.Invocation);
        Assert.Null(provider.LeasedCamera);
        fixture.Host.Advance(waitForCommand: true);

        Assert.Null(fixture.Host.GuestAbilityFailure);
        Assert.Null(fixture.Host.Action);
        Assert.Null(provider.Invocation);
        Assert.Null(provider.EffectVisual);
        Assert.Equal(item ? 0 : expected.Length, fixture.Host.PresentedGuestContacts.Length);
        Assert.All(expected.GroupBy(receipt => receipt.Invocation.TargetSlot), target => Assert.Equal(target.Last().Receipt.Target.Hp, fixture.Hp(target.Key)));
        CrossoverGuestHostActionsSnapshot finished = provider.Capture();
        if (item)
        {
            Assert.Equal(stock - 1, provider.ItemStock(ability));
            Assert.Single(finished.Items!.Ledger, debit => debit.Selection.ItemId == ability && !debit.Refunded);
        }
        else if (name == "Fire")
        {
            Assert.Equal(stock - 1, provider.MagicStock(ability));
            Assert.Single(finished.CommittedSpells!.Value, debit => debit.Spell == ability);
        }
        else
        {
            Assert.Equal(stock, provider.MagicStock(ability));
        }
    }

    [Fact]
    public void Unavailable_later_meteor_callback_settles_only_outstanding_occurrences()
    {
        using CrossoverGuestStatusHostTests.Fixture fixture = new(additionalSpells: ["Meteor"]);
        Ff7BattleSnapshot snapshot = fixture.Host.Capture();
        fixture.RestoreQueuedBoundary(snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { Actor = actor.Actor with { HitPoints = 60000, MaxHitPoints = 60000 } } : actor).ToArray() });
        fixture.Ready(0);
        ushort meteor = fixture.Spell("Meteor");
        int stock = fixture.Stock(meteor);
        Ff7BattleCommandOption option = Assert.Single(fixture.Host.Commands(0), choice => choice.Command == Ff7BattleCommand.Magic && choice.Argument == meteor);
        Assert.True(fixture.Host.Submit(0, Ff7BattleCommand.Magic, meteor, (ushort)(option.ValidTargets & 0x3F0)));
        CrossoverGuestHostActions provider = fixture.Providers[0];
        List<int> delivered = [];
        Ff7BattleGuestCompositeState? partiallySettled = null;
        for (int tick = 0; tick < 4000; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
            Assert.Null(fixture.Host.GuestAbilityFailure);
            delivered.AddRange(fixture.Host.PresentedGuestContacts.Select(contact => contact.Ordinal));
            if (fixture.Host.Action?.GuestComposite is { NextContact: > 0 } partial)
            {
                partiallySettled = partial;
                break;
            }
        }
        Ff7BattleGuestCompositeState prepared = Assert.IsType<Ff7BattleGuestCompositeState>(partiallySettled);
        Assert.InRange(prepared.NextContact, 1, prepared.Contacts.Length - 1);
        Presentation(provider).ResolveActionResource = (_, _) => throw new NotSupportedException("The next callback has no compatible geometry presentation.");
        for (int tick = 0; tick < 8 && fixture.Host.Action is not null; tick++)
        {
            fixture.Host.Advance(waitForCommand: true);
            delivered.AddRange(fixture.Host.PresentedGuestContacts.Select(contact => contact.Ordinal));
        }

        Assert.Null(fixture.Host.Action);
        Assert.Null(provider.Invocation);
        Assert.Null(provider.LeasedCamera);
        Assert.Contains("next callback", Assert.IsType<CrossoverGuestPresentationOmission>(provider.LastPresentationOmission).Reason);
        Assert.Equal(Enumerable.Range(0, prepared.Contacts.Length), delivered.Order());
        Assert.Equal(stock - 1, fixture.Stock(meteor));
        Assert.Single(provider.Capture().CommittedSpells!.Value, debit => debit.Spell == meteor);
        foreach (var target in prepared.Contacts.Select(contact => contact.HitDescription.PreparedContact!).GroupBy(receipt => receipt.Invocation.TargetSlot))
        {
            Assert.Equal(target.Last().Receipt.Target.Hp, fixture.Hp(target.Key));
        }
    }

    private static CrossoverNativeMagicPresentation Presentation(CrossoverGuestHostActions provider)
    {
        return Assert.IsType<CrossoverNativeMagicPresentation>(typeof(CrossoverGuestHostActions).GetField("fireProgram", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(provider));
    }
}
