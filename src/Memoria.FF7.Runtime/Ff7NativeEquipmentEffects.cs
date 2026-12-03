using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public readonly record struct Ff7EquipmentEffects(ushort AttackElements, ushort WeakElements, ushort HalfElements, ushort NullElements, ushort AbsorbElements, uint AttackStatuses, uint ImmuneStatuses, uint InitialStatuses, uint PermanentStatuses, byte? AccessorySpecialEffect)
{
    public int CoverChancePercent => Passives.CoverChancePercent;
    public int ExperienceBonusPercent => Passives.ExperienceUnits == 0 ? 0 : (Passives.ExperienceUnits - 16) * 100 / 16;
    public int GilBonusPercent => Math.Min(16, Passives.GilBonusUnits) * 100 / 16;
    public bool RestoresHitPointsWhileWalking { get; init; }
    public bool ImprovesSteal => AccessorySpecialEffect == 4;
    public bool ImprovesManipulate => AccessorySpecialEffect == 5;
    public Ff7BattleDamageAffinity DefenseAgainst(ushort elements) => Ff7NativeBattleDamage.EffectiveAffinity(Ff7NativeBattleDamage.ElementFlags(elements, WeakElements, HalfElements, NullElements, AbsorbElements));
    internal Ff7EquipmentPassives Passives { get; init; }
}

internal readonly record struct Ff7EquipmentPassives(int ExperienceUnits, int GilBonusUnits, int CoverChancePercent);

internal readonly record struct Ff7LinkedMateriaPair(int SupportSlot, uint Support, uint Partner);

/// <summary>Projects equipment and linked materia into the native battle element and status operands.</summary>
public static class Ff7NativeEquipmentEffects
{
    public static Ff7EquipmentEffects Read(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(kernel);
        ReadOnlySpan<byte> record = character.NativeRecord;
        ReadEquipment(record, kernel, out ReadOnlySpan<byte> weapon, out ReadOnlySpan<byte> armor);
        ReadOnlySpan<byte> materia = ReadMateria(kernel);

        ushort attack = BinaryPrimitives.ReadUInt16LittleEndian(weapon[16..]);
        ushort half = 0;
        ushort nullify = 0;
        ushort absorb = 0;
        uint attackStatuses = StatusBit(weapon[5]);
        uint immune = StatusBit(armor[6]);
        AddArmorAffinity(armor[1], BinaryPrimitives.ReadUInt16LittleEndian(armor[20..]), ref half, ref nullify, ref absorb);

        byte? accessoryEffect = null;
        if (record[30] != byte.MaxValue)
        {
            ReadOnlySpan<byte> accessory = ReadGearRecord(kernel, 7, 32, 16, record[30]);
            AddArmorAffinity(accessory[4], BinaryPrimitives.ReadUInt16LittleEndian(accessory[6..]), ref half, ref nullify, ref absorb);
            immune |= BinaryPrimitives.ReadUInt32LittleEndian(accessory[8..]);
            accessoryEffect = accessory[5] == byte.MaxValue ? null : accessory[5];
        }

        Span<Ff7LinkedMateriaPair> pairs = stackalloc Ff7LinkedMateriaPair[8];
        int pairCount = CollectLinkedMateria(record, weapon[28..36], armor[9..17], materia, pairs);
        foreach (Ff7LinkedMateriaPair pair in pairs[..pairCount])
        {
            ReadOnlySpan<byte> support = materia.Slice((byte)pair.Support * 20, 20);
            ReadOnlySpan<byte> partner = materia.Slice((byte)pair.Partner * 20, 20);
            bool weaponPair = pair.SupportSlot < 8;
            if (support[14] == 0x5E && partner[12] < 16)
            {
                ushort mask = (ushort)(1 << partner[12]);
                if (weaponPair)
                {
                    attack |= mask;
                }
                else
                {
                    int rank = Ff7NativeMateriaInventory.ReadLevel(support, pair.Support >> 8);
                    AddArmorAffinity(rank switch { 1 => 2, 2 => 1, _ => 0 }, mask, ref half, ref nullify, ref absorb);
                }
            }
            else if (support[14] == 0x5F)
            {
                uint statuses = BinaryPrimitives.ReadUInt32LittleEndian(partner[9..]) & 0x00FFFFFF;
                if (weaponPair)
                {
                    attackStatuses |= statuses;
                }
                else
                {
                    immune |= statuses;
                }
            }
        }

        uint permanent = accessoryEffect switch
        {
            0 => Ff7NativeBattleStatuses.Haste,
            1 => 0x800000,
            2 => Ff7NativeBattleStatuses.DeathSentence,
            3 => Ff7NativeBattleStatuses.Reflect,
            _ => 0
        };
        uint initial = accessoryEffect == 6 ? Ff7NativeBattleStatuses.Barrier | Ff7NativeBattleStatuses.MagicBarrier : permanent;
        bool ignoreAffinity = (BinaryPrimitives.ReadUInt16LittleEndian(weapon[40..]) & 0x80) == 0;
        return new(Ff7NativeBattlePlayerStats.EffectiveAttackElements(attack, ignoreAffinity), 0, half, nullify, absorb, attackStatuses, immune, initial, permanent, accessoryEffect)
        {
            Passives = ReadPassives(record, materia),
            RestoresHitPointsWhileWalking = HasWalkingRecovery(record)
        };
    }

    public static bool IsAccessorySpecialSupported(byte? selector) => selector is null or <= 6;

    internal static bool HasWalkingRecovery(ReadOnlySpan<byte> character) => character[30] == 0x1B;

    internal static bool SupportsIndependentPassive(ReadOnlySpan<byte> materia) => HasNumericPassive(materia) || Ff7NativeBattleAll.IsMegaAll(materia);

