using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleGuestProcessAction(ushort Ability, ushort Targets, bool Group = false, int DamageScalePercent = 100)
{
    public Ff7BattleCommand Command { get; init; } = Ff7BattleCommand.Magic;
    public bool OrdinaryMagic { get; init; }
    public bool FreeMagic { get; init; }
}

/// <summary>Retains an origin command turn while its native input and action phases run.</summary>
public sealed record Ff7BattleGuestProcessOperation(uint SourceBattleStatuses, byte StatusAttack)
{
    public bool Supported => SourceBattleStatuses == 0x2000000 && StatusAttack == 255;
}

public interface IFf7BattleGuestProcess
{
    bool ProcessActive { get; }
    uint AbsoluteAddStatusImmunities { get; }
    ulong AbsoluteOriginAddStatusImmunities => 0;
    bool ProcessOwnsReadyTurn { get; }
    bool ProcessCancelling { get; }
    void RequestProcessCancellation();
    void AdvanceProcess(long hostTick);
    Ff7BattleGuestProcessAction? PollProcess(long hostTick);
    void ProcessActionCompleted(ushort ability);
    void ApplyProcessOperation(ushort ability, int targetSlot, Ff7BattleGuestProcessOperation operation);
    void CancelProcess();
}

public interface IFf7BattleGuestPresentationOnly
{
    bool IsPresentationOnly(ushort ability);
    string? PresentationOnlyUnsupportedReason(ushort ability, int targetSlot);
    void BeginPresentationOnly(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target);

    string? TryBeginPresentationOnly(Ff7BattleGuestInvocation invocation, Ff7BattlePlacement source, Ff7BattleGuestAttackTarget target, Func<byte> nextRandomByte)
    {
        BeginPresentationOnly(invocation, source, target);
        return null;
    }
}

public interface IFf7BattleGuestGuardian
{
    bool ChargingGuardianForce { get; }
    bool IsGuardianForceAbility(ushort ability);
    bool StartGuardianForceCharge(ushort ability, ushort targets, bool group);
    bool AbsorbGuardianForceDamage(int damage);
    void CreditGuardianForceKill(ushort ability);
}

public sealed partial class Ff7BattleSession
{
    private uint GuestAbsoluteAddStatusImmunities(int slot) => (GetGuestAttack(slot) as IFf7BattleGuestProcess)?.AbsoluteAddStatusImmunities ?? 0;
    private ulong GuestAbsoluteOriginAddStatusImmunities(int slot) => (GetGuestAttack(slot) as IFf7BattleGuestProcess)?.AbsoluteOriginAddStatusImmunities ?? 0;

    public bool CancelGuestProcessSelection(int slot, bool restoreReadyTurn = true)
    {
        if (GetGuestAttack(slot) is not IFf7BattleGuestProcess { ProcessActive: true } process || state.Action?.Command.ActorSlot == slot || state.Queue.Ready.Any(command => command?.ActorSlot == slot) || state.Queue.Slots.Any(entry => entry?.Command.ActorSlot == slot))
        {
            return false;
        }
        process.CancelProcess();
        if (restoreReadyTurn)
        {
            Replace(Actor(slot) with { AwaitingTurn = true });
        }
        else
        {
            FinishTurn(slot);
        }
        return true;
    }

    private void AdvanceGuestProcesses()
    {
        foreach (IFf7BattleGuestAttack guest in guestAttacks.OfType<IFf7BattleGuestAttack>())
        {
            if (guest is not IFf7BattleGuestProcess process)
            {
                continue;
            }
            bool held = process.ProcessActive;
            if (Outcome != Ff7BattleOutcome.Fighting)
            {
                process.CancelProcess();
                continue;
            }
            if (!CanAct(Actor(guest.ActorSlot)) && guest is not IFf7BattleGuestGuardian { ChargingGuardianForce: true })
            {
                if (!held)
                {
                    continue;
                }
                if (!process.ProcessCancelling)
                {
                    RemoveQueuedGuestProcessActions(guest.ActorSlot);
                    CancelGuestMagicSequence(guest.ActorSlot);
                    process.RequestProcessCancellation();
                }
                if (!process.ProcessActive)
                {
                    FinishTurn(guest.ActorSlot);
                    continue;
                }
            }
            process.AdvanceProcess(Tick);
            if (held && !process.ProcessActive)
            {
                FinishTurn(guest.ActorSlot);
                continue;
            }
            if (state.Action is not null || state.Queue.Ready.Any(command => command?.ActorSlot == guest.ActorSlot) || state.Queue.Slots.Any(entry => entry?.Command.ActorSlot == guest.ActorSlot))
            {
                continue;
            }
            if (!held && (!process.ProcessOwnsReadyTurn || !Actor(guest.ActorSlot).AwaitingTurn))
            {
                continue;
            }
            Ff7BattleGuestProcessAction? next = process.PollProcess(Tick);
            if (next is null)
            {
                if (held && !process.ProcessActive)
                {
                    FinishTurn(guest.ActorSlot);
                }
                continue;
            }
            if (next.Targets == 0 || (next.Targets & ~0x3F7) != 0 || next.DamageScalePercent <= 0)
            {
                throw new InvalidDataException("The guest process produced an invalid host action selection.");
            }
            StageGuestProcessAction(guest.ActorSlot, next);
            Replace(Actor(guest.ActorSlot) with { AwaitingTurn = false });
        }
    }

