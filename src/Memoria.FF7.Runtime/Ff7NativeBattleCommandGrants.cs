using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed record Ff7NativeBattleCommandGrant(byte Command, byte MateriaId, byte Rank, byte Slot);

public static class Ff7NativeBattleCommandGrants
{
    public static IReadOnlyList<Ff7NativeBattleCommandGrant> Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        return ReadGrants(character, kernel, beforeUpgrades: false);
    }

    internal static IReadOnlyList<Ff7NativeBattleCommandGrant> ReadGrants(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel, bool beforeUpgrades)
    {
        ReadOnlySpan<byte> materia = ReadDirectory(character, kernel);
        List<Ff7NativeBattleCommandGrant> result = [];
        HashSet<byte> commands = [];
        for (byte slot = 0; slot < 16; slot++)
        {
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(character.NativeRecord.AsSpan(64 + slot * 4));
            byte id = (byte)encoded;
            if (id == byte.MaxValue)
            {
                continue;
            }
            if (id >= 96)
            {
                throw new InvalidDataException("Equipped command materia references an absent native record.");
            }
            ReadOnlySpan<byte> record = materia.Slice(id * 20, 20);
            if ((record[13] & 15) == 7)
            {
                if (commands.Add((byte)Ff7BattleCommand.EnemySkill))
                {
                    result.Add(new((byte)Ff7BattleCommand.EnemySkill, id, 1, slot));
                }
                continue;
            }
            if ((record[13] & 15) == 8)
            {
                foreach (byte command in (ReadOnlySpan<byte>)[5, 6, 7, 9, 10, 11, 12])
                {
                    if (commands.Add(command))
                    {
                        result.Add(new(command, id, 1, slot));
                    }
                }
                continue;
            }
            if ((record[13] & 15) != 6)
            {
                continue;
            }
            byte rank = checked((byte)Ff7NativeMateriaInventory.ReadLevel(record, encoded >> 8));
            byte granted = RankedCommand(record, rank);
            if (commands.Add(granted))
            {
                result.Add(new(granted, id, rank, slot));
            }
        }
        if (!beforeUpgrades && commands.Contains((byte)Ff7BattleCommand.Mug))
        {
            result.RemoveAll(grant => grant.Command == (byte)Ff7BattleCommand.Steal);
        }
        return result.AsReadOnly();
    }

    public static Ff7BattleCommand? ReadAttackReplacement(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ReadOnlySpan<byte> materia = ReadDirectory(character, kernel);
        bool megaAll = false;
        Ff7BattleCommand? replacement = null;
        for (int offset = 64; offset < 128; offset += 4)
        {
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(character.NativeRecord.AsSpan(offset));
            int id = (byte)encoded;
            if (id == byte.MaxValue)
            {
                continue;
            }
            if (id >= materia.Length / 20)
            {
                throw new InvalidDataException("An attack replacement references an absent native materia record.");
            }
            ReadOnlySpan<byte> record = materia.Slice(id * 20, 20);
            megaAll |= Ff7NativeBattleAll.IsMegaAll(record);
            if (record[13] == 0x12)
            {
                int rank = Ff7NativeMateriaInventory.ReadLevel(record, encoded >> 8);
                replacement = (Ff7BattleCommand)RankedCommand(record, rank);
                if (replacement is not (Ff7BattleCommand.SlashAll or Ff7BattleCommand.Flash or Ff7BattleCommand.DoubleCut or Ff7BattleCommand.FourCut))
                {
                    throw new InvalidDataException("The selected materia does not grant a native attack replacement.");
                }
            }
        }
        // Each socket writes the same attack slot. Mega All runs after the complete equipment scan.
        return megaAll && replacement != Ff7BattleCommand.Flash ? Ff7BattleCommand.SlashAll : replacement;
    }

    public static IReadOnlyList<byte> ReadDoubleCommands(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ReadOnlySpan<byte> materia = ReadDirectory(character, kernel);
        List<byte> result = [];
        for (int offset = 64; offset < 128; offset += 4)
        {
            byte id = character.NativeRecord[offset];
            if (id == byte.MaxValue)
            {
                continue;
            }
            if (id >= materia.Length / 20)
            {
                throw new InvalidDataException("A double command references an absent native materia record.");
            }
            ReadOnlySpan<byte> record = materia.Slice(id * 20, 20);
            if ((record[13] & 15) != 3)
            {
                continue;
            }
            byte command = record[14];
            if (command is < 0x15 or > 0x17)
            {
                throw new InvalidDataException("The selected materia does not grant a native double command.");
            }
            if (!result.Contains(command))
            {
                result.Add(command);
            }
        }
        result.Sort();
        return result.Count == 0 ? Array.Empty<byte>() : result.AsReadOnly();
    }

    public static IReadOnlyList<byte> ReadEnemySkills(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        return EnemySkills(ReadEnemySkillMask(character, kernel) ?? 0);
    }

    internal static IReadOnlyList<byte> EnemySkills(uint mask)
    {
        byte[] skills = new byte[BitOperations.PopCount(mask)];
        for (int index = 0; index < skills.Length; index++)
        {
            skills[index] = (byte)BitOperations.TrailingZeroCount(mask);
            mask &= mask - 1;
        }
        return Array.AsReadOnly(skills);
    }

    // An empty Enemy Skill materia can learn skills. A character without one cannot.
    internal static uint? ReadEnemySkillMask(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ReadOnlySpan<byte> materia = ReadDirectory(character, kernel);
        uint? mask = null;
        for (int offset = 64; offset < 128; offset += 4)
        {
            if (IsEnemySkillMateria(character.NativeRecord[offset], materia))
            {
                mask = mask.GetValueOrDefault() | (BinaryPrimitives.ReadUInt32LittleEndian(character.NativeRecord.AsSpan(offset)) >> 8);
            }
        }
        return mask;
    }

    internal static bool IsEnemySkillMateria(byte id, ReadOnlySpan<byte> materia)
    {
        if (id == byte.MaxValue)
        {
            return false;
        }
        if (id >= materia.Length / 20)
        {
            throw new InvalidDataException("Equipped command materia references an absent native record.");
        }
        return (materia[id * 20 + 13] & 15) == 7;
    }

    private static ReadOnlySpan<byte> ReadDirectory(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(kernel);
        KernelSection[] sections = kernel.Where(section => section is not null && section.Type == 8).ToArray();
        if (character.NativeRecord is null || character.NativeRecord.Length != 132 || sections.Length != 1 || sections[0].Data.Length != 96 * 20)
        {
            throw new InvalidDataException("Native command grants require complete character and materia directories.");
        }
        return sections[0].Data.Span;
    }

    private static byte RankedCommand(ReadOnlySpan<byte> record, int rank)
    {
        foreach (byte command in record.Slice(14, 5))
        {
            if (command >= 32 && command != byte.MaxValue)
            {
                throw new InvalidDataException("Command materia grants an absent native command identity.");
            }
        }
        for (int index = rank - 1; index >= 0; index--)
        {
            byte command = record[14 + index];
            if (command != byte.MaxValue)
            {
                return command;
            }
        }
        throw new InvalidDataException("Command materia has no reachable grant at its native AP rank.");
    }
}
