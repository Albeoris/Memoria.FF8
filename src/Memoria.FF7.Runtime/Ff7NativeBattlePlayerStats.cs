using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7BattlePlayerStats(Ff7BattleDamageActor Actor, Ff7BattleDamageAction Attack, byte AttackTargetFlags, ushort AttackElements)
{
    public ushort AttackFlags { get; init; } = ushort.MaxValue;
    internal byte Strength { get; init; }
    public IReadOnlyList<Ff7LinkedCommandEffect> LinkedCommandEffects { get; init; } = Array.Empty<Ff7LinkedCommandEffect>();
    public Ff7EquipmentEffects Equipment { get; init; }
    public IReadOnlyList<Ff7EquipmentReaction> Reactions { get; init; } = Array.Empty<Ff7EquipmentReaction>();
}

/// <summary>Projects the equipped PC character record into its native battle damage and weapon inputs.</summary>
public static class Ff7NativeBattlePlayerStats
{
    internal readonly record struct CharacterStats(byte Strength, byte Vitality, byte Magic, byte Spirit, byte Dexterity, byte Luck, byte Attack, byte Accuracy, ushort Defense, byte Evade, byte MagicEvade, byte EquippedMateriaCount, byte AttackTargetFlags, Ff7EquipmentEffects Equipment, IReadOnlyList<Ff7EquipmentReaction> Reactions, IReadOnlyList<Ff7LinkedCommandEffect> LinkedCommandEffects);

    internal static ushort EffectiveAttackElements(ushort elements, bool ignoreNativeAffinity) => elements == ushort.MaxValue || ignoreNativeAffinity ? (ushort)0 : elements;

    internal static bool SupportsMateriaBattleEffects(int id, ReadOnlySpan<byte> materia)
    {
        int kind = materia[13] & 15;
        return kind is 6 or >= 8 and <= 12
            || id is 7 or 8 or 9 or 10
            || materia[13] is 0x20 or 0x40 && materia[14] is < 6 or 8 or 9
            || id == 0x0B && materia[13] == 0x30
            || materia[13] == 0 && materia[14] is 12 or 98
            || id == 0x0D && materia[13] == 0x20 && materia[14] == 0x53
            || Ff7NativeEquipmentEffects.SupportsIndependentPassive(materia)
            || kind == 5 && materia[14] is 0x51 or >= 0x54 and <= 0x5A or >= 0x5C and <= 0x5F or 0x63;
    }

    public static Ff7BattlePlayerStats Create(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> materiaModifiers)
    {
        return Create(character, kernel, materiaModifiers, requireBattleEffects: true);
    }

    internal static Ff7BattlePlayerStats Create(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> materiaModifiers, bool requireBattleEffects)
    {
        CharacterStats stats = Read(character, kernel, materiaModifiers, requireBattleEffects);
        ReadOnlySpan<byte> record = character.NativeRecord;
        ReadOnlySpan<byte> weapon = kernel[5].Data.Span.Slice(record[28] * 44, 44);
        uint statuses = (uint)(record[31] & 0x30);
        bool backRow = (record[32] & 1) == 0;
        Ff7BattleDamageActor actor = new(checked((ushort)character.Level), stats.Attack, stats.Magic, stats.Dexterity, stats.Luck, stats.Evade, stats.MagicEvade, stats.Defense, stats.Spirit, weapon[7], statuses, BackRow: backRow) { EquippedMateriaCount = stats.EquippedMateriaCount };

        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(weapon[40..]);
        if ((weapon[2] >> 4) is 1 or 3 or 6 or 10 or 11)
        {
            flags = (ushort)(flags & ~4);
        }
        Ff7BattleDamageAction weaponAttack = new(weapon[2], 16, stats.Accuracy, LongRange: (stats.AttackTargetFlags & 0x20) == 0, ForceCritical: (flags & 0x2000) == 0, CanBeBlinded: true);
        ushort elements = stats.Equipment.AttackElements;
        weaponAttack = weaponAttack with { NativePhysicalCategory = (flags & 4) == 0, NativeElements = elements == ushort.MaxValue ? (ushort)0 : elements, IgnoreNativeAffinity = (flags & 0x80) == 0 };
        return new(actor, weaponAttack, stats.AttackTargetFlags, elements) { AttackFlags = flags, Strength = stats.Strength, Equipment = stats.Equipment, Reactions = stats.Reactions, LinkedCommandEffects = stats.LinkedCommandEffects };
    }