    private bool IsGuestProcessCleanup(Ff7BattleQueuedCommand command) => command.GuestAttack && GetGuestAttack(command.ActorSlot) is IFf7BattleGuestProcess { ProcessCancelling: true } && GetGuestAttack(command.ActorSlot) is IFf7BattleGuestPresentationOnly presentation && presentation.IsPresentationOnly(command.GuestAbility);

    private void RemoveQueuedGuestProcessActions(int slot)
    {
        bool Owned(Ff7BattleQueuedCommand command) => command.GuestAttack && command.ActorSlot == slot && !command.StatusCountdown;
        Ff7BattleQueueEntry?[] slots = state.Queue.Slots.Select(entry => entry is not null && Owned(entry.Command) ? null : entry).ToArray();
        Ff7BattleQueuedCommand?[] ready = new Ff7BattleQueuedCommand?[state.Queue.Ready.Length];
        int write = state.Queue.ReadyRead;
        for (int read = state.Queue.ReadyRead; read != state.Queue.ReadyWrite; read = (read + 1) % ready.Length)
        {
            Ff7BattleQueuedCommand command = state.Queue.Ready[read]!;
            if (!Owned(command))
            {
                ready[write] = command;
                write = (write + 1) % ready.Length;
            }
        }
        state = state with { Queue = state.Queue with { Slots = slots, Ready = ready, ReadyWrite = write } };
    }

    private bool CompleteGuestProcess(Ff7BattleQueuedCommand command)
    {
        if (command.GuestAttack && GetGuestAttack(command.ActorSlot) is IFf7BattleGuestProcess { ProcessActive: true } process)
        {
            process.ProcessActionCompleted(command.GuestAbility);
            if (!process.ProcessActive)
            {
                FinishTurn(command.ActorSlot);
            }
            return true;
        }
        return false;
    }

    private bool DispatchGuestPresentationOnly(Ff7BattleQueuedCommand command, IFf7BattleGuestAttack guest, Ff7BattleGuestInvocation invocation)
    {
        if (guest is not IFf7BattleGuestPresentationOnly presentation || !presentation.IsPresentationOnly(command.GuestAbility))
        {
            return false;
        }
        if (GuestAbilityRequiresMagic(guest, command.GuestAbility) && (!CanAct(Actor(command.ActorSlot)) || !Ff7GuestBattleStatuses.CanCastMagic(Actor(command.ActorSlot).Actor.Statuses) || !GuestMagicTargetIsLegal(guest, command.GuestAbility, Actor(invocation.TargetSlot))))
        {
            FinishTurn(command.ActorSlot);
            return true;
        }
        if (presentation.PresentationOnlyUnsupportedReason(command.GuestAbility, invocation.TargetSlot) is { } unsupported)
        {
            RejectGuestAbility(command, unsupported);
            return true;
        }
        if (presentation.TryBeginPresentationOnly(invocation, VisualPlacement(command.ActorSlot), DescribeGuestTarget(invocation.TargetSlot), random.NextByte) is { } failure)
        {
            state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, failure) };
            FinishTurn(command.ActorSlot);
            return true;
        }
        state = state with { Action = new(command, Tick, -1) { GuestPresentationOnly = true }, GuestAttackUsed = true };
        return true;
    }

    private void AdvanceGuestPresentationOnly(Ff7BattleActionState active, IFf7BattleGuestAttack guest)
    {
        if (guest.Invocation != GuestInvocation(active.Command, active.StartedAt))
        {
            throw new InvalidDataException("The presentation-only process lost its invocation owner.");
        }
        Ff7BattleGuestAttackUpdate step = guest.Advance(Tick);
        if (step.Hit is not null || step.GroupHits.Count != 0 || step.CompositeContacts.Count != 0)
        {
            throw new InvalidDataException("A presentation-only process cannot publish numerical contacts.");
        }
        if (step.OperationContact is { } contact)
        {
            if (active.Applied)
            {
                throw new InvalidDataException("A presentation operation cannot publish a second contact.");
            }
            string message = contact(random.NextByte);
            state = state with { Action = active with { Applied = true }, Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, message) };
        }
        if (step.Completed)
        {
            if (step.CompletionMessage is { } message)
            {
                state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, message) };
            }
            PublishGuestSourceInteraction(active.Command, GuestInvocation(active.Command, active.StartedAt).TargetSlot);
            CompleteGuestMagic(active.Command);
            state = state with { Action = null };
            CompleteEconomyStatusPhase();
            FlushFormationAi();
        }
    }
}
