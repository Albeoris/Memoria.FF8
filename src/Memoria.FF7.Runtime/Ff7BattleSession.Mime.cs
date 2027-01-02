namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleMimeAction(int SourceSlot, byte Command, ushort Argument, ushort TargetMask, bool GroupTarget, Ff7MateriaCommandEffect Effects, long? SequenceId)
{
    public byte MpTurboLevel { get; init; }
    public int QuadraMagicCasts { get; init; }
}

public sealed partial class Ff7BattleSession
{
    private bool CanRememberMimeAction(Ff7BattleQueuedCommand command)
    {
        return command.MimeSource is null && command.CommandId is not (byte)Ff7BattleCommand.Mime and < 0x20 && command.Priority != 3 && !command.StatusCountdown && command.QuadraMagic is not { Followup: true } && ResidentPlayerStats(command.ActorSlot) is not null;
    }

    private void RememberMimeAction(Ff7BattleQueuedCommand command, byte mpTurboLevel, ushort mimeTargets)
    {
        if (!CanRememberMimeAction(command))
        {
            return;
        }

        Ff7BattleMimeAction entry = new(command.ActorSlot, command.CommandId, command.Argument, mimeTargets, command.GroupTarget, CommandEquipmentEffects(command), command.DoubleCommandId ?? command.MagicSequenceId)
        {
            MpTurboLevel = mpTurboLevel,
            QuadraMagicCasts = command.QuadraMagic?.Remaining ?? 0
        };
        Ff7BattleMimeAction? previous = state.MimeHistory?.FirstOrDefault();
        state = state with { MimeHistory = previous is not null && entry.SequenceId is not null && entry.SequenceId == previous.SequenceId && entry.SourceSlot == previous.SourceSlot ? [previous, entry] : [entry] };
    }

    private void ApplyMimeCommand(Ff7BattleQueuedCommand invocation)
    {
        int slot = invocation.ActorSlot;
        if (ResidentPlayerStats(slot) is null)
        {
            return;
        }

        bool copied = false;
        foreach (Ff7BattleMimeAction entry in state.MimeHistory ?? [])
        {
            if (!CanMime(entry, slot))
            {
                continue;
            }
            byte priority = invocation.Priority == 1 ? (byte)1 : (byte)4;
            ushort? attackId = entry.Command == (byte)Ff7BattleCommand.EnemySkill ? (ushort)(0x48 + entry.Argument) : null;
            Ff7BattleQueuedCommand repeat = new(priority, slot, entry.Command, entry.Argument, entry.TargetMask, attackId, GroupTarget: entry.GroupTarget) { MimeSource = entry };
            state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, repeat) };
            copied = true;
        }
        if (!copied && systemMessages is { } messages)
        {
            string? source = state.MimeHistory?.FirstOrDefault() is { Command: (byte)Ff7BattleCommand.Limit } previous ? Name(previous.SourceSlot) : null;
            state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, messages.FormatMimeFailure(Name(slot), source)) };
        }
    }

    private bool CanMime(Ff7BattleMimeAction action, int slot)
    {
        return (Ff7BattleCommand)action.Command switch
        {
            Ff7BattleCommand.Limit => action.SourceSlot == slot && action.Argument is not (>= 0x95 and <= 0x9B) && CanUseLimit(Actor(slot), action.Argument),
            Ff7BattleCommand.Item => ReadBattleItem(action.Argument) is not null,
            Ff7BattleCommand.EnemySkill => action.Argument < 24 && Ff7NativeBattleActionResolver.SupportsResidentAttack(ReadKernelAttack(0x48 + action.Argument)),
            Ff7BattleCommand.Summon => action.Argument is >= 0x38 and < 0x48 && HasSummonResources((byte)action.Argument),
            Ff7BattleCommand.Magic => action.Argument < 0x36 && Ff7NativeEquipmentReactions.SupportsAction(action.Command, (byte)action.Argument, kernel),
            Ff7BattleCommand.Coin => action.Argument is > 0 and <= 60000,
            Ff7BattleCommand.Throw => action.Argument is >= 128 and < 256,
            _ when UsesWeaponDamage(action.Command) => true,
            Ff7BattleCommand.Steal or Ff7BattleCommand.Sense or Ff7BattleCommand.Manipulate or Ff7BattleCommand.Defend or Ff7BattleCommand.Change => true,
            _ => false
        };
    }

    private Ff7MateriaCommandEffect MimeCommandEffects(Ff7BattleQueuedCommand command) => command.MimeSource?.Effects ?? CommandEquipmentEffects(command);

    private void ValidateMimeSnapshot(Ff7BattleSnapshot snapshot)
    {
        bool IsResidentCommand(int slot, byte command) => slot is >= 0 and < 3 && !guestEquipmentSlots.Contains(slot) && party[slot] is not null && command is > 0 and < 0x20 and not (byte)Ff7BattleCommand.Mime;
        if (snapshot.Action is { MimeTargets: not 0 } pending && (pending.Applied || (pending.MimeTargets & ~0x3F7) != 0 || pending.Command.MimeSource is not null || !IsResidentCommand(pending.Command.ActorSlot, pending.Command.CommandId)))
        {
            throw new InvalidDataException("A retained FFVII Mime target selection requires an unapplied resident command.");
        }

        bool Owned(Ff7BattleMimeAction action)
        {
            bool cast = action.Command is (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Summon;
            if (action.MpTurboLevel > 5 || action.QuadraMagicCasts is not (0 or >= 4 and <= 8) || !cast && (action.MpTurboLevel != 0 || action.QuadraMagicCasts != 0))
            {
                return false;
            }
            return IsResidentCommand(action.SourceSlot, action.Command) && (action.TargetMask & 0x3F7) == action.TargetMask && action.SequenceId is null or > 0;
        }
        if (snapshot.MimeHistory is { } history && (history.Length > 2 || history.Any(action => action is null || !Owned(action))))
        {
            throw new InvalidDataException("A FFVII Mime history requires up to two native player actions.");
        }

        Ff7BattleQueuedCommand?[] work = [snapshot.Action?.Command, .. snapshot.Queue.Slots.Select(entry => entry?.Command)];
        foreach (Ff7BattleQueuedCommand command in work.OfType<Ff7BattleQueuedCommand>().Where(command => command.MimeSource is not null))
        {
            Ff7BattleMimeAction original = command.MimeSource!;
            if (!Owned(original) || command.Priority is not (1 or 4) || command.ActorSlot is < 0 or >= 3 || guestEquipmentSlots.Contains(command.ActorSlot) || party[command.ActorSlot] is null || command.CommandId != original.Command || command.Argument != original.Argument || command.EquipmentReaction is not null || command.MagicSequenceId is not null || !CanMime(original, command.ActorSlot))
            {
                throw new InvalidDataException("A FFVII mimed command requires its original native player action.");
            }
        }
    }
}