    internal static CharacterStats Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel, IReadOnlyList<short> materiaModifiers, bool requireBattleEffects)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(materiaModifiers);
        ReadOnlySpan<byte> record = character.NativeRecord;
        if (record.Length != 132 || kernel.Count <= 8 || kernel[5].Data.Length != 128 * 44 || kernel[6].Data.Length != 32 * 36 || kernel[8].Data.Length != 96 * 20 || materiaModifiers.Count != 17 * 8)
        {
            throw new InvalidDataException("FFVII player damage statistics require the original character, equipment and materia records.");
        }
        if (record[28] >= 128 || record[29] >= 32)
        {
            throw new InvalidDataException("FFVII player damage statistics reference absent equipment.");
        }
        ReadOnlySpan<byte> weapon = kernel[5].Data.Span.Slice(record[28] * 44, 44);
        ReadOnlySpan<byte> armor = kernel[6].Data.Span.Slice(record[29] * 36, 36);
        Span<byte> equipmentBonuses = stackalloc byte[6];
        equipmentBonuses.Clear();
        AddGearBonuses(equipmentBonuses, weapon[20..]);
        AddGearBonuses(equipmentBonuses, armor[24..]);
        if (record[30] != byte.MaxValue)
        {
            if (kernel[7].Data.Length != 32 * 16 || record[30] >= 32)
            {
                throw new InvalidDataException("FFVII player damage statistics reference an absent accessory record.");
            }
            ReadOnlySpan<byte> accessory = kernel[7].Data.Span.Slice(record[30] * 16, 16);
            if (requireBattleEffects && !Ff7NativeEquipmentEffects.IsAccessorySpecialSupported(accessory[5] == byte.MaxValue ? null : accessory[5]))
            {
                throw new NotSupportedException($"FFVII battle accessory {record[30]} requires an unavailable battle command.");
            }
            for (int index = 0; index < 2; index++)
            {
                int stat = accessory[index];
                if (stat < equipmentBonuses.Length)
                {
                    equipmentBonuses[stat] = unchecked((byte)(equipmentBonuses[stat] + accessory[2 + index]));
                }
            }
        }

        Span<short> equippedBonuses = stackalloc short[6];
        equippedBonuses.Clear();
        Span<short> percentages = stackalloc short[6];
        percentages.Clear();
        byte attackTargetFlags = weapon[0];
        ReadOnlySpan<byte> materia = kernel[8].Data.Span;
        byte equippedMateriaCount = 0;
        for (int offset = 64; offset < 128; offset += 4)
        {
            int id = record[offset];
            if (id == byte.MaxValue)
            {
                continue;
            }
            equippedMateriaCount++;
            if (id >= materia.Length / 20)
            {
                throw new InvalidDataException("Equipped FFVII materia references an absent original record.");
            }
            ReadOnlySpan<byte> equipped = materia.Slice(id * 20, 20);
            int selector = equipped[14];
            if (equipped[13] is 0x20 or 0x40 && selector < percentages.Length)
            {
                uint ap = BinaryPrimitives.ReadUInt32LittleEndian(record[offset..]) >> 8;
                percentages[selector] = unchecked((short)(percentages[selector] + Ff7NativeMateriaInventory.RankedStatBonus(equipped, ap)));
            }
            if (id == 0x0B && equipped[13] == 0x30)
            {
                attackTargetFlags &= 0xDF;
            }
            if (requireBattleEffects && !SupportsMateriaBattleEffects(id, equipped))
            {
                throw new NotSupportedException($"FFVII battle materia {id} has unsupported equipment effects.");
            }
            int row = equipped[8];
            if (row == byte.MaxValue)
            {
                continue;
            }
            if (row >= materiaModifiers.Count / 8)
            {
                throw new InvalidDataException("Equipped FFVII materia references an absent statistic modifier row.");
            }
            for (int stat = 0; stat < equippedBonuses.Length; stat++)
            {
                equippedBonuses[stat] = unchecked((short)(equippedBonuses[stat] + materiaModifiers[row * 8 + stat]));
            }
        }

        Span<int> stats = stackalloc int[6];
        for (int stat = 0; stat < stats.Length; stat++)
        {
            int gearAdjusted = Math.Min(255, record[2 + stat] + record[8 + stat] + equipmentBonuses[stat]);
            int materiaBonus = equippedBonuses[stat] < 0 ? equippedBonuses[stat] : equippedBonuses[stat] & 255;
            stats[stat] = Math.Clamp(gearAdjusted + gearAdjusted * Math.Min((int)percentages[stat], 100) / 100 + materiaBonus, 0, 255);
        }

        byte attack = (byte)Math.Clamp(stats[0] + weapon[4], 1, 255);
        ushort defense = (ushort)Math.Min(255, stats[1] + armor[2]);
        return new((byte)stats[0], (byte)stats[1], (byte)stats[2], (byte)stats[3], (byte)stats[4], (byte)stats[5], attack, weapon[8], defense, armor[4], armor[5], equippedMateriaCount, attackTargetFlags, Ff7NativeEquipmentEffects.Read(character, kernel), Ff7NativeEquipmentReactions.Read(character, kernel), Ff7NativeLinkedCommandEffects.Read(character, kernel));
    }

    private static void AddGearBonuses(Span<byte> bonuses, ReadOnlySpan<byte> modifiers)
    {
        for (int index = 0; index < 4; index++)
        {
            int stat = modifiers[index];
            if (stat < bonuses.Length)
            {
                bonuses[stat] = unchecked((byte)(bonuses[stat] + modifiers[4 + index]));
            }
        }
    }
}
