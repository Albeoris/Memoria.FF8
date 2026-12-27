using System.Buffers.Binary;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public enum Ff7EquipmentSlot
{
    Weapon,
    Armor,
    Accessory
}

public sealed record Ff7EquipmentChoice(int? ItemId, int Quantity, string? UnavailableReason)
{
    public string? UnavailableReasonKey { get; init; }
}

public interface IFf7GuestArmorEquipment : IFf7GuestFieldVitals
{
    bool SupportsBracelets { get; }
    bool CanEquipBracelet(int characterId) => SupportsBracelets && StoryCharacters.Contains(characterId);
    void ApplyArmorChange(Ff7Progress candidate);
}

public sealed record Ff7GuestArmorPreview(Ff7Progress Progress, IReadOnlyList<Ff7MateriaState> ReturnedMateria);

public sealed partial class Ff7Session
{
    private sealed record MenuEquipmentChange(Ff7Progress Progress, int CharacterRecordId, byte MateriaFlags, IReadOnlyList<Ff7MateriaState> ReturnedMateria, IFf7GuestArmorEquipment? GuestArmor);
    private readonly record struct MenuEquipmentRestriction(string Key, string Fallback);

    public int? EquippedMenuItem(Ff7CharacterState character, Ff7EquipmentSlot slot)
    {
        var layout = EquipmentLayout(slot);
        int index = character.NativeRecord[layout.CharacterOffset];
        if (index == byte.MaxValue)
        {
            return null;
        }
        if (index >= layout.Count)
        {
            throw new InvalidDataException("Equipped FFVII gear references an absent original kernel record.");
        }
        return layout.FirstItemId + index;
    }

    public bool CanEditMenuEquipment(int characterId, Ff7EquipmentSlot slot)
    {
        return FindMenuEquipmentCharacter(characterId, slot, out _) is not null;
    }

    public static int BraceletRank(Ff7GuestBalance balance, int? armorItemId)
    {
        if (armorItemId is not int item)
        {
            return 0;
        }
        var layout = EquipmentLayout(Ff7EquipmentSlot.Armor);
        int index = item - layout.FirstItemId;
        if ((uint)index >= layout.Count || index >= balance.ArmorRanks.Count)
        {
            throw new InvalidDataException("A mapped FFVII armor has no junction rank.");
        }
        return balance.ArmorRanks[index];
    }

    public IReadOnlyList<Ff7EquipmentChoice> MenuEquipmentChoices(int characterId, Ff7EquipmentSlot slot)
    {
        if (FindMenuEquipmentCharacter(characterId, slot, out _) is not { } character)
        {
            return [];
        }
        var layout = EquipmentLayout(slot);
        _ = EquipmentRecords(layout.Section, layout.Stride, layout.Count);
        int? equipped = EquippedMenuItem(character, slot);
        List<Ff7EquipmentChoice> choices = [];
        if (slot == Ff7EquipmentSlot.Accessory && equipped.HasValue)
        {
            AddChoice(null);
        }
        foreach (Ff7InventorySlot item in Progress.Inventory)
        {
            if (item.Quantity > 0 && IsCompatibleEquipment(characterId, slot, item.ItemId))
            {
                AddChoice(item);
            }
        }
        return choices.AsReadOnly();

        void AddChoice(Ff7InventorySlot? incoming)
        {
            MenuEquipmentRestriction? restriction = EquipmentChangeRestriction(character, slot, equipped, incoming);
            choices.Add(new(incoming?.ItemId, incoming?.Quantity ?? 0, restriction?.Fallback) { UnavailableReasonKey = restriction?.Key });
        }
    }

    public Ff7GuestArmorPreview? PreviewGuestArmor(int characterId, int itemId)
    {
        return PrepareMenuEquipmentChange(characterId, Ff7EquipmentSlot.Armor, itemId) is { GuestArmor: not null } change
            ? new(change.Progress, change.ReturnedMateria)
            : null;
    }

    public bool TryEquipMenuItem(int characterId, Ff7EquipmentSlot slot, int? itemId)
    {
        if (PrepareMenuEquipmentChange(characterId, slot, itemId) is not { } change)
        {
            return false;
        }
        PublishNativeMenuPartyStatistics(change.Progress, change.CharacterRecordId, change.MateriaFlags, change.GuestArmor);
        return true;
    }

