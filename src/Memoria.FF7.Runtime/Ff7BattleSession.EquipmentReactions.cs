namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private void QueueOpeningEquipmentReactions()
    {
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (IsAlive(actor))
            {
                QueueEquipmentReactions(actor.Actor.Slot, Ff7EquipmentReactionTrigger.BattleStart);
            }
        }
        state = state with { EquipmentOpeningProcessed = true };
    }

    private void QueueContactEquipmentReactions(int attacker, int target, bool knockedOut, bool firstHit)
    {
        if (attacker < 4)
        {
            return;
        }
        if (knockedOut)
        {
            QueueEquipmentReactions(target, Ff7EquipmentReactionTrigger.OnDeath, attacker);
        }
        else if (firstHit && IsAlive(Actor(target)))
        {
            QueueEquipmentReactions(target, Ff7EquipmentReactionTrigger.OnHit, attacker);
        }
    }

    private void QueueEquipmentReactions(int slot, Ff7EquipmentReactionTrigger trigger, int? attacker = null)
    {
        if (ResidentPlayerStats(slot)?.Reactions is not { Count: > 0 } entries)
        {
            return;
        }

        Ff7BattleActorState source = Actor(slot);
        bool final = trigger == Ff7EquipmentReactionTrigger.OnDeath;
        if ((source.Actor.Conditions & 0x10) != 0 || !final && (source.Actor.Statuses & 0x82804C44) != 0)
        {
            return;
        }

        Dictionary<int, byte>? charges = null;
        for (int index = 0; index < entries.Count; index++)
        {
            Ff7EquipmentReaction entry = entries[index];
            if (entry.Trigger != trigger)
            {
                continue;
            }

            byte allowance = final ? source.FinalAttackUses?.GetValueOrDefault(index, entry.RateOrUses) ?? entry.RateOrUses : entry.RateOrUses;
            if (allowance == 0)
            {
                continue;
            }
            if (final)
            {
                charges ??= source.FinalAttackUses is null ? [] : new(source.FinalAttackUses);
                charges[index] = (byte)(allowance - 1);
            }
            if (ReactionRoll(100) >= (final ? 100 : allowance))
            {
                continue;
            }

            int choice = entry.RandomPool == Ff7EquipmentReactionPool.None ? 0 : ReactionRoll(Ff7NativeEquipmentReactions.PoolSize(entry.RandomPool));
            (byte command, byte argument) = Ff7NativeEquipmentReactions.Pick(entry, choice);
            byte? flags = ReactionTargetFlags(slot, command, argument);
            if (flags is null)
            {
                continue;
            }

            int target = attacker is int aggressor && (flags.Value & 2) != 0 ? aggressor : slot;
            ushort mask = trigger switch
            {
                Ff7EquipmentReactionTrigger.BattleStart => 0,
                Ff7EquipmentReactionTrigger.OnDeath => (ushort)((1 << target) & 0xF),
                _ => (ushort)(1 << target)
            };
            ushort queuedArgument = command is (byte)Ff7BattleCommand.Throw or (byte)Ff7BattleCommand.Coin ? ushort.MaxValue : argument;
            Ff7BattleQueuedCommand queued = new((byte)(final ? 0 : 1), slot, command, queuedArgument, mask) { EquipmentReaction = trigger };
            state = state with { Queue = Ff7BattleCommandQueue.Enqueue(state.Queue, queued) };
        }
        if (charges is not null)
        {
            Replace(source with { FinalAttackUses = charges });
        }
    }

    private int ReactionRoll(int choices) => (random.NextByte() * choices) >> 8;

    private byte? ReactionTargetFlags(int slot, byte command, ushort argument)
    {
        bool resource = command is (byte)Ff7BattleCommand.Throw or (byte)Ff7BattleCommand.Coin;
        if (!Ff7NativeEquipmentReactions.SupportsAction(command, resource ? (byte)0 : checked((byte)argument), kernel))
        {
            return null;
        }
        return (Ff7BattleCommand)command switch
        {
            Ff7BattleCommand.Attack => 3,
            Ff7BattleCommand.Magic => NativeBattleSpells(slot).SingleOrDefault(spell => spell.AttackId == argument)?.Attack.TargetFlags,
            Ff7BattleCommand.Summon when HasSummonResources(checked((byte)argument)) => NativeBattleSummons(slot).SingleOrDefault(summon => summon.AttackId == argument)?.Attack.TargetFlags,
            Ff7BattleCommand.Sense => 0x13,
            Ff7BattleCommand.Coin or Ff7BattleCommand.Throw => NativeResourceTargetFlags((Ff7BattleCommand)command),
            Ff7BattleCommand.Manipulate => ManipulateTargetFlags,
            Ff7BattleCommand.Mime => 0,
            Ff7BattleCommand.Steal or Ff7BattleCommand.Mug or Ff7BattleCommand.Morph or Ff7BattleCommand.Deathblow => party[slot]!.Value.AttackTargetFlags,
            _ => null
        };
    }

    private void ValidateEquipmentReactions(Ff7BattleSnapshot snapshot)
    {
        foreach (Ff7BattleActorState actor in snapshot.Actors)
        {
            if (actor.FinalAttackUses is not { } charges)
            {
                continue;
            }
            int slot = actor.Actor.Slot;
            IReadOnlyList<Ff7EquipmentReaction>? entries = slot is >= 0 and < 3 && !guestEquipmentSlots.Contains(slot) ? party[slot]?.Reactions : null;
            if (entries is null || charges.Any(pair => pair.Key < 0 || pair.Key >= entries.Count || entries[pair.Key].Trigger != Ff7EquipmentReactionTrigger.OnDeath || pair.Value >= entries[pair.Key].RateOrUses))
            {
                throw new InvalidDataException("A FFVII Final Attack charge must belong to a resident equipment reaction.");
            }
        }

        Ff7BattleQueuedCommand?[] commands = [snapshot.Action?.Command, .. snapshot.Queue.Slots.Select(entry => entry?.Command)];
        foreach (Ff7BattleQueuedCommand command in commands.OfType<Ff7BattleQueuedCommand>().Where(command => command.EquipmentReaction is not null))
        {
            Ff7BattleCommandQueue.ValidateCommand(command);
            int slot = command.ActorSlot;
            if (guestEquipmentSlots.Contains(slot) || party[slot]?.Reactions is not { } entries || !entries.Any(entry => MatchesEquipmentReaction(entry, command)) || ReactionTargetFlags(slot, command.CommandId, command.Argument) is null)
            {
                throw new InvalidDataException("A FFVII automatic command must belong to a resident equipment reaction.");
            }
        }
    }

    private static bool MatchesEquipmentReaction(Ff7EquipmentReaction entry, Ff7BattleQueuedCommand command)
    {
        if (entry.Trigger != command.EquipmentReaction)
        {
            return false;
        }
        ushort argument = command.CommandId is (byte)Ff7BattleCommand.Throw or (byte)Ff7BattleCommand.Coin ? (ushort)0 : command.Argument;
        return entry.RandomPool switch
        {
            Ff7EquipmentReactionPool.Command => Ff7NativeEquipmentReactions.MasterCommands.Contains(command.CommandId) && argument == 0,
            Ff7EquipmentReactionPool.Magic => command.CommandId == (byte)Ff7BattleCommand.Magic && command.Argument < 0x36,
            Ff7EquipmentReactionPool.Summon => command.CommandId == (byte)Ff7BattleCommand.Summon && command.Argument is >= 0x38 and < 0x48,
            _ => entry.Command == command.CommandId && entry.Argument == argument
        };
    }
}
