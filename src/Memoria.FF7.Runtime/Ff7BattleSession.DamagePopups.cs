using System.Collections.Immutable;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattleDamagePopup(Ff7BattleHit Hit, int Sequence = 0, bool Staggered = false)
{
    public const int StaggerUpdates = 8;
    private const int Lanes = 3;

    public long AgeAt(long tick) => tick - Hit.Tick - Sequence * StaggerUpdates;

    public int VerticalLane() => Sequence % Lanes;

    public bool IsVisible(long tick) => AgeAt(tick) >= 0 && !HasExpired(tick);

    internal bool HasExpired(long tick) => AgeAt(tick) >= (Staggered ? Lanes * StaggerUpdates : Ff7BattleSession.LogicUpdatesPerSecond);
}

public sealed partial class Ff7BattleSession
{
    private const int MaximumContactsPerTarget = 18;
    private const int MaximumContactBatch = MaximumContactsPerTarget * 10;
    private List<Ff7BattleHit>? capturedDamageContacts;

    public IEnumerable<Ff7BattleDamagePopup> DamagePopups()
    {
        ImmutableArray<Ff7BattleDamagePopup> batch = state.ReleasedDamagePopups ?? [];
        if (state.DisplayedHit is { SuppressNumericPopup: false } single && !batch.Any(popup => popup.Hit == single))
        {
            Ff7BattleDamagePopup popup = new(single);
            if (popup.IsVisible(Tick))
            {
                yield return popup;
            }
        }
        foreach (Ff7BattleDamagePopup popup in batch)
        {
            if (popup.IsVisible(Tick))
            {
                yield return popup;
            }
        }
    }

    private void BeginDamagePopupCapture(Ff7BattleQueuedCommand command)
    {
        capturedDamageContacts = !command.GuestAttack && ResidentPlayerStats(command.ActorSlot) is not null ? [] : null;
    }

    private void CaptureDamagePopup(Ff7BattleHit hit)
    {
        if (!hit.SuppressNumericPopup && capturedDamageContacts is { Count: < MaximumContactBatch } batch)
        {
            batch.Add(hit);
        }
    }

    private ImmutableArray<Ff7BattleHit>? FinishDamagePopupCapture()
    {
        List<Ff7BattleHit>? contacts = capturedDamageContacts;
        capturedDamageContacts = null;
        return contacts is { Count: > 1 } ? [.. contacts] : null;
    }

    private void PublishGuestDamagePopups()
    {
        List<Ff7BattleHit>? contacts = capturedDamageContacts;
        capturedDamageContacts = null;
        if (contacts is not { Count: > 0 })
        {
            return;
        }
        // A guest composite can settle several distinct actors at once. Keep the most recent
        // label per actor, as with successive single guest contacts, and age each separately.
        Dictionary<int, Ff7BattleDamagePopup> targets = new();
        int targetMask = 0;
        foreach (Ff7BattleHit hit in contacts)
        {
            targets[hit.Target] = new(hit);
            targetMask |= 1 << hit.Target;
        }
        PublishDamagePopups(targets.Values, targetMask);
    }

    private Ff7BattleActionState ReleaseDamagePopups(Ff7BattleActionState action, int? target = null)
    {
        if (action.PendingDamagePopups is not { } pending || target is int slot && !pending.Any(hit => hit.Target == slot))
        {
            return action;
        }
        Span<int> counts = stackalloc int[10];
        Span<int> order = stackalloc int[10];
        counts.Clear();
        order.Clear();
        foreach (Ff7BattleHit hit in pending)
        {
            counts[hit.Target]++;
        }
        ImmutableArray<Ff7BattleHit>.Builder remaining = ImmutableArray.CreateBuilder<Ff7BattleHit>();
        ImmutableArray<Ff7BattleDamagePopup>.Builder released = ImmutableArray.CreateBuilder<Ff7BattleDamagePopup>();
        foreach (Ff7BattleHit hit in pending)
        {
            if (target is null || target == hit.Target)
            {
                released.Add(new(hit with { Tick = Tick }, order[hit.Target]++, counts[hit.Target] > 1));
            }
            else
            {
                remaining.Add(hit);
            }
        }
        PublishDamagePopups(released);
        return action with { PendingDamagePopups = remaining.Count == 0 ? null : remaining.ToImmutable() };
    }

    private void PublishDamagePopups(IEnumerable<Ff7BattleDamagePopup> released, int replaceUnstaggeredTargets = 0)
    {
        ImmutableArray<Ff7BattleDamagePopup> earlier = state.ReleasedDamagePopups ?? [];
        state = state with { ReleasedDamagePopups = [.. earlier.Where(popup => (popup.Staggered || (replaceUnstaggeredTargets & (1 << popup.Hit.Target)) == 0) && (!popup.HasExpired(Tick) || Tick - popup.Hit.Tick < LogicUpdatesPerSecond)).Concat(released).TakeLast(MaximumContactBatch * 2)] };
    }

    private static void ValidateDamagePopupSnapshot(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.Action is { RemainingWeaponHits: { } strikes } sequence)
        {
            int lastAnimation = (Ff7BattleCommand)sequence.Command.CommandId switch
            {
                Ff7BattleCommand.DoubleCut when sequence.Animation == 0x16 => 0x17,
                Ff7BattleCommand.FourCut when sequence.Animation is >= 0x18 and < 0x1B => 0x1B,
                _ => -1
            };
            if (!sequence.Applied || strikes.IsDefaultOrEmpty || strikes.Length > lastAnimation - sequence.Animation || lastAnimation < 0 || strikes.Any(hit => !ValidHit(hit) || hit.Source != sequence.Command.ActorSlot))
            {
                throw new InvalidDataException("FFVII battle snapshot contains invalid follow-up weapon strikes.");
            }
        }
        if (snapshot.Action is { PendingDamagePopups: { } pending } action && (pending.IsDefaultOrEmpty || pending.Length > MaximumContactBatch || pending.Any(hit => !ValidHit(hit) || hit.Source != action.Command.ActorSlot) || pending.GroupBy(hit => hit.Target).Any(group => group.Count() > MaximumContactsPerTarget)) ||
            snapshot.ReleasedDamagePopups is { } released && (released.IsDefaultOrEmpty || released.Length > MaximumContactBatch * 2 || released.Any(popup => !ValidHit(popup.Hit) || popup.Sequence is < 0 or >= MaximumContactsPerTarget || !popup.Staggered && popup.Sequence != 0)))
        {
            throw new InvalidDataException("FFVII battle snapshot contains invalid damage popup contacts.");
        }

        bool ValidHit(Ff7BattleHit? hit) => hit is { Source: >= 0 and < 3, SuppressNumericPopup: false, Tick: >= 0 } && hit.Tick <= snapshot.Tick && snapshot.Actors.Any(actor => actor.Actor.Slot == hit.Source) && snapshot.Actors.Any(actor => actor.Actor.Slot == hit.Target);
    }
}