    private MenuEquipmentChange? PrepareMenuEquipmentChange(int characterId, Ff7EquipmentSlot slot, int? itemId)
    {
        if (!CanUsePlayerMenu || FindMenuEquipmentCharacter(characterId, slot, out IFf7GuestArmorEquipment? guestArmor) is not { } character)
        {
            return null;
        }
        Ff7InventorySlot? incoming = itemId is int selected ? Progress.Inventory.SingleOrDefault(item => item.ItemId == selected && item.Quantity > 0) : null;
        if (itemId.HasValue && (incoming is null || !IsCompatibleEquipment(characterId, slot, itemId.Value)))
        {
            return null;
        }
        int? equipped = EquippedMenuItem(character, slot);
        if (EquipmentChangeRestriction(character, slot, equipped, incoming) is not null)
        {
            return null;
        }

        Ff7InventorySlot[] inventory = Ff7NativeInventory.Normalize(Progress.Inventory);
        if (incoming is not null)
        {
            inventory = incoming.Quantity == 1
                ? inventory.Where(item => item.ItemId != incoming.ItemId).ToArray()
                : inventory.Select(item => item.ItemId == incoming.ItemId ? item with { Quantity = item.Quantity - 1 } : item).ToArray();
        }
        if (equipped is int returned)
        {
            inventory = Ff7NativeInventory.Acquire(inventory, (ushort)(returned | 512));
        }

        var layout = EquipmentLayout(slot);
        byte[] record = character.NativeRecord.ToArray();
        record[layout.CharacterOffset] = incoming is null ? byte.MaxValue : (byte)(incoming.ItemId - layout.FirstItemId);
        Ff7MateriaState[] materia = Progress.Materia;
        List<Ff7MateriaState> returnedMateria = [];
        byte materiaFlags = 0;
        if (incoming is not null)
        {
            foreach ((int offset, uint encoded) in DisplacedMateria(character, slot, incoming.ItemId))
            {
                int id = (byte)encoded;
                if (id >= materiaTypes.Length)
                {
                    throw new InvalidDataException("Equipped FFVII materia references an absent original kernel record.");
                }
                materia = Ff7NativeMateriaInventory.Acquire(materia, id, encoded >> 8);
                returnedMateria.Add(new(id, encoded >> 8));
                BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(offset), uint.MaxValue);
                if (executable.NativeMateriaClasses[materiaTypes[id] & 15] == 10)
                {
                    materiaFlags |= 1;
                }
                if (id == 44)
                {
                    materiaFlags |= 2;
                }
            }
        }
        Ff7Progress candidate = Progress with
        {
            Characters = Progress.Characters.Select(current => current.Id == character.Id ? current with { NativeRecord = record } : current).ToArray(),
            Inventory = inventory,
            Materia = materia
        };
        candidate.Validate();
        return new(candidate, character.Id, materiaFlags, returnedMateria.AsReadOnly(), guestArmor);
    }

    private MenuEquipmentRestriction? EquipmentChangeRestriction(Ff7CharacterState character, Ff7EquipmentSlot slot, int? equipped, Ff7InventorySlot? incoming)
    {
        if (incoming is null)
        {
            if (slot != Ff7EquipmentSlot.Accessory || !equipped.HasValue)
            {
                return new("ff7.equip.restriction.no-removable-gear", "There is no removable gear in this slot.");
            }
            byte flags = World?.ReadPersistentByte(512 + 0x6F) ?? Machine.Variables.ReadByte(FieldBank.Persistent2Byte, 0x6F);
            if ((flags & 1) != 0)
            {
                return new("ff7.equip.restriction.accessory-removal", "Accessory removal is currently unavailable.");
            }
        }
        else
        {
            if (incoming.ItemId == equipped)
            {
                return new("ff7.equip.restriction.already-equipped", "This gear is already equipped.");
            }
            if (slot == Ff7EquipmentSlot.Accessory)
            {
                var layout = EquipmentLayout(slot);
                ReadOnlySpan<byte> accessory = EquipmentRecords(layout.Section, layout.Stride, layout.Count).Slice((incoming.ItemId - layout.FirstItemId) * layout.Stride, layout.Stride);
                if (!Ff7NativeEquipmentEffects.IsAccessorySpecialSupported(accessory[5] == byte.MaxValue ? null : accessory[5]))
                {
                    return new("ff7.equip.restriction.accessory-effects", "This accessory requires a battle command that is unavailable.");
                }
            }
            if (Progress.Materia.Length + DisplacedMateria(character, slot, incoming.ItemId).Count > 200)
            {
                return new("ff7.equip.restriction.materia-capacity", "Make room in materia inventory for the displaced materia.");
            }
        }
        if (equipped is int returned)
        {
            Ff7InventorySlot? stack = Progress.Inventory.SingleOrDefault(item => item.ItemId == returned);
            if (stack?.Quantity >= 99 || stack is null && Progress.Inventory.Length == Ff7NativeInventory.SlotCount && incoming?.Quantity != 1)
            {
                return new("ff7.equip.restriction.inventory-capacity", "Make room in item inventory for the equipped gear.");
            }
        }
        return null;
    }

    private Ff7CharacterState? FindMenuEquipmentCharacter(int characterId, Ff7EquipmentSlot slot, out IFf7GuestArmorEquipment? guestArmor)
    {
        guestArmor = null;
        if (!Enum.IsDefined(slot))
        {
            return null;
        }
        IFf7GuestFieldVitals? guests = GuestFieldVitals;
        if (guests?.StoryCharacters.Contains(characterId) == true)
        {
            if (slot != Ff7EquipmentSlot.Armor || guests is not IFf7GuestArmorEquipment equipment || !equipment.CanEquipBracelet(characterId))
            {
                return null;
            }
            guestArmor = equipment;
        }
        return Ff7NativeCharacterIdentity.ActiveRecord(Progress, characterId);
    }

    private bool IsCompatibleEquipment(int characterId, Ff7EquipmentSlot slot, int itemId)
    {
        var layout = EquipmentLayout(slot);
        int index = itemId - layout.FirstItemId;
        if ((uint)index >= layout.Count)
        {
            return false;
        }
        ReadOnlySpan<byte> records = EquipmentRecords(layout.Section, layout.Stride, layout.Count);
        ushort mask = BinaryPrimitives.ReadUInt16LittleEndian(records[(index * layout.Stride + layout.CompatibilityOffset)..]);
        return (mask & (1 << characterId)) != 0;
    }

    private List<(int Offset, uint Encoded)> DisplacedMateria(Ff7CharacterState character, Ff7EquipmentSlot slot, int incoming)
    {
        if (slot == Ff7EquipmentSlot.Accessory)
        {
            return [];
        }
        var layout = EquipmentLayout(slot);
        ReadOnlySpan<byte> records = EquipmentRecords(layout.Section, layout.Stride, layout.Count);
        ReadOnlySpan<byte> slots = records.Slice((incoming - layout.FirstItemId) * layout.Stride + layout.KernelMateriaOffset, 8);
        List<(int Offset, uint Encoded)> displaced = [];
        for (int index = 0; index < slots.Length; index++)
        {
            int offset = layout.CharacterMateriaOffset + index * 4;
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(character.NativeRecord.AsSpan(offset));
            if (slots[index] == 0 && encoded != uint.MaxValue)
            {
                displaced.Add((offset, encoded));
            }
        }
        return displaced;
    }

    private ReadOnlySpan<byte> EquipmentRecords(int section, int stride, int count)
    {
        IReadOnlyList<KernelSection> kernel = MenuKernel();
        if (kernel.Count <= section || kernel[section].Data.Length != stride * count)
        {
            throw new InvalidDataException("FFVII Equip requires the original equipment kernel records.");
        }
        return kernel[section].Data.Span;
    }

    private IReadOnlyList<KernelSection> MenuKernel()
    {
        return battleKernel ??= KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
    }

    private static (int CharacterOffset, int FirstItemId, int Section, int Stride, int Count, int CompatibilityOffset, int CharacterMateriaOffset, int KernelMateriaOffset, int KernelGrowthOffset) EquipmentLayout(Ff7EquipmentSlot slot) => slot switch
    {
        Ff7EquipmentSlot.Weapon => (28, 128, 5, 44, 128, 14, 64, 28, 6),
        Ff7EquipmentSlot.Armor => (29, 256, 6, 36, 32, 18, 96, 9, 17),
        Ff7EquipmentSlot.Accessory => (30, 288, 7, 16, 32, 12, 0, 0, -1),
        _ => throw new ArgumentOutOfRangeException(nameof(slot))
    };
}
