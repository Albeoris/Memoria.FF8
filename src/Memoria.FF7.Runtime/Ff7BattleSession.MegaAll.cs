namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private static int GroupUses(Ff7BattleActorState actor, Ff7BattleCommand command, ushort argument = 0)
    {
        return actor.AllUses?.GetValueOrDefault(Ff7NativeBattleAll.GroupUseKey(command, argument)) ?? 0;
    }

    private bool AdmitsMegaAllGroup(Ff7BattleQueuedCommand command)
    {
        return command.MimeSource is not null || GroupUses(Actor(command.ActorSlot), (Ff7BattleCommand)command.CommandId, command.Argument) > 0;
    }

    private static bool TrySpendAllUse(Ff7BattleActorState source, Ff7BattleQueuedCommand command, out Dictionary<byte, int>? remaining)
    {
        remaining = source.AllUses;
        if (!command.GroupTarget || command.MimeSource is not null || command.QuadraMagic is not null)
        {
            return true;
        }
        byte key = Ff7NativeBattleAll.GroupUseKey((Ff7BattleCommand)command.CommandId, command.Argument);
        if (remaining?.TryGetValue(key, out int uses) != true || uses <= 0)
        {
            return false;
        }
        if (uses != Ff7NativeBattleAll.UnlimitedUses)
        {
            remaining = new(remaining) { [key] = uses - 1 };
        }
        return true;
    }

    private bool SpendCommandAllUse(Ff7BattleQueuedCommand command)
    {
        Ff7BattleActorState actor = Actor(command.ActorSlot);
        if (!TrySpendAllUse(actor, command, out Dictionary<byte, int>? remaining))
        {
            return false;
        }
        if (!ReferenceEquals(actor.AllUses, remaining))
        {
            Replace(actor with { AllUses = remaining });
        }
        return true;
    }
}
