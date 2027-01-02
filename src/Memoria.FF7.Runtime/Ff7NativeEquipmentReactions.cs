using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public enum Ff7EquipmentReactionTrigger
{
    OnHit,
    BattleStart,
    OnDeath
}

public enum Ff7EquipmentReactionPool
{
    None,
    Command,
    Magic,
    Summon
}

public enum Ff7EquipmentReactionAvailability
{
    Available,
    PartiallyAvailable,
    Unavailable
}

public readonly record struct Ff7EquipmentReaction(int Slot, int MateriaId, Ff7EquipmentReactionTrigger Trigger, byte Command, byte Argument, byte RateOrUses)
{
    public Ff7EquipmentReactionPool RandomPool { get; init; }
    public Ff7EquipmentReactionAvailability Availability { get; init; }
}

internal static class Ff7NativeEquipmentReactions
{
    internal static ReadOnlySpan<byte> MasterCommands => [5, 6, 8, 9, 10, 11, 12];

    internal static IReadOnlyList<Ff7EquipmentReaction> Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        const int maximumReactions = 8;
        ReadOnlySpan<byte> actor = character.NativeRecord;
        ReadOnlySpan<byte> directory = kernel[8].Data.Span;
        List<Ff7EquipmentReaction> reactions = [];
        for (int slot = 0; slot < 16 && reactions.Count < maximumReactions; slot++)
        {
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(actor[(64 + slot * 4)..]);
            if ((byte)encoded != 0x0D)
            {
                continue;
            }
            ReadOnlySpan<byte> counter = directory.Slice((byte)encoded * 20, 20);
            if (counter[13] == 0x20 && counter[14] == 0x53)
            {
                byte rate = counter[14 + Ff7NativeMateriaInventory.ReadLevel(counter, encoded >> 8)];
                reactions.Add(new(slot, (byte)encoded, Ff7EquipmentReactionTrigger.OnHit, (byte)Ff7BattleCommand.Attack, 0, rate));
            }
        }

        HashSet<byte>? commands = null;
        foreach (Ff7LinkedMateriaPair pair in Ff7NativeEquipmentEffects.ReadLinkedMateria(character, kernel))
        {
            ReadOnlySpan<byte> support = directory.Slice((byte)pair.Support * 20, 20);
            int selector = support[14];
            if (selector is < 0x54 or > 0x57 || reactions.Count == maximumReactions)
            {
                continue;
            }

            ReadOnlySpan<byte> partner = directory.Slice((byte)pair.Partner * 20, 20);
            byte rate = support[14 + Ff7NativeMateriaInventory.ReadLevel(support, pair.Support >> 8)];
            Ff7EquipmentReactionTrigger trigger = selector switch
            {
                0x56 => Ff7EquipmentReactionTrigger.BattleStart,
                0x57 => Ff7EquipmentReactionTrigger.OnDeath,
                _ => Ff7EquipmentReactionTrigger.OnHit
            };
            Ff7EquipmentReaction entry = new(pair.SupportSlot, (byte)pair.Support, trigger, 0, 0, rate);
            switch (partner[13] & 15)
            {
                case 6 when selector != 0x55:
                    commands ??= Ff7NativeBattleCommandGrants.ReadGrants(character, kernel, beforeUpgrades: true).Select(grant => grant.Command).ToHashSet();
                    if (partner[14] is 5 or 6 or >= 8 and <= 12 && commands.Contains(partner[14]))
                    {
                        reactions.Add(entry with { Command = partner[14] });
                    }
                    if (reactions.Count < maximumReactions && partner[15] is 7 or 0x11 && commands.Contains(partner[15]))
                    {
                        reactions.Add(entry with { Command = partner[15] });
                    }
                    break;
                case 8 when selector != 0x55:
                    reactions.Add(entry with { RandomPool = Ff7EquipmentReactionPool.Command });
                    break;
                case 9 when selector != 0x54:
                    int rank = Ff7NativeMateriaInventory.ReadLevel(partner, pair.Partner >> 8);
                    for (int level = rank; level > 0; level--)
                    {
                        byte attack = partner[13 + level];
                        if (attack != byte.MaxValue)
                        {
                            reactions.Add(entry with { Command = (byte)Ff7BattleCommand.Magic, Argument = attack });
                            break;
                        }
                    }
                    break;
                case 10 when selector != 0x54:
                    reactions.Add(entry with { Command = (byte)Ff7BattleCommand.Magic, RandomPool = Ff7EquipmentReactionPool.Magic });
                    break;
                case 11 when selector != 0x54:
                    reactions.Add(entry with { Command = (byte)Ff7BattleCommand.Summon, Argument = partner[14] });
                    break;
                case 12 when selector != 0x54:
                    reactions.Add(entry with { Command = (byte)Ff7BattleCommand.Summon, RandomPool = Ff7EquipmentReactionPool.Summon });
                    break;
            }
        }
        for (int index = 0; index < reactions.Count; index++)
        {
            Ff7EquipmentReaction entry = reactions[index];
            int count = PoolSize(entry.RandomPool);
            int supported = 0;
            for (int choice = 0; choice < count; choice++)
            {
                var (command, argument) = Pick(entry, choice);
                if (SupportsAction(command, argument, kernel))
                {
                    supported++;
                }
            }
            reactions[index] = entry with { Availability = supported == count ? Ff7EquipmentReactionAvailability.Available : supported == 0 ? Ff7EquipmentReactionAvailability.Unavailable : Ff7EquipmentReactionAvailability.PartiallyAvailable };
        }
        return reactions.Count == 0 ? Array.Empty<Ff7EquipmentReaction>() : reactions.AsReadOnly();
    }

    internal static int PoolSize(Ff7EquipmentReactionPool pool) => pool switch
    {
        Ff7EquipmentReactionPool.Command => MasterCommands.Length,
        Ff7EquipmentReactionPool.Magic => 0x36,
        Ff7EquipmentReactionPool.Summon => 16,
        _ => 1
    };

    internal static (byte Command, byte Argument) Pick(Ff7EquipmentReaction entry, int choice) => entry.RandomPool switch
    {
        Ff7EquipmentReactionPool.Command => (MasterCommands[choice], 0),
        Ff7EquipmentReactionPool.Magic => ((byte)Ff7BattleCommand.Magic, (byte)choice),
        Ff7EquipmentReactionPool.Summon => ((byte)Ff7BattleCommand.Summon, (byte)(0x38 + choice)),
        _ => (entry.Command, entry.Argument)
    };

    internal static bool SupportsAction(byte command, byte argument, IReadOnlyList<KernelSection> kernel)
    {
        return (Ff7BattleCommand)command switch
        {
            Ff7BattleCommand.Attack or Ff7BattleCommand.Sense or Ff7BattleCommand.Steal or Ff7BattleCommand.Mug
                or Ff7BattleCommand.Morph or Ff7BattleCommand.Deathblow or Ff7BattleCommand.Manipulate
                or Ff7BattleCommand.Coin or Ff7BattleCommand.Throw or Ff7BattleCommand.Mime => true,
            Ff7BattleCommand.Magic when argument < 0x36 => Ff7NativeBattleActionResolver.SupportsResidentAttack(Ff7BattleAttack.Read(kernel[1].Data.Span.Slice(argument * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize))),
            Ff7BattleCommand.Summon => argument is >= 0x38 and < 0x48,
            _ => false
        };
    }
}
