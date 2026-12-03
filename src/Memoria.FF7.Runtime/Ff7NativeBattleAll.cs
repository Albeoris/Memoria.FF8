using System.Collections.ObjectModel;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

/// <summary>Reads the initial per-spell battle uses granted by linked All materia.</summary>
public static class Ff7NativeBattleAll
{
    public static IReadOnlyDictionary<byte, int> Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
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
        return new ReadOnlyDictionary<byte, int>(uses);
    }

    private static void AddPair(ReadOnlySpan<byte> support, uint supportAp, ReadOnlySpan<byte> magic, uint magicAp, ReadOnlySpan<byte> attacks, Dictionary<byte, int> uses)
    {
        if ((support[13] & 0x0F) != 5 || support[14] != 0x51 || (magic[13] & 0x0F) != 9)
        {
            return;
        }
        int supportLevel = Ff7NativeMateriaInventory.ReadLevel(support, supportAp);
        int magicLevel = Ff7NativeMateriaInventory.ReadLevel(magic, magicAp);
        foreach (byte spell in magic.Slice(14, magicLevel))
        {
            if (spell < 56 && (attacks[spell * Ff7BattleAttack.RecordSize + 0x0C] & 8) != 0)
            {
                uses[spell] = uses.GetValueOrDefault(spell) + supportLevel;
            }
        }
    }
}
