namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleQueuedCommand(byte Priority, int ActorSlot, byte CommandId, ushort Argument, ushort TargetMask, ushort? AttackId = null, byte[]? Message = null, byte? Callback = null, bool GroupTarget = false)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? MagicSequenceId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? DoubleCommandId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool ActiveVisitorMenu { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MessageOffset { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7QuadraMagicCast? QuadraMagic { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7EquipmentReactionTrigger? EquipmentReaction { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ManipulationController { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool AddedCut { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool LuckySevens { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool IsAutomaticAction => IsMateriaAction || LuckySevens;
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool IsMateriaAction => EquipmentReaction is not null || AddedCut || MimeSource is not null && Priority < 2;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleMimeAction? MimeSource { get; init; }
    public int MagicDamageScalePercent { get; init; } = 100;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MagicSelectionConfirmed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool TargetlessEffect { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? ToyEffect { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal bool CanStartEffect => TargetMask != 0 || TargetlessEffect;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuestPresentationConfirmed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuestAttack { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleGuestReaction? GuestReaction { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? HostAutoPotionInventorySlot { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ushort GuestAbility { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool StatusCountdown { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool CompelledAttack { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reflected { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? GuestPrimaryTarget { get; init; }

    public static Ff7BattleQueuedCommand FromAi(Ff7BattleAiCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ushort argument = command.CommandId == 0x20 ? checked((ushort)command.SceneAttackSlot) : command.AttackId;
        ushort? attackId = command.CommandId == 0x20 ? command.AttackId : null;
        return new(command.Priority, command.ActorSlot, command.CommandId, argument, command.TargetMask, attackId, command.Message, command.Callback) { MessageOffset = command.MessageOffset };
    }
}

public sealed record Ff7BattleQueueEntry(int PhysicalSlot, byte Sequence, Ff7BattleQueuedCommand Command);
public readonly record struct Ff7BattleQueueSelection(Ff7BattleCommandQueueState State, Ff7BattleQueueEntry? Entry);

public sealed record Ff7BattleCommandQueueState(Ff7BattleQueueEntry?[] Slots, byte[] ReadSequences, byte[] WriteSequences, Ff7BattleQueuedCommand?[] Ready, int ReadyRead = 0, int ReadyWrite = 0, byte LastEnqueuedPriority = 0)
{
    public static Ff7BattleCommandQueueState Create()
    {
        return new(new Ff7BattleQueueEntry?[Ff7BattleCommandQueue.Capacity], new byte[Ff7BattleCommandQueue.PriorityCount], new byte[Ff7BattleCommandQueue.PriorityCount], new Ff7BattleQueuedCommand?[Ff7BattleCommandQueue.ReadyRingLength]);
    }

    public void Validate()
    {
        if (Slots is not { Length: Ff7BattleCommandQueue.Capacity } || ReadSequences is not { Length: Ff7BattleCommandQueue.PriorityCount } || WriteSequences is not { Length: Ff7BattleCommandQueue.PriorityCount } || Ready is not { Length: Ff7BattleCommandQueue.ReadyRingLength } || (uint)ReadyRead >= Ready.Length || (uint)ReadyWrite >= Ready.Length || LastEnqueuedPriority >= Ff7BattleCommandQueue.PriorityCount)
        {
            throw new InvalidDataException("FFVII battle command queue state has invalid bounds.");
        }

        Span<ulong> sequences = stackalloc ulong[Ff7BattleCommandQueue.PriorityCount];
        sequences.Clear();
        for (int priority = 0; priority < ReadSequences.Length; priority++)
        {
            if (unchecked((byte)(WriteSequences[priority] - ReadSequences[priority])) > Slots.Length)
            {
                throw new InvalidDataException("FFVII battle command queue sequence window exceeds its physical capacity.");
            }
        }
        for (int slot = 0; slot < Slots.Length; slot++)
        {
            if (Slots[slot] is not Ff7BattleQueueEntry entry)
            {
                continue;
            }
            Ff7BattleCommandQueue.ValidateCommand(entry.Command);
            byte priority = entry.Command.Priority;
            int distance = unchecked((byte)(entry.Sequence - ReadSequences[priority]));
            int window = unchecked((byte)(WriteSequences[priority] - ReadSequences[priority]));
            if (entry.PhysicalSlot != slot || distance >= window || (sequences[priority] & (1UL << distance)) != 0)
            {
                throw new InvalidDataException("FFVII battle command queue entry is outside its native sequence window.");
            }
            sequences[priority] |= 1UL << distance;
        }
        int readyCount = (ReadyWrite - ReadyRead + Ready.Length) % Ready.Length;
        for (int offset = 0; offset < Ready.Length; offset++)
        {
            Ff7BattleQueuedCommand? command = Ready[(ReadyRead + offset) % Ready.Length];
            if (offset < readyCount)
            {
                Ff7BattleCommandQueue.ValidateCommand(command);
                if (command!.Priority != Ff7BattleCommandQueue.ReadyPriority(command.CommandId))
                {
                    throw new InvalidDataException("FFVII battle readiness ring command has an invalid class.");
                }
            }
            else if (command is not null)
            {
                throw new InvalidDataException("FFVII battle readiness ring has an occupied slot outside its cursor range.");
            }
        }
    }
}

/// <summary>Native command insertion, readiness transfer and priority arbitration. The encounter consumes the selected command.</summary>
public static class Ff7BattleCommandQueue
{
    public const int Capacity = 64;
    public const int PriorityCount = 7;
    internal const int ReadyRingLength = 16;

    public static Ff7BattleCommandQueueState Enqueue(Ff7BattleCommandQueueState state, Ff7BattleQueuedCommand command)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateCommand(command);
        state.Validate();
        return Insert(state, command);
    }

    public static Ff7BattleCommandQueueState StageReady(Ff7BattleCommandQueueState state, int actorSlot, byte commandId, ushort argument = 0, ushort targetMask = 0, bool groupTarget = false, bool guestAttack = false, ushort guestAbility = 0, bool compelledAttack = false, long? magicSequenceId = null, int magicDamageScalePercent = 100)
    {
        ushort? attackId = commandId == (byte)Ff7BattleCommand.EnemySkill ? checked((ushort)(0x48 + argument)) : null;
        Ff7BattleQueuedCommand command = new(ReadyPriority(commandId), actorSlot, commandId, argument, targetMask, attackId, GroupTarget: groupTarget) { GuestAttack = guestAttack, GuestAbility = guestAbility, CompelledAttack = compelledAttack, MagicSequenceId = magicSequenceId, MagicDamageScalePercent = magicDamageScalePercent };
        return StageReady(state, command);
    }

    internal static Ff7BattleCommandQueueState StageReady(Ff7BattleCommandQueueState state, Ff7BattleQueuedCommand command)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        ValidateCommand(command);
        int nextWrite = (state.ReadyWrite + 1) % ReadyRingLength;
        if (nextWrite == state.ReadyRead)
        {
            throw new InvalidOperationException("FFVII battle readiness ring has no free slot.");
        }
        Ff7BattleQueuedCommand?[] ready = (Ff7BattleQueuedCommand?[])state.Ready.Clone();
        ready[state.ReadyWrite] = command;
        return state with { Ready = ready, ReadyWrite = nextWrite };
    }

    public static Ff7BattleCommandQueueState PromoteReady(Ff7BattleCommandQueueState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Validate();
        if (state.ReadyRead == state.ReadyWrite)
        {
            return state;
        }
        Ff7BattleCommandQueueState next = state;
        for (int read = state.ReadyRead; read != state.ReadyWrite; read = (read + 1) % ReadyRingLength)
        {
            next = Insert(next, state.Ready[read]!);
        }
        return next with { Ready = new Ff7BattleQueuedCommand?[ReadyRingLength], ReadyRead = state.ReadyWrite };
    }

    public static Ff7BattleQueueSelection TakeNext(Ff7BattleCommandQueueState state, int priorityLimitExclusive = PriorityCount)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfLessThan(priorityLimitExclusive, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(priorityLimitExclusive, PriorityCount);
        state.Validate();
        byte[]? read = null;
        for (int priority = 0; priority < priorityLimitExclusive; priority++)
        {
            byte sequence = state.ReadSequences[priority];
            if (sequence == state.WriteSequences[priority])
            {
                continue;
            }
            read ??= (byte[])state.ReadSequences.Clone();
            read[priority] = unchecked((byte)(sequence + 1));
            for (int slot = 0; slot < state.Slots.Length; slot++)
            {
                if (state.Slots[slot] is not { } entry || entry.Command.Priority != priority || entry.Sequence != sequence)
                {
                    continue;
                }
                Ff7BattleQueueEntry?[] slots = (Ff7BattleQueueEntry?[])state.Slots.Clone();
                slots[slot] = null;
                return new(state with { ReadSequences = read, Slots = slots }, entry);
            }
        }
        return new(read is null ? state : state with { ReadSequences = read }, null);
    }

    internal static Ff7BattleCommandQueueState CancelActor(Ff7BattleCommandQueueState state, int slot, bool guestProcessOnly = false)
    {
        return CancelWhere(state, (slot, guestProcessOnly), static (owner, command) => command.ActorSlot == owner.slot && (!owner.guestProcessOnly || command.GuestAttack && !command.StatusCountdown));
    }

    internal static Ff7BattleCommandQueueState CancelWhere<T>(Ff7BattleCommandQueueState state, T owner, Func<T, Ff7BattleQueuedCommand, bool> matches)
    {
        // Queued commands retain their sequence numbers. The readiness ring must stay contiguous.
        Ff7BattleQueueEntry?[]? slots = null;
        for (int index = 0; index < state.Slots.Length; index++)
        {
            if (state.Slots[index] is { } entry && matches(owner, entry.Command))
            {
                slots ??= (Ff7BattleQueueEntry?[])state.Slots.Clone();
                slots[index] = null;
            }
        }
        Ff7BattleQueuedCommand?[]? ready = null;
        int write = state.ReadyRead;
        for (int read = state.ReadyRead; read != state.ReadyWrite; read = (read + 1) % ReadyRingLength)
        {
            Ff7BattleQueuedCommand command = state.Ready[read]!;
            if (matches(owner, command))
            {
                ready ??= (Ff7BattleQueuedCommand?[])state.Ready.Clone();
            }
            else
            {
                if (ready is not null)
                {
                    ready[write] = command;
                }
                write = (write + 1) % ReadyRingLength;
            }
            if (ready is not null)
            {
                ready[read] = null;
            }
        }
        return slots is null && ready is null ? state : state with { Slots = slots ?? state.Slots, Ready = ready ?? state.Ready, ReadyWrite = write };
    }

    public static uint ActorConditionsAfterEnqueue(Ff7BattleQueuedCommand command, uint actorConditions)
    {
        ValidateCommand(command);
        if (command.Priority < 2)
        {
            return actorConditions;
        }
        return (actorConditions & ~0x20U) | ((command.CommandId & 0x3F) == 0x13 ? 0x20U : 0);
    }

    internal static byte ReadyPriority(byte commandId) => commandId == 0x14 ? (byte)5 : (byte)6;

    internal static void ValidateCommand(Ff7BattleQueuedCommand? command)
    {
        if (command is null || command.Priority >= PriorityCount || command.ActorSlot is < -1 or > 9 || command.Callback is >= 16 || command.MagicSequenceId is <= 0 || command.MagicDamageScalePercent is < 0 or > 100 || command.MagicDamageScalePercent != 100 && command.CommandId is not (2 or 0x20) || command.Message is not null && (command.CommandId != 0x21 || command.Message.Length == 0 || command.Message[^1] != 0xFF))
        {
            throw new InvalidDataException("FFVII battle command has invalid native fields.");
        }
        if (command.DoubleCommandId is long pair && (pair <= 0 || command.Priority != ReadyPriority(command.CommandId) || command is not { ActorSlot: >= 0 and < 3, CommandId: 2 or 3 or 4, GuestAttack: false, StatusCountdown: false, CompelledAttack: false, MagicSequenceId: null, MimeSource: null, Message: null, Callback: null } || command.GroupTarget && command.CommandId != (byte)Ff7BattleCommand.Magic))
        {
            throw new InvalidDataException("A FFVII double command requires a resident magic, summon or item selection.");
        }
        if (command.EquipmentReaction is { } trigger && (!Enum.IsDefined(trigger) || command.Priority != (trigger == Ff7EquipmentReactionTrigger.OnDeath ? 0 : 1) || command is not { ActorSlot: >= 0 and < 3, GuestAttack: false, StatusCountdown: false, MagicSequenceId: null, Message: null, Callback: null } || command.GroupTarget && (command.CommandId != 2 || trigger == Ff7EquipmentReactionTrigger.OnHit) || command.CommandId is not (1 or 2 or 3 or 5 or 6 or 7 or 8 or 9 or 0x0A or 0x0B or 0x0C or 0x11)))
        {
            throw new InvalidDataException("A FFVII equipment reaction requires a native actor and its automatic command class.");
        }
        if (command.LuckySevens && command is not { ActorSlot: >= 0 and < 3, Priority: 1, CommandId: 1, Argument: 0, GuestAttack: false, EquipmentReaction: null, MagicSequenceId: null, StatusCountdown: false, GroupTarget: false, MimeSource: null, GuestReaction: null, Callback: null })
        {
            throw new InvalidDataException("A Lucky Sevens strike requires an automatic resident attack.");
        }
        if (command.AddedCut && command is not { ActorSlot: >= 0 and < 3, Priority: 3, CommandId: 1, Argument: 0, GuestAttack: false, EquipmentReaction: null, MagicSequenceId: null, StatusCountdown: false, GroupTarget: false })
        {
            throw new InvalidDataException("A linked follow-up strike requires a resident actor and a native attack.");
        }
        if (command.HostAutoPotionInventorySlot is int hostInventorySlot && (hostInventorySlot is < 0 or >= Ff7NativeBattleInventory.SlotCount ||
            command is not { GuestAttack: false, ActorSlot: >= 0 and < 3, Priority: 1, GroupTarget: false, EquipmentReaction: null, MagicSequenceId: null, Reflected: false, CompelledAttack: false, GuestReaction: Ff7BattleGuestReaction.AutoPotion, CommandId: (byte)Ff7BattleCommand.Item, GuestAbility: 0, Argument: 0 or 1 or 2 or 5 } || command.TargetMask != 1 << command.ActorSlot))
        {
            throw new InvalidDataException("A host Auto-Potion requires its reserved FFVII inventory slot and single guest recipient.");
        }
        if (command.HostAutoPotionInventorySlot is null && command.GuestReaction is { } guestReaction &&
            (command is not { GuestAttack: true, ActorSlot: >= 0 and < 3, Priority: 1, EquipmentReaction: null, MagicSequenceId: null, Reflected: false, CompelledAttack: false } ||
                command.GroupTarget != (guestReaction == Ff7BattleGuestReaction.AutomaticGuardian) ||
                guestReaction switch
                {
                    Ff7BattleGuestReaction.Counter => command.CommandId != (byte)Ff7BattleCommand.Attack || (command.TargetMask & 0x3F0) == 0,
                    Ff7BattleGuestReaction.AutoPotion => command.CommandId != (byte)Ff7BattleCommand.Item || command.TargetMask != 1 << command.ActorSlot,
                    Ff7BattleGuestReaction.AngeloRush => command is not { CommandId: (byte)Ff7BattleCommand.Magic, GuestAbility: 0xF00B } || (command.TargetMask & 0x3F0) == 0,
                    Ff7BattleGuestReaction.AngeloRecover => command is not { CommandId: (byte)Ff7BattleCommand.Magic, GuestAbility: 0xF00C } || command.TargetMask != 1 << command.ActorSlot,
                    Ff7BattleGuestReaction.AngeloReverse => command is not { CommandId: (byte)Ff7BattleCommand.Magic, GuestAbility: 0xF00D } || command.TargetMask != 1 << command.ActorSlot,
                    Ff7BattleGuestReaction.AngeloPeriodic => command is not { CommandId: (byte)Ff7BattleCommand.Magic, GuestAbility: >= 0xF00C and <= 0xF00E } || command.TargetMask is not (1 or 2 or 4),
                    Ff7BattleGuestReaction.AutomaticGuardian => command is not { CommandId: (byte)Ff7BattleCommand.Magic, GuestAbility: 0xF500 or 0xF501 or 0xF5FF or >= 0xF507 and <= 0xF50A } || command.TargetMask == 0 ||
                        (command.TargetMask & (command.GuestAbility == 0xF5FF ? ~7 : ~0x3F0)) != 0,
                    _ => true
                }))
        {
            throw new InvalidDataException("A guest reaction requires its origin command and contact target.");
        }
        bool guestShape = command is { GuestAbility: 0, CommandId: 1, Argument: 0 } or { GuestAbility: 0, CommandId: 0x14, Argument: 0 } or { GuestAbility: > 0, CommandId: 2 } or { GuestAbility: > 0 and <= byte.MaxValue, CommandId: 4 };
        if (command.ManipulationController is int controller && (controller is < 0 or >= 3 || command.ActorSlot < 4 || command.Priority != ReadyPriority((byte)Ff7BattleCommand.ControlledEnemy) || command.CommandId is not (0x20 or 2 or 0x0D) || command.GuestAttack || command.EquipmentReaction is not null))
        {
            throw new InvalidDataException("A controlled command requires its resident controller and physical enemy actor.");
        }
        if (command.CommandId == (byte)Ff7BattleCommand.EnemySkill && (command.ActorSlot is < 0 or 3 || command.ActorSlot < 3 && command.Priority != ReadyPriority(command.CommandId) && command.MimeSource is null || command.Argument >= 0x18 || command.AttackId != 0x48 + command.Argument))
        {
            throw new InvalidDataException("An enemy skill requires its matching global attack and native bank argument.");
        }
        if (command.StatusCountdown && (command is not { Priority: 3, ActorSlot: >= 0, CommandId: 2, Argument: 0x36, GuestAttack: false, GroupTarget: false, AttackId: null, Message: null, Callback: null } || command.TargetMask != 0 && command.TargetMask != 1 << command.ActorSlot))
        {
            throw new InvalidDataException("A status countdown requires its native self-targeted Death command.");
        }
        if (command.CompelledAttack && command is not { GuestAttack: true, GuestAbility: 0, CommandId: 1, Argument: 0, TargetMask: 0, GroupTarget: false })
        {
            throw new InvalidDataException("A compelled guest attack must await its ordinary target selection.");
        }
        if (command.GuestPrimaryTarget is int primary && (command is not { GuestAttack: true, Reflected: true, GroupTarget: true, CommandId: 2 } || primary is < 0 or 3 or > 9 || (command.TargetMask & (1 << primary)) == 0))
        {
            throw new InvalidDataException("A reflected group primary target must belong to its ordered selected contacts.");
        }
        if (command.GuestPresentationConfirmed && command is not { GuestAttack: true, CommandId: (byte)Ff7BattleCommand.Magic, GuestAbility: > 0, MagicSequenceId: null, MagicSelectionConfirmed: false, MagicDamageScalePercent: 100, Reflected: false })
        {
            throw new InvalidDataException("A confirmed guest presentation requires an ordinary, single-cast guest Magic command.");
        }
        if (command.GuestAbility != 0 && !command.GuestAttack || command.GuestAttack && (command.Priority != (command.GuestReaction is null ? ReadyPriority(command.CommandId) : 1) || command is not { ActorSlot: >= 0 and < 3, AttackId: null, Message: null, Callback: null } || !guestShape || command.Argument != command.GuestAbility || (command.TargetMask & 0x3F7) != command.TargetMask || command.CommandId == 0x14 && (command.TargetMask & 0x3F0) != command.TargetMask || (!command.CompelledAttack && (command.GroupTarget ? command.CommandId is not (2 or 4) || command.TargetMask == 0 : !System.Numerics.BitOperations.IsPow2(command.TargetMask)))))
        {
            throw new InvalidDataException("A guest command requires one selected actor occurrence and the ordinary player queue class.");
        }
    }

    private static Ff7BattleCommandQueueState Insert(Ff7BattleCommandQueueState state, Ff7BattleQueuedCommand command)
    {
        int slot = Array.FindIndex(state.Slots, entry => entry is null);
        byte priority = command.Priority;
        byte sequence = state.WriteSequences[priority];
        if (slot < 0 || unchecked((byte)(sequence - state.ReadSequences[priority])) >= Capacity)
        {
            throw new InvalidOperationException("FFVII battle command queue has no free slot in its native sequence window.");
        }
        Ff7BattleQueueEntry?[] slots = (Ff7BattleQueueEntry?[])state.Slots.Clone();
        byte[] write = (byte[])state.WriteSequences.Clone();
        slots[slot] = new(slot, sequence, command with { Message = command.Message?.ToArray() });
        write[priority] = unchecked((byte)(sequence + 1));
        return state with { Slots = slots, WriteSequences = write, LastEnqueuedPriority = priority };
    }
}