    internal static Ff7EquipmentPassives ReadPassives(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel) => ReadPassives(character.NativeRecord, ReadMateria(kernel));

    private static Ff7EquipmentPassives ReadPassives(ReadOnlySpan<byte> character, ReadOnlySpan<byte> materia)
    {
        if (character.Length != 132)
        {
            throw new InvalidDataException("FFVII equipment passives require an original character record.");
        }
        int experience = 0;
        int gil = 0;
        int cover = 0;
        for (int offset = 64; offset < 128; offset += 4)
        {
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(character[offset..]);
            int entry = (byte)encoded;
            if (entry == byte.MaxValue)
            {
                continue;
            }
            if (entry >= 96)
            {
                throw new InvalidDataException("Equipped FFVII materia references an absent original record.");
            }
            ReadOnlySpan<byte> definition = materia.Slice(entry * 20, 20);
            if (!HasNumericPassive(definition))
            {
                continue;
            }
            int rank = Ff7NativeMateriaInventory.ReadLevel(definition, encoded >> 8);
            byte amount = definition[14 + rank];
            switch (definition[13])
            {
                case 0x20:
                    cover += amount;
                    break;
                case 0x40:
                case 0x41:
                    while (amount == byte.MaxValue && rank > 1)
                    {
                        amount = definition[14 + --rank];
                    }
                    if (definition[13] == 0x40)
                    {
                        experience += amount;
                    }
                    else
                    {
                        gil += amount;
                    }
                    break;
            }
        }
        return new(Math.Min(32, experience), Math.Min(32, gil), Math.Min(100, cover & 0xFF));
    }

    private static bool HasNumericPassive(ReadOnlySpan<byte> materia) => (materia[13], materia[14]) is (0x40, 10) or (0x41, 0) or (0x20, 11);

    internal static IReadOnlyList<Ff7LinkedMateriaPair> ReadLinkedMateria(Ff7CharacterState character, IReadOnlyList<KernelSection> kernel)
    {
        ReadOnlySpan<byte> record = character.NativeRecord;
        ReadEquipment(record, kernel, out ReadOnlySpan<byte> weapon, out ReadOnlySpan<byte> armor);
        Span<Ff7LinkedMateriaPair> pairs = stackalloc Ff7LinkedMateriaPair[8];
        int count = CollectLinkedMateria(record, weapon[28..36], armor[9..17], ReadMateria(kernel), pairs);
        return Array.AsReadOnly(pairs[..count].ToArray());
    }

    private static int CollectLinkedMateria(ReadOnlySpan<byte> character, ReadOnlySpan<byte> weaponSlots, ReadOnlySpan<byte> armorSlots, ReadOnlySpan<byte> materia, Span<Ff7LinkedMateriaPair> pairs)
    {
        int count = 0;
        for (int slot = 0; slot < 16; slot += 2)
        {
            ReadOnlySpan<byte> slots = slot < 8 ? weaponSlots : armorSlots;
            int offset = slot % 8;
            if ((slots[offset], slots[offset + 1]) is not ((2, 3) or (6, 7)))
            {
                continue;
            }
            uint first = BinaryPrimitives.ReadUInt32LittleEndian(character[(64 + slot * 4)..]);
            uint second = BinaryPrimitives.ReadUInt32LittleEndian(character[(68 + slot * 4)..]);
            if ((byte)first == byte.MaxValue || (byte)second == byte.MaxValue)
            {
                continue;
            }
            if ((byte)first >= 96 || (byte)second >= 96)
            {
                throw new InvalidDataException("Linked FFVII materia references an absent original record.");
            }
            bool firstIsSupport = (materia[(byte)first * 20 + 13] & 15) == 5;
            bool secondIsSupport = (materia[(byte)second * 20 + 13] & 15) == 5;
            if (firstIsSupport != secondIsSupport)
            {
                pairs[count++] = firstIsSupport ? new(slot, first, second) : new(slot + 1, second, first);
            }
        }
        return count;
    }

    private static void ReadEquipment(ReadOnlySpan<byte> character, IReadOnlyList<KernelSection> kernel, out ReadOnlySpan<byte> weapon, out ReadOnlySpan<byte> armor)
    {
        if (character.Length != 132)
        {
            throw new InvalidDataException("FFVII equipment effects require an original character record.");
        }
        weapon = ReadGearRecord(kernel, 5, 128, 44, character[28]);
        armor = ReadGearRecord(kernel, 6, 32, 36, character[29]);
    }

    private static ReadOnlySpan<byte> ReadGearRecord(IReadOnlyList<KernelSection> kernel, ushort type, int count, int stride, int id)
    {
        ReadOnlySpan<byte> data = kernel.Single(section => section.Type == type).Data.Span;
        if (id >= count || data.Length != count * stride)
        {
            throw new InvalidDataException("FFVII equipment effects require the original equipment records.");
        }
        return data.Slice(id * stride, stride);
    }

    private static ReadOnlySpan<byte> ReadMateria(IReadOnlyList<KernelSection> kernel)
    {
        ReadOnlySpan<byte> records = kernel.Single(section => section.Type == 8).Data.Span;
        if (records.Length != 96 * 20)
        {
            throw new InvalidDataException("FFVII equipment effects require the original materia records.");
        }
        return records;
    }

    private static uint StatusBit(byte status) => status < 32 ? 1U << status : 0;

    private static void AddArmorAffinity(int type, ushort elements, ref ushort half, ref ushort nullify, ref ushort absorb)
    {
        switch (type)
        {
            case 0:
                absorb |= elements;
                break;
            case 1:
                nullify |= elements;
                break;
            case 2:
                half |= elements;
                break;
        }
    }
}
