using System.Collections.Immutable;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestFallbackState(Ff7BattleGuestInvocation Invocation, BattleNativeAction Action, Ff7BattleGuestPhysicalHit Prepared)
{
    public CrossoverBattleAction? StockAction { get; init; }
    public CrossoverGuestItemDebit? ItemCost { get; init; }
    public CrossoverDrawCastReceipt? DrawCast { get; init; }
    public bool PrepaidMagic { get; init; }
}

internal sealed record CrossoverGuestPresentationOmission(Ff7BattleGuestInvocation Invocation, ushort Effect, string Reason);

internal sealed partial class CrossoverGuestHostActions
{
    private CrossoverGuestFallbackState? fallback;
    internal CrossoverGuestPresentationOmission? LastPresentationOmission { get; private set; }

    private bool CanOmitPresentation(BattleNativeAction action, NotSupportedException error)
    {
        return UsesOrdinaryPresentationBridge(action) && error is not CrossoverUnsupportedContactException;
    }

    private void RestoreFallback(CrossoverGuestFallbackState? saved)
    {
        if (saved is null)
        {
            return;
        }
        Ff7BattleGuestInvocation invocation = saved.Invocation;
        BattleNativeAction action = saved.Action;
        ushort ability = saved.DrawCast?.Ability ?? (invocation.GuestCommand == 4 ? action.ActionId : CrossoverGuestAbilityCatalog.Key(action.Command, action.ActionId));
        if (fire is not null || limit is not null || attack.Invocation is not null || !UsesOrdinaryPresentationBridge(action) || ability != invocation.GuestAbility ||
            invocation.RequestId != host.RequestId || invocation.FormationId != host.Formation.FormationId || invocation.ActorSlot != ActorSlot || invocation.StartedAt != host.Tick ||
            saved.Prepared.PreparedContact is not { } preparedContact || (preparedContact.Invocation with { TargetSlot = invocation.TargetSlot }) != invocation ||
            !OwnsAbilityCost(invocation, action, saved.StockAction, saved.ItemCost, saved.DrawCast, saved.PrepaidMagic))
        {
            throw new InvalidDataException("The saved guest action without presentation does not match its prepared contact and committed cost.");
        }
        fallback = saved;
    }

    private Ff7BattleGuestAttackUpdate FinishWithoutPresentation(Ff7BattleGuestInvocation invocation, BattleNativeAction action, Ff7BattleGuestPhysicalHit preparedContact, long hostTick)
    {
        Ff7BattleActionState active = host.Action ?? throw new InvalidDataException("The guest action lost its host contact schedule.");
        if (active.Command.ActorSlot != ActorSlot || active.StartedAt != invocation.StartedAt || active.GuestContinuation is not null)
        {
            throw new InvalidDataException("The guest action without presentation does not own its host contacts.");
        }
        attack.AdvanceIdle(hostTick, host.Actors.Single(actor => actor.Actor.Slot == ActorSlot).Actor.Statuses, null);
        CompleteGuardianAffinity(action, IsDrawCast(invocation.GuestAbility));
        fallback = null;
        if (active.GuestComposite is not { } composite)
        {
            return new(active.Applied ? null : preparedContact, true);
        }
        IReadOnlyList<int> settled = composite.SettledContacts.IsEmpty && composite.NextContact != 0
            ? Enumerable.Range(0, composite.NextContact).ToArray()
            : composite.SettledContacts;
        ImmutableArray<Ff7BattleGuestCompositeContact> remaining = composite.Contacts.Where(contact => !settled.Contains(contact.Ordinal)).ToImmutableArray();
        return composite.GroupPublication
            ? new(null, true) { GroupHits = remaining.Select(contact => contact.HitDescription).ToImmutableArray() }
            : new(null, true) { CompositeContacts = remaining.Select(contact => contact.Ordinal).ToImmutableArray() };
    }
}
