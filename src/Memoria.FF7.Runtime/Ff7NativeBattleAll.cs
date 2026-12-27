using System.Buffers.Binary;
using System.Collections.ObjectModel;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7GroupTargeting(Ff7BattleCommand Command, byte Ability, int? Uses);

/// <summary>Reads the initial per-action battle uses granted by All and Mega All materia.</summary>
public static class Ff7NativeBattleAll
{
    internal const int UnlimitedUses = int.MaxValue;
    private const byte CommandStockMask = 0x80;

    public static IReadOnlyDictionary<byte, int> Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
        => ReadActions(character, kernel, includeCommands: false);

    internal static IReadOnlyDictionary<byte, int> ReadActions(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel, bool includeCommands = true)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(kernel);
        ReadOnlySpan<byte> materia = kernel.Single(section => section.Type == 8).Data.Span;
        ReadOnlySpan<byte> attacks = kernel.Single(section => section.Type == 1).Data.Span;
        ReadOnlySpan<byte> record = character.NativeRecord;
        if (record.Length != 132 || materia.Length != 96 * 20 || attacks.Length != 128 * Ff7BattleAttack.RecordSize)
        {
            throw new InvalidDataException("FFVII All materia admission requires original character and kernel records.");
        }
        Dictionary<byte, int> uses = [];
        foreach (Ff7LinkedMateriaPair pair in Ff7NativeEquipmentEffects.ReadLinkedMateria(character, kernel))
        {
            ReadOnlySpan<byte> support = materia.Slice((byte)pair.Support * 20, 20);
            ReadOnlySpan<byte> magic = materia.Slice((byte)pair.Partner * 20, 20);
            AddPair(support, pair.Support >> 8, magic, pair.Partner >> 8, attacks, uses);
        }
        int megaAllRank = 0;
        for (int slot = 0; slot < 16; slot++)
        {
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(record[(64 + slot * 4)..]);
            if ((byte)encoded == byte.MaxValue)
            {
                continue;
            }
            if ((byte)encoded >= 96)
            {
                throw new InvalidDataException("FFVII All materia admission references an absent original materia.");
            }
            ReadOnlySpan<byte> equipped = materia.Slice((byte)encoded * 20, 20);
            if (IsMegaAll(equipped))
            {
                megaAllRank += Ff7NativeMateriaInventory.ReadLevel(equipped, encoded >> 8);
            }
        }
        if (megaAllRank > 0)
        {
            foreach (Ff7BattleSpell spell in Ff7NativeBattleSpells.Read(character, kernel))
            {
                if ((spell.Attack.TargetFlags & 8) != 0)
                {
                    uses[spell.AttackId] = uses.GetValueOrDefault(spell.AttackId) + megaAllRank;
                }
            }
            if (includeCommands)
            {
                foreach (Ff7NativeBattleCommandGrant grant in Ff7NativeBattleCommandGrants.Read(character, kernel))
                {
                    Ff7BattleCommand command = (Ff7BattleCommand)grant.Command;
                    if (SupportsMegaAllGrouping(command))
                    {
                        uses[GroupUseKey(command, 0)] = megaAllRank;
                    }
                }
            }
        }
        return new ReadOnlyDictionary<byte, int>(uses);
    }

    internal static bool IsMegaAll(ReadOnlySpan<byte> materia) => (materia[13] & 15) == 4 && materia[14] == 0x51;

    internal static bool SupportsMegaAllGrouping(Ff7BattleCommand command)
        => command is Ff7BattleCommand.Steal or Ff7BattleCommand.Sense or Ff7BattleCommand.Morph or Ff7BattleCommand.Deathblow or Ff7BattleCommand.Manipulate or Ff7BattleCommand.Mug;

    internal static byte GroupUseKey(Ff7BattleCommand command, ushort argument)
        => command == Ff7BattleCommand.Magic ? checked((byte)argument) : (byte)(CommandStockMask | (byte)command);

    internal static IReadOnlyList<Ff7GroupTargeting> Describe(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel, Ff7BattleCommand? replacement)
    {
        List<Ff7GroupTargeting> entries = [];
        foreach (var row in ReadActions(character, kernel).OrderBy(row => row.Key))
        {
            entries.Add((row.Key & CommandStockMask) == 0
                ? new(Ff7BattleCommand.Magic, row.Key, row.Value)
                : new((Ff7BattleCommand)(row.Key & ~CommandStockMask), 0, row.Value));
        }
        if (replacement is Ff7BattleCommand.SlashAll or Ff7BattleCommand.Flash)
        {
            entries.Add(new(replacement.Value, 0, null));
        }
        return entries.AsReadOnly();
    }

    private static void AddPair(ReadOnlySpan<byte> support, uint supportAp, ReadOnlySpan<byte> magic, uint magicAp, ReadOnlySpan<byte> attacks, Dictionary<byte, int> uses)
    {
        if ((support[13] & 0x0F) != 5 || support[14] != 0x51)
        {
            return;
        }
        int supportLevel = Ff7NativeMateriaInventory.ReadLevel(support, supportAp);
        if ((magic[13] & 0x0F) == 10)
        {
            for (byte spell = 0; spell < 56; spell++)
            {
                AddEligibleSpell(spell, supportLevel, attacks, uses);
            }
            return;
        }
        if ((magic[13] & 0x0F) != 9)
        {
            return;
        }
        int magicLevel = Ff7NativeMateriaInventory.ReadLevel(magic, magicAp);
        foreach (byte spell in magic.Slice(14, magicLevel))
        {
            AddEligibleSpell(spell, supportLevel, attacks, uses);
        }
    }

    private static void AddEligibleSpell(byte spell, int level, ReadOnlySpan<byte> attacks, Dictionary<byte, int> uses)
    {
        if (spell < 56 && (attacks[spell * Ff7BattleAttack.RecordSize + 0x0C] & 8) != 0)
        {
            uses[spell] = uses.GetValueOrDefault(spell) + level;
        }
    }
}
