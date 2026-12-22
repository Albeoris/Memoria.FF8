namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattleSelection(ushort Argument, ushort Targets, bool Group = false);

public sealed partial class Ff7BattleSession
{
    public bool CanUseDoubleCommand(int slot, Ff7BattleCommand command)
    {
        if (MenuCommandId(slot, command) == (byte)command)
        {
            return false;
        }
        return PlayerMenuCommands(slot).Any(option => option.Command == command);
    }

    public byte MenuCommandId(int slot, Ff7BattleCommand command)
    {
        return ResidentPlayerStats(slot) is { } stats && HasDoubleCommand(stats, command) ? DoubleCommandId(command) : (byte)command;
    }

    private static bool HasDoubleCommand(Ff7BattlePlayerStats stats, Ff7BattleCommand command)
    {
        return command is Ff7BattleCommand.Magic or Ff7BattleCommand.Summon or Ff7BattleCommand.Item && stats.DoubleCommands.Contains(DoubleCommandId(command));
    }

    private static byte DoubleCommandId(Ff7BattleCommand command)
    {
        return (byte)(0x15 + (byte)command - (byte)Ff7BattleCommand.Magic);
    }

    public IReadOnlyList<Ff7BattleCommandOption> SecondCommandOptions(int slot, Ff7BattleCommand command, Ff7BattleSelection first)
    {
        if (MenuCommandId(slot, command) == (byte)command)
        {
            return [];
        }
        IReadOnlyList<Ff7BattleCommandOption> menu = PlayerMenuCommands(slot);
        if (!ValidDoubleSelection(menu, command, first))
        {
            return [];
        }

        // Only the item menu reserves the first selection. MP and materia charges belong to each dispatched action.
        List<Ff7BattleCommandOption> choices = [];
        foreach (Ff7BattleCommandOption option in menu)
        {
            if (option.Command != command)
            {
                continue;
            }
            if (command == Ff7BattleCommand.Item && first.Argument == option.Argument)
            {
                if (option.Cost > 1)
                {
                    choices.Add(option with { Cost = option.Cost - 1 });
                }
                continue;
            }
            choices.Add(option);
        }
        return choices.AsReadOnly();
    }

    public bool SubmitDoubleCommand(int slot, Ff7BattleCommand command, Ff7BattleSelection first, Ff7BattleSelection second)
    {
        if (!ValidDoubleSelection(SecondCommandOptions(slot, command, first), command, second))
        {
            return false;
        }

        long id = checked(state.NextMagicSequenceId + 1);
        Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.StageReady(state.Queue, Create(first));
        queue = Ff7BattleCommandQueue.StageReady(queue, Create(second));
        state = state with { Queue = queue, NextMagicSequenceId = id };
        Replace(Actor(slot) with { AwaitingTurn = false });
        return true;

        Ff7BattleQueuedCommand Create(Ff7BattleSelection choice)
        {
            return new(Ff7BattleCommandQueue.ReadyPriority((byte)command), slot, (byte)command, choice.Argument, choice.Targets, GroupTarget: choice.Group) { DoubleCommandId = id };
        }
    }

    private static bool ValidDoubleSelection(IReadOnlyList<Ff7BattleCommandOption> menu, Ff7BattleCommand command, Ff7BattleSelection selection)
    {
        Ff7BattleCommandOption? option = menu.FirstOrDefault(entry => entry.Command == command && entry.Argument == selection.Argument);
        if (option is null || option.UnsupportedReason is not null || selection.Group && (command != Ff7BattleCommand.Magic || option.GroupUses == 0))
        {
            return false;
        }
        if (command == Ff7BattleCommand.Summon && (selection.Targets & 15) != 0)
        {
            return false;
        }
        return ValidSequenceSelection(option, selection.Targets, selection.Group);
    }

    private Ff7BattleQueuedCommand ResolveDoubleCommandGroup(Ff7BattleQueuedCommand command)
    {
        if (command.DoubleCommandId is not null && command.GroupTarget && !AdmitsMegaAllGroup(command))
        {
            return command with { GroupTarget = false };
        }
        return command;
    }

    private void ValidateDoubleCommands(Ff7BattleSnapshot snapshot)
    {
        IEnumerable<Ff7BattleQueuedCommand> commands = snapshot.Queue.Ready.OfType<Ff7BattleQueuedCommand>().Concat(snapshot.Queue.Slots.OfType<Ff7BattleQueueEntry>().Select(entry => entry.Command));
        if (snapshot.Action?.Command is { DoubleCommandId: not null } active)
        {
            Ff7BattleCommandQueue.ValidateCommand(active);
            commands = commands.Append(active);
        }
        foreach (var pair in commands.Where(command => command.DoubleCommandId.HasValue).GroupBy(command => command.DoubleCommandId!.Value))
        {
            Ff7BattleQueuedCommand owner = pair.First();
            if (pair.Key > snapshot.NextMagicSequenceId || pair.Count() > 2 || pair.Any(entry => entry.ActorSlot != owner.ActorSlot || entry.CommandId != owner.CommandId) || guestEquipmentSlots.Contains(owner.ActorSlot) || party[owner.ActorSlot] is not { } stats || !HasDoubleCommand(stats, (Ff7BattleCommand)owner.CommandId))
            {
                throw new InvalidDataException("A FFVII double command requires an equipped owner and at most two selections from one menu.");
            }
        }
    }
}
