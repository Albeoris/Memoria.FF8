using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Events;

namespace Memoria.FF7.Runtime;

public enum Ff7MateriaClass : byte
{
    Magic = 4,
    Support = 5,
    Command = 8,
    Independent = 9,
    Summon = 10
}

public sealed record Ff7EquippedMateriaSlot(int Slot, bool Linked, int MateriaId, uint AbilityPoints)
{
    public Ff7MateriaClass? MateriaClass { get; init; }
}

public sealed partial class Ff7Session
{
    public int? EnemySkillCount(int materiaId, uint abilityPoints)
    {
        if ((uint)materiaId >= materiaTypes.Length || abilityPoints > 0xFFFFFF)
        {
            throw new InvalidDataException("A materia progress display requires a valid record and its 24-bit value.");
        }
        return (materiaTypes[materiaId] & 15) == 7 ? BitOperations.PopCount(abilityPoints) : null;
    }

    public IReadOnlyList<Ff7EquippedMateriaSlot> EquippedMateria(int characterId)
    {
        if (Ff7NativeCharacterIdentity.ActiveRecord(Progress, characterId) is not { } character)
        {
            return [];
        }
        return EquippedMateria(character);
    }

    private IReadOnlyList<Ff7EquippedMateriaSlot> EquippedMateria(Ff7CharacterState character)
    {
        ReadOnlySpan<byte> record = character.NativeRecord;
        var weaponLayout = EquipmentLayout(Ff7EquipmentSlot.Weapon);
        var armorLayout = EquipmentLayout(Ff7EquipmentSlot.Armor);
        ReadOnlySpan<byte> weapon = EquipmentRecords(weaponLayout.Section, weaponLayout.Stride, weaponLayout.Count).Slice(record[weaponLayout.CharacterOffset] * weaponLayout.Stride + weaponLayout.KernelMateriaOffset, 8);
        ReadOnlySpan<byte> armor = EquipmentRecords(armorLayout.Section, armorLayout.Stride, armorLayout.Count).Slice(record[armorLayout.CharacterOffset] * armorLayout.Stride + armorLayout.KernelMateriaOffset, 8);
        List<Ff7EquippedMateriaSlot> slots = [];
        for (int slot = 0; slot < 16; slot++)
        {
            int kind = slot < 8 ? weapon[slot] & 3 : armor[slot - 8] & 3;
            if (kind != 0)
            {
                uint materia = BinaryPrimitives.ReadUInt32LittleEndian(record[(64 + slot * 4)..]);
                byte id = (byte)materia;
                if (id != byte.MaxValue && id >= materiaTypes.Length)
                {
                    throw new InvalidDataException("The equipped materia references an absent kernel record.");
                }
                slots.Add(new(slot, kind is 2 or 3, id, materia >> 8)
                {
                    MateriaClass = id == byte.MaxValue ? null : (Ff7MateriaClass)executable.NativeMateriaClasses[materiaTypes[id] & 15]
                });
            }
        }
        return slots.AsReadOnly();
    }

    public bool EquipMateria(int characterId, int equippedSlot, int? inventorySlot)
    {
        if (!CanUsePlayerMenu || GuestFieldVitals?.StoryCharacters.Contains(characterId) == true)
        {
            return false;
        }
        Ff7EquippedMateriaSlot? equipped = EquippedMateria(characterId).SingleOrDefault(candidate => candidate.Slot == equippedSlot);
        if (equipped is null)
        {
            return false;
        }
        List<Ff7MateriaState> inventory = [.. Ff7NativeMateriaInventory.Normalize(Progress.Materia)];
        Ff7MateriaState? replacement = inventorySlot is int slot ? inventory.SingleOrDefault(materia => materia.NativeSlot == slot) : null;
        if (inventorySlot.HasValue && replacement is null || replacement is null && (equipped.MateriaId == 255 || inventory.Count == 200))
        {
            return false;
        }
        if (replacement is not null)
        {
            inventory.Remove(replacement);
        }
        if (equipped.MateriaId != 255)
        {
            int freeSlot = inventorySlot ?? Enumerable.Range(0, 200).First(slot => inventory.All(materia => materia.NativeSlot != slot));
            inventory.Add(new(equipped.MateriaId, equipped.AbilityPoints, freeSlot));
        }
        Ff7CharacterState[] characters = (Ff7CharacterState[])Progress.Characters.Clone();
        int recordId = Ff7NativeCharacterIdentity.RecordId(characterId);
        int index = Array.FindIndex(characters, character => character.Id == recordId);
        byte[] native = (byte[])characters[index].NativeRecord.Clone();
        uint encoded = replacement is null ? uint.MaxValue : replacement.AbilityPoints << 8 | (uint)replacement.MateriaId;
        BinaryPrimitives.WriteUInt32LittleEndian(native.AsSpan(64 + equippedSlot * 4), encoded);
        characters[index] = characters[index] with { NativeRecord = native };
        Ff7Progress candidate = Progress with { Characters = characters, Materia = Ff7NativeMateriaInventory.Normalize(inventory) };
        candidate.Validate();
        PublishNativeMenuPartyStatistics(candidate, recordId);
        return true;
    }

    private FieldHostReply AcquireMateria(FieldMateriaCommand command)
    {
        if (Progress.Materia.Length == 200)
        {
            return new(true, unchecked((int)command.Encoded));
        }
        int id = (byte)command.Encoded;
        if (id >= materiaTypes.Length)
        {
            throw new NotSupportedException("FFVII acquired materia references an absent original kernel record.");
        }
        Progress = Progress with { Materia = Ff7NativeMateriaInventory.Acquire(Progress.Materia, id, command.Encoded >> 8) };
        int flags = executable.NativeMateriaClasses[materiaTypes[id] & 15] == 10 ? 1 : 0;
        if (id == 44)
        {
            flags |= 2;
        }
        if (flags != 0)
        {
            byte current = Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 75);
            Machine.Variables.WriteByte(FieldBank.Persistent0Byte, 75, (byte)(current | flags));
        }
        return new(true, -1);
    }
}
