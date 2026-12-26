using System.Collections.Immutable;
using Memoria.FF7.Formats;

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

    private static ImmutableArray<byte> OrderedReactionTargets(Ff7BattleActionState action)
    {
        if (action.PendingDamagePopups is { } contacts)
        {
            ImmutableArray<byte>.Builder rows = ImmutableArray.CreateBuilder<byte>(contacts.Length);
            foreach (Ff7BattleHit hit in contacts)
            {
                rows.Add(checked((byte)hit.Target));
            }
            return rows.MoveToImmutable();
        }
        return action.PendingDisplayHit is { } last ? [checked((byte)last.Target)] : [];
    }

    private Ff7BattleActionState ScheduleIndexedReactions(Ff7BattleActionState action, ReadOnlySpan<byte> operands)
    {
        ImmutableArray<byte> targets = OrderedReactionTargets(action);
        if (targets.IsEmpty)
        {
            return action;
        }
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleIndexedReactions(EnsurePrimaryEffects(), targets, operands[0], operands[1]) };
        return action with { PrimaryCallbacksRunning = true };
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

    private Ff7BattleActionState ReleaseDamagePopups(Ff7BattleActionState action, int? target = null, ushort? attackId = null)
    {
        if (action.PendingDamagePopups is not { } pending)
        {
            return action;
        }
        Span<int> counts = stackalloc int[10];
        Span<int> order = stackalloc int[10];
        counts.Clear();
        order.Clear();
        foreach (Ff7BattleHit hit in pending)
        {
            if (attackId is null || attackId == hit.AttackId)
            {
                counts[hit.Target]++;
            }
        }
        if (target is int slot && counts[slot] == 0)
        {
            return action;
        }
        ImmutableArray<Ff7BattleHit>.Builder remaining = ImmutableArray.CreateBuilder<Ff7BattleHit>();
        ImmutableArray<Ff7BattleDamagePopup>.Builder released = ImmutableArray.CreateBuilder<Ff7BattleDamagePopup>();
        foreach (Ff7BattleHit hit in pending)
        {
            if ((target is null || target == hit.Target) && (attackId is null || attackId == hit.AttackId))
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

    private void ValidateDamagePopupSnapshot(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.Action is { RemainingStrikes: { } strikes } sequence)
        {
            bool validSeries = (Ff7BattleCommand)sequence.Command.CommandId switch
            {
                Ff7BattleCommand.DoubleCut => sequence.Animation == 0x16 && strikes is { IsDefault: false, Length: 1 },
                Ff7BattleCommand.FourCut => sequence.Animation is >= 0x18 and < 0x1B && !strikes.IsDefaultOrEmpty && strikes.Length <= 0x1B - sequence.Animation,
                Ff7BattleCommand.Limit when IsTifaStrike(sequence.Command) => !strikes.IsDefaultOrEmpty && strikes.Length <= 6,
                _ => false
            };
            if (!sequence.Applied || !validSeries || strikes.Any(hit => !ValidHit(hit) || hit.Source != sequence.Command.ActorSlot))
            {
                throw new InvalidDataException("FFVII battle snapshot contains invalid follow-up strikes.");
            }
            if (IsTifaStrike(sequence.Command))
            {
                IReadOnlyList<byte> learned = Ff7NativeBattleLimits.ReadTifaTechniques(characters[sequence.Command.ActorSlot]!, kernel);
                int previous = sequence.Command.Argument;
                foreach (Ff7BattleHit strike in strikes)
                {
                    if (strike.AttackId <= previous || strike.AttackId > 0x9B || !learned.Contains((byte)strike.AttackId))
                    {
                        throw new InvalidDataException("Invalid follow-up technique in Tifa's Limit.");
                    }
                    previous = strike.AttackId;
                }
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
