using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed record Ff7BattleSpell(byte AttackId, Ff7BattleAttack Attack, byte MpTurboLevel = 0);

/// <summary>Projects the spell IDs enabled by the character's equipped native magic materia.</summary>
public static class Ff7NativeBattleSpells
{
    public static IEnumerable<Ff7BattleSpell> Catalog(IReadOnlyList<KernelSection> kernel)
    {
        ReadOnlyMemory<byte> attacks = kernel.Single(section => section.Type == 1).Data;
        // The magic table ends where the summon records begin.
        for (byte index = 0; index < 0x38; index++)
        {
            Ff7BattleAttack attack = Ff7BattleAttack.Read(attacks.Span.Slice(index * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
            if (Ff7NativeBattleActionResolver.SupportsResidentAttack(attack))
            {
                yield return new(index, attack);
            }
        }
    }

    public static IReadOnlyList<Ff7BattleSpell> Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(kernel);
        ReadOnlySpan<byte> materia = kernel.Single(section => section.Type == 8).Data.Span;
        ReadOnlySpan<byte> attacks = kernel.Single(section => section.Type == 1).Data.Span;
        if (character.NativeRecord.Length != 132 || materia.Length != 96 * 20 || attacks.Length != 128 * Ff7BattleAttack.RecordSize)
        {
            throw new InvalidDataException("FFVII battle spell admission requires original character, materia and attack records.");
        }
        SortedSet<byte> available = [];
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
                throw new InvalidDataException("Equipped FFVII materia references an absent original record.");
            }
            ReadOnlySpan<byte> equipped = materia.Slice(id * 20, 20);
            if ((equipped[13] & 15) == 10)
            {
                for (byte spell = 0; spell < 0x36; spell++)
                {
                    available.Add(spell);
                }
                continue;
            }
            if ((equipped[13] & 0x0F) != 9)
            {
                continue;
            }
            int level = Ff7NativeMateriaInventory.ReadLevel(equipped, encoded >> 8);
            foreach (byte spell in equipped.Slice(14, level))
            {
                if (spell < 56)
                {
                    available.Add(spell);
                }
            }
        }
        if (available.Count == 0)
        {
            return [];
        }

        Span<byte> turboLevels = stackalloc byte[56];
        turboLevels.Clear();
        ReadMpTurbo(character, materia, kernel, turboLevels, 9);

        List<Ff7BattleSpell> spells = new(available.Count);
        foreach (byte spell in available)
        {
            Ff7BattleAttack attack = Ff7BattleAttack.Read(attacks.Slice(spell * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
            byte turboLevel = turboLevels[spell];
            spells.Add(new(spell, ApplyMpTurboCost(attack, turboLevel), turboLevel));
        }
        return spells.AsReadOnly();
    }

    internal static Ff7BattleAttack ApplyMpTurboCost(Ff7BattleAttack attack, byte rank)
    {
        int cost = attack.CastingCost;
        return rank == 0 ? attack : attack with { CastingCost = (ushort)Math.Min(255, cost + cost * rank / 10 + 1) };
    }

    internal static void ReadMpTurbo(Ff7CharacterState character, ReadOnlySpan<byte> materia, IReadOnlyList<KernelSection> kernel, Span<byte> levels, int materiaClass)
    {
        foreach (Ff7LinkedMateriaPair pair in Ff7NativeEquipmentEffects.ReadLinkedMateria(character, kernel))
        {
            AddMpTurbo(pair.Support, pair.Partner, materia, levels, materiaClass);
        }
    }

    private static void AddMpTurbo(uint support, uint target, ReadOnlySpan<byte> materia, Span<byte> levels, int materiaClass)
    {
        ReadOnlySpan<byte> supportRecord = materia.Slice((byte)support * 20, 20);
        ReadOnlySpan<byte> targetRecord = materia.Slice((byte)target * 20, 20);
        if ((supportRecord[13] & 15) != 5 || supportRecord[14] != 0x58)
        {
            return;
        }

        int targetClass = targetRecord[13] & 15;
        int supportLevel = Ff7NativeMateriaInventory.ReadLevel(supportRecord, support >> 8);
        if (targetClass == materiaClass + 1)
        {
            Span<byte> masterLevels = materiaClass == 11 ? levels.Slice(0x38, 16) : levels;
            for (int index = 0; index < masterLevels.Length; index++)
            {
                masterLevels[index] = (byte)Math.Min(5, masterLevels[index] + supportLevel);
            }
            return;
        }
        if (targetClass != materiaClass)
        {
            return;
        }

        int targetCount = materiaClass == 11 ? 1 : Ff7NativeMateriaInventory.ReadLevel(targetRecord, target >> 8);
        foreach (byte spell in targetRecord.Slice(14, targetCount))
        {
            if (spell < levels.Length)
            {
                levels[spell] = (byte)Math.Min(5, levels[spell] + supportLevel);
            }
        }
    }

}
