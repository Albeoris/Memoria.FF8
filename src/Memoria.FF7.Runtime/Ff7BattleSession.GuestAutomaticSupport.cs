namespace Memoria.FF7.Runtime;

public enum Ff7BattleGuestSupportStage
{
    Entry,
    Periodic,
    Defeat
}

public sealed record Ff7BattleGuestSupportClock(bool EntryInitialized, ushort Cooldown, bool GilgameshUsed, bool WipeConsidered = false);

public readonly record struct Ff7BattleGuestSupportSelection(ushort Ability, ushort Targets, Ff7BattleGuestReaction Reaction);

public interface IFf7BattleGuestAutomaticSupport
{
    byte AutomaticSupportCooldown { get; }
    bool HasOccupiedGuestSummon { get; }
    Ff7BattleGuestSupportSelection? SelectAutomaticSupport(Ff7BattleSession battle, Ff7BattleGuestSupportStage stage, bool gilgameshUsed, bool summonOccupied, Func<byte> nextRandomByte);
}

public sealed partial class Ff7BattleSession
{
    private IFf7BattleGuestAutomaticSupport? automaticSupport;

    public bool IsGuestAutomaticSummonOccupied => state.Action?.Command.GuestReaction == Ff7BattleGuestReaction.AutomaticGuardian ||
        state.PendingGuestDispatch?.Command.GuestReaction == Ff7BattleGuestReaction.AutomaticGuardian || state.Queue.Slots.Any(entry => entry?.Command.GuestReaction == Ff7BattleGuestReaction.AutomaticGuardian);

    public void BindGuestAutomaticSupport(IFf7BattleGuestAutomaticSupport provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (automaticSupport is not null)
        {
            throw new InvalidOperationException("The mixed battle already has an automatic support producer.");
        }
        if (state.GuestAutomaticSupport is { } saved && (saved.Cooldown > provider.AutomaticSupportCooldown ||
            !saved.EntryInitialized && (saved.Cooldown != 0 || saved.GilgameshUsed || saved.WipeConsidered)))
        {
            throw new InvalidDataException("The saved automatic support clock exceeds its source battle rules.");
        }
        automaticSupport = provider;
        state = state with { GuestAutomaticSupport = state.GuestAutomaticSupport ?? (Tick > 0 && !IntroActive ? new(true, provider.AutomaticSupportCooldown, false) : new(false, 0, false)) };
    }

    private void AdvanceGuestAutomaticSupport(Ff7BattleGuestSupportStage stage, Ff7BattleRng? supportRandom = null)
    {
        if (automaticSupport is not { } producer || state.GuestAutomaticSupport is not { } clock)
        {
            return;
        }
        if (stage == Ff7BattleGuestSupportStage.Entry && clock.EntryInitialized || stage == Ff7BattleGuestSupportStage.Defeat && clock.WipeConsidered)
        {
            return;
        }
        if (stage == Ff7BattleGuestSupportStage.Periodic && clock.Cooldown != 0)
        {
            state = state with { GuestAutomaticSupport = clock with { Cooldown = (ushort)(clock.Cooldown - 1) } };
            return;
        }
        bool occupied = producer.HasOccupiedGuestSummon || state.Action?.Command.CommandId == (byte)Ff7BattleCommand.Summon || IsGuestAutomaticSummonOccupied || IsGuestPhoenixPinion(state.Action?.Command) || IsGuestPhoenixPinion(state.PendingGuestDispatch?.Command) || state.Queue.Slots.Any(entry => IsGuestPhoenixPinion(entry?.Command));
        Ff7BattleGuestSupportSelection? action = producer.SelectAutomaticSupport(this, stage, clock.GilgameshUsed, occupied, (supportRandom ?? random).NextByte);
        clock = stage == Ff7BattleGuestSupportStage.Defeat ? clock with { WipeConsidered = true } : clock with { EntryInitialized = true, Cooldown = producer.AutomaticSupportCooldown };
        if (action is { } selected)
        {
            clock = clock with { GilgameshUsed = clock.GilgameshUsed || selected.Ability is >= 0xF507 and <= 0xF50A };
        }
        if (action is { Targets: not 0 } admitted)
        {
            if (producer is not IFf7BattleGuestAttack actor || GetGuestAttack(actor.ActorSlot) != actor)
            {
                throw new InvalidDataException("The automatic support producer must belong to a bound FFVIII guest.");
            }
            Ff7BattleQueuedCommand command = new(1, actor.ActorSlot, (byte)Ff7BattleCommand.Magic, admitted.Ability, admitted.Targets, GroupTarget: admitted.Reaction == Ff7BattleGuestReaction.AutomaticGuardian)
            {
                GuestAttack = true,
                GuestAbility = admitted.Ability,
                GuestReaction = admitted.Reaction
            };
            state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, command) };
        }
        state = state with { GuestAutomaticSupport = clock };
    }

    private static bool IsIndependentGuestSupport(Ff7BattleQueuedCommand command)
    {
        return command.GuestReaction is Ff7BattleGuestReaction.AngeloPeriodic or Ff7BattleGuestReaction.AutomaticGuardian;
    }

    private static bool IsGuestPhoenixPinion(Ff7BattleQueuedCommand? command)
    {
        return command is { GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Item, GuestAbility: 31, GuestReaction: null };
    }

    private static bool IsQueuedGuestWipeRecovery(Ff7BattleQueueEntry? entry)
    {
        return entry?.Command is { GuestReaction: Ff7BattleGuestReaction.AngeloReverse } or
            { GuestReaction: Ff7BattleGuestReaction.AngeloPeriodic, GuestAbility: 0xF00D } or { GuestReaction: Ff7BattleGuestReaction.AutomaticGuardian, GuestAbility: 0xF501 or 0xF5FF };
    }

    private void QueueGuestPhoenixRevival(Ff7BattleQueuedCommand command)
    {
        bool chargedPhoenix = command is { GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Magic, GuestReaction: null } &&
            GetGuestAttack(command.ActorSlot) is IFf7BattleGuestGuardian guardian && guardian.TriggersPhoenixRevival(command.GuestAbility);
        if (!chargedPhoenix && command is not { GuestReaction: Ff7BattleGuestReaction.AutomaticGuardian, GuestAbility: 0xF501 } && !IsGuestPhoenixPinion(command))
        {
            return;
        }
        ushort targets = Mask(state.Actors.Where(actor => actor.Actor.Slot < 3 && actor.Actor.HitPoints == 0 && (GetOriginSavedStatuses(actor.Actor.Slot) & 5) == 1));
        if (targets != 0)
        {
            Ff7BattleQueuedCommand revival = new(1, command.ActorSlot, (byte)Ff7BattleCommand.Magic, 0xF5FF, targets, GroupTarget: true) { GuestAttack = true, GuestAbility = 0xF5FF, GuestReaction = Ff7BattleGuestReaction.AutomaticGuardian };
            state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, revival) };
        }
    }

    private Ff7BattleActionReceipt? ResolveIndependentSupportContact(int targetSlot, Ff7BattleActionVitals source, Ff7BattleActionVitals target, Ff7BattleDamageAction action, Ff7BattleRng contactRandom)
    {
        if (action.GuestSupportSearch)
        {
            return new(source, target, new(false, false, 0), 0, 0) { SuppressNumericPopup = true };
        }
        if (!action.GuestSupportEject)
        {
            return null;
        }
        contactRandom.NextByte();
        uint added = CanForceRemoveGuestMonster(targetSlot) ? Ff7NativeBattleActionResolver.Death : 0;
        return new(source, target, new(added == 0, false, 0), added, 0) { SuppressNumericPopup = true };
    }
}
