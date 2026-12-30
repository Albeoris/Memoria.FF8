using System.Buffers.Binary;

namespace Memoria.FF7.Runtime;

public static class Ff7NativeMateriaInventory
{
    public const int SlotCount = 200;

    internal static int GrowthMultiplier(int growthRate) => growthRate switch { 0 => 0, 2 => 2, 3 => 3, _ => 1 };

    internal static int RankedStatBonus(ReadOnlySpan<byte> materia, uint abilityPoints)
    {
        int level = ReadLevel(materia, abilityPoints);
        if (materia[13] == 0x40)
        {
            while (level > 0 && materia[14 + level] == byte.MaxValue)
            {
                level--;
            }
            if (level == 0)
            {
                throw new InvalidDataException("FFVII stat materia has no defined bonus at its current level.");
            }
        }
        return materia[14 + level];
    }

    internal static int ReadLevel(ReadOnlySpan<byte> materia, uint abilityPoints)
    {
        for (int index = 3; index >= 0; index--)
        {
            ushort threshold = BinaryPrimitives.ReadUInt16LittleEndian(materia[(index * 2)..]);
            if (threshold != ushort.MaxValue && abilityPoints >= threshold * 100u)
            {
                return index + 2;
            }
        }
        return 1;
    }

    public static Ff7MateriaState[] Normalize(IReadOnlyList<Ff7MateriaState> inventory)
    {
        Span<int> owners = stackalloc int[SlotCount];
        Validate(inventory, owners);
        return Ff7NativeInventorySlots.Resolve(inventory, owners, static materia => materia.NativeSlot, static (materia, slot) => materia with { NativeSlot = slot });
    }

    internal static void Validate(IReadOnlyList<Ff7MateriaState> inventory)
    {
        Validate(inventory, stackalloc int[SlotCount]);
    }

    private static void Validate(IReadOnlyList<Ff7MateriaState> inventory, Span<int> owners)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        if (inventory.Count > SlotCount)
        {
            throw new InvalidDataException("The native materia inventory exceeds 200 slots.");
        }
        owners.Fill(-1);
        for (int index = 0; index < inventory.Count; index++)
        {
            Ff7MateriaState materia = inventory[index] ?? throw new InvalidDataException("A native materia record is missing.");
            ValidateMateria(materia.MateriaId, materia.AbilityPoints);
            Ff7NativeInventorySlots.Reserve(owners, materia.NativeSlot, index);
        }
    }

    private static void ValidateMateria(int materiaId, uint abilityPoints)
    {
        if (materiaId is < 0 or > 254 || abilityPoints > 0xFFFFFF)
        {
            throw new InvalidDataException("The native encoded materia is invalid.");
        }
    }

    public static Ff7MateriaState[] Acquire(IReadOnlyList<Ff7MateriaState> inventory, int materiaId, uint abilityPoints)
    {
        ValidateMateria(materiaId, abilityPoints);
        Ff7MateriaState[] normalized = Normalize(inventory);
        if (normalized.Length == SlotCount)
        {
            return normalized;
        }
        int slot = Ff7NativeInventorySlots.FirstFree(normalized, static materia => materia.NativeSlot);
        return [.. normalized.AsSpan(0, slot), new(materiaId, abilityPoints, slot), .. normalized.AsSpan(slot)];
    }

    public static Ff7MateriaState[] Erase(IReadOnlyList<Ff7MateriaState> inventory, int nativeSlot, int materiaId)
    {
        Ff7MateriaState[] normalized = Normalize(inventory);
        Ff7MateriaState selected = normalized.Single(materia => materia.NativeSlot == nativeSlot);
        if (selected.MateriaId != materiaId)
        {
            throw new InvalidDataException("The selected native materia slot changed its identity.");
        }
        return normalized.Where(materia => materia.NativeSlot != nativeSlot).ToArray();
    }
}
